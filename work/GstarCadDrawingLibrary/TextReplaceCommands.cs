using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using Gssoft.Gscad.ApplicationServices;
using Gssoft.Gscad.DatabaseServices;
using Gssoft.Gscad.EditorInput;
using Gssoft.Gscad.Geometry;
using Gssoft.Gscad.Runtime;
using GcadApplication = Gssoft.Gscad.ApplicationServices.Application;

namespace GstarCadDrawingLibrary
{
    /// <summary>
    /// 内容替换与块放置命令（v2.2 新增，界面参考贱人工具箱按钮风格）。
    /// </summary>
    public sealed class TextReplaceCommands
    {
        [CommandMethod("DLREPLACETEXT")]
        public void ReplaceTextContent()
        {
            Run(delegate(Document document)
            {
                Editor editor = document.Editor;
                string oldValue;
                string newValue;
                bool ignoreCase;
                using (TextReplaceDialog dialog = new TextReplaceDialog())
                {
                    if (dialog.ShowDialog() != DialogResult.OK)
                    {
                        return;
                    }
                    oldValue = dialog.OldValue;
                    newValue = dialog.NewValue;
                    ignoreCase = dialog.IgnoreCase;
                }

                if (string.IsNullOrEmpty(oldValue))
                {
                    editor.WriteMessage("\n原内容不能为空。\n");
                    return;
                }

                // 范围：整图或框选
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
                    options.MessageForAdding = "\n框选要替换的文字：";
                    options.MessageForRemoval = "\n移除对象：";
                    options.RejectObjectsOnLockedLayers = true;
                    PromptSelectionResult selectionResult = editor.GetSelection(options);
                    if (selectionResult.Status != PromptStatus.OK || selectionResult.Value == null)
                    {
                        return;
                    }
                    selected = selectionResult.Value.GetObjectIds();
                }

                int replaced = 0;
                using (Transaction transaction = document.Database.TransactionManager.StartTransaction())
                {
                    IEnumerable<ObjectId> iterate = (selected != null)
                        ? (IEnumerable<ObjectId>)selected
                        : IterateSpace(document.Database);
                    foreach (ObjectId objectId in iterate)
                    {
                        if (!string.Equals(objectId.ObjectClass.DxfName, "TEXT", StringComparison.OrdinalIgnoreCase) &&
                            !string.Equals(objectId.ObjectClass.DxfName, "MTEXT", StringComparison.OrdinalIgnoreCase) &&
                            !string.Equals(objectId.ObjectClass.DxfName, "ATTRIB", StringComparison.OrdinalIgnoreCase))
                        {
                            continue;
                        }

                        Entity entity = transaction.GetObject(objectId, OpenMode.ForWrite, false) as Entity;
                        string current = null;
                        if (entity is DBText)
                        {
                            current = ((DBText)entity).TextString;
                        }
                        else if (entity is MText)
                        {
                            current = ((MText)entity).Contents;
                        }
                        else if (entity is AttributeReference)
                        {
                            current = ((AttributeReference)entity).TextString;
                        }

                        if (current == null)
                        {
                            continue;
                        }

                        string updated = ReplaceText(current, oldValue, newValue, ignoreCase);
                        if (!string.Equals(current, updated, StringComparison.Ordinal))
                        {
                            if (entity is DBText)
                            {
                                ((DBText)entity).TextString = updated;
                            }
                            else if (entity is MText)
                            {
                                ((MText)entity).Contents = updated;
                            }
                            else if (entity is AttributeReference)
                            {
                                ((AttributeReference)entity).TextString = updated;
                            }
                            replaced++;
                        }
                    }

                    transaction.Commit();
                }

                editor.Regen();
                editor.WriteMessage("\n已替换 " + replaced + " 处文字内容。\n");
            });
        }

        [CommandMethod("DLPLACEBLOCK")]
        public void PlaceBlock()
        {
            Run(delegate(Document document)
            {
                Editor editor = document.Editor;
                ObjectId sourceId;
                if (!TryGetBlockReference(document, "\n选择要放置的块参照：", out sourceId))
                {
                    return;
                }

                PromptKeywordOptions keywordOptions = new PromptKeywordOptions("\n放置方式：");
                keywordOptions.Keywords.Add("复制");
                keywordOptions.Keywords.Add("移动");
                keywordOptions.Keywords.Default = "复制";
                keywordOptions.AllowNone = true;
                PromptResult keywordResult = editor.GetKeywords(keywordOptions);
                if (keywordResult.Status != PromptStatus.OK)
                {
                    return;
                }
                bool move = string.Equals(keywordResult.StringResult, "移动", StringComparison.OrdinalIgnoreCase);

                using (Transaction transaction = document.Database.TransactionManager.StartTransaction())
                {
                    BlockReference source = transaction.GetObject(sourceId, OpenMode.ForRead) as BlockReference;
                    if (source == null)
                    {
                        editor.WriteMessage("\n所选对象不是块参照。\n");
                        return;
                    }

                    ObjectId definitionId = source.BlockTableRecord;
                    Scale3d scale = source.ScaleFactors;
                    double rotation = source.Rotation;
                    ObjectId layerId = source.LayerId;

                    if (move)
                    {
                        PromptPointResult point = editor.GetPoint("\n指定移动目标位置：");
                        if (point.Status != PromptStatus.OK)
                        {
                            return;
                        }
                        BlockReference target = transaction.GetObject(sourceId, OpenMode.ForWrite) as BlockReference;
                        if (target != null)
                        {
                            target.Position = point.Value;
                        }
                        transaction.Commit();
                        editor.Regen();
                        editor.WriteMessage("\n已移动块到指定位置。\n");
                        return;
                    }

                    // 复制模式：连续点选放置位置
                    int placed = 0;
                    BlockTableRecord currentSpace = (BlockTableRecord)transaction.GetObject(
                        document.Database.CurrentSpaceId,
                        OpenMode.ForWrite);
                    while (true)
                    {
                        PromptPointOptions pointOptions = new PromptPointOptions("\n指定放置位置（回车或 Esc 结束）：");
                        PromptPointResult point = editor.GetPoint(pointOptions);
                        if (point.Status != PromptStatus.OK)
                        {
                            break;
                        }

                        BlockReference copy = new BlockReference(point.Value, definitionId);
                        copy.ScaleFactors = scale;
                        copy.Rotation = rotation;
                        copy.LayerId = layerId;
                        currentSpace.AppendEntity(copy);
                        transaction.AddNewlyCreatedDBObject(copy, true);
                        CopyAttributes(source, copy, transaction);
                        placed++;
                        editor.WriteMessage("\n已放置第 " + placed + " 个。\n");
                    }

                    transaction.Commit();
                    editor.Regen();
                    editor.WriteMessage("\n已放置 " + placed + " 个块参照。\n");
                }
            });
        }

        private static void CopyAttributes(BlockReference source, BlockReference target, Transaction transaction)
        {
            ObjectId definitionId = source.BlockTableRecord;
            BlockTableRecord definition = (BlockTableRecord)transaction.GetObject(definitionId, OpenMode.ForRead);
            Dictionary<string, string> sourceValues = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (ObjectId attributeId in source.AttributeCollection)
            {
                AttributeReference attribute = transaction.GetObject(attributeId, OpenMode.ForRead, false) as AttributeReference;
                if (attribute != null)
                {
                    sourceValues[attribute.Tag] = attribute.TextString;
                }
            }

            foreach (ObjectId objectId in definition)
            {
                AttributeDefinition attributeDefinition = transaction.GetObject(objectId, OpenMode.ForRead, false) as AttributeDefinition;
                if (attributeDefinition == null || attributeDefinition.Constant)
                {
                    continue;
                }

                AttributeReference copy = new AttributeReference();
                copy.SetAttributeFromBlock(attributeDefinition, target.BlockTransform);
                string previousValue;
                if (sourceValues.TryGetValue(attributeDefinition.Tag, out previousValue))
                {
                    copy.TextString = previousValue;
                }
                else
                {
                    copy.TextString = attributeDefinition.TextString;
                }
                target.AttributeCollection.AppendAttribute(copy);
                transaction.AddNewlyCreatedDBObject(copy, true);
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

        private static string ReplaceText(string input, string oldValue, string newValue, bool ignoreCase)
        {
            if (string.IsNullOrEmpty(oldValue) || input == null)
            {
                return input;
            }
            StringComparison comparison = ignoreCase ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            int index = 0;
            int start = 0;
            System.Text.StringBuilder builder = new System.Text.StringBuilder();
            while ((index = input.IndexOf(oldValue, start, comparison)) >= 0)
            {
                builder.Append(input.Substring(start, index - start));
                builder.Append(newValue);
                start = index + oldValue.Length;
            }
            builder.Append(input.Substring(start));
            return builder.ToString();
        }

        private static bool TryGetBlockReference(Document document, string prompt, out ObjectId objectId)
        {
            PromptEntityResult result = document.Editor.GetEntity(prompt);
            if (result.Status == PromptStatus.OK &&
                string.Equals(result.ObjectId.ObjectClass.DxfName, "INSERT", StringComparison.OrdinalIgnoreCase))
            {
                objectId = result.ObjectId;
                return true;
            }
            if (result.Status == PromptStatus.OK)
            {
                document.Editor.WriteMessage("\n所选对象不是块参照。\n");
            }
            objectId = ObjectId.Null;
            return false;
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

        /// <summary>“原内容→替换为”对话框。</summary>
        private sealed class TextReplaceDialog : Form
        {
            private readonly TextBox oldBox;
            private readonly TextBox newBox;
            private readonly CheckBox caseBox;

            public TextReplaceDialog()
            {
                Text = "内容替换";
                StartPosition = FormStartPosition.CenterParent;
                FormBorderStyle = FormBorderStyle.FixedDialog;
                MinimizeBox = false;
                MaximizeBox = false;
                ShowInTaskbar = false;
                ClientSize = new Size(400, 188);
                Font = new System.Drawing.Font("Microsoft YaHei UI", 9F);

                Label oldLabel = new Label();
                oldLabel.Text = "原内容：";
                oldLabel.Location = new Point(14, 14);
                oldLabel.Size = new Size(70, 22);

                oldBox = new TextBox();
                oldBox.Location = new Point(96, 14);
                oldBox.Size = new Size(292, 23);

                Label newLabel = new Label();
                newLabel.Text = "替换为：";
                newLabel.Location = new Point(14, 50);
                newLabel.Size = new Size(70, 22);

                newBox = new TextBox();
                newBox.Location = new Point(96, 50);
                newBox.Size = new Size(292, 23);

                caseBox = new CheckBox();
                caseBox.Text = "忽略大小写（默认不区分）";
                caseBox.Checked = true;
                caseBox.Location = new Point(96, 84);
                caseBox.Size = new Size(292, 22);

                Label tip = new Label();
                tip.Text = "范围：下一步框选文字，直接回车则整图替换。";
                tip.ForeColor = Color.Gray;
                tip.Location = new Point(14, 112);
                tip.Size = new Size(372, 20);

                Button okButton = new Button();
                okButton.Text = "确定";
                okButton.DialogResult = DialogResult.OK;
                okButton.Location = new Point(232, 144);
                okButton.Size = new Size(75, 28);

                Button cancelButton = new Button();
                cancelButton.Text = "取消";
                cancelButton.DialogResult = DialogResult.Cancel;
                cancelButton.Location = new Point(313, 144);
                cancelButton.Size = new Size(75, 28);

                Controls.Add(oldLabel);
                Controls.Add(oldBox);
                Controls.Add(newLabel);
                Controls.Add(newBox);
                Controls.Add(caseBox);
                Controls.Add(tip);
                Controls.Add(okButton);
                Controls.Add(cancelButton);
                AcceptButton = okButton;
                CancelButton = cancelButton;
            }

            public string OldValue { get { return oldBox.Text; } }
            public string NewValue { get { return newBox.Text; } }
            public bool IgnoreCase { get { return caseBox.Checked; } }
        }
    }
}