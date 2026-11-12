using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Text;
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
    /// 操作录制宏命令（v2.8 新增）：
    /// DLRECORD  录制实体改动（文字改值/移动/删除/新增），结束选择参照实体保存为宏；
    /// DLREPLAY  选择宏与参照实例，按相对位置把改动重放到目标实体；
    /// DLREMACROS 打开宏保存目录。
    /// </summary>
    public sealed class OperationRecorderCommands
    {
        [CommandMethod("DLRECORD")]
        public void RecordMacro()
        {
            Run(delegate(Document document)
            {
                if (OperationRecorderEngine.IsRecording)
                {
                    PromptEntityOptions pickOptions = new PromptEntityOptions(
                        "\n结束录制：请选择参照实体（宏的基准对象），或输入[句柄/取消录制]：");
                    pickOptions.Keywords.Add("句柄");
                    pickOptions.Keywords.Add("取消录制");
                    PromptEntityResult pickResult = document.Editor.GetEntity(pickOptions);
                    ObjectId anchorId = ObjectId.Null;
                    if (pickResult.Status == PromptStatus.Keyword &&
                        string.Equals(pickResult.StringResult, "取消录制", StringComparison.OrdinalIgnoreCase))
                    {
                        OperationRecorderEngine.CancelRecording(document);
                        document.Editor.WriteMessage("\n录制已取消，本次改动未保存为宏。\n");
                        return;
                    }
                    if (pickResult.Status == PromptStatus.Keyword &&
                        string.Equals(pickResult.StringResult, "句柄", StringComparison.OrdinalIgnoreCase))
                    {
                        PromptResult handleResult = document.Editor.GetString("\n输入参照实体的图元句柄（十六进制）：");
                        if (handleResult.Status != PromptStatus.OK || string.IsNullOrEmpty(handleResult.StringResult))
                        {
                            document.Editor.WriteMessage("\n句柄无效，仍处于录制状态。\n");
                            return;
                        }
                        long parsedHandle;
                        try
                        {
                            string text = handleResult.StringResult.Trim();
                            if (text.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
                            {
                                text = text.Substring(2);
                            }
                            parsedHandle = Convert.ToInt64(text, 16);
                        }
                        catch (System.Exception)
                        {
                            document.Editor.WriteMessage("\n句柄格式无效，仍处于录制状态。\n");
                            return;
                        }
                        anchorId = OperationRecorderEngine.FindEntityByHandle(document.Database, parsedHandle);
                        if (anchorId.IsNull)
                        {
                            document.Editor.WriteMessage("\n未找到该句柄对应的实体，仍处于录制状态。\n");
                            return;
                        }
                    }
                    else if (pickResult.Status == PromptStatus.OK)
                    {
                        anchorId = pickResult.ObjectId;
                    }
                    else
                    {
                        document.Editor.WriteMessage("\n已取消保存，仍处于录制状态。再次执行 DLRECORD 可重新选择参照实体。\n");
                        return;
                    }

                    string defaultName = "宏-" + DateTime.Now.ToString("yyyyMMdd-HHmmss");
                    PromptStringOptions nameOptions = new PromptStringOptions("\n宏名称 <" + defaultName + ">：");
                    PromptResult nameResult = document.Editor.GetString(nameOptions);
                    string macroName = defaultName;
                    if (nameResult.Status == PromptStatus.OK && !string.IsNullOrEmpty(nameResult.StringResult))
                    {
                        macroName = nameResult.StringResult.Trim();
                    }

                    RecorderMacro macro = OperationRecorderEngine.StopRecording(document, anchorId, macroName);
                    if (macro.Steps == null || macro.Steps.Count == 0)
                    {
                        document.Editor.WriteMessage("\n录制期间未捕获到任何实体改动，宏未保存。\n");
                        return;
                    }
                    string path = OperationRecorderEngine.SaveMacro(macro);
                    document.Editor.WriteMessage(
                        "\n宏已保存：" + macro.Steps.Count + " 步改动 → " + path + "\n重放请执行 DLREPLAY。\n");
                    return;
                }

                PromptKeywordOptions startOptions = new PromptKeywordOptions("\n开始录制实体改动？");
                startOptions.Keywords.Add("开始");
                startOptions.Keywords.Add("取消");
                startOptions.Keywords.Default = "开始";
                startOptions.AllowNone = true;
                PromptResult startResult = document.Editor.GetKeywords(startOptions);
                if (startResult.Status != PromptStatus.OK ||
                    string.Equals(startResult.StringResult, "取消", StringComparison.OrdinalIgnoreCase))
                {
                    return;
                }

                int snapshotCount = OperationRecorderEngine.StartRecording(document);
                document.Editor.WriteMessage(
                    "\n录制开始（已登记 " + snapshotCount + " 个实体）。做你的操作，完成后执行 DLRECORD 选择参照实体保存。\n");
            });
        }

        [CommandMethod("DLREPLAY")]
        public void ReplayMacro()
        {
            Run(delegate(Document document)
            {
                if (OperationRecorderEngine.IsRecording)
                {
                    document.Editor.WriteMessage("\n正在录制中，请先执行 DLRECORD 结束并保存宏。\n");
                    return;
                }

                Editor editor = document.Editor;

                OperationRecorderEngine.EnsureDirectory();
                PromptKeywordOptions macroOptions = new PromptKeywordOptions("\n选择宏：");
                macroOptions.Keywords.Add("最近宏");
                macroOptions.Keywords.Add("选择文件");
                macroOptions.Keywords.Default = "最近宏";
                macroOptions.AllowNone = true;
                PromptResult macroResult = editor.GetKeywords(macroOptions);
                if (macroResult.Status != PromptStatus.OK)
                {
                    return;
                }

                string macroPath = null;
                if (string.Equals(macroResult.StringResult, "选择文件", StringComparison.OrdinalIgnoreCase))
                {
                    OpenFileDialog picker = new OpenFileDialog();
                    picker.Title = "选择要重放的操作宏";
                    picker.Filter = "操作宏 (*.macro.json)|*.macro.json|全部文件 (*.*)|*.*";
                    picker.InitialDirectory = OperationRecorderEngine.MacroDirectory;
                    if (picker.ShowDialog() != DialogResult.OK)
                    {
                        return;
                    }
                    macroPath = picker.FileName;
                }
                else
                {
                    DirectoryInfo macroDir = new DirectoryInfo(OperationRecorderEngine.MacroDirectory);
                    FileInfo[] files = macroDir.GetFiles("*" + OperationRecorderEngine.MacroExtension);
                    if (files.Length == 0)
                    {
                        editor.WriteMessage("\n宏目录下还没有宏文件（" + macroDir.FullName + "）。\n");
                        return;
                    }
                    FileInfo newest = files[0];
                    foreach (FileInfo file in files)
                    {
                        if (file.LastWriteTimeUtc > newest.LastWriteTimeUtc)
                        {
                            newest = file;
                        }
                    }
                    macroPath = newest.FullName;
                }

                RecorderMacro macro;
                try
                {
                    macro = OperationRecorderEngine.LoadMacro(macroPath);
                }
                catch (System.Exception ex)
                {
                    MessageBox.Show("宏文件读取失败：" + ex.Message, "操作录制", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
                if (macro == null || macro.Steps == null || macro.Steps.Count == 0 || macro.Anchor == null)
                {
                    MessageBox.Show("宏内容为空或不完整。", "操作录制", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }

                PromptKeywordOptions scopeOptions = new PromptKeywordOptions("\n重放范围：");
                scopeOptions.Keywords.Add("全图");
                scopeOptions.Keywords.Add("框选");
                scopeOptions.Keywords.Default = "全图";
                scopeOptions.AllowNone = true;
                PromptResult scopeResult = editor.GetKeywords(scopeOptions);
                if (scopeResult.Status != PromptStatus.OK)
                {
                    return;
                }
                ObjectId[] selectionIds = null;
                if (string.Equals(scopeResult.StringResult, "框选", StringComparison.OrdinalIgnoreCase))
                {
                    PromptSelectionOptions selectionOptions = new PromptSelectionOptions();
                    selectionOptions.MessageForAdding = "\n框选重放范围：";
                    selectionOptions.MessageForRemoval = "\n移除对象：";
                    selectionOptions.RejectObjectsOnLockedLayers = true;
                    PromptSelectionResult selectionResult = editor.GetSelection(selectionOptions);
                    if (selectionResult.Status != PromptStatus.OK || selectionResult.Value == null)
                    {
                        return;
                    }
                    selectionIds = selectionResult.Value.GetObjectIds();
                }

                PromptKeywordOptions anchorOptions = new PromptKeywordOptions("\n参照实例定位方式：");
                anchorOptions.Keywords.Add("自动查找");
                anchorOptions.Keywords.Add("手动拾取");
                anchorOptions.Keywords.Default = "自动查找";
                anchorOptions.AllowNone = true;
                PromptResult anchorResult = editor.GetKeywords(anchorOptions);
                if (anchorResult.Status != PromptStatus.OK)
                {
                    return;
                }
                ObjectId pickedAnchorId = ObjectId.Null;
                if (string.Equals(anchorResult.StringResult, "手动拾取", StringComparison.OrdinalIgnoreCase))
                {
                    PromptEntityResult entityResult = editor.GetEntity("\n选择参照实体实例：");
                    if (entityResult.Status != PromptStatus.OK)
                    {
                        return;
                    }
                    pickedAnchorId = entityResult.ObjectId;
                }

                List<ReplayCandidate> candidates = OperationRecorderEngine.CollectCandidates(document.Database, selectionIds);
                List<ReplayCandidate> anchors = OperationRecorderEngine.FindAnchorInstances(candidates, macro.Anchor);
                if (!pickedAnchorId.IsNull)
                {
                    bool exists = false;
                    foreach (ReplayCandidate anchor in anchors)
                    {
                        if (anchor.Id == pickedAnchorId)
                        {
                            exists = true;
                            break;
                        }
                    }
                    if (!exists)
                    {
                        ReplayCandidate picked = FindCandidateById(candidates, pickedAnchorId);
                        if (picked != null)
                        {
                            anchors.Insert(0, picked);
                        }
                    }
                }
                if (anchors.Count == 0)
                {
                    editor.WriteMessage(
                        "\n未找到与宏参照匹配的实体（需类型/图层一致，文字类还要求显示值和字高接近）。可用「手动拾取」指定。\n");
                    return;
                }

                double tolerance = OperationRecorderEngine.ComputeTolerance(macro);
                List<ReplayPlanItem> items = BuildPlan(macro, anchors, candidates, tolerance);
                int executable = 0;
                foreach (ReplayPlanItem item in items)
                {
                    if (item.Status == "将执行")
                    {
                        executable++;
                    }
                }
                editor.WriteMessage(
                    "\n参照实例 " + anchors.Count + " 个 × 宏步骤 " + macro.Steps.Count + " 步，共 " + items.Count +
                    " 项，其中可执行 " + executable + " 项（匹配容差 " + tolerance.ToString("0.0##") + "）。\n");
                if (executable == 0)
                {
                    editor.WriteMessage("没有可执行的重放项，已结束。\n");
                    return;
                }

                PromptKeywordOptions confirmOptions = new PromptKeywordOptions("\n确认方式：");
                confirmOptions.Keywords.Add("预览确认");
                confirmOptions.Keywords.Add("直接执行");
                confirmOptions.Keywords.Default = "预览确认";
                confirmOptions.AllowNone = true;
                PromptResult confirmResult = editor.GetKeywords(confirmOptions);
                if (confirmResult.Status != PromptStatus.OK)
                {
                    return;
                }
                bool preview = !string.Equals(confirmResult.StringResult, "直接执行", StringComparison.OrdinalIgnoreCase);

                if (preview)
                {
                    DialogResult dialogResult = DialogResult.None;
                    using (ReplayPreviewDialog previewDialog = new ReplayPreviewDialog(items))
                    {
                        dialogResult = previewDialog.ShowDialog();
                    }
                    if (dialogResult != DialogResult.OK)
                    {
                        return;
                    }
                }

                int[] counts = ApplyPlan(document, items);
                string logPath = WriteReplayLog(macro, items, counts);
                editor.WriteMessage(
                    "\n重放完成：改值 " + counts[0] + "、移动 " + counts[1] + "、删除 " + counts[2] +
                    "、新增 " + counts[3] + "，跳过 " + counts[4] + "。\n回放日志：" + logPath + "\n");
            });
        }

        [CommandMethod("DLREMACROS")]
        public void OpenMacroDirectory()
        {
            Run(delegate(Document document)
            {
                OperationRecorderEngine.EnsureDirectory();
                Process.Start("explorer.exe", OperationRecorderEngine.MacroDirectory);
            });
        }

        private static ReplayCandidate FindCandidateById(List<ReplayCandidate> candidates, ObjectId id)
        {
            foreach (ReplayCandidate candidate in candidates)
            {
                if (candidate.Id == id)
                {
                    return candidate;
                }
            }
            return null;
        }

        // ---------- 计划构建 ----------

        private static List<ReplayPlanItem> BuildPlan(
            RecorderMacro macro,
            List<ReplayCandidate> anchors,
            List<ReplayCandidate> candidates,
            double tolerance)
        {
            List<ReplayPlanItem> items = new List<ReplayPlanItem>();
            for (int i = 0; i < anchors.Count; i++)
            {
                ReplayCandidate anchor = anchors[i];
                for (int s = 0; s < macro.Steps.Count; s++)
                {
                    RecorderStep step = macro.Steps[s];
                    ReplayPlanItem item = new ReplayPlanItem();
                    item.InstanceIndex = i + 1;
                    item.Step = step;
                    item.AnchorId = anchor.Id;
                    item.AnchorX = anchor.KeyX;
                    item.AnchorY = anchor.KeyY;

                    if (step.Kind == "TextChange")
                    {
                        item.Action = "改值";
                        item.TargetX = anchor.KeyX + step.NewOffsetX;
                        item.TargetY = anchor.KeyY + step.NewOffsetY;
                        ReplayCandidate target = FindNearest(candidates, step.EntityType, item.TargetX, item.TargetY, tolerance);
                        if (target == null)
                        {
                            item.Status = "未找到";
                            item.Detail = "该位置附近无 " + step.EntityType;
                        }
                        else if (string.Equals(target.Displayed, step.OldDisplayed, StringComparison.OrdinalIgnoreCase))
                        {
                            item.Status = "将执行";
                            item.TargetId = target.Id;
                            item.Detail = step.OldDisplayed + " → " + step.NewDisplayed;
                        }
                        else if (string.Equals(target.Displayed, step.NewDisplayed, StringComparison.OrdinalIgnoreCase))
                        {
                            item.Status = "已改过跳过";
                            item.TargetId = target.Id;
                            item.Detail = "当前已是 " + step.NewDisplayed;
                        }
                        else
                        {
                            item.Status = "值不符跳过";
                            item.TargetId = target.Id;
                            item.Detail = "当前是 \"" + target.Displayed + "\"，不是 \"" + step.OldDisplayed + "\"";
                        }
                    }
                    else if (step.Kind == "Move")
                    {
                        item.Action = "移动";
                        item.TargetX = anchor.KeyX + step.OldOffsetX;
                        item.TargetY = anchor.KeyY + step.OldOffsetY;
                        ReplayCandidate target = FindNearest(candidates, step.EntityType, item.TargetX, item.TargetY, tolerance);
                        if (target == null)
                        {
                            item.Status = "未找到";
                            item.Detail = "该位置附近无 " + step.EntityType;
                        }
                        else if (target.Id == anchor.Id)
                        {
                            item.Status = "参照本体跳过";
                            item.Detail = "参照实体自身不重放移动";
                        }
                        else
                        {
                            item.Status = "将执行";
                            item.TargetId = target.Id;
                            item.Detail = "位移 (" + (step.NewOffsetX - step.OldOffsetX).ToString("0.###") +
                                ", " + (step.NewOffsetY - step.OldOffsetY).ToString("0.###") + ")";
                        }
                    }
                    else if (step.Kind == "Erase")
                    {
                        item.Action = "删除";
                        item.TargetX = anchor.KeyX + step.OldOffsetX;
                        item.TargetY = anchor.KeyY + step.OldOffsetY;
                        ReplayCandidate target = FindNearest(candidates, step.EntityType, item.TargetX, item.TargetY, tolerance);
                        if (target == null)
                        {
                            item.Status = "未找到";
                            item.Detail = "该位置附近无 " + step.EntityType;
                        }
                        else if (target.Id == anchor.Id)
                        {
                            item.Status = "参照本体跳过";
                            item.Detail = "参照实体自身不删除";
                        }
                        else
                        {
                            item.Status = "将执行";
                            item.TargetId = target.Id;
                            item.Detail = step.EntityType + " / " + target.Layer;
                        }
                    }
                    else if (step.Kind == "AppendText")
                    {
                        item.Action = "新增";
                        item.TargetX = anchor.KeyX + step.NewOffsetX;
                        item.TargetY = anchor.KeyY + step.NewOffsetY;
                        ReplayCandidate existing = FindNearest(candidates, step.EntityType, item.TargetX, item.TargetY, tolerance);
                        if (existing != null && string.Equals(existing.Displayed, step.NewDisplayed, StringComparison.OrdinalIgnoreCase))
                        {
                            item.Status = "已存在跳过";
                            item.Detail = "该位置已有 \"" + step.NewDisplayed + "\"";
                        }
                        else
                        {
                            item.Status = "将执行";
                            item.Detail = "插入 \"" + step.NewDisplayed + "\"";
                        }
                    }
                    else
                    {
                        item.Action = "不支持";
                        item.Status = "不支持跳过";
                        item.Detail = "非文字新增暂不重放（" + step.EntityType + "）";
                    }
                    items.Add(item);
                }
            }
            return items;
        }

        private static ReplayCandidate FindNearest(
            List<ReplayCandidate> candidates,
            string dxfName,
            double x,
            double y,
            double tolerance)
        {
            ReplayCandidate best = null;
            double bestDistance = double.MaxValue;
            foreach (ReplayCandidate candidate in candidates)
            {
                if (!string.Equals(candidate.DxfName, dxfName, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                double dx = candidate.KeyX - x;
                double dy = candidate.KeyY - y;
                double distance = Math.Sqrt(dx * dx + dy * dy);
                if (distance <= tolerance && distance < bestDistance)
                {
                    best = candidate;
                    bestDistance = distance;
                }
            }
            return best;
        }

        // ---------- 计划执行 ----------

        private static int[] ApplyPlan(Document document, List<ReplayPlanItem> items)
        {
            int[] counts = new int[5]; // 改值/移动/删除/新增/跳过
            Database database = document.Database;
            using (Transaction transaction = database.TransactionManager.StartTransaction())
            {
                LayerTable layerTable = (LayerTable)transaction.GetObject(database.LayerTableId, OpenMode.ForRead);
                foreach (ReplayPlanItem item in items)
                {
                    if (item.Status != "将执行")
                    {
                        counts[4]++;
                        continue;
                    }
                    try
                    {
                        RecorderStep step = item.Step;
                        double targetX = item.TargetX;
                        double targetY = item.TargetY;
                        if (step.Kind == "TextChange")
                        {
                            Entity entity = transaction.GetObject(item.TargetId, OpenMode.ForWrite, false) as Entity;
                            DBText dbText = entity as DBText;
                            MText mText = entity as MText;
                            AttributeReference attrib = entity as AttributeReference;
                            bool moved = Math.Abs(step.OldOffsetX - step.NewOffsetX) > 1e-9 ||
                                         Math.Abs(step.OldOffsetY - step.NewOffsetY) > 1e-9;
                            Point3d targetPoint = new Point3d(targetX, targetY, 0.0);
                            if (dbText != null)
                            {
                                dbText.TextString = step.NewRaw;
                                if (moved)
                                {
                                    dbText.Position = targetPoint;
                                    if (!dbText.IsDefaultAlignment)
                                    {
                                        dbText.AlignmentPoint = targetPoint;
                                    }
                                }
                            }
                            else if (mText != null)
                            {
                                mText.Contents = step.NewRaw;
                                if (moved)
                                {
                                    mText.Location = targetPoint;
                                }
                            }
                            else if (attrib != null)
                            {
                                attrib.TextString = step.NewRaw;
                            }
                            counts[0]++;
                        }
                        else if (step.Kind == "Move")
                        {
                            Entity entity = transaction.GetObject(item.TargetId, OpenMode.ForWrite, false) as Entity;
                            Vector3d delta = new Vector3d(
                                step.NewOffsetX - step.OldOffsetX,
                                step.NewOffsetY - step.OldOffsetY,
                                0);
                            entity.TransformBy(Matrix3d.Displacement(delta));
                            counts[1]++;
                        }
                        else if (step.Kind == "Erase")
                        {
                            Entity entity = transaction.GetObject(item.TargetId, OpenMode.ForWrite, false) as Entity;
                            entity.Erase();
                            counts[2]++;
                        }
                        else if (step.Kind == "AppendText")
                        {
                            Entity anchorEntity = transaction.GetObject(item.AnchorId, OpenMode.ForRead, false) as Entity;
                            BlockTableRecord space = (BlockTableRecord)transaction.GetObject(anchorEntity.OwnerId, OpenMode.ForRead);
                            ObjectId inserted = ObjectId.Null;
                            if (string.Equals(step.EntityType, "MTEXT", StringComparison.OrdinalIgnoreCase))
                            {
                                MText mText = new MText();
                                mText.SetDatabaseDefaults();
                                mText.Contents = step.NewRaw;
                                mText.Location = new Point3d(targetX, targetY, 0);
                                mText.TextHeight = step.Height > 0 ? step.Height : 2.5;
                                if (step.MTextWidth > 0)
                                {
                                    mText.Width = step.MTextWidth;
                                }
                                mText.Attachment = (AttachmentPoint)step.Justify;
                                mText.Rotation = step.Rotation;
                                mText.Layer = EnsureLayer(transaction, layerTable, database, step.Layer);
                                mText.TextStyleId = ResolveTextStyle(transaction, database, step.TextStyle);
                                if (step.ColorIndex != 0)
                                {
                                    mText.ColorIndex = step.ColorIndex;
                                }
                                inserted = space.AppendEntity(mText);
                            }
                            else
                            {
                                DBText dbText = new DBText();
                                dbText.SetDatabaseDefaults();
                                dbText.TextString = step.NewRaw;
                                dbText.Height = step.Height > 0 ? step.Height : 2.5;
                                dbText.Rotation = step.Rotation;
                                if (step.WidthFactor > 0)
                                {
                                    dbText.WidthFactor = step.WidthFactor;
                                }
                                dbText.Layer = EnsureLayer(transaction, layerTable, database, step.Layer);
                                dbText.TextStyleId = ResolveTextStyle(transaction, database, step.TextStyle);
                                dbText.Justify = (AttachmentPoint)step.Justify;
                                dbText.Position = new Point3d(targetX, targetY, 0);
                                if (!dbText.IsDefaultAlignment)
                                {
                                    dbText.AlignmentPoint = new Point3d(
                                        item.AnchorX + step.AlignOffsetX,
                                        item.AnchorY + step.AlignOffsetY,
                                        0);
                                }
                                if (step.ColorIndex != 0)
                                {
                                    dbText.ColorIndex = step.ColorIndex;
                                }
                                inserted = space.AppendEntity(dbText);
                            }
                            counts[3]++;
                            item.Detail = "已插入 #" + (inserted.IsNull ? "?" : inserted.Handle.Value.ToString());
                        }
                        else
                        {
                            counts[4]++;
                        }
                    }
                    catch (System.Exception ex)
                    {
                        item.Status = "执行失败";
                        item.Detail = ex.Message;
                        counts[4]++;
                    }
                }
                transaction.Commit();
            }
            return counts;
        }

        private static string EnsureLayer(Transaction transaction, LayerTable layerTable, Database database, string layerName)
        {
            if (string.IsNullOrEmpty(layerName) || layerName == "0")
            {
                return "0";
            }
            if (layerTable.Has(layerName))
            {
                return layerName;
            }
            try
            {
                LayerTableRecord record = new LayerTableRecord();
                record.Name = layerName;
                layerTable.UpgradeOpen();
                layerTable.Add(record);
                transaction.AddNewlyCreatedDBObject(record, true);
                return layerName;
            }
            catch
            {
                return "0";
            }
        }

        private static ObjectId ResolveTextStyle(Transaction transaction, Database database, string styleName)
        {
            try
            {
                TextStyleTable styleTable = (TextStyleTable)transaction.GetObject(database.TextStyleTableId, OpenMode.ForRead);
                if (!string.IsNullOrEmpty(styleName) && styleTable.Has(styleName))
                {
                    return styleTable[styleName];
                }
            }
            catch
            {
            }
            return database.Textstyle;
        }

        private static string WriteReplayLog(RecorderMacro macro, List<ReplayPlanItem> items, int[] counts)
        {
            OperationRecorderEngine.EnsureDirectory();
            string path = Path.Combine(
                OperationRecorderEngine.MacroDirectory,
                "replay-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".log");
            StringBuilder builder = new StringBuilder();
            builder.AppendLine("宏：" + macro.Name + "（" + macro.CreatedAt + "）");
            builder.AppendLine("时间：" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            builder.AppendLine("统计：改值 " + counts[0] + "、移动 " + counts[1] + "、删除 " + counts[2] +
                "、新增 " + counts[3] + "、跳过/失败 " + counts[4]);
            builder.AppendLine("----------------------------------------");
            foreach (ReplayPlanItem item in items)
            {
                if (item.Status == "将执行" || item.Status == "已改过跳过")
                {
                    continue;
                }
                builder.AppendLine("实例" + item.InstanceIndex + " [" + item.Action + "] @(" +
                    item.TargetX.ToString("0.##") + "," + item.TargetY.ToString("0.##") + ") " +
                    item.Status + "：" + item.Detail);
            }
            File.WriteAllText(path, builder.ToString(), new UTF8Encoding(false));
            return path;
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
    }

    /// <summary>重放预览对话框：列出计划中的每一项改动，确认后执行。</summary>
    internal sealed class ReplayPreviewDialog : Form
    {
        private readonly ListView listView;
        private readonly Label summaryLabel;

        public ReplayPreviewDialog(List<ReplayPlanItem> items)
        {
            Text = "重放预览";
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.Sizable;
            MinimizeBox = false;
            MaximizeBox = false;
            ShowInTaskbar = false;
            ClientSize = new Size(860, 520);
            Font = new System.Drawing.Font("Microsoft YaHei UI", 9F);
            BackColor = Color.White;

            int change = 0;
            int moved = 0;
            int erased = 0;
            int appended = 0;
            int skipped = 0;
            foreach (ReplayPlanItem item in items)
            {
                if (item.Status != "将执行")
                {
                    skipped++;
                    continue;
                }
                if (item.Action == "改值")
                {
                    change++;
                }
                else if (item.Action == "移动")
                {
                    moved++;
                }
                else if (item.Action == "删除")
                {
                    erased++;
                }
                else if (item.Action == "新增")
                {
                    appended++;
                }
            }
            summaryLabel = new Label();
            summaryLabel.Text = "共 " + items.Count + " 项：改值 " + change + "、移动 " + moved +
                "、删除 " + erased + "、新增 " + appended + "、跳过 " + skipped +
                "（跳过项详见回放日志）";
            summaryLabel.Location = new Point(12, 10);
            summaryLabel.Size = new Size(820, 24);
            summaryLabel.ForeColor = Color.FromArgb(38, 90, 70);

            listView = new ListView();
            listView.View = View.Details;
            listView.FullRowSelect = true;
            listView.HideSelection = true;
            listView.Location = new Point(12, 40);
            listView.Size = new Size(820, 410);
            listView.Columns.Add("实例", 50);
            listView.Columns.Add("动作", 55);
            listView.Columns.Add("目标位置", 150);
            listView.Columns.Add("原值", 190);
            listView.Columns.Add("新值/明细", 240);
            listView.Columns.Add("状态", 90);

            int shown = 0;
            foreach (ReplayPlanItem item in items)
            {
                if (shown >= 400)
                {
                    break;
                }
                ListViewItem row = new ListViewItem(item.InstanceIndex.ToString());
                row.SubItems.Add(item.Action);
                row.SubItems.Add("(" + item.TargetX.ToString("0.##") + ", " + item.TargetY.ToString("0.##") + ")");
                string oldDisplay = item.Step == null ? string.Empty : (item.Step.OldDisplayed ?? string.Empty);
                row.SubItems.Add(oldDisplay.Length > 40 ? oldDisplay.Substring(0, 40) + "…" : oldDisplay);
                string detail = item.Detail ?? string.Empty;
                row.SubItems.Add(detail.Length > 50 ? detail.Substring(0, 50) + "…" : detail);
                row.SubItems.Add(item.Status);
                if (item.Status == "将执行")
                {
                    row.ForeColor = Color.FromArgb(30, 90, 60);
                }
                else
                {
                    row.ForeColor = Color.Gray;
                }
                listView.Items.Add(row);
                shown++;
            }
            if (items.Count > 400)
            {
                Label more = new Label();
                more.Text = "（仅显示前 400 项，共 " + items.Count + " 项）";
                more.Location = new Point(12, 452);
                more.Size = new Size(400, 20);
                more.ForeColor = Color.Gray;
                Controls.Add(more);
            }

            Button applyButton = new Button();
            applyButton.Text = "应用 (" + (change + moved + erased + appended) + ")";
            applyButton.Location = new Point(650, 480);
            applyButton.Size = new Size(88, 30);
            applyButton.FlatStyle = FlatStyle.Flat;
            applyButton.BackColor = Color.FromArgb(38, 139, 98);
            applyButton.ForeColor = Color.White;
            applyButton.DialogResult = DialogResult.OK;

            Button cancelButton = new Button();
            cancelButton.Text = "取消";
            cancelButton.Location = new Point(748, 480);
            cancelButton.Size = new Size(84, 30);
            cancelButton.FlatStyle = FlatStyle.Flat;
            cancelButton.DialogResult = DialogResult.Cancel;

            Controls.Add(summaryLabel);
            Controls.Add(listView);
            Controls.Add(applyButton);
            Controls.Add(cancelButton);
            CancelButton = cancelButton;
        }
    }
}
