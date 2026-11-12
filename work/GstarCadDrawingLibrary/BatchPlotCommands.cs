using System;
using System.Collections.Generic;
using System.IO;
using System.Windows.Forms;
using Gssoft.Gscad.ApplicationServices;
using Gssoft.Gscad.DatabaseServices;
using Gssoft.Gscad.EditorInput;
using Gssoft.Gscad.Geometry;
using Gssoft.Gscad.PlottingServices;
using Gssoft.Gscad.Runtime;
using GcadApplication = Gssoft.Gscad.ApplicationServices.Application;
using PlotType = Gssoft.Gscad.DatabaseServices.PlotType;

namespace GstarCadDrawingLibrary
{
    /// <summary>
    /// 批量打印与批量转 PDF：参考快刀批量转 PDF 的全自动体验。
    /// 选中图框后零干预逐张输出，支持直接打印 / PDF / PLT，并支持多文件无人值守批处理。
    /// </summary>
    public sealed class BatchPlotCommands
    {
        [CommandMethod("DLPLOT")]
        public void BatchPlot()
        {
            Run(delegate(Document document)
            {
                Editor editor = document.Editor;
                BatchPlotOptions options;
                using (BatchPlotDialog dialog = new BatchPlotDialog())
                {
                    DialogResult dialogResult;
                    try
                    {
                        dialogResult = dialog.ShowDialog();
                    }
                    catch (System.Exception ex)
                    {
                        editor.WriteMessage("\n无法打开批量打印设置窗口：" + ex.Message + "\n");
                        return;
                    }

                    if (dialogResult != DialogResult.OK)
                    {
                        return;
                    }

                    options = dialog.BuildOptions();
                }

                if (options.OutputMode != BatchPlotOutputMode.Printer)
                {
                    options.OutputDirectory = ResolveOutputDirectory(document, options.OutputDirectory);
                }

                ObjectId[] frameIds = SelectFrames(document, options.FrameLayer, options.UseBlockFrames, options.BlockNames);
                if (frameIds == null || frameIds.Length == 0)
                {
                    editor.WriteMessage("\n未选择到任何图框，批量打印已取消。\n");
                    return;
                }

                List<Extents3d> frames;
                using (Transaction transaction = document.Database.TransactionManager.StartTransaction())
                {
                    frames = CollectFrameExtents(transaction, frameIds);
                    transaction.Commit();
                }

                if (frames.Count == 0)
                {
                    editor.WriteMessage("\n所选图框无法提取有效范围，请确认图框是闭合矩形多段线。\n");
                    return;
                }

                if (options.OutputMode == BatchPlotOutputMode.MergedPdf)
                {
                    using (SaveFileDialog save = new SaveFileDialog())
                    {
                        save.Title = "保存合并后的 PDF（共 " + frames.Count + " 页）";
                        save.Filter = "PDF 文件 (*.pdf)|*.pdf";
                        save.OverwritePrompt = true;
                        string baseName = string.IsNullOrEmpty(options.FileNamePrefix)
                            ? Path.GetFileNameWithoutExtension(document.Name)
                            : options.FileNamePrefix;
                        save.FileName = BatchPlotOptions.CleanFileName(baseName) + ".pdf";
                        try
                        {
                            string docDir = Path.GetDirectoryName(document.Name);
                            if (!string.IsNullOrEmpty(docDir) && Directory.Exists(docDir))
                            {
                                save.InitialDirectory = docDir;
                            }
                        }
                        catch
                        {
                        }

                        if (save.ShowDialog() != DialogResult.OK)
                        {
                            return;
                        }

                        options.MergedPdfPath = save.FileName;
                    }
                }

                PlotFrameList(document, frames, options);
            });
        }

        [CommandMethod("DLPLOTFRAME")]
        public void PlotSingleFrame()
        {
            Run(delegate(Document document)
            {
                Editor editor = document.Editor;
                BatchPlotOptions options;
                using (BatchPlotDialog dialog = new BatchPlotDialog())
                {
                    if (dialog.ShowDialog() != DialogResult.OK)
                    {
                        return;
                    }

                    options = dialog.BuildOptions();
                }

                if (options.OutputMode != BatchPlotOutputMode.Printer)
                {
                    options.OutputDirectory = ResolveOutputDirectory(document, options.OutputDirectory);
                }

                PromptEntityResult entityResult = editor.GetEntity("\n选择要打印的图框（闭合矩形多段线）：");
                if (entityResult.Status != PromptStatus.OK)
                {
                    return;
                }

                Extents3d extents;
                using (Transaction transaction = document.Database.TransactionManager.StartTransaction())
                {
                    Entity entity = transaction.GetObject(entityResult.ObjectId, OpenMode.ForRead, false) as Entity;
                    if (entity == null || !TryGetEntityExtents(entity, out extents))
                    {
                        editor.WriteMessage("\n所选对象无法提取有效范围。\n");
                        return;
                    }

                    transaction.Commit();
                }

                List<Extents3d> frames = new List<Extents3d>();
                frames.Add(extents);
                PlotFrameList(document, frames, options);
            });
        }

        /// <summary>诊断命令：把当前空间全部图框合并输出到固定 PDF，用于验证多页写入与设备可用性。</summary>
        [CommandMethod("DLPMTEST")]
        public void MergePdfTest()
        {
            Run(delegate(Document document)
            {
                Editor editor = document.Editor;
                try
                {
                    foreach (PlotConfigInfo info in PlotConfigManager.Devices)
                    {
                        TraceLog("device list=[" + info.DeviceName + "]");
                    }
                }
                catch
                {
                }

                PromptSelectionResult all = editor.SelectAll();
                if (all.Status != PromptStatus.OK || all.Value == null)
                {
                    editor.WriteMessage("\n没有可选择的对象。\n");
                    return;
                }

                List<Extents3d> frames;
                using (Transaction transaction = document.Database.TransactionManager.StartTransaction())
                {
                    frames = CollectFrameExtents(transaction, all.Value.GetObjectIds());
                    transaction.Commit();
                }

                editor.WriteMessage("\n识别到图框 " + frames.Count + " 个。\n");
                if (frames.Count == 0)
                {
                    return;
                }

                // 设备候选：DWG TO PDF 最优先，其次其它 PDF 设备，最后全部设备兜底，逐个试配直到 Validate 通过
                List<string> candidates = new List<string>();
                try
                {
                    foreach (PlotConfigInfo info in PlotConfigManager.Devices)
                    {
                        if (!string.IsNullOrEmpty(info.DeviceName))
                        {
                            candidates.Add(info.DeviceName);
                        }
                    }
                }
                catch
                {
                }
                candidates.Sort(delegate(string a, string b) { return DeviceScore(b).CompareTo(DeviceScore(a)); });

                BatchPlotOptions options = null;
                string okDevice = null;
                foreach (string dev in candidates)
                {
                    BatchPlotOptions trial = new BatchPlotOptions();
                    trial.OutputMode = BatchPlotOutputMode.MergedPdf;
                    trial.DeviceName = dev;
                    trial.MediaName = string.Empty;
                    trial.FitToPaper = true;
                    trial.CenterOnPaper = true;
                    trial.AutoRotate = true;
                    try
                    {
                        BuildPlotInfo(document, frames[0], trial, 1);
                        okDevice = dev;
                        options = trial;
                        break;
                    }
                    catch (System.Exception ex)
                    {
                        TraceLog("device probe fail=[" + dev + "] " + ex.GetType().Name + ": " + ex.Message);
                    }
                }

                if (options == null)
                {
                    editor.WriteMessage("\n没有任何打印设备能通过校验，请检查打印机配置。\n");
                    return;
                }

                options.MergedPdfPath = @"C:\Temp\merge-test.pdf";
                editor.WriteMessage("使用设备=" + okDevice + "\n");
                PlotMergedPdf(document, frames, options);
            });
        }

        /// <summary>设备可用性打分：浩辰自带 DWG TO PDF 最高，其次其它 PDF 驱动（pdfFactory 等虚拟机降权）。</summary>
        private static int DeviceScore(string name)
        {
            if (string.IsNullOrEmpty(name))
            {
                return -1;
            }

            string n = name.ToUpperInvariant();
            if (n.Contains("DWG TO PDF") || n.Contains("DWGTOPDF"))
            {
                return 100;
            }

            if (n.Contains("PDF") && !n.Contains("PDFFACTORY") && !n.Contains("FINEPRINT"))
            {
                return 50;
            }

            if (n.Contains("PDF"))
            {
                return 30;
            }

            return 0;
        }

        /// <summary>
        /// 多文件无人值守批量转换：选择多个 DWG，逐个打开、自动识别图框、输出 PDF 后关闭。
        /// 对齐快刀批量转 PDF 的“多文件、多图连续无人值守”能力。
        /// </summary>
        [CommandMethod("DLBATCH")]
        public void BatchConvertFiles()
        {
            Run(delegate(Document document)
            {
                Editor editor = document.Editor;
                string frameLayer;
                string outputDirectory;
                bool fitToPaper;
                double scaleDenominator;
                bool useBlockFrames;
                string blockNames;
                List<string> files;

                using (BatchFileListDialog dialog = new BatchFileListDialog())
                {
                    if (dialog.ShowDialog() != DialogResult.OK)
                    {
                        return;
                    }

                    files = dialog.GetFiles();
                    frameLayer = dialog.FrameLayerText;
                    outputDirectory = dialog.OutputDirectoryText;
                    fitToPaper = dialog.FitToPaperSelected;
                    scaleDenominator = dialog.ScaleDenominatorValue;
                    useBlockFrames = dialog.UseBlockFrames;
                    blockNames = dialog.BlockNamesText;
                }

                if (files == null || files.Count == 0)
                {
                    editor.WriteMessage("\n未选择任何 DWG 文件，批量转换已取消。\n");
                    return;
                }

                BatchPlotOptions options = new BatchPlotOptions();
                options.OutputMode = BatchPlotOutputMode.PdfFile;
                options.DeviceName = DetectPdfDevice();
                options.FrameLayer = frameLayer == null ? string.Empty : frameLayer.Trim();
                options.UseBlockFrames = useBlockFrames;
                options.BlockNames = blockNames == null ? string.Empty : blockNames.Trim();
                options.FitToPaper = fitToPaper;
                options.ScaleDenominator = scaleDenominator;
                options.AutoRotate = true;
                options.CenterOnPaper = true;
                options.Copies = 1;
                options.FileNamePrefix = string.Empty;

                if (string.IsNullOrEmpty(options.DeviceName))
                {
                    editor.WriteMessage("\n未找到 PDF 打印设备（DWG To PDF），无法批量输出 PDF。\n");
                    return;
                }

                DocumentCollection documents = GcadApplication.DocumentManager;

                // 用户显式指定的输出目录：统一解析一次（不存在则自动创建）。
                string fixedDirectory = ResolveOutputDirectory(document, outputDirectory);

                // 关键：命令执行中直接 Open 会切换活动文档，导致本命令被宿主静默中止。
                // 必须把"逐个打开→识别→输出→关闭"的整个循环放进应用上下文执行。
                BatchRunState state = new BatchRunState();
                state.Files = files;
                state.Options = options;
                state.OutputDirectory = outputDirectory;
                state.FixedDirectory = fixedDirectory;
                state.SourceDocument = document;
                documents.ExecuteInApplicationContext(RunBatchConversion, state);

                foreach (string message in state.Messages)
                {
                    editor.WriteMessage(message);
                }

                editor.WriteMessage(
                    "\n批量转换完成：处理文件 " + files.Count + " 个（成功 " + state.FileOk
                    + "，失败 " + state.FileFailed + "），输出 PDF 共 " + state.TotalSheets + " 张。\n");
            });
        }

        /// <summary>批量转换的运行状态（应用上下文回调与命令之间传递）。</summary>
        private sealed class BatchRunState
        {
            public List<string> Files;
            public BatchPlotOptions Options;
            public string OutputDirectory;
            public string FixedDirectory;
            public Document SourceDocument;
            public int FileOk;
            public int FileFailed;
            public int TotalSheets;
            public List<string> Messages = new List<string>();
        }

        /// <summary>
        /// 应用上下文回调：在这里打开/关闭文档不会被宿主视为命令中断，
        /// 可安全完成多文件循环（对齐 CAD 自带 PUBLISH 的批处理机制）。
        /// </summary>
        private static void RunBatchConversion(object data)
        {
            BatchRunState state = (BatchRunState)data;
            DocumentCollection documents = GcadApplication.DocumentManager;
            BatchPlotOptions options = state.Options;

            foreach (string file in state.Files)
            {
                Document working = null;
                try
                {
                    // 非只读打开：只读文档在旧格式（如 LT2004）下打印输出会受限。
                    working = documents.Open(file, false);
                }
                catch (System.Exception ex)
                {
                    state.FileFailed++;
                    state.Messages.Add("\n打开失败：" + Path.GetFileName(file) + "（" + BuildFullMessage(ex) + "）\n");
                    continue;
                }

                if (working == null)
                {
                    state.FileFailed++;
                    state.Messages.Add("\n打开失败：" + Path.GetFileName(file) + "（返回空文档）\n");
                    continue;
                }

                try
                {
                    // 未指定输出目录时，输出到当前 DWG 所在目录；指定了则统一输出到指定目录。
                    options.OutputDirectory = string.IsNullOrEmpty(state.OutputDirectory)
                        ? ResolveOutputDirectory(working, string.Empty)
                        : state.FixedDirectory;
                    List<Extents3d> frames = DetectFramesSilently(working, options.FrameLayer, options.UseBlockFrames, options.BlockNames);
                    if (frames.Count == 0)
                    {
                        state.FileFailed++;
                        state.Messages.Add("\n" + Path.GetFileName(file) + "：未识别到图框，已跳过。\n");
                    }
                    else
                    {
                        options.FileNamePrefix = Path.GetFileNameWithoutExtension(file);
                        int before = state.TotalSheets;
                        PlotFrameList(working, frames, options);
                        state.TotalSheets += frames.Count;
                        state.FileOk++;
                        state.Messages.Add(
                            "\n" + Path.GetFileName(file) + "：输出 " + frames.Count + " 张 PDF（累计 "
                            + state.TotalSheets + "）。\n");
                    }
                }
                catch (System.Exception ex)
                {
                    state.FileFailed++;
                    state.Messages.Add("\n" + Path.GetFileName(file) + "：转换失败（" + BuildFullMessage(ex) + "）\n");
                }
                finally
                {
                    try
                    {
                        working.CloseAndDiscard();
                    }
                    catch
                    {
                        // 关闭失败不中断后续文件。
                    }
                }
            }

            // 恢复原活动文档，避免批量结束后停在最后处理的图纸上。
            try
            {
                if (state.SourceDocument != null && !state.SourceDocument.IsDisposed)
                {
                    documents.MdiActiveDocument = state.SourceDocument;
                }
            }
            catch
            {
                // 恢复失败不影响结果。
            }
        }

        [CommandMethod("DLPLOTLAYOUT")]
        public void BatchCreateLayouts()
        {
            Run(delegate(Document document)
            {
                Editor editor = document.Editor;
                string frameLayer;
                string deviceName;
                string mediaName;
                bool fitToPaper;
                double scaleDenominator;
                bool useBlockLayout;
                string blockLayoutNames;

                using (BatchPlotDialog dialog = new BatchPlotDialog())
                {
                    dialog.SetLayoutOnlyMode();
                    if (dialog.ShowDialog() != DialogResult.OK)
                    {
                        return;
                    }

                    frameLayer = dialog.FrameLayerText;
                    deviceName = dialog.SelectedDeviceName;
                    mediaName = dialog.SelectedMediaName;
                    fitToPaper = dialog.FitToPaperSelected;
                    scaleDenominator = dialog.ScaleDenominatorValue;
                    useBlockLayout = dialog.UseBlockFrames;
                    blockLayoutNames = dialog.BlockNamesText;
                }

                ObjectId[] frameIds = SelectFrames(document, frameLayer, useBlockLayout, blockLayoutNames);
                if (frameIds == null || frameIds.Length == 0)
                {
                    editor.WriteMessage("\n未选择到任何图框，批量生成布局已取消。\n");
                    return;
                }

                Database database = document.Database;
                LayoutManager layoutManager = LayoutManager.Current;
                int created = 0;
                int failed = 0;
                int sequence = 1;
                List<string> usedNames = new List<string>();

                using (Transaction transaction = database.TransactionManager.StartTransaction())
                {
                    List<Extents3d> frames = CollectFrameExtents(transaction, frameIds);
                    foreach (Extents3d extents in frames)
                    {
                        string layoutName;
                        bool nameReady = false;
                        do
                        {
                            layoutName = "图框-" + sequence.ToString("000");
                            sequence++;
                            nameReady = !layoutManager.LayoutExists(layoutName) && !usedNames.Contains(layoutName);
                        }
                        while (!nameReady);

                        try
                        {
                            CreateLayoutForFrame(document, transaction, layoutManager, layoutName, extents, deviceName, mediaName, fitToPaper, scaleDenominator);
                            usedNames.Add(layoutName);
                            created++;
                        }
                        catch (System.Exception)
                        {
                            failed++;
                        }
                    }

                    transaction.Commit();
                }

                editor.Regen();
                editor.WriteMessage(
                    "\n批量生成布局完成：创建 " + created + " 个布局，失败 " + failed + "。可在布局页签逐个输出。\n");
            });
        }

        /// <summary>展开异常链信息，便于定位真实报错原因。</summary>
        internal static string BuildFullMessage(System.Exception ex)
        {
            if (ex == null)
            {
                return "未知错误";
            }

            System.Text.StringBuilder builder = new System.Text.StringBuilder();
            System.Exception current = ex;
            int depth = 0;
            while (current != null && depth < 3)
            {
                if (builder.Length > 0)
                {
                    builder.Append(" ← ");
                }

                builder.Append(current.Message);
                current = current.InnerException;
                depth++;
            }

            return builder.ToString();
        }

        /// <summary>探测系统中的 PDF 打印设备（DWG To PDF 等，兼容浩辰 CAD 与 AutoCAD 的设备命名）。</summary>
        internal static string DetectPdfDevice()
        {
            try
            {
                string firstDevice = null;
                foreach (PlotConfigInfo info in PlotConfigManager.Devices)
                {
                    string name = info.DeviceName;
                    if (string.IsNullOrEmpty(name))
                    {
                        continue;
                    }

                    if (firstDevice == null)
                    {
                        firstDevice = name;
                    }

                    if (name.IndexOf("PDF", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        return name;
                    }
                }

                return firstDevice;
            }
            catch
            {
                return null;
            }
        }

        internal static ObjectId[] SelectFrames(Document document, string frameLayer, bool useBlockFrames, string blockNames)
        {
            Editor editor = document.Editor;
            PromptSelectionOptions options = new PromptSelectionOptions();
            options.MessageForRemoval = "\n移除图框：";
            options.RejectObjectsFromNonCurrentSpace = true;
            options.RejectObjectsOnLockedLayers = true;
            options.SingleOnly = false;

            TypedValue[] values;
            if (useBlockFrames)
            {
                options.MessageForAdding = "\n选择打印图框（图块），可框选或逐个选择：";
                List<TypedValue> blockValues = new List<TypedValue>();
                blockValues.Add(new TypedValue((int)DxfCode.Start, "INSERT"));
                if (!string.IsNullOrEmpty(blockNames))
                {
                    blockValues.Add(new TypedValue((int)DxfCode.BlockName, blockNames));
                }
                values = blockValues.ToArray();
            }
            else
            {
                options.MessageForAdding = "\n选择打印图框（闭合矩形多段线），可框选或逐个选择：";
                bool hasFilter = !string.IsNullOrEmpty(frameLayer);
                values = hasFilter
                    ? new TypedValue[]
                    {
                        new TypedValue((int)DxfCode.Start, "LWPOLYLINE,POLYLINE"),
                        new TypedValue((int)DxfCode.LayerName, frameLayer)
                    }
                    : new TypedValue[]
                    {
                        new TypedValue((int)DxfCode.Start, "LWPOLYLINE,POLYLINE")
                    };
            }

            SelectionFilter filter = new SelectionFilter(values);
            PromptSelectionResult result = editor.GetSelection(options, filter);
            if (result.Status == PromptStatus.Error)
            {
                result = editor.GetSelection(options);
            }

            if (result.Status != PromptStatus.OK || result.Value == null)
            {
                return null;
            }

            return result.Value.GetObjectIds();
        }

        /// <summary>判断块名是否匹配用户填写的模式串（逗号/分号分隔多个，支持 * ? 通配，忽略大小写）。</summary>
        internal static bool MatchBlockPattern(string blockName, string patterns)
        {
            if (string.IsNullOrEmpty(blockName) || string.IsNullOrWhiteSpace(patterns))
            {
                return true;
            }

            foreach (string rawPattern in patterns.Split(new char[] { ',', '，', ';', '；' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string pattern = rawPattern.Trim();
                if (pattern.Length == 0)
                {
                    continue;
                }

                string regex = System.Text.RegularExpressions.Regex.Escape(pattern).Replace("\\*", ".*").Replace("\\?", ".");
                if (System.Text.RegularExpressions.Regex.IsMatch(blockName, regex, System.Text.RegularExpressions.RegexOptions.IgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// 静默识别图框（无人值守）：图层模式遍历模型空间的闭合矩形多段线，图块模式遍历模型空间的块参照（按块名通配过滤），
        /// 过滤过小图元，并按“从上到下、行内从左到右”排序，保证输出顺序符合阅读习惯。
        /// </summary>
        internal static List<Extents3d> DetectFramesSilently(Document document, string frameLayer, bool useBlockFrames, string blockNames)
        {
            List<Extents3d> frames = new List<Extents3d>();
            Database database = document.Database;
            bool hasLayer = !string.IsNullOrEmpty(frameLayer);
            double minSize = 100D;

            using (Transaction transaction = database.TransactionManager.StartTransaction())
            {
                BlockTableRecord space = (BlockTableRecord)transaction.GetObject(database.CurrentSpaceId, OpenMode.ForRead);
                foreach (ObjectId objectId in space)
                {
                    if (!objectId.IsValid || objectId.IsErased)
                    {
                        continue;
                    }

                    if (useBlockFrames)
                    {
                        BlockReference blockFrame = transaction.GetObject(objectId, OpenMode.ForRead, false) as BlockReference;
                        if (blockFrame == null)
                        {
                            continue;
                        }

                        if (!MatchBlockPattern(blockFrame.Name, blockNames))
                        {
                            continue;
                        }

                        Extents3d blockExtents;
                        if (!TryGetEntityExtents(blockFrame, out blockExtents))
                        {
                            continue;
                        }

                        double blockWidth = blockExtents.MaxPoint.X - blockExtents.MinPoint.X;
                        double blockHeight = blockExtents.MaxPoint.Y - blockExtents.MinPoint.Y;
                        if (blockWidth < minSize || blockHeight < minSize)
                        {
                            continue;
                        }

                        frames.Add(blockExtents);
                        continue;
                    }

                    string dxfName = objectId.ObjectClass.DxfName;
                    if (!string.Equals(dxfName, "LWPOLYLINE", StringComparison.OrdinalIgnoreCase)
                        && !string.Equals(dxfName, "POLYLINE", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    Polyline polyline = transaction.GetObject(objectId, OpenMode.ForRead, false) as Polyline;
                    if (polyline == null || !polyline.Closed)
                    {
                        continue;
                    }

                    if (hasLayer
                        && !string.Equals(polyline.Layer, frameLayer, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    Extents3d extents;
                    if (!TryGetEntityExtents(polyline, out extents))
                    {
                        continue;
                    }

                    double width = extents.MaxPoint.X - extents.MinPoint.X;
                    double height = extents.MaxPoint.Y - extents.MinPoint.Y;
                    if (width < minSize || height < minSize)
                    {
                        continue;
                    }

                    frames.Add(extents);
                }

                transaction.Commit();
            }

            // 从上到下分行（Y 降序），行内从左到右（X 升序）；行高取最大图框高度的 60%。
            double rowHeight = 0D;
            foreach (Extents3d extents in frames)
            {
                rowHeight = Math.Max(rowHeight, extents.MaxPoint.Y - extents.MinPoint.Y);
            }

            if (rowHeight <= 0D)
            {
                rowHeight = 1D;
            }

            rowHeight *= 0.6D;
            frames.Sort(delegate(Extents3d a, Extents3d b)
            {
                double aCenterY = (a.MinPoint.Y + a.MaxPoint.Y) / 2D;
                double bCenterY = (b.MinPoint.Y + b.MaxPoint.Y) / 2D;
                int rowA = (int)Math.Floor(aCenterY / rowHeight);
                int rowB = (int)Math.Floor(bCenterY / rowHeight);
                if (rowA != rowB)
                {
                    return rowB.CompareTo(rowA);
                }

                double aCenterX = (a.MinPoint.X + a.MaxPoint.X) / 2D;
                double bCenterX = (b.MinPoint.X + b.MaxPoint.X) / 2D;
                return aCenterX.CompareTo(bCenterX);
            });

            return frames;
        }

        internal static List<Extents3d> CollectFrameExtents(Transaction transaction, ObjectId[] frameIds)
        {
            List<Extents3d> frames = new List<Extents3d>();
            foreach (ObjectId objectId in frameIds)
            {
                Entity entity = transaction.GetObject(objectId, OpenMode.ForRead, false) as Entity;
                if (entity == null)
                {
                    continue;
                }

                Extents3d extents;
                if (TryGetEntityExtents(entity, out extents))
                {
                    frames.Add(extents);
                }
            }

            return frames;
        }

        private static void TraceLog(string line)
        {
            try
            {
                string dir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "GstarCadDrawingLibrary",
                    "logs");
                Directory.CreateDirectory(dir);
                File.AppendAllText(
                    Path.Combine(dir, "batchplot-trace.log"),
                    DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + " " + line + Environment.NewLine,
                    new System.Text.UTF8Encoding(false));
            }
            catch
            {
            }
        }

        internal static bool TryGetEntityExtents(Entity entity, out Extents3d extents)
        {
            try
            {
                Extents3d value = entity.GeometricExtents;
                if (value.MinPoint.X > value.MaxPoint.X || value.MinPoint.Y > value.MaxPoint.Y)
                {
                    extents = default(Extents3d);
                    return false;
                }

                extents = value;
                return true;
            }
            catch
            {
                extents = default(Extents3d);
                return false;
            }
        }

        /// <summary>零干预循环输出：直接打印 / PDF / PLT / 合并 PDF，逐张输出后汇总结果。</summary>
        internal static void PlotFrameList(Document document, List<Extents3d> frames, BatchPlotOptions options)
        {
            if (options.OutputMode == BatchPlotOutputMode.MergedPdf)
            {
                PlotMergedPdf(document, frames, options);
                return;
            }

            Editor editor = document.Editor;
            string modeName = options.OutputMode == BatchPlotOutputMode.PdfFile
                ? "PDF"
                : (options.OutputMode == BatchPlotOutputMode.PltFile ? "PLT" : "打印");

            int success = 0;
            int failed = 0;
            List<string> outputs = new List<string>();
            for (int i = 0; i < frames.Count; i++)
            {
                try
                {
                    string output = PlotFrame(document, frames[i], options, i + 1);
                    if (!string.IsNullOrEmpty(output))
                    {
                        outputs.Add(Path.GetFileName(output));
                    }

                    success++;
                }
                catch (System.Exception ex)
                {
                    failed++;
                    TraceLog("plot frame=" + (i + 1) + " FAILED " + ex.GetType().Name + ": " + ex.Message
                        + " device=[" + options.DeviceName + "] media=[" + options.MediaName + "] mode=" + options.OutputMode);
                    editor.WriteMessage("\n第 " + (i + 1) + " 张" + modeName + "输出失败：" + ex.Message + "\n");
                }
            }

            editor.WriteMessage(
                "\n批量" + modeName + "完成：共 " + frames.Count + " 个图框，成功 "
                + success + "，失败 " + failed + "。\n");
            if (outputs.Count > 0)
            {
                editor.WriteMessage("输出目录：" + options.OutputDirectory + "\n");
                foreach (string name in outputs)
                {
                    editor.WriteMessage("  " + name + "\n");
                }
            }
        }

        internal static string PlotFrame(Document document, Extents3d frameExtents, BatchPlotOptions options, int frameIndex)
        {
            PlotInfo plotInfo = BuildPlotInfo(document, frameExtents, options, frameIndex);

            string outputFileName = null;
            if (options.OutputMode == BatchPlotOutputMode.PdfFile
                || options.OutputMode == BatchPlotOutputMode.PltFile)
            {
                outputFileName = options.ResolveOutputFileName(document, frameIndex,
                    options.OutputMode == BatchPlotOutputMode.PdfFile ? ".pdf" : ".plt");
            }

            using (PlotEngine engine = PlotFactory.CreatePublishEngine())
            {
                using (PlotProgressDialog progress = new PlotProgressDialog(false, 1, true))
                {
                    progress.OnBeginPlot();

                    engine.BeginPlot(progress, null);
                    engine.BeginDocument(
                        plotInfo,
                        document.Name,
                        null,
                        options.Copies,
                        outputFileName != null,
                        outputFileName);
                    engine.BeginPage(new PlotPageInfo(), null, true, null);
                    engine.BeginGenerateGraphics(null);
                    engine.EndGenerateGraphics(null);
                    engine.EndPage(null);
                    engine.EndDocument(null);
                    engine.EndPlot(null);
                }
            }

            return outputFileName;
        }

        /// <summary>按图框构建并校验单页打印配置（单页输出与合并 PDF 共用）。</summary>
        private static PlotInfo BuildPlotInfo(Document document, Extents3d frameExtents, BatchPlotOptions options, int frameIndex)
        {
            Database database = document.Database;
            ObjectId layoutId = GetModelLayoutId(database);

            PlotConfig config;
            try
            {
                config = string.IsNullOrEmpty(options.DeviceName)
                    ? PlotConfigManager.SetCurrentConfig("")
                    : PlotConfigManager.SetCurrentConfig(options.DeviceName);
            }
            catch
            {
                // 设备不可用时回退默认设备，避免整批打印中断。
                config = null;
            }

            if (config == null)
            {
                try
                {
                    config = PlotConfigManager.SetCurrentConfig("");
                }
                catch
                {
                    config = null;
                }
            }
            PlotSettings settings = new PlotSettings(true);
            PlotSettingsValidator validator = PlotSettingsValidator.Current;
            // 关联打印设备（SetPlotConfigurationName）：此前从未调用，导致 settings 无设备，
            // Validate 抛 eNonePlotDevice，批量打印整批失败。此为多页合并与单页输出的共同前置。
            try
            {
                validator.SetPlotConfigurationName(settings, options.DeviceName,
                    string.IsNullOrEmpty(options.MediaName) ? null : options.MediaName);
            }
            catch (System.Exception cfgEx)
            {
                TraceLog("plot frame=" + frameIndex + " setconfig fail device=[" + options.DeviceName + "] err=" + cfgEx.Message);
            }

            // 顺序敏感（浩辰 API 实测）：必须先 SetPlotWindowArea 再 SetPlotType，反序抛 eInvalidInput；
            // 全部逐项容错，单项失败不中断，最后统一 Validate。
            Extents2d window = new Extents2d(
                frameExtents.MinPoint.X, frameExtents.MinPoint.Y,
                frameExtents.MaxPoint.X, frameExtents.MaxPoint.Y);
            try { validator.SetPlotWindowArea(settings, window); }
            catch (System.Exception ex) { TraceLog("plot frame=" + frameIndex + " SetPlotWindowArea fail " + ex.Message); }
            try { validator.SetPlotType(settings, PlotType.Window); }
            catch (System.Exception ex) { TraceLog("plot frame=" + frameIndex + " SetPlotType fail " + ex.Message); }
            try { validator.SetPlotCentered(settings, options.CenterOnPaper); }
            catch (System.Exception ex) { TraceLog("plot frame=" + frameIndex + " SetPlotCentered fail " + ex.Message); }

            // 媒体名容错：设备媒体表里没有该名称时，尝试前缀/包含匹配，仍失败则用设备默认媒体。
            string mediaApplied = options.MediaName;
            try
            {
                validator.SetCanonicalMediaName(settings, options.MediaName);
            }
            catch (System.Exception mediaEx)
            {
                TraceLog("plot frame=" + frameIndex + " media fail name=[" + options.MediaName + "] err=" + mediaEx.Message);
                string matched = FindMediaName(config, options.MediaName);
                // 纸张为空或完全匹配不上时，落到设备默认媒体：优先 A4/A3，其次媒体表第一项。
                // 不设置有效纸张会让 Validate 直接抛 eInvalidInput，导致整批打印失败。
                if (string.IsNullOrEmpty(matched) && config != null)
                {
                    try
                    {
                        System.Collections.Specialized.StringCollection names = config.CanonicalMediaNames;
                        if (names != null && names.Count > 0)
                        {
                            foreach (string n in names)
                            {
                                if (string.IsNullOrEmpty(n) || n.IndexOf("user", StringComparison.OrdinalIgnoreCase) >= 0)
                                {
                                    continue;
                                }

                                if (n.IndexOf("A4", StringComparison.OrdinalIgnoreCase) >= 0 || n.IndexOf("A3", StringComparison.OrdinalIgnoreCase) >= 0)
                                {
                                    matched = n;
                                    break;
                                }
                            }

                            if (string.IsNullOrEmpty(matched))
                            {
                                matched = names[0];
                            }
                        }
                    }
                    catch
                    {
                    }
                }

                if (!string.IsNullOrEmpty(matched) && !string.Equals(matched, options.MediaName, StringComparison.OrdinalIgnoreCase))
                {
                    try
                    {
                        validator.SetCanonicalMediaName(settings, matched);
                        mediaApplied = matched;
                        TraceLog("plot frame=" + frameIndex + " media matched=[" + matched + "]");
                    }
                    catch
                    {
                        mediaApplied = null;
                    }
                }
                else
                {
                    mediaApplied = null;
                }
            }

            TraceLog("plot frame=" + frameIndex + " device=[" + options.DeviceName + "] media=["
                + (mediaApplied == null ? "(设备默认)" : mediaApplied) + "]");
            try { validator.SetPlotPaperUnits(settings, PlotPaperUnit.Millimeters); }
            catch (System.Exception ex) { TraceLog("plot frame=" + frameIndex + " SetPlotPaperUnits fail " + ex.Message); }
            try { validator.SetPlotRotation(settings, ResolveRotation(config, options, frameExtents)); }
            catch (System.Exception ex) { TraceLog("plot frame=" + frameIndex + " SetPlotRotation fail " + ex.Message); }

            if (options.FitToPaper)
            {
                try { validator.SetUseStandardScale(settings, true); validator.SetStdScaleType(settings, StdScaleType.ScaleToFit); }
                catch (System.Exception ex) { TraceLog("plot frame=" + frameIndex + " SetStdScale fail " + ex.Message); }
            }
            else
            {
                try { validator.SetUseStandardScale(settings, false); validator.SetCustomPrintScale(settings, new CustomScale(1D, options.ScaleDenominator)); }
                catch (System.Exception ex) { TraceLog("plot frame=" + frameIndex + " SetCustomScale fail " + ex.Message); }
            }

            PlotInfo plotInfo = new PlotInfo();
            plotInfo.Layout = layoutId;
            plotInfo.OverrideSettings = settings;
            PlotInfoValidator plotValidator = new PlotInfoValidator();
            // 宽容匹配：设备媒体表不完全一致时自动采用最近似媒体，避免 Validate 直接抛 eInvalidInput。
            plotValidator.MediaMatchingPolicy = MatchingPolicy.MatchEnabledTemporaryCustom;
            plotValidator.Validate(plotInfo);
            TraceLog("plot frame=" + frameIndex + " validate ok");
            return plotInfo;
        }

        /// <summary>
        /// 合并输出：所有图框按顺序写入同一个 PDF 文件（一次 BeginDocument + 多页 BeginPage），
        /// 不产生中间文件。逐页使用的 PlotInfo 独立构建，因此允许混排幅面。
        /// </summary>
        internal static void PlotMergedPdf(Document document, List<Extents3d> frames, BatchPlotOptions options)
        {
            Editor editor = document.Editor;
            string path = options.MergedPdfPath;
            if (string.IsNullOrEmpty(path))
            {
                editor.WriteMessage("\n未指定合并 PDF 的保存路径，已取消。\n");
                return;
            }

            List<PlotInfo> pages = new List<PlotInfo>();
            int skipped = 0;
            for (int i = 0; i < frames.Count; i++)
            {
                try
                {
                    pages.Add(BuildPlotInfo(document, frames[i], options, i + 1));
                }
                catch (System.Exception ex)
                {
                    skipped++;
                    TraceLog("merged page=" + (i + 1) + " skipped " + ex.GetType().Name + ": " + ex.Message
                        + " device=[" + options.DeviceName + "] media=[" + options.MediaName + "]");
                    editor.WriteMessage("\n第 " + (i + 1) + " 页配置校验失败，已跳过：" + ex.Message + "\n");
                }
            }

            if (pages.Count == 0)
            {
                editor.WriteMessage("\n所有图框都无法生成打印配置，合并 PDF 已取消。\n");
                return;
            }

            try
            {
                string dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                {
                    Directory.CreateDirectory(dir);
                }

                if (File.Exists(path))
                {
                    File.Delete(path);
                }

                using (PlotEngine engine = PlotFactory.CreatePublishEngine())
                {
                    using (PlotProgressDialog progress = new PlotProgressDialog(false, pages.Count, true))
                    {
                        progress.OnBeginPlot();
                        engine.BeginPlot(progress, null);
                        // isMultiPage=true：把后续所有 BeginPage 写入同一个文件
                        engine.BeginDocument(pages[0], document.Name, null, 1, true, path);
                        for (int i = 0; i < pages.Count; i++)
                        {
                            engine.BeginPage(new PlotPageInfo(), pages[i], i == pages.Count - 1, null);
                            engine.BeginGenerateGraphics(null);
                            engine.EndGenerateGraphics(null);
                            engine.EndPage(null);
                        }
                        engine.EndDocument(null);
                        engine.EndPlot(null);
                    }
                }
            }
            catch (System.Exception ex)
            {
                TraceLog("merged pdf FAILED " + ex.GetType().Name + ": " + ex.Message + " | " + ex.StackTrace);
                editor.WriteMessage("\n合并 PDF 失败：" + ex.Message + "\n");
                return;
            }

            long size = 0;
            try
            {
                if (File.Exists(path))
                {
                    size = new FileInfo(path).Length;
                }
            }
            catch
            {
            }
            editor.WriteMessage("\n合并 PDF 完成：共 " + pages.Count + " 页"
                + (skipped > 0 ? "（跳过 " + skipped + " 页）" : string.Empty)
                + "，文件 " + Math.Round(size / 1024.0, 1) + " KB\n" + path + "\n");
        }

        /// <summary>在设备媒体表中查找与期望名称最接近的媒体（前缀匹配优先，其次包含匹配）。</summary>
        private static string FindMediaName(PlotConfig config, string wanted)
        {
            if (config == null || string.IsNullOrEmpty(wanted))
            {
                return null;
            }

            try
            {
                System.Collections.Specialized.StringCollection names = config.CanonicalMediaNames;
                if (names == null || names.Count == 0)
                {
                    return null;
                }

                foreach (string name in names)
                {
                    if (!string.IsNullOrEmpty(name) && name.StartsWith(wanted, StringComparison.OrdinalIgnoreCase))
                    {
                        return name;
                    }
                }

                foreach (string name in names)
                {
                    if (!string.IsNullOrEmpty(name) && name.IndexOf(wanted, StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        return name;
                    }
                }
            }
            catch
            {
            }

            return null;
        }

        internal static string ResolveOutputDirectory(Document document, string configured)
        {
            if (!string.IsNullOrEmpty(configured))
            {
                try
                {
                    // 用户显式指定的目录：不存在则自动创建，确保输出到所选目录。
                    Directory.CreateDirectory(configured);
                    return configured;
                }
                catch
                {
                    // 创建失败时回退到图纸目录。
                }
            }

            string directory = Path.GetDirectoryName(document.Name);
            if (string.IsNullOrEmpty(directory))
            {
                directory = Environment.GetFolderPath(Environment.SpecialFolder.Desktop);
            }

            return directory;
        }

        internal static PlotRotation ResolveRotation(PlotConfig config, BatchPlotOptions options, Extents3d frameExtents)
        {
            if (!options.AutoRotate)
            {
                return PlotRotation.Degrees000;
            }

            double frameWidth = frameExtents.MaxPoint.X - frameExtents.MinPoint.X;
            double frameHeight = frameExtents.MaxPoint.Y - frameExtents.MinPoint.Y;
            if (frameWidth <= 0D || frameHeight <= 0D)
            {
                return PlotRotation.Degrees000;
            }

            try
            {
                MediaBounds bounds = config.GetMediaBounds(options.MediaName);
                Point2d paperSize = bounds.PageSize;
                double paperWidth = paperSize.X;
                double paperHeight = paperSize.Y;
                if (paperWidth <= 0D || paperHeight <= 0D)
                {
                    return PlotRotation.Degrees000;
                }

                bool frameIsWide = frameWidth > frameHeight;
                bool paperIsWide = paperWidth > paperHeight;
                if (frameIsWide != paperIsWide)
                {
                    return PlotRotation.Degrees090;
                }

                return PlotRotation.Degrees000;
            }
            catch
            {
                return PlotRotation.Degrees000;
            }
        }

        internal static ObjectId GetModelLayoutId(Database database)
        {
            using (Transaction transaction = database.TransactionManager.StartTransaction())
            {
                DBDictionary layoutDictionary = (DBDictionary)transaction.GetObject(database.LayoutDictionaryId, OpenMode.ForRead);
                foreach (DBDictionaryEntry entry in layoutDictionary)
                {
                    Layout layout = transaction.GetObject(entry.Value, OpenMode.ForRead) as Layout;
                    if (layout != null && layout.ModelType)
                    {
                        transaction.Commit();
                        return entry.Value;
                    }
                }

                transaction.Commit();
            }

            return database.CurrentSpaceId;
        }

        internal static void CreateLayoutForFrame(
            Document document,
            Transaction transaction,
            LayoutManager layoutManager,
            string layoutName,
            Extents3d frameExtents,
            string deviceName,
            string mediaName,
            bool fitToPaper,
            double scaleDenominator)
        {
            layoutManager.CreateLayout(layoutName);
            ObjectId layoutId = layoutManager.GetLayoutId(layoutName);
            Layout layout = (Layout)transaction.GetObject(layoutId, OpenMode.ForWrite);

            if (!string.IsNullOrEmpty(mediaName))
            {
                try
                {
                    PlotSettingsValidator validator = PlotSettingsValidator.Current;
                    validator.SetCanonicalMediaName(layout, mediaName);
                    validator.SetPlotPaperUnits(layout, PlotPaperUnit.Millimeters);
                }
                catch
                {
                    // 纸张设置失败时保留布局默认设置。
                }
            }

            try
            {
                PlotConfig config = string.IsNullOrEmpty(deviceName)
                    ? PlotConfigManager.SetCurrentConfig("")
                    : PlotConfigManager.SetCurrentConfig(deviceName);
                MediaBounds bounds = config.GetMediaBounds(mediaName);
                Point2d paperSize = bounds.PageSize;
                double paperWidth = paperSize.X;
                double paperHeight = paperSize.Y;
                double margin = Math.Min(paperWidth, paperHeight) * 0.04D;
                paperWidth -= margin * 2D;
                paperHeight -= margin * 2D;

                double frameWidth = frameExtents.MaxPoint.X - frameExtents.MinPoint.X;
                double frameHeight = frameExtents.MaxPoint.Y - frameExtents.MinPoint.Y;
                bool frameIsWide = frameWidth > frameHeight;
                bool paperIsWide = paperWidth > paperHeight;
                PlotSettingsValidator validator = PlotSettingsValidator.Current;
                if (frameIsWide != paperIsWide)
                {
                    validator.SetPlotRotation(layout, PlotRotation.Degrees090);
                    validator.SetPlotCentered(layout, true);
                }
                else
                {
                    validator.SetPlotRotation(layout, PlotRotation.Degrees000);
                    validator.SetPlotCentered(layout, true);
                }

                validator.SetPlotType(layout, PlotType.Layout);
            }
            catch
            {
                // 设备或纸张读取失败时保留布局默认设置。
            }

            ObjectId paperSpaceId = layout.BlockTableRecordId;
            BlockTableRecord paperSpace = (BlockTableRecord)transaction.GetObject(paperSpaceId, OpenMode.ForWrite);
            Viewport viewport = new Viewport();
            try
            {
                Point2d paperSize = layout.PlotPaperSize;
                viewport.Width = paperSize.X * 0.92D;
                viewport.Height = paperSize.Y * 0.92D;
            }
            catch
            {
                viewport.Width = 420D;
                viewport.Height = 297D;
            }

            viewport.CenterPoint = new Point3d(viewport.Width / 2D, viewport.Height / 2D, 0D);
            viewport.ViewDirection = Vector3d.ZAxis;
            viewport.ViewTarget = Point3d.Origin;

            double frameWidthModel = frameExtents.MaxPoint.X - frameExtents.MinPoint.X;
            double frameHeightModel = frameExtents.MaxPoint.Y - frameExtents.MinPoint.Y;
            double viewScale;
            if (fitToPaper || scaleDenominator <= 0D)
            {
                viewScale = Math.Min(viewport.Width / frameWidthModel, viewport.Height / frameHeightModel);
            }
            else
            {
                viewScale = 1D / scaleDenominator;
            }

            viewport.CustomScale = viewScale;
            viewport.ViewHeight = frameHeightModel / viewScale;
            double centerX = (frameExtents.MinPoint.X + frameExtents.MaxPoint.X) / 2D;
            double centerY = (frameExtents.MinPoint.Y + frameExtents.MaxPoint.Y) / 2D;
            viewport.ViewCenter = new Point2d(centerX, centerY);

            paperSpace.AppendEntity(viewport);
            transaction.AddNewlyCreatedDBObject(viewport, true);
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

    internal enum BatchPlotOutputMode
    {
        Printer,
        PdfFile,
        PltFile,
        /// <summary>全部图框按顺序输出到同一个多页 PDF（类似浩辰原生「多页文件」）。</summary>
        MergedPdf
    }

    /// <summary>批量打印参数（由设置对话框构建）。</summary>
    internal sealed class BatchPlotOptions
    {
        public string DeviceName = string.Empty;
        public string MediaName = string.Empty;
        public string FrameLayer = string.Empty;

        /// <summary>图框来源：false=按图层识别闭合矩形多段线（默认），true=按图块名识别块参照。</summary>
        public bool UseBlockFrames = false;

        /// <summary>图块名过滤：逗号分隔多个模式，支持 * ? 通配，留空不过滤（框选范围即图框）。</summary>
        public string BlockNames = string.Empty;
        public string OutputDirectory = string.Empty;

        /// <summary>保存位置预设：源文件路径 / 源文件路径\PDF / 自定义目录。</summary>
        public string DirectoryPreset = "源文件路径";

        /// <summary>文件序号起始编号（分次打印接续编号用）。</summary>
        public int StartNumber = 1;

        /// <summary>序号位数（1–4，不足补零，如 2 位 → 01、02…）。</summary>
        public int NumberDigits = 2;
        public string FileNamePrefix = "图框";
        public BatchPlotOutputMode OutputMode = BatchPlotOutputMode.Printer;
        public bool FitToPaper = true;
        public double ScaleDenominator = 100D;
        public bool AutoRotate = true;
        public bool CenterOnPaper = true;
        public int Copies = 1;

        /// <summary>合并 PDF 时的目标文件路径（由 SaveFileDialog 选择）。</summary>
        public string MergedPdfPath = string.Empty;

        /// <summary>按保存位置预设与起始编号生成输出文件名：前缀（默认图纸名）-序号.扩展名，自动避免重名。</summary>
        public string ResolveOutputFileName(Document document, int frameIndex, string extension)
        {
            string directory = ResolveDirectoryByPreset(document);
            string fileName = FileNamePrefix;
            if (string.IsNullOrEmpty(fileName))
            {
                fileName = Path.GetFileNameWithoutExtension(document.Name);
            }

            fileName = CleanFileName(fileName);
            int digits = NumberDigits < 1 ? 2 : Math.Min(4, NumberDigits);
            int sequence = StartNumber + frameIndex - 1;
            if (sequence < 1)
            {
                sequence = frameIndex;
            }

            string sequenceText = sequence.ToString(new string('0', digits));
            string candidate = Path.Combine(directory, fileName + "-" + sequenceText + extension);
            int retry = 1;
            while (File.Exists(candidate))
            {
                candidate = Path.Combine(directory, fileName + "-" + sequenceText + "-" + retry.ToString("0") + extension);
                retry++;
            }

            return candidate;
        }

        /// <summary>按预设解析输出目录：源文件路径 / 源文件路径\PDF / 自定义目录（留空回退源目录）。</summary>
        public string ResolveDirectoryByPreset(Document document)
        {
            string docDir = string.Empty;
            try
            {
                docDir = Path.GetDirectoryName(document.Name);
            }
            catch
            {
            }

            if (DirectoryPreset == "源文件路径\\PDF")
            {
                return string.IsNullOrEmpty(docDir) ? "PDF" : Path.Combine(docDir, "PDF");
            }

            if (DirectoryPreset == "自定义目录")
            {
                return BatchPlotCommands.ResolveOutputDirectory(document, OutputDirectory);
            }

            // 源文件路径（默认）
            return string.IsNullOrEmpty(docDir)
                ? BatchPlotCommands.ResolveOutputDirectory(document, OutputDirectory)
                : docDir;
        }

        internal static string CleanFileName(string name)
        {
            if (string.IsNullOrEmpty(name))
            {
                return "输出";
            }

            char[] invalid = Path.GetInvalidFileNameChars();
            foreach (char c in invalid)
            {
                name = name.Replace(c, '_');
            }

            return name.Trim();
        }
    }
}
