using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using Gssoft.Gscad.ApplicationServices;
using Gssoft.Gscad.DatabaseServices;
using Gssoft.Gscad.EditorInput;
using Gssoft.Gscad.Runtime;
using GcadApplication = Gssoft.Gscad.ApplicationServices.Application;

namespace GstarCadDrawingLibrary
{
    /// <summary>表格替换目标对象类型。</summary>
    public enum TableReplaceTarget
    {
        SingleLineText,
        MultiLineText,
        BlockAttribute,
        BlockName
    }

    /// <summary>表格替换配置。</summary>
    public sealed class TableMapConfig
    {
        public string FilePath;
        public IList<string> Headers;
        public IList<string[]> Rows;
        public int KeyColumnIndex;
        public int ValueColumnIndex;
        public TableReplaceTarget ObjectType;
        public string KeyTag;      // 仅块属性：键来源属性标签
        public string ValueTag;    // 仅块属性：写入目标属性标签（空=键属性）

        public string ColumnTitle(int index)
        {
            if (Headers != null && index >= 0 && index < Headers.Count)
            {
                return Headers[index];
            }
            return "列 " + (index + 1);
        }
    }

    /// <summary>
    /// 表格一对一替换 / 按表反向回填属性（DLTABLEMAP，v2.2 新增）。
    /// 语义：以 Excel/CSV 台账为数据源，取“键列”在图纸对象中匹配，把“值列”写入对象对应字段。
    /// 典型场景：按基站编号反查台账，把编号、站名等属性一一回填到图纸块/文字。
    /// </summary>
    public sealed class TableReplaceCommands
    {
        [CommandMethod("DLTABLEMAP")]
        public void ReplaceFromTable()
        {
            Run(delegate(Document document)
            {
                Editor editor = document.Editor;

                // 1) 选择 Excel/CSV 文件
                string filePath = PickTableFile();
                if (filePath == null)
                {
                    return;
                }

                // 2) 读取表格数据
                IList<string> headers;
                IList<string[]> rows = ReadTable(filePath, out headers);
                if (rows == null || rows.Count == 0)
                {
                    editor.WriteMessage("\n表格为空或无法读取。\n");
                    return;
                }

                // 3) 配置映射与目标对象
                TableMapConfig config;
                using (TableMapDialog dialog = new TableMapDialog(filePath, headers, rows))
                {
                    if (dialog.ShowDialog() != DialogResult.OK)
                    {
                        return;
                    }
                    config = dialog.Config;
                }

                // 4) 选择范围（整图或框选）
                ObjectId[] selected = null;
                PromptKeywordOptions scopeOptions = new PromptKeywordOptions("\n替换范围：");
                scopeOptions.Keywords.Add("整图");
                scopeOptions.Keywords.Add("框选");
                scopeOptions.Keywords.Default = "整图";
                scopeOptions.AllowNone = true;
                PromptResult scopeResult = editor.GetKeywords(scopeOptions);
                if (scopeResult.Status != PromptStatus.OK)
                {
                    return;
                }
                if (string.Equals(scopeResult.StringResult, "框选", StringComparison.OrdinalIgnoreCase))
                {
                    PromptSelectionOptions options = new PromptSelectionOptions();
                    options.MessageForAdding = "\n框选要处理的对象：";
                    options.MessageForRemoval = "\n移除对象：";
                    options.RejectObjectsOnLockedLayers = true;
                    PromptSelectionResult selectionResult = editor.GetSelection(options);
                    if (selectionResult.Status != PromptStatus.OK || selectionResult.Value == null)
                    {
                        return;
                    }
                    selected = selectionResult.Value.GetObjectIds();
                }

                // 5) 构建 键列→值列 映射
                Dictionary<string, string> map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                for (int r = 0; r < rows.Count; r++)
                {
                    string key = SafeCell(rows[r], config.KeyColumnIndex);
                    string value = SafeCell(rows[r], config.ValueColumnIndex);
                    if (!string.IsNullOrWhiteSpace(key) && !map.ContainsKey(key))
                    {
                        map[key] = value ?? string.Empty;
                    }
                }
                if (map.Count == 0)
                {
                    editor.WriteMessage("\n表格键列没有可用数据。\n");
                    return;
                }

                // 6) 执行替换
                int replaced = 0;
                int notFound = 0;
                using (Transaction transaction = document.Database.TransactionManager.StartTransaction())
                {
                    IEnumerable<ObjectId> iterate = (selected != null)
                        ? (IEnumerable<ObjectId>)selected
                        : IterateSpace(document.Database);
                    foreach (ObjectId objectId in iterate)
                    {
                        string keyValue;
                        string valueTag = string.IsNullOrEmpty(config.ValueTag) ? config.KeyTag : config.ValueTag;
                        if (config.ObjectType == TableReplaceTarget.SingleLineText)
                        {
                            if (!string.Equals(objectId.ObjectClass.DxfName, "TEXT", StringComparison.OrdinalIgnoreCase))
                            {
                                continue;
                            }
                            keyValue = GetTextString(transaction.GetObject(objectId, OpenMode.ForRead, false) as Entity);
                        }
                        else if (config.ObjectType == TableReplaceTarget.MultiLineText)
                        {
                            if (!string.Equals(objectId.ObjectClass.DxfName, "MTEXT", StringComparison.OrdinalIgnoreCase))
                            {
                                continue;
                            }
                            keyValue = GetTextString(transaction.GetObject(objectId, OpenMode.ForRead, false) as Entity);
                        }
                        else if (config.ObjectType == TableReplaceTarget.BlockAttribute)
                        {
                            if (!string.Equals(objectId.ObjectClass.DxfName, "INSERT", StringComparison.OrdinalIgnoreCase))
                            {
                                continue;
                            }
                            BlockReference reference = (BlockReference)transaction.GetObject(objectId, OpenMode.ForRead, false);
                            keyValue = ReadAttribute(reference, transaction, config.KeyTag);
                        }
                        else
                        {
                            if (!string.Equals(objectId.ObjectClass.DxfName, "INSERT", StringComparison.OrdinalIgnoreCase))
                            {
                                continue;
                            }
                            BlockReference reference = (BlockReference)transaction.GetObject(objectId, OpenMode.ForRead, false);
                            keyValue = GetEffectiveBlockName(reference, transaction);
                        }

                        if (string.IsNullOrWhiteSpace(keyValue))
                        {
                            continue;
                        }
                        string newValue;
                        if (!map.TryGetValue(keyValue.Trim(), out newValue))
                        {
                            notFound++;
                            continue;
                        }

                        Entity writable = transaction.GetObject(objectId, OpenMode.ForWrite, false) as Entity;
                        if (config.ObjectType == TableReplaceTarget.SingleLineText ||
                            config.ObjectType == TableReplaceTarget.MultiLineText)
                        {
                            SetTextString(writable, newValue);
                            replaced++;
                        }
                        else if (config.ObjectType == TableReplaceTarget.BlockAttribute)
                        {
                            if (WriteAttribute((BlockReference)writable, transaction, valueTag, newValue))
                            {
                                replaced++;
                            }
                        }
                        else
                        {
                            BlockReference reference = (BlockReference)writable;
                            reference.BlockTableRecord = FindBlockId(transaction, newValue);
                            replaced++;
                        }
                    }

                    transaction.Commit();
                }

                editor.Regen();
                editor.WriteMessage("\n表格替换完成：替换 " + replaced + " 处" +
                    (notFound > 0 ? "，未命中 " + notFound + " 处" : string.Empty) + "。\n");
            });
        }

        private static string SafeCell(string[] row, int index)
        {
            return (index >= 0 && index < row.Length) ? row[index] ?? string.Empty : string.Empty;
        }

        private static void Run(Action<Document> action)
        {
            Document document = GcadApplication.DocumentManager.MdiActiveDocument;
            if (document == null)
            {
                return;
            }
            try
            {
                action(document);
            }
            catch (System.Exception ex)
            {
                document.Editor.WriteMessage("\n操作失败：" + ex.Message + "\n");
            }
        }

        private static IEnumerable<ObjectId> IterateSpace(Database database)
        {
            List<ObjectId> ids = new List<ObjectId>();
            using (Transaction transaction = database.TransactionManager.StartTransaction())
            {
                BlockTableRecord currentSpace = (BlockTableRecord)transaction.GetObject(
                    database.CurrentSpaceId,
                    OpenMode.ForRead);
                foreach (ObjectId objectId in currentSpace)
                {
                    ids.Add(objectId);
                }
                transaction.Commit();
            }
            return ids;
        }

        private static string GetTextString(Entity entity)
        {
            if (entity is DBText)
            {
                return ((DBText)entity).TextString;
            }
            if (entity is MText)
            {
                return ((MText)entity).Contents;
            }
            if (entity is AttributeReference)
            {
                return ((AttributeReference)entity).TextString;
            }
            return null;
        }

        private static void SetTextString(Entity entity, string value)
        {
            if (entity is DBText)
            {
                ((DBText)entity).TextString = value;
            }
            else if (entity is MText)
            {
                ((MText)entity).Contents = value;
            }
            else if (entity is AttributeReference)
            {
                ((AttributeReference)entity).TextString = value;
            }
        }

        private static string ReadAttribute(BlockReference reference, Transaction transaction, string tag)
        {
            if (string.IsNullOrEmpty(tag))
            {
                return null;
            }
            foreach (ObjectId attributeId in reference.AttributeCollection)
            {
                AttributeReference attribute = transaction.GetObject(attributeId, OpenMode.ForRead, false) as AttributeReference;
                if (attribute != null && string.Equals(attribute.Tag, tag, StringComparison.OrdinalIgnoreCase))
                {
                    return attribute.TextString;
                }
            }
            return null;
        }

        private static bool WriteAttribute(BlockReference reference, Transaction transaction, string tag, string value)
        {
            if (string.IsNullOrEmpty(tag))
            {
                return false;
            }
            foreach (ObjectId attributeId in reference.AttributeCollection)
            {
                AttributeReference attribute = transaction.GetObject(attributeId, OpenMode.ForWrite, false) as AttributeReference;
                if (attribute != null && string.Equals(attribute.Tag, tag, StringComparison.OrdinalIgnoreCase))
                {
                    attribute.TextString = value;
                    return true;
                }
            }
            return false;
        }

        private static string GetEffectiveBlockName(BlockReference reference, Transaction transaction)
        {
            ObjectId definitionId = reference.IsDynamicBlock
                ? reference.DynamicBlockTableRecord
                : reference.BlockTableRecord;
            if (definitionId.IsNull)
            {
                return null;
            }
            BlockTableRecord definition = (BlockTableRecord)transaction.GetObject(definitionId, OpenMode.ForRead, false);
            return definition == null ? null : definition.Name;
        }

        private static ObjectId FindBlockId(Transaction transaction, string blockName)
        {
            BlockTable blockTable = (BlockTable)transaction.GetObject(
                GcadApplication.DocumentManager.MdiActiveDocument.Database.BlockTableId,
                OpenMode.ForRead);
            if (blockTable.Has(blockName))
            {
                return blockTable[blockName];
            }
            return ObjectId.Null;
        }

        private static string PickTableFile()
        {
            using (OpenFileDialog dialog = new OpenFileDialog())
            {
                dialog.Title = "选择表格文件（Excel 或 CSV）";
                dialog.Filter = "表格文件|*.xlsx;*.xls;*.csv|Excel 工作簿|*.xlsx;*.xls|CSV 文件|*.csv|所有文件|*.*";
                return dialog.ShowDialog() == DialogResult.OK ? dialog.FileName : null;
            }
        }

        private static IList<string[]> ReadTable(string filePath, out IList<string> headers)
        {
            string extension = Path.GetExtension(filePath);
            if (!string.IsNullOrEmpty(extension) &&
                string.Equals(extension, ".csv", StringComparison.OrdinalIgnoreCase))
            {
                return ReadCsv(filePath, out headers);
            }
            return ReadExcel(filePath, out headers);
        }

        private static IList<string[]> ReadCsv(string filePath, out IList<string> headers)
        {
            headers = null;
            List<string[]> rows = new List<string[]>();
            string[] lines = File.ReadAllLines(filePath, Encoding.Default);
            foreach (string line in lines)
            {
                if (string.IsNullOrWhiteSpace(line))
                {
                    continue;
                }
                string[] fields = ParseCsvLine(line);
                if (fields.Length == 0)
                {
                    continue;
                }
                rows.Add(fields);
            }
            return rows;
        }

        private static string[] ParseCsvLine(string line)
        {
            List<string> fields = new List<string>();
            bool inQuotes = false;
            StringBuilder field = new StringBuilder();
            for (int i = 0; i < line.Length; i++)
            {
                char c = line[i];
                if (inQuotes)
                {
                    if (c == '"')
                    {
                        if (i + 1 < line.Length && line[i + 1] == '"')
                        {
                            field.Append('"');
                            i++;
                        }
                        else
                        {
                            inQuotes = false;
                        }
                    }
                    else
                    {
                        field.Append(c);
                    }
                }
                else if (c == '"')
                {
                    inQuotes = true;
                }
                else if (c == ',')
                {
                    fields.Add(field.ToString());
                    field.Length = 0;
                }
                else
                {
                    field.Append(c);
                }
            }
            fields.Add(field.ToString());
            return fields.ToArray();
        }

        private static IList<string[]> ReadExcel(string filePath, out IList<string> headers)
        {
            headers = null;
            string[] progIds = new string[] { "Excel.Application", "KET.Application", "ket.Application" };
            object application = null;
            Type excelType = null;
            foreach (string progId in progIds)
            {
                excelType = Type.GetTypeFromProgID(progId);
                if (excelType != null)
                {
                    break;
                }
            }
            if (excelType == null)
            {
                throw new InvalidOperationException("未检测到 Excel 或 WPS 表格组件，无法读取 .xlsx/.xls。请改用 CSV 文件。");
            }

            List<string[]> rows = new List<string[]>();
            object workbooks = null;
            object workbook = null;
            object worksheets = null;
            try
            {
                application = Activator.CreateInstance(excelType);
                SetProperty(application, "Visible", false);
                SetProperty(application, "DisplayAlerts", false);
                workbooks = GetProperty(application, "Workbooks");
                workbook = InvokeMethod(workbooks, "Open", filePath, 0, true);
                worksheets = GetProperty(workbook, "Worksheets");
                object worksheet = GetProperty(worksheets, "Item", 1);
                object usedRange = GetProperty(worksheet, "UsedRange");
                object rawValues = GetProperty(usedRange, "Value2");
                int rowCount = Convert.ToInt32(GetProperty(GetProperty(usedRange, "Rows"), "Count"), CultureInfo.InvariantCulture);
                int columnCount = Convert.ToInt32(GetProperty(GetProperty(usedRange, "Columns"), "Count"), CultureInfo.InvariantCulture);
                string[,] values = new string[rowCount, columnCount];
                Array arrayValue = rawValues as Array;
                if (arrayValue != null && arrayValue.Rank == 2)
                {
                    int firstRow = arrayValue.GetLowerBound(0);
                    int firstColumn = arrayValue.GetLowerBound(1);
                    for (int r = 0; r < rowCount; r++)
                    {
                        for (int c = 0; c < columnCount; c++)
                        {
                            values[r, c] = FormatValue(arrayValue.GetValue(firstRow + r, firstColumn + c));
                        }
                    }
                }
                for (int r = 0; r < rowCount; r++)
                {
                    string[] row = new string[columnCount];
                    bool empty = true;
                    for (int c = 0; c < columnCount; c++)
                    {
                        row[c] = values[r, c] ?? string.Empty;
                        if (!string.IsNullOrWhiteSpace(row[c]))
                        {
                            empty = false;
                        }
                    }
                    if (!empty)
                    {
                        rows.Add(row);
                    }
                }
            }
            finally
            {
                if (workbook != null)
                {
                    try { InvokeMethod(workbook, "Close", false); } catch { }
                }
                if (application != null)
                {
                    try { InvokeMethod(application, "Quit"); } catch { }
                }
                ReleaseComObject(worksheets);
                ReleaseComObject(workbook);
                ReleaseComObject(workbooks);
                ReleaseComObject(application);
            }
            return rows;
        }

        private static string FormatValue(object value)
        {
            if (value == null)
            {
                return string.Empty;
            }
            if (value is double)
            {
                return ((double)value).ToString("G15", CultureInfo.CurrentCulture);
            }
            return Convert.ToString(value, CultureInfo.CurrentCulture) ?? string.Empty;
        }

        private static object GetProperty(object target, string name, params object[] arguments)
        {
            return target.GetType().InvokeMember(
                name, BindingFlags.GetProperty, null, target,
                arguments == null || arguments.Length == 0 ? null : arguments,
                CultureInfo.CurrentCulture);
        }

        private static void SetProperty(object target, string name, object value)
        {
            target.GetType().InvokeMember(
                name, BindingFlags.SetProperty, null, target,
                new object[] { value }, CultureInfo.CurrentCulture);
        }

        private static object InvokeMethod(object target, string name, params object[] arguments)
        {
            return target.GetType().InvokeMember(
                name, BindingFlags.InvokeMethod, null, target,
                arguments == null || arguments.Length == 0 ? null : arguments,
                CultureInfo.CurrentCulture);
        }

        private static void ReleaseComObject(object value)
        {
            if (value != null && Marshal.IsComObject(value))
            {
                try { Marshal.FinalReleaseComObject(value); } catch { }
            }
        }
    }

    /// <summary>DLTABLEMAP 配置对话框。</summary>
    internal sealed class TableMapDialog : Form
    {
        private readonly IList<string[]> rows;
        private readonly IList<string> headers;
        private readonly CheckBox headerBox;
        private readonly ComboBox keyColumnBox;
        private readonly ComboBox valueColumnBox;
        private readonly ComboBox targetTypeBox;
        private readonly TextBox keyTagBox;
        private readonly TextBox valueTagBox;

        public TableMapDialog(string filePath, IList<string> headers, IList<string[]> rows)
        {
            this.rows = rows;
            this.headers = headers;

            Text = "表格一对一替换设置";
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MinimizeBox = false;
            MaximizeBox = false;
            ShowInTaskbar = false;
            ClientSize = new Size(460, 330);
            Font = new System.Drawing.Font("Microsoft YaHei UI", 9F);

            Label fileLabel = new Label();
            fileLabel.Text = "数据：" + Path.GetFileName(filePath);
            fileLabel.ForeColor = Color.Gray;
            fileLabel.Location = new Point(14, 12);
            fileLabel.Size = new Size(430, 22);

            headerBox = new CheckBox();
            headerBox.Text = "第 1 行是列标题";
            headerBox.Checked = true;
            headerBox.Location = new Point(14, 38);
            headerBox.Size = new Size(220, 22);
            headerBox.CheckedChanged += delegate { RebuildColumns(); };

            Label keyLabel = new Label();
            keyLabel.Text = "键列（图纸对象与它匹配）：";
            keyLabel.Location = new Point(14, 66);
            keyLabel.Size = new Size(200, 20);

            keyColumnBox = new ComboBox();
            keyColumnBox.DropDownStyle = ComboBoxStyle.DropDownList;
            keyColumnBox.Location = new Point(14, 90);
            keyColumnBox.Size = new Size(430, 25);

            Label valueLabel = new Label();
            valueLabel.Text = "值列（用该列的新值替换）：";
            valueLabel.Location = new Point(14, 122);
            valueLabel.Size = new Size(200, 20);

            valueColumnBox = new ComboBox();
            valueColumnBox.DropDownStyle = ComboBoxStyle.DropDownList;
            valueColumnBox.Location = new Point(14, 146);
            valueColumnBox.Size = new Size(430, 25);

            Label typeLabel = new Label();
            typeLabel.Text = "替换目标对象：";
            typeLabel.Location = new Point(14, 178);
            typeLabel.Size = new Size(200, 20);

            targetTypeBox = new ComboBox();
            targetTypeBox.DropDownStyle = ComboBoxStyle.DropDownList;
            targetTypeBox.Items.AddRange(new object[] { "单行文字", "多行文字", "块属性", "块名" });
            targetTypeBox.SelectedIndex = 0;
            targetTypeBox.Location = new Point(14, 202);
            targetTypeBox.Size = new Size(430, 25);
            targetTypeBox.SelectedIndexChanged += delegate { UpdateTagVisibility(); };

            Label keyTagLabel = new Label();
            keyTagLabel.Text = "键来源属性标签（块属性时）：";
            keyTagLabel.Location = new Point(14, 234);
            keyTagLabel.Size = new Size(240, 20);

            keyTagBox = new TextBox();
            keyTagBox.Location = new Point(248, 232);
            keyTagBox.Size = new Size(196, 23);

            Label valueTagLabel = new Label();
            valueTagLabel.Text = "写入属性标签（块属性时，留空=键属性）：";
            valueTagLabel.Location = new Point(14, 262);
            valueTagLabel.Size = new Size(250, 20);

            valueTagBox = new TextBox();
            valueTagBox.Location = new Point(248, 260);
            valueTagBox.Size = new Size(196, 23);

            Button okButton = new Button();
            okButton.Text = "确定";
            okButton.DialogResult = DialogResult.OK;
            okButton.Location = new Point(272, 290);
            okButton.Size = new Size(80, 28);

            Button cancelButton = new Button();
            cancelButton.Text = "取消";
            cancelButton.DialogResult = DialogResult.Cancel;
            cancelButton.Location = new Point(360, 290);
            cancelButton.Size = new Size(80, 28);

            Controls.Add(fileLabel);
            Controls.Add(headerBox);
            Controls.Add(keyLabel);
            Controls.Add(keyColumnBox);
            Controls.Add(valueLabel);
            Controls.Add(valueColumnBox);
            Controls.Add(typeLabel);
            Controls.Add(targetTypeBox);
            Controls.Add(keyTagLabel);
            Controls.Add(keyTagBox);
            Controls.Add(valueTagLabel);
            Controls.Add(valueTagBox);
            Controls.Add(okButton);
            Controls.Add(cancelButton);
            AcceptButton = okButton;
            CancelButton = cancelButton;

            RebuildColumns();
        }

        public TableMapConfig Config
        {
            get
            {
                TableMapConfig config = new TableMapConfig();
                config.Headers = headers;
                config.Rows = rows;
                config.KeyColumnIndex = keyColumnBox.SelectedIndex;
                config.ValueColumnIndex = valueColumnBox.SelectedIndex;
                config.ObjectType = (TableReplaceTarget)targetTypeBox.SelectedIndex;
                config.KeyTag = keyTagBox.Text.Trim();
                config.ValueTag = valueTagBox.Text.Trim();
                if (headerBox.Checked && rows.Count > 0)
                {
                    config.Headers = Row(0);
                    if (rows.Count > 1)
                    {
                        List<string[]> dataRows = new List<string[]>();
                        for (int i = 1; i < rows.Count; i++)
                        {
                            dataRows.Add(rows[i]);
                        }
                        config.Rows = dataRows;
                    }
                    else
                    {
                        config.Rows = rows;
                    }
                }
                else
                {
                    config.Rows = rows;
                }
                return config;
            }
        }

        private string[] Row(int index)
        {
            string[] row = new string[rows[0].Length];
            for (int c = 0; c < rows[0].Length; c++)
            {
                row[c] = SafeCell(rows[index], c);
            }
            return row;
        }

        private void RebuildColumns()
        {
            keyColumnBox.Items.Clear();
            valueColumnBox.Items.Clear();
            int dataStart = headerBox.Checked && rows.Count > 0 ? 1 : 0;
            int columnCount = rows.Count > 0 ? rows[0].Length : 0;
            for (int c = 0; c < columnCount; c++)
            {
                string title = "列 " + (c + 1);
                if (dataStart == 1 && c < rows[0].Length)
                {
                    string h = SafeCell(rows[0], c);
                    if (!string.IsNullOrWhiteSpace(h))
                    {
                        title = h;
                    }
                }
                keyColumnBox.Items.Add((c + 1) + "：" + title);
                valueColumnBox.Items.Add((c + 1) + "：" + title);
            }
            if (keyColumnBox.Items.Count > 0)
            {
                keyColumnBox.SelectedIndex = 0;
            }
            if (valueColumnBox.Items.Count > 1)
            {
                valueColumnBox.SelectedIndex = 1;
            }
            else if (valueColumnBox.Items.Count > 0)
            {
                valueColumnBox.SelectedIndex = 0;
            }
        }

        private void UpdateTagVisibility()
        {
            bool blockAttribute = targetTypeBox.SelectedIndex == 2;
            keyTagBox.Enabled = blockAttribute;
            valueTagBox.Enabled = blockAttribute;
        }

        private static string SafeCell(string[] row, int index)
        {
            return (index >= 0 && index < row.Length) ? row[index] ?? string.Empty : string.Empty;
        }
    }
}