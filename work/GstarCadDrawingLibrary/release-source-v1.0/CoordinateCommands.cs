using System;
using System.Collections.Generic;
using System.Globalization;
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
    /// <summary>坐标工具：提取到 Excel、从 Excel 还原、Z 轴归零。</summary>
    public sealed class CoordinateCommands
    {
        [CommandMethod("DLCODEOUT")]
        public void ExportCoordinates()
        {
            Run(delegate(Document document)
            {
                Editor editor = document.Editor;
                PromptKeywordOptions targetOptions = new PromptKeywordOptions("\n选择提取对象 [点(Point)/圆心(Circle)/多段线顶点(Polyline)] <多段线顶点>：");
                targetOptions.Keywords.Add("P", "P", "点");
                targetOptions.Keywords.Add("C", "C", "圆心");
                targetOptions.Keywords.Add("L", "L", "多段线顶点");
                targetOptions.AllowNone = true;
                PromptResult targetResult = editor.GetKeywords(targetOptions);
                if (targetResult.Status != PromptStatus.OK && targetResult.Status != PromptStatus.None)
                {
                    return;
                }

                string mode = targetResult.Status == PromptStatus.OK ? targetResult.StringResult : "L";
                int digits;
                if (!TryGetPositiveInteger(editor, "\n坐标小数位数 <3>：", true, 3, out digits) || digits > 8)
                {
                    return;
                }

                ObjectId[] selectedIds = GetSelection(document, "选择要提取坐标的对象", false);
                if (selectedIds == null)
                {
                    return;
                }

                List<string> rows = new List<string>();
                using (Transaction transaction = document.Database.TransactionManager.StartTransaction())
                {
                    int sequence = 1;
                    foreach (ObjectId objectId in selectedIds)
                    {
                        Entity entity = transaction.GetObject(objectId, OpenMode.ForRead, false) as Entity;
                        if (entity == null)
                        {
                            continue;
                        }

                        if (mode == "P")
                        {
                            DBPoint point = entity as DBPoint;
                            if (point != null)
                            {
                                rows.Add(FormatRow(sequence++, point.Position, digits));
                            }
                        }
                        else if (mode == "C")
                        {
                            Circle circle = entity as Circle;
                            if (circle != null)
                            {
                                rows.Add(FormatRow(sequence++, circle.Center, digits));
                            }
                        }
                        else
                        {
                            Polyline polyline = entity as Polyline;
                            if (polyline != null)
                            {
                                for (int i = 0; i < polyline.NumberOfVertices; i++)
                                {
                                    Point3d vertex = polyline.GetPoint3dAt(i);
                                    rows.Add(FormatRow(sequence++, vertex, digits));
                                }
                            }
                        }
                    }

                    transaction.Commit();
                }

                if (rows.Count == 0)
                {
                    editor.WriteMessage("\n未提取到符合条件的坐标。\n");
                    return;
                }

                StringBuilder builder = new StringBuilder();
                builder.AppendLine("序号\tX\tY\tZ");
                foreach (string row in rows)
                {
                    builder.AppendLine(row);
                }

                try
                {
                    Clipboard.SetText(builder.ToString());
                    editor.WriteMessage("\n已提取 " + rows.Count + " 个坐标并复制到剪贴板，可直接粘贴到 Excel。\n");
                }
                catch (System.Exception ex)
                {
                    editor.WriteMessage("\n写入剪贴板失败：" + ex.Message + "\n");
                }
            });
        }

        [CommandMethod("DLCODEIN")]
        public void ImportCoordinates()
        {
            Run(delegate(Document document)
            {
                Editor editor = document.Editor;
                string clipboardText = string.Empty;
                try
                {
                    if (Clipboard.ContainsText())
                    {
                        clipboardText = Clipboard.GetText();
                    }
                }
                catch (System.Exception ex)
                {
                    editor.WriteMessage("\n读取剪贴板失败：" + ex.Message + "\n");
                    return;
                }

                List<Point3d> points = ParseCoordinates(clipboardText);
                if (points.Count == 0)
                {
                    editor.WriteMessage("\n剪贴板中没有可识别的坐标。请先在 Excel 中选中“X Y”两列（可含标题，自动跳过）并复制。\n");
                    return;
                }

                PromptKeywordOptions targetOptions = new PromptKeywordOptions("\n生成对象 [点(Point)/多段线(Polyline)] <点>：");
                targetOptions.Keywords.Add("P", "P", "点");
                targetOptions.Keywords.Add("L", "L", "多段线");
                targetOptions.AllowNone = true;
                PromptResult targetResult = editor.GetKeywords(targetOptions);
                if (targetResult.Status != PromptStatus.OK && targetResult.Status != PromptStatus.None)
                {
                    return;
                }

                bool asPolyline = targetResult.Status == PromptStatus.OK
                    && string.Equals(targetResult.StringResult, "L", StringComparison.OrdinalIgnoreCase);

                Database database = document.Database;
                using (Transaction transaction = database.TransactionManager.StartTransaction())
                {
                    BlockTableRecord currentSpace = (BlockTableRecord)transaction.GetObject(database.CurrentSpaceId, OpenMode.ForWrite);
                    if (asPolyline)
                    {
                        Polyline polyline = new Polyline();
                        for (int i = 0; i < points.Count; i++)
                        {
                            polyline.AddVertexAt(i, new Point2d(points[i].X, points[i].Y), 0D, 0D, 0D);
                        }

                        currentSpace.AppendEntity(polyline);
                        transaction.AddNewlyCreatedDBObject(polyline, true);
                    }
                    else
                    {
                        foreach (Point3d point in points)
                        {
                            DBPoint dbPoint = new DBPoint(point);
                            currentSpace.AppendEntity(dbPoint);
                            transaction.AddNewlyCreatedDBObject(dbPoint, true);
                        }
                    }

                    transaction.Commit();
                }

                int displayCount = Math.Min(points.Count, 5);
                string preview = string.Empty;
                for (int i = 0; i < displayCount; i++)
                {
                    preview += "(" + points[i].X.ToString("0.###", CultureInfo.CurrentCulture) + ", "
                        + points[i].Y.ToString("0.###", CultureInfo.CurrentCulture) + ") ";
                }

                editor.WriteMessage(
                    "\n已生成 " + (asPolyline ? "多段线" : "点") + "，共使用 " + points.Count
                    + " 个坐标。前几个坐标：" + preview + "\n");
            });
        }

        [CommandMethod("DLZCOORD")]
        public void ZeroZCoordinate()
        {
            Run(delegate(Document document)
            {
                Editor editor = document.Editor;
                PromptKeywordOptions scopeOptions = new PromptKeywordOptions("\n归零范围 [全图(All)/手动选择(Select)] <全图>：");
                scopeOptions.Keywords.Add("A", "A", "全图");
                scopeOptions.Keywords.Add("S", "S", "手动选择");
                scopeOptions.AllowNone = true;
                PromptResult scopeResult = editor.GetKeywords(scopeOptions);
                if (scopeResult.Status != PromptStatus.OK && scopeResult.Status != PromptStatus.None)
                {
                    return;
                }

                ObjectId[] targetIds;
                if (scopeResult.Status == PromptStatus.OK
                    && string.Equals(scopeResult.StringResult, "S", StringComparison.OrdinalIgnoreCase))
                {
                    targetIds = GetSelection(document, "选择要归零的对象", false);
                    if (targetIds == null)
                    {
                        return;
                    }
                }
                else
                {
                    PromptSelectionResult allResult = editor.SelectAll();
                    if (allResult.Status != PromptStatus.OK || allResult.Value == null)
                    {
                        editor.WriteMessage("\n当前图纸没有可处理的对象。\n");
                        return;
                    }

                    targetIds = allResult.Value.GetObjectIds();
                }

                int changed = 0;
                int skipped = 0;
                using (Transaction transaction = document.Database.TransactionManager.StartTransaction())
                {
                    foreach (ObjectId objectId in targetIds)
                    {
                        Entity entity = transaction.GetObject(objectId, OpenMode.ForWrite, false) as Entity;
                        if (entity == null)
                        {
                            skipped++;
                            continue;
                        }

                        try
                        {
                            if (ZeroEntityZ(entity))
                            {
                                changed++;
                            }
                            else
                            {
                                skipped++;
                            }
                        }
                        catch
                        {
                            skipped++;
                        }
                    }

                    transaction.Commit();
                }

                editor.Regen();
                editor.WriteMessage("\nZ 轴归零完成：调整 " + changed + " 个对象，无需处理或跳过 " + skipped + " 个。\n");
            });
        }

        internal static bool ZeroEntityZ(Entity entity)
        {
            DBPoint point = entity as DBPoint;
            if (point != null)
            {
                return MoveToZero(point.Position, delegate(Point3d p) { point.Position = p; });
            }

            DBText dbText = entity as DBText;
            if (dbText != null)
            {
                bool changedText = MoveToZero(dbText.Position, delegate(Point3d p) { dbText.Position = p; });
                if (dbText.Justify != AttachmentPoint.BaseLeft)
                {
                    changedText |= MoveToZero(dbText.AlignmentPoint, delegate(Point3d p) { dbText.AlignmentPoint = p; });
                }

                return changedText;
            }

            MText mText = entity as MText;
            if (mText != null)
            {
                return MoveToZero(mText.Location, delegate(Point3d p) { mText.Location = p; });
            }

            Circle circle = entity as Circle;
            if (circle != null)
            {
                return MoveToZero(circle.Center, delegate(Point3d p) { circle.Center = p; });
            }

            Arc arc = entity as Arc;
            if (arc != null)
            {
                return MoveToZero(arc.Center, delegate(Point3d p) { arc.Center = p; });
            }

            Ellipse ellipse = entity as Ellipse;
            if (ellipse != null)
            {
                return MoveToZero(ellipse.Center, delegate(Point3d p) { ellipse.Center = p; });
            }

            Line line = entity as Line;
            if (line != null)
            {
                bool changedLine = MoveToZero(line.StartPoint, delegate(Point3d p) { line.StartPoint = p; });
                changedLine |= MoveToZero(line.EndPoint, delegate(Point3d p) { line.EndPoint = p; });
                return changedLine;
            }

            Polyline polyline = entity as Polyline;
            if (polyline != null)
            {
                if (Math.Abs(polyline.Elevation) < 1E-9)
                {
                    return false;
                }

                polyline.Elevation = 0D;
                return true;
            }

            Polyline2d polyline2d = entity as Polyline2d;
            if (polyline2d != null)
            {
                if (Math.Abs(polyline2d.Elevation) < 1E-9)
                {
                    return false;
                }

                polyline2d.Elevation = 0D;
                return true;
            }

            Hatch hatch = entity as Hatch;
            if (hatch != null)
            {
                if (Math.Abs(hatch.Elevation) < 1E-9)
                {
                    return false;
                }

                hatch.Elevation = 0D;
                return true;
            }

            BlockReference reference = entity as BlockReference;
            if (reference != null)
            {
                return MoveToZero(reference.Position, delegate(Point3d p) { reference.Position = p; });
            }

            Dimension dimension = entity as Dimension;
            if (dimension != null)
            {
                AlignedDimension aligned = dimension as AlignedDimension;
                if (aligned != null)
                {
                    bool changedDim = MoveToZero(aligned.XLine1Point, delegate(Point3d p) { aligned.XLine1Point = p; });
                    changedDim |= MoveToZero(aligned.XLine2Point, delegate(Point3d p) { aligned.XLine2Point = p; });
                    changedDim |= MoveToZero(aligned.DimLinePoint, delegate(Point3d p) { aligned.DimLinePoint = p; });
                    return changedDim;
                }

                RotatedDimension rotated = dimension as RotatedDimension;
                if (rotated != null)
                {
                    bool changedRot = MoveToZero(rotated.XLine1Point, delegate(Point3d p) { rotated.XLine1Point = p; });
                    changedRot |= MoveToZero(rotated.XLine2Point, delegate(Point3d p) { rotated.XLine2Point = p; });
                    changedRot |= MoveToZero(rotated.DimLinePoint, delegate(Point3d p) { rotated.DimLinePoint = p; });
                    return changedRot;
                }

                RadialDimension radial = dimension as RadialDimension;
                if (radial != null)
                {
                    bool changedRad = MoveToZero(radial.Center, delegate(Point3d p) { radial.Center = p; });
                    changedRad |= MoveToZero(radial.ChordPoint, delegate(Point3d p) { radial.ChordPoint = p; });
                    return changedRad;
                }

                return false;
            }

            Spline spline = entity as Spline;
            if (spline != null)
            {
                bool changedSpline = false;
                int count = spline.NumControlPoints;
                Point3dCollection controlPoints = new Point3dCollection();
                for (int i = 0; i < count; i++)
                {
                    controlPoints.Add(spline.GetControlPointAt(i));
                }

                for (int i = 0; i < count; i++)
                {
                    Point3d current = controlPoints[i];
                    if (Math.Abs(current.Z) > 1E-9)
                    {
                        spline.SetControlPointAt(i, new Point3d(current.X, current.Y, 0D));
                        changedSpline = true;
                    }
                }

                return changedSpline;
            }

            return false;
        }

        private static bool MoveToZero(Point3d current, Action<Point3d> setter)
        {
            if (Math.Abs(current.Z) < 1E-9)
            {
                return false;
            }

            setter(new Point3d(current.X, current.Y, 0D));
            return true;
        }

        internal static List<Point3d> ParseCoordinates(string text)
        {
            List<Point3d> points = new List<Point3d>();
            if (string.IsNullOrEmpty(text))
            {
                return points;
            }

            string[] lines = text.Replace("\r\n", "\n").Split('\n');
            bool headerSkipped = false;
            foreach (string rawLine in lines)
            {
                string line = rawLine == null ? string.Empty : rawLine.Trim();
                if (line.Length == 0)
                {
                    continue;
                }

                string[] parts = line.Split(new char[] { '\t', ',', ' ', ';' }, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length < 2)
                {
                    continue;
                }

                double x;
                double y;
                if (!double.TryParse(parts[parts.Length - 2], NumberStyles.Float, CultureInfo.InvariantCulture, out x)
                    || !double.TryParse(parts[parts.Length - 1], NumberStyles.Float, CultureInfo.InvariantCulture, out y))
                {
                    if (!headerSkipped)
                    {
                        headerSkipped = true;
                    }

                    continue;
                }

                points.Add(new Point3d(x, y, 0D));
            }

            return points;
        }

        private static string FormatRow(int sequence, Point3d point, int digits)
        {
            string format = "F" + digits;
            return sequence.ToString(CultureInfo.CurrentCulture) + "\t"
                + point.X.ToString(format, CultureInfo.InvariantCulture) + "\t"
                + point.Y.ToString(format, CultureInfo.InvariantCulture) + "\t"
                + point.Z.ToString(format, CultureInfo.InvariantCulture);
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

        private static ObjectId[] GetSelection(Document document, string message, bool unused)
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

        private static bool TryGetPositiveInteger(Editor editor, string message, bool hasDefault, int defaultValue, out int value)
        {
            value = defaultValue;
            PromptIntegerOptions options = new PromptIntegerOptions(message);
            options.AllowZero = false;
            options.AllowNegative = false;
            if (hasDefault)
            {
                options.DefaultValue = defaultValue;
                options.UseDefaultValue = true;
            }

            PromptIntegerResult result = editor.GetInteger(options);
            if (result.Status != PromptStatus.OK)
            {
                return false;
            }

            value = result.Value;
            return value > 0;
        }
    }
}
