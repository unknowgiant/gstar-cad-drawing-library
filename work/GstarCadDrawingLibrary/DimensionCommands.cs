using System;
using System.Collections.Generic;
using System.Globalization;
using Gssoft.Gscad.ApplicationServices;
using Gssoft.Gscad.DatabaseServices;
using Gssoft.Gscad.EditorInput;
using Gssoft.Gscad.Geometry;
using Gssoft.Gscad.Runtime;
using GcadApplication = Gssoft.Gscad.ApplicationServices.Application;

namespace GstarCadDrawingLibrary
{
    /// <summary>标注工具组：弧长、公差、斜率、坐标标注、智能标高、标注样式调整、合并与数值缩放。</summary>
    public sealed class DimensionCommands
    {
        [CommandMethod("DLDIMARC")]
        public void MarkArcLength()
        {
            Run(delegate(Document document)
            {
                Editor editor = document.Editor;
                PromptEntityOptions entityOptions = new PromptEntityOptions("\n选择要标注弧长的圆弧：");
                entityOptions.SetRejectMessage("\n所选对象不是圆弧。");
                entityOptions.AddAllowedClass(typeof(Arc), true);
                PromptEntityResult entityResult = editor.GetEntity(entityOptions);
                if (entityResult.Status != PromptStatus.OK)
                {
                    return;
                }

                double textHeight;
                if (!TryGetPositiveDouble(editor, "\n输入文字高度 <3>：", true, 3D, out textHeight))
                {
                    return;
                }

                Database database = document.Database;
                using (Transaction transaction = database.TransactionManager.StartTransaction())
                {
                    Arc arc = transaction.GetObject(entityResult.ObjectId, OpenMode.ForRead, false) as Arc;
                    if (arc == null)
                    {
                        editor.WriteMessage("\n所选对象不是圆弧。\n");
                        return;
                    }

                    double length = arc.GetDistanceAtParameter(arc.EndParam) - arc.GetDistanceAtParameter(arc.StartParam);
                    Point3d middle = arc.GetPointAtDist(length / 2D);
                    Vector3d radial = middle - arc.Center;
                    if (radial.Length > 0D)
                    {
                        radial = radial.GetNormal();
                    }
                    else
                    {
                        radial = Vector3d.XAxis;
                    }

                    Point3d textPoint = arc.Center + radial * (arc.Radius + textHeight * 0.6D);
                    string content = "⌒" + length.ToString("0.###", CultureInfo.CurrentCulture);

                    MText text = new MText();
                    text.Contents = content;
                    text.Location = textPoint;
                    text.TextHeight = textHeight;
                    text.Attachment = AttachmentPoint.BottomCenter;
                    text.Rotation = Math.Atan2(radial.Y, radial.X) - Math.PI / 2D;

                    BlockTableRecord currentSpace = (BlockTableRecord)transaction.GetObject(database.CurrentSpaceId, OpenMode.ForWrite);
                    currentSpace.AppendEntity(text);
                    transaction.AddNewlyCreatedDBObject(text, true);
                    transaction.Commit();

                    editor.WriteMessage("\n弧长标注完成：弧长 = " + length.ToString("0.###", CultureInfo.CurrentCulture) + "。\n");
                }
            });
        }

        [CommandMethod("DLDIMTOL")]
        public void AddTolerance()
        {
            Run(delegate(Document document)
            {
                Editor editor = document.Editor;
                double upper;
                if (!TryGetDouble(editor, "\n输入上偏差 <0.5>：", true, 0.5D, out upper))
                {
                    return;
                }

                double lower;
                if (!TryGetDouble(editor, "\n输入下偏差 <0.2>：", true, 0.2D, out lower))
                {
                    return;
                }

                ObjectId[] selectedIds = GetSelection(document, "选择要添加公差的标注", false);
                if (selectedIds == null)
                {
                    return;
                }

                int changed = 0;
                int skipped = 0;
                using (Transaction transaction = document.Database.TransactionManager.StartTransaction())
                {
                    foreach (ObjectId objectId in selectedIds)
                    {
                        Dimension dimension = transaction.GetObject(objectId, OpenMode.ForWrite, false) as Dimension;
                        if (dimension == null)
                        {
                            skipped++;
                            continue;
                        }

                        double measurement;
                        try
                        {
                            measurement = dimension.Measurement;
                        }
                        catch
                        {
                            skipped++;
                            continue;
                        }

                        double upperText = upper >= 0D ? upper : -upper;
                        double lowerText = lower;
                        string sign = lower < 0D ? "-" : "+";
                        string content = measurement.ToString("0.###", CultureInfo.CurrentCulture)
                            + "\\S" + (upper >= 0D ? "+" : "-") + upperText.ToString("0.###", CultureInfo.CurrentCulture)
                            + "^" + sign + Math.Abs(lowerText).ToString("0.###", CultureInfo.CurrentCulture) + ";";
                        dimension.DimensionText = "\\A1;" + content;
                        changed++;
                    }

                    transaction.Commit();
                }

                document.Editor.Regen();
                document.Editor.WriteMessage("\n已为 " + changed + " 个标注添加公差，跳过 " + skipped + " 个非标注对象。\n");
            });
        }

        [CommandMethod("DLDIMRESTORE")]
        public void RestoreDimensionText()
        {
            Run(delegate(Document document)
            {
                ObjectId[] selectedIds = GetSelection(document, "选择要恢复测量值的标注", false);
                if (selectedIds == null)
                {
                    return;
                }

                int changed = 0;
                int skipped = 0;
                using (Transaction transaction = document.Database.TransactionManager.StartTransaction())
                {
                    foreach (ObjectId objectId in selectedIds)
                    {
                        Dimension dimension = transaction.GetObject(objectId, OpenMode.ForWrite, false) as Dimension;
                        if (dimension == null)
                        {
                            skipped++;
                            continue;
                        }

                        dimension.DimensionText = null;
                        changed++;
                    }

                    transaction.Commit();
                }

                document.Editor.Regen();
                document.Editor.WriteMessage("\n已恢复 " + changed + " 个标注的测量值，跳过 " + skipped + " 个非标注对象。\n");
            });
        }

        [CommandMethod("DLDIMSCALE")]
        public void ScaleDimensionText()
        {
            Run(delegate(Document document)
            {
                Editor editor = document.Editor;
                double factor;
                if (!TryGetDouble(editor, "\n输入测量值缩放系数（如 0.001、2）<0.001>：", true, 0.001D, out factor))
                {
                    return;
                }

                if (Math.Abs(factor) < 1E-12)
                {
                    editor.WriteMessage("\n缩放系数不能为 0。\n");
                    return;
                }

                ObjectId[] selectedIds = GetSelection(document, "选择要缩放测量值的标注", false);
                if (selectedIds == null)
                {
                    return;
                }

                int changed = 0;
                int skipped = 0;
                using (Transaction transaction = document.Database.TransactionManager.StartTransaction())
                {
                    foreach (ObjectId objectId in selectedIds)
                    {
                        Dimension dimension = transaction.GetObject(objectId, OpenMode.ForWrite, false) as Dimension;
                        if (dimension == null)
                        {
                            skipped++;
                            continue;
                        }

                        double measurement;
                        try
                        {
                            measurement = dimension.Measurement;
                        }
                        catch
                        {
                            skipped++;
                            continue;
                        }

                        double scaled = measurement * factor;
                        dimension.DimensionText = scaled.ToString("0.###", CultureInfo.CurrentCulture);
                        changed++;
                    }

                    transaction.Commit();
                }

                document.Editor.Regen();
                document.Editor.WriteMessage("\n已按系数 " + factor + " 缩放 " + changed + " 个标注，跳过 " + skipped + " 个非标注对象。\n");
            });
        }

        [CommandMethod("DLDIMSLOPE")]
        public void MarkSlope()
        {
            Run(delegate(Document document)
            {
                Editor editor = document.Editor;
                PromptPointOptions firstOptions = new PromptPointOptions("\n指定斜坡起点：");
                PromptPointResult firstResult = editor.GetPoint(firstOptions);
                if (firstResult.Status != PromptStatus.OK)
                {
                    return;
                }

                PromptPointOptions secondOptions = new PromptPointOptions("\n指定斜坡终点：");
                secondOptions.UseBasePoint = true;
                secondOptions.BasePoint = firstResult.Value;
                PromptPointResult secondResult = editor.GetPoint(secondOptions);
                if (secondResult.Status != PromptStatus.OK)
                {
                    return;
                }

                PromptKeywordOptions modeOptions = new PromptKeywordOptions("\n选择标注格式 [百分比(P)/坡度比(R)] <百分比>：");
                modeOptions.Keywords.Add("P", "P", "百分比");
                modeOptions.Keywords.Add("R", "R", "坡度比");
                modeOptions.AllowNone = true;
                PromptResult modeResult = editor.GetKeywords(modeOptions);
                if (modeResult.Status != PromptStatus.OK && modeResult.Status != PromptStatus.None)
                {
                    return;
                }

                bool useRatio = modeResult.Status == PromptStatus.OK
                    && string.Equals(modeResult.StringResult, "R", StringComparison.OrdinalIgnoreCase);

                double textHeight;
                if (!TryGetPositiveDouble(editor, "\n输入文字高度 <3>：", true, 3D, out textHeight))
                {
                    return;
                }

                PromptPointOptions textOptions = new PromptPointOptions("\n指定文字位置：");
                PromptPointResult textResult = editor.GetPoint(textOptions);
                if (textResult.Status != PromptStatus.OK)
                {
                    return;
                }

                Point3d start = firstResult.Value;
                Point3d end = secondResult.Value;
                double run = Math.Sqrt(Math.Pow(end.X - start.X, 2D) + Math.Pow(end.Y - start.Y, 2D));
                double rise = end.Z - start.Z;
                if (Math.Abs(rise) < 1E-9 || run < 1E-9)
                {
                    editor.WriteMessage("\n两点高差或水平距离为 0，无法标注斜率。\n");
                    return;
                }

                double ratio = rise / run;
                string content = useRatio
                    ? "1:" + Math.Abs(1D / ratio).ToString("0.##", CultureInfo.CurrentCulture)
                    : (ratio * 100D).ToString("0.##", CultureInfo.CurrentCulture) + "%";
                if (ratio < 0D)
                {
                    content = "-" + content;
                }

                double rotation = Math.Atan2(end.Y - start.Y, end.X - start.X);

                Database database = document.Database;
                using (Transaction transaction = database.TransactionManager.StartTransaction())
                {
                    BlockTableRecord currentSpace = (BlockTableRecord)transaction.GetObject(database.CurrentSpaceId, OpenMode.ForWrite);
                    DBText text = new DBText();
                    text.Position = textResult.Value;
                    text.TextString = content;
                    text.Height = textHeight;
                    text.Rotation = rotation;
                    text.Justify = AttachmentPoint.BottomCenter;
                    currentSpace.AppendEntity(text);
                    transaction.AddNewlyCreatedDBObject(text, true);
                    transaction.Commit();
                }

                editor.WriteMessage("\n斜率标注完成：" + content + "。\n");
            });
        }

        [CommandMethod("DLDIMCOORD")]
        public void MarkCoordinate()
        {
            Run(delegate(Document document)
            {
                Editor editor = document.Editor;
                PromptKeywordOptions axisOptions = new PromptKeywordOptions("\n选择标注轴 [双轴(B)/X轴(X)/Y轴(Y)] <双轴>：");
                axisOptions.Keywords.Add("B", "B", "双轴");
                axisOptions.Keywords.Add("X", "X", "X轴");
                axisOptions.Keywords.Add("Y", "Y", "Y轴");
                axisOptions.AllowNone = true;
                PromptResult axisResult = editor.GetKeywords(axisOptions);
                if (axisResult.Status != PromptStatus.OK && axisResult.Status != PromptStatus.None)
                {
                    return;
                }

                string axis = axisResult.Status == PromptStatus.OK ? axisResult.StringResult : "B";
                string xPrefix;
                if (!TryGetString(editor, "\n输入 X 坐标前缀（可为空）<>：", true, out xPrefix))
                {
                    return;
                }

                string yPrefix;
                if (!TryGetString(editor, "\n输入 Y 坐标前缀（可为空）<>：", true, out yPrefix))
                {
                    return;
                }

                double textHeight;
                if (!TryGetPositiveDouble(editor, "\n输入文字高度 <2.5>：", true, 2.5D, out textHeight))
                {
                    return;
                }

                Database database = document.Database;
                int marked = 0;
                bool repeat = true;
                while (repeat)
                {
                    PromptPointOptions pointOptions = new PromptPointOptions("\n指定要标注坐标的点（回车结束）：");
                    PromptPointResult pointResult = editor.GetPoint(pointOptions);
                    if (pointResult.Status != PromptStatus.OK)
                    {
                        break;
                    }

                    PromptPointOptions textOptions = new PromptPointOptions("\n指定标注文字位置：");
                    textOptions.UseBasePoint = true;
                    textOptions.BasePoint = pointResult.Value;
                    PromptPointResult textResult = editor.GetPoint(textOptions);
                    if (textResult.Status != PromptStatus.OK)
                    {
                        break;
                    }

                    Point3d target = pointResult.Value;
                    Point3d textPoint = textResult.Value;
                    string xText = xPrefix + FormatCoordinate(target.X);
                    string yText = yPrefix + FormatCoordinate(target.Y);
                    string content;
                    if (axis == "X")
                    {
                        content = xText;
                    }
                    else if (axis == "Y")
                    {
                        content = yText;
                    }
                    else
                    {
                        content = xText + ", " + yText;
                    }

                    using (Transaction transaction = database.TransactionManager.StartTransaction())
                    {
                        BlockTableRecord currentSpace = (BlockTableRecord)transaction.GetObject(database.CurrentSpaceId, OpenMode.ForWrite);
                        Line leader = new Line(target, textPoint);
                        currentSpace.AppendEntity(leader);
                        transaction.AddNewlyCreatedDBObject(leader, true);

                        Circle dot = new Circle(target, Vector3d.ZAxis, textHeight * 0.18D);
                        currentSpace.AppendEntity(dot);
                        transaction.AddNewlyCreatedDBObject(dot, true);

                        bool leftSide = textPoint.X < target.X;
                        DBText text = new DBText();
                        text.Position = new Point3d(textPoint.X, textPoint.Y + textHeight * 0.2D, target.Z);
                        text.TextString = content;
                        text.Height = textHeight;
                        text.Justify = leftSide ? AttachmentPoint.MiddleRight : AttachmentPoint.MiddleLeft;
                        text.AlignmentPoint = text.Position;
                        currentSpace.AppendEntity(text);
                        transaction.AddNewlyCreatedDBObject(text, true);
                        transaction.Commit();
                    }

                    marked++;
                }

                editor.WriteMessage("\n坐标标注完成，共标注 " + marked + " 个点。\n");
            });
        }

        [CommandMethod("DLDIMELEV")]
        public void MarkElevation()
        {
            Run(delegate(Document document)
            {
                Editor editor = document.Editor;
                double value;
                if (!TryGetDouble(editor, "\n输入标高值（正负均可，如 3.15 或 -0.45）<0>：", false, 0D, out value))
                {
                    return;
                }

                double textHeight;
                if (!TryGetPositiveDouble(editor, "\n输入文字高度 <3>：", true, 3D, out textHeight))
                {
                    return;
                }

                Database database = document.Database;
                int marked = 0;
                while (true)
                {
                    PromptPointOptions pointOptions = new PromptPointOptions("\n指定标高符号插入点（回车结束）：");
                    PromptPointResult pointResult = editor.GetPoint(pointOptions);
                    if (pointResult.Status != PromptStatus.OK)
                    {
                        break;
                    }

                    Point3d insert = pointResult.Value;
                    double size = textHeight * 1.2D;
                    using (Transaction transaction = database.TransactionManager.StartTransaction())
                    {
                        BlockTableRecord currentSpace = (BlockTableRecord)transaction.GetObject(database.CurrentSpaceId, OpenMode.ForWrite);

                        Polyline triangle = new Polyline();
                        triangle.AddVertexAt(0, new Point2d(insert.X, insert.Y + size * 0.9D), 0D, 0D, 0D);
                        triangle.AddVertexAt(1, new Point2d(insert.X - size * 0.55D, insert.Y + size * 1.8D), 0D, 0D, 0D);
                        triangle.AddVertexAt(2, new Point2d(insert.X + size * 0.55D, insert.Y + size * 1.8D), 0D, 0D, 0D);
                        triangle.Closed = true;
                        currentSpace.AppendEntity(triangle);
                        transaction.AddNewlyCreatedDBObject(triangle, true);

                        Line baseline = new Line(
                            new Point3d(insert.X - size * 1.6D, insert.Y + size * 1.8D, insert.Z),
                            new Point3d(insert.X + size * 1.6D, insert.Y + size * 1.8D, insert.Z));
                        currentSpace.AppendEntity(baseline);
                        transaction.AddNewlyCreatedDBObject(baseline, true);

                        DBText text = new DBText();
                        text.Position = new Point3d(insert.X + size * 1.8D, insert.Y + size * 1.45D, insert.Z);
                        text.TextString = value >= 0D
                            ? "+" + value.ToString("0.###", CultureInfo.CurrentCulture)
                            : value.ToString("0.###", CultureInfo.CurrentCulture);
                        text.Height = textHeight;
                        text.Justify = AttachmentPoint.MiddleLeft;
                        text.AlignmentPoint = text.Position;
                        currentSpace.AppendEntity(text);
                        transaction.AddNewlyCreatedDBObject(text, true);
                        transaction.Commit();
                    }

                    marked++;
                }

                editor.WriteMessage("\n智能标高完成，共插入 " + marked + " 处。\n");
            });
        }

        [CommandMethod("DLDIMSTYLEFIT")]
        public void FitDimensionStyle()
        {
            Run(delegate(Document document)
            {
                Editor editor = document.Editor;
                double textHeight;
                if (!TryGetPositiveDouble(editor, "\n输入标注字高（将按 ISO-25 比例调整当前标注样式）<2.5>：", true, 2.5D, out textHeight))
                {
                    return;
                }

                Database database = document.Database;
                using (Transaction transaction = database.TransactionManager.StartTransaction())
                {
                    DimStyleTableRecord style = transaction.GetObject(database.Dimstyle, OpenMode.ForWrite) as DimStyleTableRecord;
                    if (style == null)
                    {
                        editor.WriteMessage("\n无法获取当前标注样式。\n");
                        return;
                    }

                    double factor = textHeight / 2.5D;
                    style.Dimdli = 6.25D * factor;
                    style.Dimexe = 1.25D * factor;
                    style.Dimexo = 0.625D * factor;
                    style.Dimasz = 3.5D * factor;
                    style.Dimgap = 0.625D * factor;
                    database.SetDimstyleData(style);
                    transaction.Commit();
                }

                editor.Regen();
                editor.WriteMessage("\n已按字高 " + textHeight + " 调整当前标注样式（基线间距/超出尺寸线/起点偏移/箭头/文字偏移）。\n");
            });
        }

        [CommandMethod("DLDIMMERGE")]
        public void MergeDimensions()
        {
            Run(delegate(Document document)
            {
                ObjectId[] selectedIds = GetSelection(document, "选择要合并的共线连续标注（两个以上）", false);
                if (selectedIds == null || selectedIds.Length < 2)
                {
                    document.Editor.WriteMessage("\n请至少选择两个标注。\n");
                    return;
                }

                List<AlignedDimension> dimensions = new List<AlignedDimension>();
                List<ObjectId> removeIds = new List<ObjectId>();
                using (Transaction transaction = document.Database.TransactionManager.StartTransaction())
                {
                    foreach (ObjectId objectId in selectedIds)
                    {
                        AlignedDimension aligned = transaction.GetObject(objectId, OpenMode.ForRead, false) as AlignedDimension;
                        if (aligned != null)
                        {
                            dimensions.Add(aligned);
                        }
                    }

                    if (dimensions.Count < 2)
                    {
                        document.Editor.WriteMessage("\n所选对象中没有足够的对齐标注，合并已取消。\n");
                        return;
                    }

                    Point3d minPoint = dimensions[0].XLine1Point;
                    Point3d maxPoint = dimensions[0].XLine2Point;
                    Plane plane = new Plane(dimensions[0].XLine1Point, Vector3d.ZAxis);
                    foreach (AlignedDimension dimension in dimensions)
                    {
                        minPoint = MinPoint(minPoint, dimension.XLine1Point);
                        minPoint = MinPoint(minPoint, dimension.XLine2Point);
                        maxPoint = MaxPoint(maxPoint, dimension.XLine1Point);
                        maxPoint = MaxPoint(maxPoint, dimension.XLine2Point);
                        removeIds.Add(dimension.ObjectId);
                    }

                    minPoint = new Point3d(minPoint.X, minPoint.Y, plane.PointOnPlane.Z);
                    maxPoint = new Point3d(maxPoint.X, maxPoint.Y, plane.PointOnPlane.Z);

                    double dimLineOffset = dimensions[0].DimLinePoint.DistanceTo(dimensions[0].XLine1Point);
                    Vector3d direction = (maxPoint - minPoint).GetNormal();
                    Vector3d perpendicular = new Vector3d(-direction.Y, direction.X, 0D);
                    Point3d dimLinePoint = MidPoint(minPoint, maxPoint) + perpendicular * dimLineOffset;

                    BlockTableRecord currentSpace = (BlockTableRecord)transaction.GetObject(document.Database.CurrentSpaceId, OpenMode.ForWrite);
                    AlignedDimension merged = new AlignedDimension(minPoint, maxPoint, dimLinePoint, "<>", document.Database.Dimstyle);
                    currentSpace.AppendEntity(merged);
                    transaction.AddNewlyCreatedDBObject(merged, true);

                    foreach (ObjectId objectId in removeIds)
                    {
                        Entity old = transaction.GetObject(objectId, OpenMode.ForWrite, false) as Entity;
                        if (old != null)
                        {
                            old.Erase();
                        }
                    }

                    transaction.Commit();
                    document.Editor.WriteMessage("\n已合并 " + removeIds.Count + " 个标注为 1 个总标注。\n");
                }

                document.Editor.Regen();
            });
        }

        private static Point3d MinPoint(Point3d a, Point3d b)
        {
            return new Point3d(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Min(a.Z, b.Z));
        }
        private static Point3d MaxPoint(Point3d a, Point3d b)
        {
            return new Point3d(Math.Max(a.X, b.X), Math.Max(a.Y, b.Y), Math.Max(a.Z, b.Z));
        }

        private static Point3d MidPoint(Point3d a, Point3d b)
        {
            return new Point3d((a.X + b.X) / 2D, (a.Y + b.Y) / 2D, (a.Z + b.Z) / 2D);
        }

        private static string FormatCoordinate(double value)
        {
            return value.ToString("0.000", CultureInfo.CurrentCulture);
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

        private static ObjectId[] GetSelection(Document document, string message, bool singleText)
        {
            PromptSelectionOptions options = new PromptSelectionOptions();
            options.MessageForAdding = "\n" + message + "：";
            options.MessageForRemoval = "\n移除对象：";
            options.RejectObjectsFromNonCurrentSpace = true;
            options.RejectObjectsOnLockedLayers = true;
            PromptSelectionResult result = document.Editor.GetSelection(options);
            return result.Status == PromptStatus.OK && result.Value != null
                ? result.Value.GetObjectIds()
                : null;
        }

        private static bool TryGetPositiveDouble(Editor editor, string message, bool hasDefault, double defaultValue, out double value)
        {
            return TryGetDouble(editor, message, hasDefault, defaultValue, out value) && value > 0D;
        }

        private static bool TryGetDouble(Editor editor, string message, bool hasDefault, double defaultValue, out double value)
        {
            value = defaultValue;
            PromptDoubleOptions options = new PromptDoubleOptions(message);
            options.AllowNegative = true;
            options.AllowZero = true;
            if (hasDefault)
            {
                options.DefaultValue = defaultValue;
                options.UseDefaultValue = true;
            }

            PromptDoubleResult result = editor.GetDouble(options);
            if (result.Status != PromptStatus.OK)
            {
                return false;
            }

            value = result.Value;
            return true;
        }

        private static bool TryGetString(Editor editor, string message, bool allowEmpty, out string value)
        {
            value = string.Empty;
            PromptStringOptions options = new PromptStringOptions(message);
            options.AllowSpaces = true;
            PromptResult result = editor.GetString(options);
            if (result.Status != PromptStatus.OK)
            {
                return false;
            }

            value = result.StringResult == null ? string.Empty : result.StringResult.Trim();
            return allowEmpty || value.Length > 0;
        }
    }
}
