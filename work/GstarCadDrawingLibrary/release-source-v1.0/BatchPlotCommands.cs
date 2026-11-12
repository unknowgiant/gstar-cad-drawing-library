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
    /// <summary>批量打印：按图框批量输出到打印机或 PLT 文件，并支持批量生成布局。</summary>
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

                ObjectId[] frameIds = SelectFrames(document, options.FrameLayer);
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

                int success = 0;
                int failed = 0;
                foreach (Extents3d extents in frames)
                {
                    try
                    {
                        PlotFrame(document, extents, options);
                        success++;
                    }
                    catch (System.Exception ex)
                    {
                        failed++;
                        editor.WriteMessage("\n打印失败：" + ex.Message + "\n");
                    }
                }

                editor.WriteMessage(
                    "\n批量打印完成：共 " + frames.Count + " 个图框，成功 "
                    + success + "，失败 " + failed + "。\n");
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

                try
                {
                    PlotFrame(document, extents, options);
                    editor.WriteMessage("\n单图框打印完成。\n");
                }
                catch (System.Exception ex)
                {
                    editor.WriteMessage("\n打印失败：" + ex.Message + "\n");
                }
            });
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
                }

                ObjectId[] frameIds = SelectFrames(document, frameLayer);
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

        internal static ObjectId[] SelectFrames(Document document, string frameLayer)
        {
            Editor editor = document.Editor;
            PromptSelectionOptions options = new PromptSelectionOptions();
            options.MessageForAdding = "\n选择打印图框（闭合矩形多段线），可框选或逐个选择：";
            options.MessageForRemoval = "\n移除图框：";
            options.RejectObjectsFromNonCurrentSpace = true;
            options.RejectObjectsOnLockedLayers = true;
            options.SingleOnly = false;

            bool hasFilter = !string.IsNullOrEmpty(frameLayer);
            TypedValue[] values = hasFilter
                ? new TypedValue[]
                {
                    new TypedValue((int)DxfCode.Start, "LWPOLYLINE,POLYLINE"),
                    new TypedValue((int)DxfCode.LayerName, frameLayer)
                }
                : new TypedValue[]
                {
                    new TypedValue((int)DxfCode.Start, "LWPOLYLINE,POLYLINE")
                };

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

        internal static void PlotFrame(Document document, Extents3d frameExtents, BatchPlotOptions options)
        {
            Database database = document.Database;
            ObjectId layoutId = GetModelLayoutId(database);

            PlotConfig config = PlotConfigManager.SetCurrentConfig(options.DeviceName);
            PlotSettings settings = new PlotSettings(true);
            PlotSettingsValidator validator = PlotSettingsValidator.Current;
            validator.SetPlotType(settings, PlotType.Window);
            Extents2d window = new Extents2d(
                frameExtents.MinPoint.X, frameExtents.MinPoint.Y,
                frameExtents.MaxPoint.X, frameExtents.MaxPoint.Y);
            validator.SetPlotWindowArea(settings, window);
            validator.SetPlotCentered(settings, options.CenterOnPaper);
            validator.SetCanonicalMediaName(settings, options.MediaName);
            validator.SetPlotPaperUnits(settings, PlotPaperUnit.Millimeters);
            validator.SetPlotRotation(settings, ResolveRotation(config, options, frameExtents));

            if (options.FitToPaper)
            {
                validator.SetUseStandardScale(settings, true);
                validator.SetStdScaleType(settings, StdScaleType.ScaleToFit);
            }
            else
            {
                validator.SetUseStandardScale(settings, false);
                validator.SetCustomPrintScale(settings, new CustomScale(1D, options.ScaleDenominator));
            }

            PlotInfo plotInfo = new PlotInfo();
            plotInfo.Layout = layoutId;
            plotInfo.OverrideSettings = settings;
            PlotInfoValidator plotValidator = new PlotInfoValidator();
            plotValidator.MediaMatchingPolicy = MatchingPolicy.MatchEnabled;
            plotValidator.Validate(plotInfo);

            string outputFileName = null;
            if (options.OutputMode == BatchPlotOutputMode.PltFile)
            {
                outputFileName = options.ResolveOutputFileName(document);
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
                        options.OutputMode == BatchPlotOutputMode.PltFile,
                        outputFileName);
                    engine.BeginPage(new PlotPageInfo(), null, true, null);
                    engine.BeginGenerateGraphics(null);
                    engine.EndGenerateGraphics(null);
                    engine.EndPage(null);
                    engine.EndDocument(null);
                    engine.EndPlot(null);
                }
            }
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
        PltFile
    }

    /// <summary>批量打印参数（由设置对话框构建）。</summary>
    internal sealed class BatchPlotOptions
    {
        public string DeviceName = string.Empty;
        public string MediaName = string.Empty;
        public string FrameLayer = string.Empty;
        public string OutputDirectory = string.Empty;
        public string FileNamePrefix = "图框";
        public BatchPlotOutputMode OutputMode = BatchPlotOutputMode.Printer;
        public bool FitToPaper = true;
        public double ScaleDenominator = 100D;
        public bool AutoRotate = true;
        public bool CenterOnPaper = true;
        public int Copies = 1;

        public string ResolveOutputFileName(Document document)
        {
            string directory = OutputDirectory;
            if (string.IsNullOrEmpty(directory) || !Directory.Exists(directory))
            {
                directory = Path.GetDirectoryName(document.Name);
                if (string.IsNullOrEmpty(directory))
                {
                    directory = Environment.GetFolderPath(Environment.SpecialFolder.Desktop);
                }
            }

            string extension = ".plt";
            string fileName = FileNamePrefix;
            if (string.IsNullOrEmpty(fileName))
            {
                fileName = Path.GetFileNameWithoutExtension(document.Name);
            }

            int sequence = 1;
            string candidate = Path.Combine(directory, fileName + extension);
            while (File.Exists(candidate))
            {
                candidate = Path.Combine(directory, fileName + "-" + sequence.ToString("00") + extension);
                sequence++;
            }

            return candidate;
        }
    }
}
