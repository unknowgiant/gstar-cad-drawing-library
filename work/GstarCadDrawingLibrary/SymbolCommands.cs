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
    /// <summary>专业符号：粗糙度、折断线、焊缝、指北针、箭头、圆中心线、剖切符号、楼梯箭头。</summary>
    public sealed class SymbolCommands
    {
        [CommandMethod("DLSYMROUGH")]
        public void DrawRoughness()
        {
            Run(delegate(Document document)
            {
                Editor editor = document.Editor;
                double height;
                if (!TryGetPositiveDouble(editor, "\n符号字高 <3>：", true, 3D, out height))
                {
                    return;
                }

                string value;
                if (!TryGetString(editor, "\n粗糙度数值 <Ra 3.2>：", true, out value))
                {
                    return;
                }

                bool removeMaterial = AskYesNo(editor, "\n是否去除材料 [去除(Y)/不去除(N)] <去除>：", true);
                bool repeat = true;
                int count = 0;
                while (repeat)
                {
                    PromptPointOptions insertOptions = new PromptPointOptions("\n指定符号尖端点（回车结束）：");
                    PromptPointResult insertResult = editor.GetPoint(insertOptions);
                    if (insertResult.Status != PromptStatus.OK)
                    {
                        break;
                    }

                    PromptAngleOptions angleOptions = new PromptAngleOptions("\n指定符号方向角 <0>：");
                    angleOptions.UseBasePoint = true;
                    angleOptions.BasePoint = insertResult.Value;
                    angleOptions.DefaultValue = 0D;
                    angleOptions.UseDefaultValue = true;
                    PromptDoubleResult angleResult = editor.GetAngle(angleOptions);
                    if (angleResult.Status != PromptStatus.OK)
                    {
                        break;
                    }

                    using (Transaction transaction = document.Database.TransactionManager.StartTransaction())
                    {
                        BlockTableRecord currentSpace = (BlockTableRecord)transaction.GetObject(document.Database.CurrentSpaceId, OpenMode.ForWrite);
                        Matrix3d transform = Matrix3d.Rotation(angleResult.Value, Vector3d.ZAxis, insertResult.Value);
                        double h = height;
                        List<Line> lines = new List<Line>();
                        lines.Add(new Line(new Point3d(0, 0, 0), new Point3d(-h * 0.5D, h, 0)));
                        lines.Add(new Line(new Point3d(-h * 0.5D, h, 0), new Point3d(h * 0.85D, h, 0)));
                        lines.Add(new Line(new Point3d(h * 0.35D, h * 0.62D, 0), new Point3d(h * 1.35D, h * 0.62D, 0)));
                        if (!removeMaterial)
                        {
                            lines.Add(new Line(new Point3d(h * 0.85D, h, 0), new Point3d(h * 1.35D, h * 1.38D, 0)));
                        }

                        foreach (Line line in lines)
                        {
                            line.TransformBy(transform);
                            currentSpace.AppendEntity(line);
                            transaction.AddNewlyCreatedDBObject(line, true);
                        }

                        if (!string.IsNullOrEmpty(value))
                        {
                            DBText text = new DBText();
                            text.Position = new Point3d(h * 0.4D, h * 1.05D, 0D);
                            text.TextString = value;
                            text.Height = height;
                            text.TransformBy(transform);
                            currentSpace.AppendEntity(text);
                            transaction.AddNewlyCreatedDBObject(text, true);
                        }

                        transaction.Commit();
                    }

                    count++;
                }

                document.Editor.WriteMessage("\n粗糙度符号绘制完成，共 " + count + " 处。\n");
            });
        }

        [CommandMethod("DLSYMBREAK")]
        public void DrawBreakLine()
        {
            Run(delegate(Document document)
            {
                Editor editor = document.Editor;
                PromptPointOptions startOptions = new PromptPointOptions("\n指定折断线起点：");
                PromptPointResult startResult = editor.GetPoint(startOptions);
                if (startResult.Status != PromptStatus.OK)
                {
                    return;
                }

                PromptPointOptions endOptions = new PromptPointOptions("\n指定折断线终点：");
                endOptions.UseBasePoint = true;
                endOptions.BasePoint = startResult.Value;
                PromptPointResult endResult = editor.GetPoint(endOptions);
                if (endResult.Status != PromptStatus.OK)
                {
                    return;
                }

                double width;
                if (!TryGetPositiveDouble(editor, "\n断口尺寸 <2>：", true, 2D, out width))
                {
                    return;
                }

                Point3d a = startResult.Value;
                Point3d b = endResult.Value;
                Vector3d direction = b - a;
                double length = direction.Length;
                if (length < width * 3D)
                {
                    editor.WriteMessage("\n两点距离过短，无法绘制断口。\n");
                    return;
                }

                direction = direction.GetNormal();
                Vector3d normal = new Vector3d(-direction.Y, direction.X, 0D);
                Point3d middle = MidPoint(a, b);
                Point3d segStart = a + direction * ((length - width * 2D) / 2D);
                Point3d segEnd = b - direction * ((length - width * 2D) / 2D);

                Point2dCollection vertices = new Point2dCollection();
                AddVertex(vertices, a);
                AddVertex(vertices, segStart);
                AddVertex(vertices, segStart + direction * (width / 2D) + normal * (width / 2D));
                AddVertex(vertices, segStart + direction * (width * 1.5D) - normal * (width / 2D));
                AddVertex(vertices, segEnd);
                AddVertex(vertices, b);

                using (Transaction transaction = document.Database.TransactionManager.StartTransaction())
                {
                    Polyline polyline = new Polyline();
                    for (int i = 0; i < vertices.Count; i++)
                    {
                        Point2d vertex = vertices[i];
                        polyline.AddVertexAt(i, new Point2d(vertex.X, vertex.Y), 0D, 0D, 0D);
                    }

                    BlockTableRecord currentSpace = (BlockTableRecord)transaction.GetObject(document.Database.CurrentSpaceId, OpenMode.ForWrite);
                    currentSpace.AppendEntity(polyline);
                    transaction.AddNewlyCreatedDBObject(polyline, true);
                    transaction.Commit();
                }

                document.Editor.Regen();
                document.Editor.WriteMessage("\n折断线绘制完成。\n");
            });
        }

        [CommandMethod("DLSYMWELD")]
        public void DrawWeldSymbol()
        {
            Run(delegate(Document document)
            {
                Editor editor = document.Editor;
                PromptKeywordOptions weldOptions = new PromptKeywordOptions("\n选择焊缝形式 [角焊缝(F)/V形焊缝(V)] <角焊缝>：");
                weldOptions.Keywords.Add("F", "F", "角焊缝");
                weldOptions.Keywords.Add("V", "V", "V形焊缝");
                weldOptions.AllowNone = true;
                PromptResult weldResult = editor.GetKeywords(weldOptions);
                if (weldResult.Status != PromptStatus.OK && weldResult.Status != PromptStatus.None)
                {
                    return;
                }

                bool filletWeld = weldResult.Status != PromptStatus.OK
                    || string.Equals(weldResult.StringResult, "F", StringComparison.OrdinalIgnoreCase);

                double size;
                if (!TryGetPositiveDouble(editor, "\n符号尺寸 <4>：", true, 4D, out size))
                {
                    return;
                }

                PromptPointOptions baseOptions = new PromptPointOptions("\n指定符号基准点（引线起点）：");
                PromptPointResult baseResult = editor.GetPoint(baseOptions);
                if (baseResult.Status != PromptStatus.OK)
                {
                    return;
                }

                PromptPointOptions endOptions = new PromptPointOptions("\n指定符号放置点（引线终点）：");
                endOptions.UseBasePoint = true;
                endOptions.BasePoint = baseResult.Value;
                PromptPointResult endResult = editor.GetPoint(endOptions);
                if (endResult.Status != PromptStatus.OK)
                {
                    return;
                }

                using (Transaction transaction = document.Database.TransactionManager.StartTransaction())
                {
                    BlockTableRecord currentSpace = (BlockTableRecord)transaction.GetObject(document.Database.CurrentSpaceId, OpenMode.ForWrite);
                    Point3d start = baseResult.Value;
                    Point3d end = endResult.Value;

                    Line leader = new Line(start, end);
                    currentSpace.AppendEntity(leader);
                    transaction.AddNewlyCreatedDBObject(leader, true);

                    Point3d symbolOrigin = end;
                    Solid symbol;
                    if (filletWeld)
                    {
                        symbol = CreateSolid(
                            symbolOrigin,
                            symbolOrigin + new Vector3d(size, 0, 0),
                            symbolOrigin + new Vector3d(0, size, 0));
                    }
                    else
                    {
                        symbol = CreateSolid(
                            symbolOrigin,
                            symbolOrigin + new Vector3d(size / 2D, size, 0),
                            symbolOrigin + new Vector3d(size, 0, 0));
                    }

                    currentSpace.AppendEntity(symbol);
                    transaction.AddNewlyCreatedDBObject(symbol, true);
                    transaction.Commit();
                }

                document.Editor.Regen();
                document.Editor.WriteMessage("\n焊缝符号绘制完成。\n");
            });
        }

        [CommandMethod("DLSYMNORTH")]
        public void DrawNorthArrow()
        {
            Run(delegate(Document document)
            {
                Editor editor = document.Editor;
                double radius;
                if (!TryGetPositiveDouble(editor, "\n指北针半径 <50>：", true, 50D, out radius))
                {
                    return;
                }

                PromptPointOptions centerOptions = new PromptPointOptions("\n指定圆心位置：");
                PromptPointResult centerResult = editor.GetPoint(centerOptions);
                if (centerResult.Status != PromptStatus.OK)
                {
                    return;
                }

                using (Transaction transaction = document.Database.TransactionManager.StartTransaction())
                {
                    BlockTableRecord currentSpace = (BlockTableRecord)transaction.GetObject(document.Database.CurrentSpaceId, OpenMode.ForWrite);
                    Point3d center = centerResult.Value;

                    Circle circle = new Circle(center, Vector3d.ZAxis, radius);
                    currentSpace.AppendEntity(circle);
                    transaction.AddNewlyCreatedDBObject(circle, true);

                    Solid pointer = CreateSolid(
                        center + new Vector3d(0, radius, 0),
                        center + new Vector3d(-radius * 0.22D, 0, 0),
                        center + new Vector3d(radius * 0.22D, 0, 0));
                    currentSpace.AppendEntity(pointer);
                    transaction.AddNewlyCreatedDBObject(pointer, true);

                    Line tail = new Line(center, center + new Vector3d(0, -radius, 0));
                    currentSpace.AppendEntity(tail);
                    transaction.AddNewlyCreatedDBObject(tail, true);

                    DBText text = new DBText();
                    text.Position = center + new Vector3d(-radius * 0.18D, radius * 1.08D, 0);
                    text.TextString = "N";
                    text.Height = radius * 0.32D;
                    currentSpace.AppendEntity(text);
                    transaction.AddNewlyCreatedDBObject(text, true);
                    transaction.Commit();
                }

                document.Editor.Regen();
                document.Editor.WriteMessage("\n指北针绘制完成。\n");
            });
        }

        [CommandMethod("DLSYMARROW")]
        public void DrawArrow()
        {
            Run(delegate(Document document)
            {
                Editor editor = document.Editor;
                double headSize;
                if (!TryGetPositiveDouble(editor, "\n箭头长度 <3>：", true, 3D, out headSize))
                {
                    return;
                }

                int count = 0;
                while (true)
                {
                    PromptPointOptions startOptions = new PromptPointOptions("\n指定箭头起点（回车结束）：");
                    PromptPointResult startResult = editor.GetPoint(startOptions);
                    if (startResult.Status != PromptStatus.OK)
                    {
                        break;
                    }

                    PromptPointOptions endOptions = new PromptPointOptions("\n指定箭头指向点：");
                    endOptions.UseBasePoint = true;
                    endOptions.BasePoint = startResult.Value;
                    PromptPointResult endResult = editor.GetPoint(endOptions);
                    if (endResult.Status != PromptStatus.OK)
                    {
                        break;
                    }

                    Point3d start = startResult.Value;
                    Point3d end = endResult.Value;
                    Vector3d direction = end - start;
                    if (direction.Length < headSize)
                    {
                        document.Editor.WriteMessage("\n箭头长度过短，已跳过。\n");
                        continue;
                    }

                    direction = direction.GetNormal();
                    Vector3d normal = new Vector3d(-direction.Y, direction.X, 0D);
                    Point3d tailPoint = end - direction * headSize;
                    double halfWidth = headSize * 0.28D;

                    using (Transaction transaction = document.Database.TransactionManager.StartTransaction())
                    {
                        BlockTableRecord currentSpace = (BlockTableRecord)transaction.GetObject(document.Database.CurrentSpaceId, OpenMode.ForWrite);
                        Line shaft = new Line(start, tailPoint);
                        currentSpace.AppendEntity(shaft);
                        transaction.AddNewlyCreatedDBObject(shaft, true);

                        Solid head = CreateSolid(
                            end,
                            tailPoint + normal * halfWidth,
                            tailPoint - normal * halfWidth);
                        currentSpace.AppendEntity(head);
                        transaction.AddNewlyCreatedDBObject(head, true);
                        transaction.Commit();
                    }

                    count++;
                }

                document.Editor.Regen();
                document.Editor.WriteMessage("\n箭头绘制完成，共 " + count + " 个。\n");
            });
        }

        [CommandMethod("DLSYMCENTER")]
        public void DrawCircleCenterLine()
        {
            Run(delegate(Document document)
            {
                Editor editor = document.Editor;
                PromptEntityOptions entityOptions = new PromptEntityOptions("\n选择要添加中心线的圆或圆弧：");
                entityOptions.SetRejectMessage("\n所选对象不是圆或圆弧。");
                entityOptions.AddAllowedClass(typeof(Circle), false);
                PromptEntityResult entityResult = editor.GetEntity(entityOptions);
                if (entityResult.Status != PromptStatus.OK)
                {
                    return;
                }

                double extend;
                if (!TryGetPositiveDouble(editor, "\n中心线超出圆周的长度 <5>：", true, 5D, out extend))
                {
                    return;
                }

                using (Transaction transaction = document.Database.TransactionManager.StartTransaction())
                {
                    Circle circle = transaction.GetObject(entityResult.ObjectId, OpenMode.ForRead, false) as Circle;
                    if (circle == null)
                    {
                        editor.WriteMessage("\n所选对象不是圆或圆弧。\n");
                        return;
                    }

                    Point3d center = circle.Center;
                    double reach = circle.Radius + extend;
                    ObjectId[] lineIds = new ObjectId[2];
                    BlockTableRecord currentSpace = (BlockTableRecord)transaction.GetObject(document.Database.CurrentSpaceId, OpenMode.ForWrite);

                    Line horizontal = new Line(
                        new Point3d(center.X - reach, center.Y, center.Z),
                        new Point3d(center.X + reach, center.Y, center.Z));
                    Line vertical = new Line(
                        new Point3d(center.X, center.Y - reach, center.Z),
                        new Point3d(center.X, center.Y + reach, center.Z));
                    lineIds[0] = currentSpace.AppendEntity(horizontal);
                    transaction.AddNewlyCreatedDBObject(horizontal, true);
                    lineIds[1] = currentSpace.AppendEntity(vertical);
                    transaction.AddNewlyCreatedDBObject(vertical, true);
                    ApplyCenterLineType(document.Database, transaction, lineIds);
                    transaction.Commit();
                }

                document.Editor.Regen();
                editor.WriteMessage("\n圆中心线绘制完成。\n");
            });
        }

        [CommandMethod("DLSYMSECTION")]
        public void DrawSectionMark()
        {
            Run(delegate(Document document)
            {
                Editor editor = document.Editor;
                PromptPointOptions startOptions = new PromptPointOptions("\n指定剖切位置线起点：");
                PromptPointResult startResult = editor.GetPoint(startOptions);
                if (startResult.Status != PromptStatus.OK)
                {
                    return;
                }

                PromptPointOptions endOptions = new PromptPointOptions("\n指定剖切位置线终点：");
                endOptions.UseBasePoint = true;
                endOptions.BasePoint = startResult.Value;
                PromptPointResult endResult = editor.GetPoint(endOptions);
                if (endResult.Status != PromptStatus.OK)
                {
                    return;
                }

                string label;
                if (!TryGetString(editor, "\n输入剖切编号 <1>：", true, out label))
                {
                    return;
                }

                double height;
                if (!TryGetPositiveDouble(editor, "\n符号字高 <4>：", true, 4D, out height))
                {
                    return;
                }

                Point3d a = startResult.Value;
                Point3d b = endResult.Value;
                Vector3d direction = b - a;
                if (direction.Length < 1E-6)
                {
                    editor.WriteMessage("\n两点重合，无法绘制剖切符号。\n");
                    return;
                }

                direction = direction.GetNormal();
                Vector3d normal = new Vector3d(-direction.Y, direction.X, 0D);

                using (Transaction transaction = document.Database.TransactionManager.StartTransaction())
                {
                    BlockTableRecord currentSpace = (BlockTableRecord)transaction.GetObject(document.Database.CurrentSpaceId, OpenMode.ForWrite);
                    double tickLength = height * 0.8D;

                    Line tickA = new Line(a - normal * tickLength / 2D, a + normal * tickLength / 2D);
                    Line tickB = new Line(b - normal * tickLength / 2D, b + normal * tickLength / 2D);
                    currentSpace.AppendEntity(tickA);
                    transaction.AddNewlyCreatedDBObject(tickA, true);
                    currentSpace.AppendEntity(tickB);
                    transaction.AddNewlyCreatedDBObject(tickB, true);

                    DBText textA = new DBText();
                    textA.Position = a + normal * (height * 0.8D);
                    textA.TextString = label;
                    textA.Height = height;
                    textA.Justify = AttachmentPoint.BottomCenter;
                    textA.AlignmentPoint = textA.Position;
                    currentSpace.AppendEntity(textA);
                    transaction.AddNewlyCreatedDBObject(textA, true);

                    DBText textB = new DBText();
                    textB.Position = b + normal * (height * 0.8D);
                    textB.TextString = label;
                    textB.Height = height;
                    textB.Justify = AttachmentPoint.BottomCenter;
                    textB.AlignmentPoint = textB.Position;
                    currentSpace.AppendEntity(textB);
                    transaction.AddNewlyCreatedDBObject(textB, true);
                    transaction.Commit();
                }

                document.Editor.Regen();
                editor.WriteMessage("\n剖切符号绘制完成。\n");
            });
        }

        [CommandMethod("DLSYMSTAIR")]
        public void DrawStairArrow()
        {
            Run(delegate(Document document)
            {
                Editor editor = document.Editor;
                PromptPointOptions startOptions = new PromptPointOptions("\n指定楼梯线起点：");
                PromptPointResult startResult = editor.GetPoint(startOptions);
                if (startResult.Status != PromptStatus.OK)
                {
                    return;
                }

                PromptPointOptions endOptions = new PromptPointOptions("\n指定楼梯线终点（箭头指向）：");
                endOptions.UseBasePoint = true;
                endOptions.BasePoint = startResult.Value;
                PromptPointResult endResult = editor.GetPoint(endOptions);
                if (endResult.Status != PromptStatus.OK)
                {
                    return;
                }

                string label;
                if (!TryGetString(editor, "\n输入说明文字（如“上 18 级”）<上>：", true, out label))
                {
                    return;
                }

                double height;
                if (!TryGetPositiveDouble(editor, "\n文字高度 <3>：", true, 3D, out height))
                {
                    return;
                }

                Point3d start = startResult.Value;
                Point3d end = endResult.Value;
                Vector3d direction = end - start;
                if (direction.Length < 1E-6)
                {
                    editor.WriteMessage("\n两点重合。\n");
                    return;
                }

                direction = direction.GetNormal();
                Vector3d normal = new Vector3d(-direction.Y, direction.X, 0D);
                Point3d tail = end - direction * (height * 1.2D);
                double halfWidth = height * 0.35D;

                using (Transaction transaction = document.Database.TransactionManager.StartTransaction())
                {
                    BlockTableRecord currentSpace = (BlockTableRecord)transaction.GetObject(document.Database.CurrentSpaceId, OpenMode.ForWrite);
                    Line shaft = new Line(start, tail);
                    currentSpace.AppendEntity(shaft);
                    transaction.AddNewlyCreatedDBObject(shaft, true);

                    Solid head = CreateSolid(end, tail + normal * halfWidth, tail - normal * halfWidth);
                    currentSpace.AppendEntity(head);
                    transaction.AddNewlyCreatedDBObject(head, true);

                    if (!string.IsNullOrEmpty(label))
                    {
                        DBText text = new DBText();
                        text.Position = MidPoint(start, end) + normal * (height * 0.8D);
                        text.TextString = label;
                        text.Height = height;
                        text.Justify = AttachmentPoint.BottomCenter;
                        text.AlignmentPoint = text.Position;
                        text.Rotation = Math.Atan2(direction.Y, direction.X);
                        currentSpace.AppendEntity(text);
                        transaction.AddNewlyCreatedDBObject(text, true);
                    }

                    transaction.Commit();
                }

                document.Editor.Regen();
                editor.WriteMessage("\n楼梯箭头绘制完成。\n");
            });
        }

        internal static Solid CreateSolid(Point3d first, Point3d second, Point3d third)
        {
            Solid solid = new Solid(first, second, third, third);
            return solid;
        }

        private static Point3d MidPoint(Point3d a, Point3d b)
        {
            return new Point3d((a.X + b.X) / 2D, (a.Y + b.Y) / 2D, (a.Z + b.Z) / 2D);
        }

        private static void AddVertex(Point2dCollection collection, Point3d point)
        {
            collection.Add(new Point2d(point.X, point.Y));
        }

        private static void ApplyCenterLineType(Database database, Transaction transaction, ObjectId[] lineIds)
        {
            string[] candidates = new string[] { "CENTER", "CENTER2", "DASHDOT" };
            ObjectId centerTypeId = ObjectId.Null;
            try
            {
                LinetypeTable lineTypeTable = (LinetypeTable)transaction.GetObject(database.LinetypeTableId, OpenMode.ForRead);
                foreach (string name in candidates)
                {
                    if (lineTypeTable.Has(name))
                    {
                        centerTypeId = lineTypeTable[name];
                        break;
                    }
                }

                if (centerTypeId == ObjectId.Null)
                {
                    database.LoadLineTypeFile("CENTER", "acadiso.lin");
                    if (lineTypeTable.Has("CENTER"))
                    {
                        centerTypeId = lineTypeTable["CENTER"];
                    }
                }

                if (centerTypeId != ObjectId.Null)
                {
                    foreach (ObjectId lineId in lineIds)
                    {
                        Line line = transaction.GetObject(lineId, OpenMode.ForWrite, false) as Line;
                        if (line != null)
                        {
                            line.LinetypeId = centerTypeId;
                        }
                    }
                }
            }
            catch
            {
                // 线型文件不可用时保持 Continuous。
            }
        }

        private static bool AskYesNo(Editor editor, string message, bool defaultYes)
        {
            PromptKeywordOptions options = new PromptKeywordOptions(message);
            options.Keywords.Add("Y", "Y", "去除");
            options.Keywords.Add("N", "N", "不去除");
            options.AllowNone = true;
            PromptResult result = editor.GetKeywords(options);
            if (result.Status == PromptStatus.None)
            {
                return defaultYes;
            }

            if (result.Status != PromptStatus.OK)
            {
                return defaultYes;
            }

            return string.Equals(result.StringResult, "Y", StringComparison.OrdinalIgnoreCase);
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
