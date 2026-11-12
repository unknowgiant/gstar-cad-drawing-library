using System;
using System.Collections.Generic;
using System.IO;
using System.Windows.Forms;
using Gssoft.Gscad.ApplicationServices;
using Gssoft.Gscad.DatabaseServices;
using Gssoft.Gscad.EditorInput;
using Gssoft.Gscad.Runtime;
using GcadApplication = Gssoft.Gscad.ApplicationServices.Application;

namespace GstarCadDrawingLibrary
{
    /// <summary>
    /// 图纸打散（DLBREAK）：批量把 DWG 图纸模型空间中的块参照递归炸开为散件，
    /// 直接改写原文件（可选自动备份 .break.bak），打散后的图纸可直接用于图纸合并（DLMERGE）。
    /// </summary>
    public sealed class BatchExplodeCommands
    {
        /// <summary>批量打散选中的 DWG 图纸（递归炸开模型空间块参照，直接改写原文件）。</summary>
        [CommandMethod("DLBREAK", CommandFlags.Session)]
        public void BatchExplode()
        {
            Document document = GcadApplication.DocumentManager.MdiActiveDocument;
            if (document == null)
            {
                return;
            }

            Editor editor = document.Editor;

            List<string> files;
            bool backup;
            using (BatchExplodeDialog dialog = new BatchExplodeDialog())
            {
                if (dialog.ShowDialog() != DialogResult.OK)
                {
                    return;
                }

                files = dialog.Files;
                backup = dialog.BackupOriginal;
            }

            if (files == null || files.Count == 0)
            {
                editor.WriteMessage("\n未选择任何图纸文件。\n");
                return;
            }

            List<string> report = new List<string>();
            int ok = ExplodeCore(files, backup, report);

            editor.WriteMessage("\n图纸打散完成：成功 " + ok + " / " + files.Count + " 个。");
            foreach (string line in report)
            {
                editor.WriteMessage("\n  " + line);
            }
            editor.WriteMessage("\n打散后的图纸可直接用「图纸合并 DLMERGE」合并。\n");
        }

        /// <summary>
        /// 打散核心：对每个文件，递归炸开模型空间全部块参照（含嵌套块），然后覆盖保存原文件。
        /// report 中每行格式："OK|文件名|说明" 或 "ERR|文件名|原因"。
        /// 返回成功数。
        /// </summary>
        public static int ExplodeCore(IList<string> files, bool backup, IList<string> report)
        {
            int ok = 0;
            if (files == null)
            {
                return ok;
            }

            foreach (string file in files)
            {
                string fileName = string.IsNullOrEmpty(file) ? file : Path.GetFileName(file);
                if (string.IsNullOrWhiteSpace(file) || !File.Exists(file))
                {
                    AddReport(report, "ERR", fileName, "文件不存在");
                    continue;
                }

                if (IsOpenInDocuments(file))
                {
                    AddReport(report, "ERR", fileName, "图纸当前已在 CAD 中打开，请先关闭");
                    continue;
                }

                try
                {
                    if (backup)
                    {
                        File.Copy(file, file + ".break.bak", true);
                    }

                    int before;
                    int exploded;
                    int after;
                    int purged;
                    using (Database database = new Database(false, true))
                    {
                        database.ReadDwgFile(
                            file,
                            FileOpenMode.OpenForReadAndAllShare,
                            true,
                            string.Empty);
                        before = CollectModelSpaceBlockReferences(database).Count;
                        exploded = ExplodeAllBlockReferences(database);
                        after = CollectModelSpaceBlockReferences(database).Count;
                        purged = PurgeUnusedBlocks(database);
                        database.SaveAs(file, DwgVersion.Current);
                    }

                    string detail = "块 " + before + " → " + after + "，共打散 " + exploded
                        + " 个，清理残留块定义 " + purged + " 个";
                    if (after > 0)
                    {
                        detail += "（剩余 " + after + " 个块无法炸开，多为代理/特殊实体）";
                    }

                    AddReport(report, "OK", fileName, detail + (backup ? "（已备份 .break.bak）" : string.Empty));
                    ok++;
                }
                catch (System.Exception ex)
                {
                    AddReport(report, "ERR", fileName, ex.Message);
                }
            }

            return ok;
        }

        /// <summary>
        /// 递归炸开模型空间的全部块参照（含嵌套块）：逐轮炸开顶层块，炸出来的嵌套块在下一轮继续炸，
        /// 直到模型空间没有块参照。常规 Explode 炸不开的块（代理实体构成等）改用「克隆定义实体＋应用
        /// 块变换」的手工拆解兜底；仍失败才保留原样。外部参照（Xref）不炸。
        /// 返回总共打散的块数。
        /// </summary>
        public static int ExplodeAllBlockReferences(Database database)
        {
            int total = 0;
            int stuckRounds = 0;
            while (stuckRounds < 3)
            {
                List<ObjectId> references = CollectModelSpaceBlockReferences(database);
                if (references.Count == 0)
                {
                    break;
                }

                int roundExploded = 0;
                using (Transaction transaction = database.TransactionManager.StartTransaction())
                {
                    BlockTable blockTable = (BlockTable)transaction.GetObject(
                        database.BlockTableId, OpenMode.ForRead);
                    BlockTableRecord modelSpace = (BlockTableRecord)transaction.GetObject(
                        blockTable[BlockTableRecord.ModelSpace], OpenMode.ForWrite);

                    foreach (ObjectId objectId in references)
                    {
                        BlockReference reference = null;
                        try
                        {
                            reference = transaction.GetObject(objectId, OpenMode.ForWrite, false) as BlockReference;
                        }
                        catch
                        {
                            continue;
                        }

                        if (reference == null)
                        {
                            continue;
                        }

                        BlockTableRecord definition =
                            transaction.GetObject(reference.BlockTableRecord, OpenMode.ForRead, false)
                            as BlockTableRecord;
                        if (definition != null && definition.IsFromExternalReference)
                        {
                            continue;
                        }

                        bool exploded = false;
                        DBObjectCollection pieces = new DBObjectCollection();
                        try
                        {
                            reference.Explode(pieces);
                        }
                        catch
                        {
                            // 炸开失败时交给手工拆解兜底。
                        }

                        if (pieces.Count > 0)
                        {
                            bool appended = false;
                            foreach (Entity piece in pieces)
                            {
                                try
                                {
                                    modelSpace.AppendEntity(piece);
                                    transaction.AddNewlyCreatedDBObject(piece, true);
                                    appended = true;
                                }
                                catch
                                {
                                    // 个别炸出实体无法入库时跳过该实体。
                                }
                            }

                            if (appended)
                            {
                                reference.Erase();
                                exploded = true;
                            }
                        }

                        if (!exploded && TryManualExplode(reference, modelSpace, transaction))
                        {
                            exploded = true;
                        }

                        if (exploded)
                        {
                            roundExploded++;
                        }
                    }

                    transaction.Commit();
                }

                total += roundExploded;
                if (roundExploded == 0)
                {
                    // 连续几轮都没有任何进展（剩下的全是炸不开的块）才结束。
                    stuckRounds++;
                }
                else
                {
                    stuckRounds = 0;
                }
            }

            return total;
        }

        /// <summary>
        /// 手工拆解兜底：把块定义中的实体逐个克隆到模型空间并应用块参照变换，然后删除块参照。
        /// 仅用于常规 Explode 失败的块；定义中含属性定义（ATTDEF）的块不拆（避免丢失属性文字）。
        /// </summary>
        private static bool TryManualExplode(BlockReference reference, BlockTableRecord modelSpace, Transaction transaction)
        {
            try
            {
                BlockTableRecord definition =
                    transaction.GetObject(reference.BlockTableRecord, OpenMode.ForRead, false) as BlockTableRecord;
                if (definition == null || definition.IsFromExternalReference)
                {
                    return false;
                }

                List<Entity> clones = new List<Entity>();
                foreach (ObjectId objectId in definition)
                {
                    Entity entity =
                        transaction.GetObject(objectId, OpenMode.ForRead, false) as Entity;
                    if (entity == null || entity is AttributeDefinition)
                    {
                        return false;
                    }

                    Entity clone = (Entity)entity.Clone();
                    clone.TransformBy(reference.BlockTransform);
                    clones.Add(clone);
                }

                foreach (Entity clone in clones)
                {
                    modelSpace.AppendEntity(clone);
                    transaction.AddNewlyCreatedDBObject(clone, true);
                }

                reference.Erase();
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static List<ObjectId> CollectModelSpaceBlockReferences(Database database)
        {
            List<ObjectId> result = new List<ObjectId>();
            using (Transaction transaction = database.TransactionManager.StartTransaction())
            {
                BlockTable blockTable = (BlockTable)transaction.GetObject(
                    database.BlockTableId, OpenMode.ForRead);
                if (blockTable.Has(BlockTableRecord.ModelSpace))
                {
                    BlockTableRecord modelSpace = (BlockTableRecord)transaction.GetObject(
                        blockTable[BlockTableRecord.ModelSpace], OpenMode.ForRead);
                    foreach (ObjectId objectId in modelSpace)
                    {
                        if (string.Equals(objectId.ObjectClass.DxfName, "INSERT", StringComparison.OrdinalIgnoreCase))
                        {
                            result.Add(objectId);
                        }
                    }
                }

                transaction.Commit();
            }

            return result;
        }

        /// <summary>
        /// 清理打散后残留的无引用块定义（块表 PURGE），让图块列表也彻底干净。返回清理数。
        /// </summary>
        private static int PurgeUnusedBlocks(Database database)
        {
            int purged = 0;
            try
            {
                using (Transaction transaction = database.TransactionManager.StartTransaction())
                {
                    BlockTable blockTable = (BlockTable)transaction.GetObject(
                        database.BlockTableId, OpenMode.ForRead);
                    ObjectIdCollection candidates = new ObjectIdCollection();
                    foreach (ObjectId objectId in blockTable)
                    {
                        BlockTableRecord record =
                            transaction.GetObject(objectId, OpenMode.ForRead, false) as BlockTableRecord;
                        if (record == null || record.IsLayout || record.IsFromExternalReference)
                        {
                            continue;
                        }

                        candidates.Add(objectId);
                    }

                    database.Purge(candidates);
                    foreach (ObjectId objectId in candidates)
                    {
                        try
                        {
                            DBObject databaseObject = transaction.GetObject(objectId, OpenMode.ForWrite);
                            databaseObject.Erase();
                            purged++;
                        }
                        catch
                        {
                            // 单个块定义清理失败时跳过。
                        }
                    }

                    transaction.Commit();
                }
            }
            catch
            {
                // PURGE 失败不影响打散结果。
            }

            return purged;
        }

        private static void AddReport(IList<string> report, string kind, string fileName, string message)
        {
            if (report != null)
            {
                report.Add(kind + "|" + fileName + "|" + message);
            }
        }

        private static bool IsOpenInDocuments(string path)
        {
            try
            {
                string full = Path.GetFullPath(path);
                DocumentCollection documents = GcadApplication.DocumentManager;
                foreach (Document document in documents)
                {
                    if (document == null)
                    {
                        continue;
                    }

                    try
                    {
                        string name = document.Name;
                        if (!string.IsNullOrEmpty(name)
                            && string.Equals(Path.GetFullPath(name), full, StringComparison.OrdinalIgnoreCase))
                        {
                            return true;
                        }
                    }
                    catch
                    {
                        // 单个文档名异常时忽略。
                    }
                }
            }
            catch
            {
                // 文档遍历失败时按未打开处理。
            }

            return false;
        }
    }

    /// <summary>DLBREAK 图纸打散对话框。</summary>
    internal sealed class BatchExplodeDialog : Form
    {
        private readonly ListView fileList;
        private readonly CheckBox backupBox;
        private readonly Label statusLabel;

        public BatchExplodeDialog()
        {
            Text = "图纸打散（把图纸中的块递归炸开为散件，直接改写原文件）";
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MinimizeBox = false;
            MaximizeBox = false;
            ShowInTaskbar = false;
            ClientSize = new System.Drawing.Size(640, 352);
            Font = new System.Drawing.Font("Microsoft YaHei UI", 9F);

            Label listLabel = new Label();
            listLabel.Text = "要打散的图纸（打散后可直接用「图纸合并」合并）：";
            listLabel.Location = new System.Drawing.Point(14, 12);
            listLabel.AutoSize = true;

            fileList = new ListView();
            fileList.View = View.Details;
            fileList.FullRowSelect = true;
            fileList.MultiSelect = true;
            fileList.ShowItemToolTips = true;
            fileList.Location = new System.Drawing.Point(14, 34);
            fileList.Size = new System.Drawing.Size(612, 180);
            fileList.Columns.Add("图纸文件", 480);
            fileList.Columns.Add("大小", 110);

            Button addButton = new Button();
            addButton.Text = "添加图纸...";
            addButton.Location = new System.Drawing.Point(14, 222);
            addButton.Size = new System.Drawing.Size(92, 28);
            addButton.Click += OnAddFiles;

            Button removeButton = new Button();
            removeButton.Text = "移除所选";
            removeButton.Location = new System.Drawing.Point(114, 222);
            removeButton.Size = new System.Drawing.Size(92, 28);
            removeButton.Click += OnRemoveSelected;

            Button clearButton = new Button();
            clearButton.Text = "清空列表";
            clearButton.Location = new System.Drawing.Point(214, 222);
            clearButton.Size = new System.Drawing.Size(92, 28);
            clearButton.Click += OnClearList;

            backupBox = new CheckBox();
            backupBox.Text = "打散前自动备份原件（文件名.break.bak）";
            backupBox.Checked = true;
            backupBox.Location = new System.Drawing.Point(14, 258);
            backupBox.Size = new System.Drawing.Size(500, 22);

            statusLabel = new Label();
            statusLabel.Text = "提示：打散会直接改写原图纸（把块炸开为散件），请确认图纸不在当前 CAD 中打开。";
            statusLabel.ForeColor = System.Drawing.Color.FromArgb(75, 82, 89);
            statusLabel.Location = new System.Drawing.Point(14, 284);
            statusLabel.Size = new System.Drawing.Size(612, 22);

            Button okButton = new Button();
            okButton.Text = "开始打散";
            okButton.DialogResult = DialogResult.OK;
            okButton.Location = new System.Drawing.Point(444, 312);
            okButton.Size = new System.Drawing.Size(92, 28);

            Button cancelButton = new Button();
            cancelButton.Text = "取消";
            cancelButton.DialogResult = DialogResult.Cancel;
            cancelButton.Location = new System.Drawing.Point(544, 312);
            cancelButton.Size = new System.Drawing.Size(84, 28);

            Controls.Add(listLabel);
            Controls.Add(fileList);
            Controls.Add(addButton);
            Controls.Add(removeButton);
            Controls.Add(clearButton);
            Controls.Add(backupBox);
            Controls.Add(statusLabel);
            Controls.Add(okButton);
            Controls.Add(cancelButton);
            AcceptButton = okButton;
            CancelButton = cancelButton;
        }

        public List<string> Files
        {
            get
            {
                List<string> files = new List<string>();
                foreach (ListViewItem item in fileList.Items)
                {
                    string path = item.Tag as string;
                    if (!string.IsNullOrEmpty(path))
                    {
                        files.Add(path);
                    }
                }

                return files;
            }
        }

        public bool BackupOriginal
        {
            get { return backupBox.Checked; }
        }

        private void OnAddFiles(object sender, EventArgs e)
        {
            using (OpenFileDialog dialog = new OpenFileDialog())
            {
                dialog.Title = "选择要打散的 DWG 图纸";
                dialog.Filter = "DWG 图纸|*.dwg";
                dialog.Multiselect = true;
                if (dialog.ShowDialog(this) != DialogResult.OK)
                {
                    return;
                }

                foreach (string file in dialog.FileNames)
                {
                    AddFile(file);
                }

                UpdateStatus();
            }
        }

        private void AddFile(string file)
        {
            foreach (ListViewItem existing in fileList.Items)
            {
                if (string.Equals((string)existing.Tag, file, StringComparison.OrdinalIgnoreCase))
                {
                    return;
                }
            }

            ListViewItem item = new ListViewItem();
            item.Text = Path.GetFileName(file);
            try
            {
                item.SubItems.Add(Math.Round(new FileInfo(file).Length / 1024.0).ToString("0") + " KB");
            }
            catch
            {
                item.SubItems.Add(string.Empty);
            }

            item.Tag = file;
            item.ToolTipText = file;
            fileList.Items.Add(item);
        }

        private void OnRemoveSelected(object sender, EventArgs e)
        {
            List<ListViewItem> selected = new List<ListViewItem>();
            foreach (ListViewItem item in fileList.SelectedItems)
            {
                selected.Add(item);
            }

            foreach (ListViewItem item in selected)
            {
                fileList.Items.Remove(item);
            }

            UpdateStatus();
        }

        private void OnClearList(object sender, EventArgs e)
        {
            fileList.Items.Clear();
            UpdateStatus();
        }

        private void UpdateStatus()
        {
            statusLabel.Text = "共 " + fileList.Items.Count + " 个图纸。打散会直接改写原图纸（把块炸开为散件）。";
        }
    }
}