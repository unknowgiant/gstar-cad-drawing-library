using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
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
    /// 图纸合并（DLMERGE，v2.5）：把多个 DWG 文件合并为一个新图纸文件。
    /// 对齐与占位基准＝每张图纸中识别到的【图框】（面积最大的闭合矩形多段线，可选按图层过滤）
    /// 的包围盒：左对齐＝图框左边缘，从上到下＝图框顶边；找不到图框时回退内容包围盒并在明细中提示。
    /// 默认每行 1 个图纸（纵向单列）；每行数量可调（行内从左到右，水平间隔生效）。
    /// 间隔单位＝图形单位。流程：选图纸 → 设置 → 弹保存窗口 → 合并到内存库 → 另存新 DWG。
    /// </summary>
    public sealed class MergeDrawingCommands
    {
        private static readonly Regex InvalidBlockNameCharacters = new Regex(
            "[<>/\\\\\":;?*|,=`]",
            RegexOptions.Compiled);

        [CommandMethod("DLMERGE", CommandFlags.Session)]
        public void MergeDrawings()
        {
            Document document = GcadApplication.DocumentManager.MdiActiveDocument;
            if (document == null)
            {
                return;
            }

            try
            {
                List<string> files;
                int columns;
                double gapX;
                double gapY;
                string frameLayer;
                bool explode;
                bool labelDrawings;
                bool openAfter;
                using (MergeDrawingsDialog dialog = new MergeDrawingsDialog())
                {
                    if (dialog.ShowDialog() != DialogResult.OK)
                    {
                        return;
                    }
                    files = dialog.Files;
                    columns = dialog.ColumnsPerRow;
                    gapX = dialog.GapX;
                    gapY = dialog.GapY;
                    frameLayer = dialog.FrameLayer;
                    explode = dialog.ExplodeAfterInsert;
                    labelDrawings = dialog.LabelDrawings;
                    openAfter = dialog.OpenAfterMerge;
                }

                Editor editor = document.Editor;
                if (files == null || files.Count == 0)
                {
                    editor.WriteMessage("\n未选择任何图纸文件。\n");
                    return;
                }

                string savePath;
                using (SaveFileDialog dialog = new SaveFileDialog())
                {
                    dialog.Title = "保存合并后的图纸（位置与文件名）";
                    dialog.Filter = "DWG 图纸|*.dwg";
                    dialog.FileName = "合并图纸.dwg";
                    dialog.OverwritePrompt = true;
                    try
                    {
                        string directory = Path.GetDirectoryName(files[0]);
                        if (!string.IsNullOrEmpty(directory) && Directory.Exists(directory))
                        {
                            dialog.InitialDirectory = directory;
                        }
                    }
                    catch
                    {
                    }

                    if (dialog.ShowDialog() != DialogResult.OK)
                    {
                        return;
                    }
                    savePath = dialog.FileName;
                }

                List<string> errors = new List<string>();
                int merged = MergeCore(files, columns, gapX, gapY, frameLayer, explode, labelDrawings, savePath, errors);

                editor.WriteMessage("\n图纸合并完成：成功 " + merged + " / " + files.Count + " 个，已保存到：\n  " + savePath + "\n");
                if (errors != null && errors.Count > 0)
                {
                    editor.WriteMessage("失败明细：");
                    foreach (string error in errors)
                    {
                        editor.WriteMessage("\n  " + error);
                    }
                    editor.WriteMessage("\n");
                }

                if (openAfter && merged > 0 && File.Exists(savePath))
                {
                    try
                    {
                        GcadApplication.DocumentManager.Open(savePath, false);
                    }
                    catch (System.Exception ex)
                    {
                        editor.WriteMessage("\n自动打开新图纸失败，请手动打开：" + ex.Message + "\n");
                    }
                }
            }
            catch (System.Exception ex)
            {
                if (document.Editor != null)
                {
                    document.Editor.WriteMessage("\n操作失败：" + ex.Message + "\n");
                }
            }
        }

        /// <summary>
        /// 合并核心：把多个 DWG 按每行 columns 个（默认 1=纵向单列）合并进新建内存数据库并另存。
        /// 对齐与占位以每张图纸的图框包围盒为基准（面积最大的闭合矩形多段线，可选图层过滤；
        /// 找不到时回退内容包围盒）：行内容左对齐＝图框左边缘，从上到下＝图框顶边。
        /// 间隔单位＝图形单位。labelDrawings＝在每站图框左侧标注图纸名称。返回成功数，失败与提示写入 errors。
        /// </summary>
        public static int MergeCore(
            IList<string> files,
            int columns,
            double gapX,
            double gapY,
            string frameLayer,
            bool explode,
            bool labelDrawings,
            string savePath,
            IList<string> errors)
        {
            if (columns < 1)
            {
                columns = 1;
            }

            Database target = new Database(true, true);
            List<BlockPlacement> placements = new List<BlockPlacement>();
            int merged = 0;
            int isolatedLayers = 0;

            try
            {
                double rowTop = 0;
                double cursorX = 0;
                double rowHeight = 0;
                int column = 0;
                foreach (string file in files)
                {
                    string fileName = Path.GetFileName(file);
                    if (string.IsNullOrWhiteSpace(file) || !File.Exists(file))
                    {
                        if (errors != null)
                        {
                            errors.Add((string.IsNullOrEmpty(fileName) ? file : fileName) + "：文件不存在。");
                        }
                        continue;
                    }

                    try
                    {
                        Point3d baseMin;
                        Point3d baseMax;
                        using (Database sourceDatabase = new Database(false, true))
                        {
                            sourceDatabase.ReadDwgFile(
                                file,
                                FileOpenMode.OpenForReadAndAllShare,
                                true,
                                string.Empty);

                            bool frameFound;
                            FindFrameOrContentExtent(sourceDatabase, frameLayer, out baseMin, out baseMax, out frameFound);
                            if (!frameFound && errors != null)
                            {
                                errors.Add("提示：" + fileName + " 未找到图框（闭合矩形多段线），已按内容范围对齐。");
                            }

                            string blockName = MakeUniqueBlockName(target, Path.GetFileNameWithoutExtension(file));

                            // v2.6：同名图层定义冲突时按站隔离，避免后合并的站被先到者改色。
                            isolatedLayers += IsolateConflictingLayers(target, sourceDatabase, blockName);

                            ObjectId definitionId = target.Insert(blockName, sourceDatabase, false);

                            // 以基准包围盒（图框）为锚：左对齐＝基准左边缘落在行起点，从上到下＝基准顶边落在 rowTop。
                            Point3d position = new Point3d(cursorX - baseMin.X, rowTop - baseMax.Y, 0);
                            placements.Add(new BlockPlacement(definitionId, position, fileName, baseMin, baseMax));
                            merged++;
                        }

                        rowHeight = Math.Max(rowHeight, baseMax.Y - baseMin.Y);
                        column++;
                        if (column >= columns)
                        {
                            column = 0;
                            rowTop -= rowHeight + gapY;
                            rowHeight = 0;
                            cursorX = 0;
                        }
                        else
                        {
                            cursorX += (baseMax.X - baseMin.X) + gapX;
                        }
                    }
                    catch (System.Exception ex)
                    {
                        if (errors != null)
                        {
                            errors.Add(fileName + "：" + ex.Message);
                        }
                    }
                }

                ObjectId labelLayerId = ObjectId.Null;
                if (labelDrawings)
                {
                    labelLayerId = EnsureLabelLayer(target);
                }

                using (Transaction transaction = target.TransactionManager.StartTransaction())
                {
                    BlockTable blockTable = (BlockTable)transaction.GetObject(target.BlockTableId, OpenMode.ForRead);
                    BlockTableRecord modelSpace = (BlockTableRecord)transaction.GetObject(
                        blockTable[BlockTableRecord.ModelSpace],
                        OpenMode.ForWrite);

                    foreach (BlockPlacement placement in placements)
                    {
                        BlockReference reference = new BlockReference(placement.Position, placement.DefinitionId);
                        modelSpace.AppendEntity(reference);
                        transaction.AddNewlyCreatedDBObject(reference, true);

                        if (labelDrawings && !labelLayerId.IsNull)
                        {
                            DBText label = CreateStationLabel(placement, labelLayerId);
                            modelSpace.AppendEntity(label);
                            transaction.AddNewlyCreatedDBObject(label, true);
                        }
                    }

                    transaction.Commit();
                }

                // v2.7.1：勾选“合并后炸开”时递归打散全部块（含嵌套块），而不是只炸一层。
                if (explode)
                {
                    int explodedBlocks = BatchExplodeCommands.ExplodeAllBlockReferences(target);
                    if (errors != null && explodedBlocks > 0)
                    {
                        errors.Add("提示：合并后已打散 " + explodedBlocks + " 个块（嵌套块全部展开）。");
                    }
                }

                target.SaveAs(savePath, DwgVersion.Current);

                if (isolatedLayers > 0 && errors != null)
                {
                    errors.Add("提示：有 " + isolatedLayers + " 个图层在所选图纸中同名但定义不同，已按站隔离（图层名形如「站名$原图层名」），各站颜色/线型保持原样。");
                }
            }
            finally
            {
                target.Dispose();
            }

            return merged;
        }

        /// <summary>
        /// 图层定义隔离（v2.6）：合并时若源图与目标库存在同名图层，但颜色/线型/线宽/打印属性不一致，
        /// 则在源库内把该图层改名为「站名前缀$原图层名」，再克隆进目标库。
        /// 这样每个站都保留原图的图层定义，不会因为后合并而互相改色（0 层与 Defpoints 不动）。
        /// 返回被隔离的图层数。
        /// </summary>
        private static int IsolateConflictingLayers(Database target, Database sourceDatabase, string prefix)
        {
            Dictionary<string, string> targetSignatures =
                new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            using (Transaction targetTransaction = target.TransactionManager.StartTransaction())
            {
                LayerTable targetLayers = (LayerTable)targetTransaction.GetObject(target.LayerTableId, OpenMode.ForRead);
                foreach (ObjectId objectId in targetLayers)
                {
                    LayerTableRecord record = targetTransaction.GetObject(objectId, OpenMode.ForRead, false) as LayerTableRecord;
                    if (record == null)
                    {
                        continue;
                    }
                    targetSignatures[record.Name] = DescribeLayer(record, targetTransaction);
                }
                targetTransaction.Commit();
            }

            if (targetSignatures.Count == 0)
            {
                return 0;
            }

            int isolated = 0;
            using (Transaction sourceTransaction = sourceDatabase.TransactionManager.StartTransaction())
            {
                LayerTable sourceLayers = (LayerTable)sourceTransaction.GetObject(sourceDatabase.LayerTableId, OpenMode.ForWrite);

                List<ObjectId> conflicts = new List<ObjectId>();
                foreach (ObjectId objectId in sourceLayers)
                {
                    LayerTableRecord record = sourceTransaction.GetObject(objectId, OpenMode.ForRead, false) as LayerTableRecord;
                    if (record == null || IsReservedLayerName(record.Name))
                    {
                        continue;
                    }

                    string targetSignature;
                    if (!targetSignatures.TryGetValue(record.Name, out targetSignature))
                    {
                        continue;
                    }

                    if (string.Equals(targetSignature, DescribeLayer(record, sourceTransaction), StringComparison.Ordinal))
                    {
                        continue;
                    }

                    conflicts.Add(objectId);
                }

                foreach (ObjectId objectId in conflicts)
                {
                    LayerTableRecord record = sourceTransaction.GetObject(objectId, OpenMode.ForWrite, false) as LayerTableRecord;
                    if (record == null)
                    {
                        continue;
                    }

                    string baseName = SanitizeLayerName(prefix + "$" + record.Name);
                    string uniqueName = baseName;
                    int suffix = 2;
                    while (sourceLayers.Has(uniqueName))
                    {
                        uniqueName = baseName + "_" + suffix.ToString(CultureInfo.InvariantCulture);
                        suffix++;
                    }

                    try
                    {
                        record.Name = uniqueName;
                        isolated++;
                    }
                    catch
                    {
                        // 单个图层改名失败时保持原样，不影响其余图纸合并。
                    }
                }

                sourceTransaction.Commit();
            }

            return isolated;
        }

        /// <summary>
        /// 生成图层定义签名，用于判断同名图层是否一致（颜色方式/色号/真彩色/线宽/可打印/线型）。
        /// </summary>
        private static string DescribeLayer(LayerTableRecord layer, Transaction transaction)
        {
            string linetypeName = string.Empty;
            try
            {
                if (!layer.LinetypeObjectId.IsNull)
                {
                    LinetypeTableRecord linetype =
                        transaction.GetObject(layer.LinetypeObjectId, OpenMode.ForRead, false) as LinetypeTableRecord;
                    if (linetype != null)
                    {
                        linetypeName = linetype.Name;
                    }
                }
            }
            catch
            {
            }

            Gssoft.Gscad.Colors.Color color = layer.Color;
            return string.Format(
                CultureInfo.InvariantCulture,
                "{0}|{1}|{2}|{3}|{4}",
                color.ColorMethod,
                color.ColorIndex,
                (int)layer.LineWeight,
                layer.IsPlottable ? 1 : 0,
                linetypeName.ToUpperInvariant());
        }

        /// <summary>
        /// 0 层与 Defpoints 不能改名（CAD 保留层），冲突时保持原样。
        /// </summary>
        private static bool IsReservedLayerName(string name)
        {
            return string.Equals(name, "0", StringComparison.OrdinalIgnoreCase)
                || string.Equals(name, "Defpoints", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// 清理图层名中的非法字符并限长，避免改名抛异常。
        /// </summary>
        private static string SanitizeLayerName(string name)
        {
            if (string.IsNullOrEmpty(name))
            {
                return "Layer";
            }

            string cleaned = InvalidBlockNameCharacters.Replace(name, "_");
            if (cleaned.Length > 200)
            {
                cleaned = cleaned.Substring(0, 200);
            }
            return cleaned;
        }

        /// <summary>标注图纸名称所用图层名（颜色白色，独立图层便于统一开关/修改）。</summary>
        private const string LabelLayerName = "站名标注";

        /// <summary>
        /// 确保标注图层存在（白色、独立图层），返回图层 ObjectId（未找到时为 ObjectId.Null）。
        /// 必须在主事务之外调用，避免嵌套事务。
        /// </summary>
        private static ObjectId EnsureLabelLayer(Database database)
        {
            ObjectId layerId = ObjectId.Null;
            using (Transaction transaction = database.TransactionManager.StartTransaction())
            {
                LayerTable layerTable = (LayerTable)transaction.GetObject(database.LayerTableId, OpenMode.ForRead);
                if (layerTable.Has(LabelLayerName))
                {
                    layerId = layerTable[LabelLayerName];
                }
                else
                {
                    LayerTableRecord record = new LayerTableRecord();
                    record.Name = LabelLayerName;
                    record.Color = Gssoft.Gscad.Colors.Color.FromColorIndex(
                        Gssoft.Gscad.Colors.ColorMethod.ByAci, 7);
                    layerTable.UpgradeOpen();
                    layerId = layerTable.Add(record);
                    transaction.AddNewlyCreatedDBObject(record, true);
                }

                transaction.Commit();
            }

            return layerId;
        }

        /// <summary>
        /// 生成站名标注文字：横排放在该站图框左侧（距离＝2 倍字高，与截图效果一致），
        /// 垂直居中于图框；字高＝图框高度 / 10（限 15～300 图形单位）。
        /// 图层用 LayerId 直接赋值（未入库实体不能用字符串图层）。
        /// </summary>
        private static DBText CreateStationLabel(BlockPlacement placement, ObjectId labelLayerId)
        {
            double height = (placement.BaseMax.Y - placement.BaseMin.Y) / 10D;
            if (height < 15D)
            {
                height = 15D;
            }

            if (height > 300D)
            {
                height = 300D;
            }

            double frameLeft = placement.Position.X + placement.BaseMin.X;
            double frameCenterY = placement.Position.Y + (placement.BaseMin.Y + placement.BaseMax.Y) / 2D;

            DBText text = new DBText();
            text.Position = new Point3d(frameLeft - height * 2D, frameCenterY - height / 2D, 0);
            text.Height = height;
            string label = Path.GetFileNameWithoutExtension(placement.FileName);
            if (label.EndsWith("-图纸", StringComparison.Ordinal))
            {
                label = label.Substring(0, label.Length - 3);
            }
            text.TextString = label;
            if (!labelLayerId.IsNull)
            {
                text.LayerId = labelLayerId;
            }

            return text;
        }

        /// <summary>
        /// 定位基准：优先找图框（闭合矩形多段线，可选图层过滤，取面积最大者），
        /// 找不到时回退为模型空间全部内容的包围盒。
        /// </summary>
        private static void FindFrameOrContentExtent(
            Database sourceDatabase,
            string frameLayer,
            out Point3d minPoint,
            out Point3d maxPoint,
            out bool frameFound)
        {
            frameFound = false;
            minPoint = new Point3d(0, 0, 0);
            maxPoint = new Point3d(0, 0, 0);

            // 1) 找图框
            double bestArea = 0;
            Extents3d bestFrame = new Extents3d();
            bool hasLayer = !string.IsNullOrWhiteSpace(frameLayer);
            double minSize = 100D;
            bool hasAnyFrame = false;

            using (Transaction transaction = sourceDatabase.TransactionManager.StartTransaction())
            {
                BlockTable blockTable = (BlockTable)transaction.GetObject(sourceDatabase.BlockTableId, OpenMode.ForRead);
                if (blockTable.Has(BlockTableRecord.ModelSpace))
                {
                    BlockTableRecord modelSpace = (BlockTableRecord)transaction.GetObject(
                        blockTable[BlockTableRecord.ModelSpace], OpenMode.ForRead);
                    foreach (ObjectId objectId in modelSpace)
                    {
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

                        if (hasLayer && !string.Equals(polyline.Layer, frameLayer, StringComparison.OrdinalIgnoreCase))
                        {
                            continue;
                        }

                        Extents3d extents;
                        if (!BatchPlotCommands.TryGetEntityExtents(polyline, out extents))
                        {
                            continue;
                        }

                        double width = extents.MaxPoint.X - extents.MinPoint.X;
                        double height = extents.MaxPoint.Y - extents.MinPoint.Y;
                        if (width < minSize || height < minSize)
                        {
                            continue;
                        }

                        double area = width * height;
                        if (!hasAnyFrame || area > bestArea)
                        {
                            bestArea = area;
                            bestFrame = extents;
                            hasAnyFrame = true;
                        }
                    }
                }
                transaction.Commit();
            }

            if (hasAnyFrame)
            {
                frameFound = true;
                minPoint = bestFrame.MinPoint;
                maxPoint = bestFrame.MaxPoint;
                return;
            }

            // 2) 回退：内容包围盒
            ComputeModelExtents(sourceDatabase, out minPoint, out maxPoint);
        }

        private static void ComputeModelExtents(Database sourceDatabase, out Point3d minPoint, out Point3d maxPoint)
        {
            minPoint = new Point3d(0, 0, 0);
            maxPoint = new Point3d(0, 0, 0);
            bool valid = false;
            using (Transaction transaction = sourceDatabase.TransactionManager.StartTransaction())
            {
                BlockTable blockTable = (BlockTable)transaction.GetObject(
                    sourceDatabase.BlockTableId,
                    OpenMode.ForRead);
                if (blockTable.Has(BlockTableRecord.ModelSpace))
                {
                    BlockTableRecord modelSpace = (BlockTableRecord)transaction.GetObject(
                        blockTable[BlockTableRecord.ModelSpace],
                        OpenMode.ForRead);
                    foreach (ObjectId objectId in modelSpace)
                    {
                        Entity entity = transaction.GetObject(objectId, OpenMode.ForRead, false) as Entity;
                        if (entity == null)
                        {
                            continue;
                        }

                        try
                        {
                            Extents3d extents = entity.GeometricExtents;
                            if (!valid)
                            {
                                minPoint = extents.MinPoint;
                                maxPoint = extents.MaxPoint;
                                valid = true;
                            }
                            else
                            {
                                minPoint = new Point3d(
                                    Math.Min(minPoint.X, extents.MinPoint.X),
                                    Math.Min(minPoint.Y, extents.MinPoint.Y),
                                    Math.Min(minPoint.Z, extents.MinPoint.Z));
                                maxPoint = new Point3d(
                                    Math.Max(maxPoint.X, extents.MaxPoint.X),
                                    Math.Max(maxPoint.Y, extents.MaxPoint.Y),
                                    Math.Max(maxPoint.Z, extents.MaxPoint.Z));
                            }
                        }
                        catch
                        {
                            // 个别实体无法提供范围时跳过。
                        }
                    }
                }

                transaction.Commit();
            }
        }

        private static string MakeUniqueBlockName(Database database, string fileName)
        {
            string baseName = InvalidBlockNameCharacters.Replace((fileName ?? string.Empty).Trim(), "_");
            if (string.IsNullOrWhiteSpace(baseName))
            {
                baseName = "合并图纸";
            }

            string candidate = baseName;
            int suffix = 1;
            while (BlockExists(database, candidate))
            {
                suffix++;
                candidate = baseName + "-" + suffix.ToString(CultureInfo.InvariantCulture);
            }

            return candidate;
        }

        private static bool BlockExists(Database database, string name)
        {
            using (Transaction transaction = database.TransactionManager.StartTransaction())
            {
                BlockTable blockTable = (BlockTable)transaction.GetObject(
                    database.BlockTableId,
                    OpenMode.ForRead);
                bool exists = blockTable.Has(name);
                transaction.Commit();
                return exists;
            }
        }

        private sealed class BlockPlacement
        {
            private readonly ObjectId definitionId;
            private readonly Point3d position;
            private readonly string fileName;
            private readonly Point3d baseMin;
            private readonly Point3d baseMax;

            public BlockPlacement(ObjectId definitionId, Point3d position, string fileName, Point3d baseMin, Point3d baseMax)
            {
                this.definitionId = definitionId;
                this.position = position;
                this.fileName = fileName;
                this.baseMin = baseMin;
                this.baseMax = baseMax;
            }

            public ObjectId DefinitionId
            {
                get { return definitionId; }
            }

            public Point3d Position
            {
                get { return position; }
            }

            public string FileName
            {
                get { return fileName; }
            }

            public Point3d BaseMin
            {
                get { return baseMin; }
            }

            public Point3d BaseMax
            {
                get { return baseMax; }
            }
        }
    }

    /// <summary>DLMERGE 图纸合并对话框。</summary>
    internal sealed class MergeDrawingsDialog : Form
    {
        private readonly ListView fileList;
        private readonly NumericUpDown columnsBox;
        private readonly TextBox gapXBox;
        private readonly TextBox gapYBox;
        private readonly TextBox frameLayerBox;
        private readonly CheckBox explodeBox;
        private readonly CheckBox labelBox;
        private readonly CheckBox openAfterBox;
        private readonly Label statusLabel;

        public MergeDrawingsDialog()
        {
            Text = "图纸合并（多个 DWG 合并为一个新文件）";
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MinimizeBox = false;
            MaximizeBox = false;
            ShowInTaskbar = false;
            ClientSize = new Size(640, 516);
            Font = new System.Drawing.Font("Microsoft YaHei UI", 9F);

            Label listLabel = new Label();
            listLabel.Text = "要合并的图纸（按列表顺序从上到下排列，图框左对齐）：";
            listLabel.Location = new Point(14, 12);
            listLabel.AutoSize = true;

            fileList = new ListView();
            fileList.View = View.Details;
            fileList.FullRowSelect = true;
            fileList.MultiSelect = true;
            fileList.ShowItemToolTips = true;
            fileList.Location = new Point(14, 34);
            fileList.Size = new Size(612, 210);
            fileList.Columns.Add("图纸文件", 480);
            fileList.Columns.Add("大小", 110);

            Button addButton = new Button();
            addButton.Text = "添加图纸...";
            addButton.Location = new Point(14, 252);
            addButton.Size = new Size(92, 28);
            addButton.Click += OnAddFiles;

            Button removeButton = new Button();
            removeButton.Text = "移除所选";
            removeButton.Location = new Point(114, 252);
            removeButton.Size = new Size(92, 28);
            removeButton.Click += OnRemoveSelected;

            Button clearButton = new Button();
            clearButton.Text = "清空列表";
            clearButton.Location = new Point(214, 252);
            clearButton.Size = new Size(92, 28);
            clearButton.Click += OnClearList;

            Button upButton = new Button();
            upButton.Text = "上移";
            upButton.Location = new Point(314, 252);
            upButton.Size = new Size(92, 28);
            upButton.Click += OnMoveUp;

            Button downButton = new Button();
            downButton.Text = "下移";
            downButton.Location = new Point(414, 252);
            downButton.Size = new Size(92, 28);
            downButton.Click += OnMoveDown;

            Label columnsLabel = new Label();
            columnsLabel.Text = "每行数量：";
            columnsLabel.Location = new Point(14, 292);
            columnsLabel.AutoSize = true;

            columnsBox = new NumericUpDown();
            columnsBox.Minimum = 1;
            columnsBox.Maximum = 99;
            columnsBox.Value = 1;
            columnsBox.Location = new Point(86, 290);
            columnsBox.Size = new Size(52, 23);

            Label gapXLabel = new Label();
            gapXLabel.Text = "水平间隔：";
            gapXLabel.Location = new Point(160, 292);
            gapXLabel.AutoSize = true;

            gapXBox = new TextBox();
            gapXBox.Text = "0";
            gapXBox.Location = new Point(228, 290);
            gapXBox.Size = new Size(66, 23);

            Label gapYLabel = new Label();
            gapYLabel.Text = "垂直间隔：";
            gapYLabel.Location = new Point(314, 292);
            gapYLabel.AutoSize = true;

            gapYBox = new TextBox();
            gapYBox.Text = "0";
            gapYBox.Location = new Point(382, 290);
            gapYBox.Size = new Size(66, 23);

            Label unitLabel = new Label();
            unitLabel.Text = "间隔单位＝图形单位（与图纸绘制单位一致，毫米制图纸下 100＝100毫米）；对齐以每张图的图框顶点为基准。";
            unitLabel.ForeColor = Color.Gray;
            unitLabel.Location = new Point(14, 328);
            unitLabel.AutoSize = true;

            Label frameLayerLabel = new Label();
            frameLayerLabel.Text = "图框图层：";
            frameLayerLabel.Location = new Point(14, 354);
            frameLayerLabel.AutoSize = true;

            frameLayerBox = new TextBox();
            frameLayerBox.Location = new Point(86, 352);
            frameLayerBox.Size = new Size(180, 23);

            Label frameLayerTip = new Label();
            frameLayerTip.Text = "（可选，留空＝自动识别最大闭合矩形；不准时填图层名）";
            frameLayerTip.ForeColor = Color.Gray;
            frameLayerTip.Location = new Point(274, 354);
            frameLayerTip.AutoSize = true;

            explodeBox = new CheckBox();
            explodeBox.Text = "合并后打散为散件（递归炸开所有块，含嵌套块）";
            explodeBox.Checked = false;
            explodeBox.Location = new Point(14, 380);
            explodeBox.Size = new Size(420, 22);

            labelBox = new CheckBox();
            labelBox.Text = "在每张图纸左侧标注图纸名称（独立图层「站名标注」，便于查找和修改）";
            labelBox.Checked = true;
            labelBox.Location = new Point(14, 404);
            labelBox.Size = new Size(520, 22);

            openAfterBox = new CheckBox();
            openAfterBox.Text = "合并完成后自动打开新图纸";
            openAfterBox.Checked = true;
            openAfterBox.Location = new Point(14, 428);
            openAfterBox.Size = new Size(420, 22);

            statusLabel = new Label();
            statusLabel.Text = "提示：点击“开始合并”后会先弹出保存窗口选择位置和文件名；合并不影响当前打开的图纸。";
            statusLabel.ForeColor = Color.FromArgb(75, 82, 89);
            statusLabel.Location = new Point(14, 454);
            statusLabel.Size = new Size(612, 22);

            Button okButton = new Button();
            okButton.Text = "开始合并";
            okButton.DialogResult = DialogResult.OK;
            okButton.Location = new Point(444, 480);
            okButton.Size = new Size(84, 28);

            Button cancelButton = new Button();
            cancelButton.Text = "取消";
            cancelButton.DialogResult = DialogResult.Cancel;
            cancelButton.Location = new Point(542, 480);
            cancelButton.Size = new Size(84, 28);

            Controls.Add(listLabel);
            Controls.Add(fileList);
            Controls.Add(addButton);
            Controls.Add(removeButton);
            Controls.Add(clearButton);
            Controls.Add(upButton);
            Controls.Add(downButton);
            Controls.Add(columnsLabel);
            Controls.Add(columnsBox);
            Controls.Add(gapXLabel);
            Controls.Add(gapXBox);
            Controls.Add(gapYLabel);
            Controls.Add(gapYBox);
            Controls.Add(unitLabel);
            Controls.Add(frameLayerLabel);
            Controls.Add(frameLayerBox);
            Controls.Add(frameLayerTip);
            Controls.Add(explodeBox);
            Controls.Add(labelBox);
            Controls.Add(openAfterBox);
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

        public int ColumnsPerRow
        {
            get { return (int)columnsBox.Value; }
        }

        public double GapX
        {
            get { return ParseGap(gapXBox.Text); }
        }

        public double GapY
        {
            get { return ParseGap(gapYBox.Text); }
        }

        public string FrameLayer
        {
            get { return (frameLayerBox.Text ?? string.Empty).Trim(); }
        }

        public bool ExplodeAfterInsert
        {
            get { return explodeBox.Checked; }
        }

        public bool LabelDrawings
        {
            get { return labelBox.Checked; }
        }

        public bool OpenAfterMerge
        {
            get { return openAfterBox.Checked; }
        }

        private static double ParseGap(string text)
        {
            double value;
            if (double.TryParse((text ?? string.Empty).Trim(), NumberStyles.Float, CultureInfo.CurrentCulture, out value))
            {
                return value;
            }
            if (double.TryParse((text ?? string.Empty).Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out value))
            {
                return value;
            }
            return 0;
        }

        private void OnAddFiles(object sender, EventArgs e)
        {
            using (OpenFileDialog dialog = new OpenFileDialog())
            {
                dialog.Title = "选择要合并的 DWG 图纸";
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
                item.SubItems.Add(Math.Round(new FileInfo(file).Length / 1024.0).ToString("0", CultureInfo.CurrentCulture) + " KB");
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

        private void OnMoveUp(object sender, EventArgs e)
        {
            MoveSelected(-1);
        }

        private void OnMoveDown(object sender, EventArgs e)
        {
            MoveSelected(1);
        }

        private void MoveSelected(int offset)
        {
            if (fileList.SelectedIndices.Count == 0)
            {
                return;
            }

            int index = fileList.SelectedIndices[0];
            int target = index + offset;
            if (target < 0 || target >= fileList.Items.Count)
            {
                return;
            }

            ListViewItem item = fileList.Items[index];
            fileList.Items.RemoveAt(index);
            fileList.Items.Insert(target, item);
            item.Selected = true;
            item.Focused = true;
        }

        private void UpdateStatus()
        {
            statusLabel.Text = "共 " + fileList.Items.Count + " 个图纸。确定后先选保存位置和文件名，再执行合并。";
        }
    }
}