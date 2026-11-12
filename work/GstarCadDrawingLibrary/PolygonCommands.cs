using System;
using System.Collections.Generic;
using Gssoft.Gscad.ApplicationServices;
using Gssoft.Gscad.DatabaseServices;
using Gssoft.Gscad.EditorInput;
using Gssoft.Gscad.Geometry;
using Gssoft.Gscad.Runtime;
using GcadApplication = Gssoft.Gscad.ApplicationServices.Application;

namespace GstarCadDrawingLibrary
{
    /// <summary>
    /// 多边形绘制：正三角形/正四边形/正五边形/正六边形、五角星、圆、椭圆、
    /// 圆锥/圆柱/长方体（三维实体）、直线、连续曲线（样条）、梯形。
    /// </summary>
    public sealed class PolygonCommands
    {
        // ---------- 正多边形 ----------

        /// <summary>正三角形：中心点 + 外接圆半径。</summary>
        [CommandMethod("DLTRIANGLE")]
        public void DrawTriangle()
        {
            DrawRegularPolygon(3, "三角形");
        }

        /// <summary>正四边形（正方形）：中心点 + 外接圆半径。</summary>
        [CommandMethod("DLSQUARE")]
        public void DrawSquare()
        {
            DrawRegularPolygon(4, "四边形");
        }

        /// <summary>正五边形：中心点 + 外接圆半径。</summary>
        [CommandMethod("DLPENTAGON")]
        public void DrawPentagon()
        {
            DrawRegularPolygon(5, "五边形");
        }

        /// <summary>正六边形：中心点 + 外接圆半径。</summary>
        [CommandMethod("DLHEXA")]
        public void DrawHexagon()
        {
            DrawRegularPolygon(6, "六边形");
        }

        private static void DrawRegularPolygon(int sides, string shapeName)
        {
            Run(delegate(Document document)
            {
                Editor editor = document.Editor;
                PromptPointResult centerResult = editor.GetPoint(
                    new PromptPointOptions("\n指定正" + shapeName + "中心点："));
                if (centerResult.Status != PromptStatus.OK)
                {
                    return;
                }

                double radius = PromptRadius(editor, centerResult.Value, "\n指定外接圆半径：");
                if (radius <= 0D)
                {
                    editor.WriteMessage("\n未输入有效半径，命令结束。\n");
                    return;
                }

                List<Point2d> vertices = new List<Point2d>();
                for (int i = 0; i < sides; i++)
                {
                    // 第一个顶点在正上方，顺时针排列。
                    double angle = (Math.PI / 2D) + (i * 2D * Math.PI / sides);
                    vertices.Add(new Point2d(
                        centerResult.Value.X + radius * Math.Cos(angle),
                        centerResult.Value.Y + radius * Math.Sin(angle)));
                }

                AppendClosedPolyline(document, vertices);
                editor.WriteMessage("\n正" + shapeName + "绘制完成（边数 " + sides + "）。\n");
            });
        }

        // ---------- 五角星 ----------

        /// <summary>五角星：中心点 + 外接圆半径，尖角朝上。</summary>
        [CommandMethod("DLSTAR")]
        public void DrawStar()
        {
            Run(delegate(Document document)
            {
                Editor editor = document.Editor;
                PromptPointResult centerResult = editor.GetPoint(
                    new PromptPointOptions("\n指定五角星中心点："));
                if (centerResult.Status != PromptStatus.OK)
                {
                    return;
                }

                double outer = PromptRadius(editor, centerResult.Value, "\n指定五角星外接圆半径：");
                if (outer <= 0D)
                {
                    editor.WriteMessage("\n未输入有效半径，命令结束。\n");
                    return;
                }

                // 内半径按黄金比例内切：r = R × sin(18°)/sin(54°) ≈ 0.382R
                double inner = outer * 0.381966D;
                List<Point2d> vertices = new List<Point2d>();
                for (int i = 0; i < 10; i++)
                {
                    bool isOuter = i % 2 == 0;
                    double angle = (Math.PI / 2D) + (i * Math.PI / 5D);
                    double r = isOuter ? outer : inner;
                    vertices.Add(new Point2d(
                        centerResult.Value.X + r * Math.Cos(angle),
                        centerResult.Value.Y + r * Math.Sin(angle)));
                }

                AppendClosedPolyline(document, vertices);
                editor.WriteMessage("\n五角星绘制完成。\n");
            });
        }

        // ---------- 圆与椭圆 ----------

        /// <summary>圆：圆心 + 半径。</summary>
        [CommandMethod("DLCIRCLE")]
        public void DrawCircle()
        {
            Run(delegate(Document document)
            {
                Editor editor = document.Editor;
                PromptPointResult centerResult = editor.GetPoint(new PromptPointOptions("\n指定圆心："));
                if (centerResult.Status != PromptStatus.OK)
                {
                    return;
                }

                double radius = PromptRadius(editor, centerResult.Value, "\n指定半径：");
                if (radius <= 0D)
                {
                    editor.WriteMessage("\n未输入有效半径，命令结束。\n");
                    return;
                }

                AppendEntity(document, new Circle(centerResult.Value, Vector3d.ZAxis, radius));
                editor.WriteMessage("\n圆绘制完成。\n");
            });
        }

        /// <summary>椭圆：中心 + 长轴端点 + 短轴半径。</summary>
        [CommandMethod("DLELLIPSE")]
        public void DrawEllipse()
        {
            Run(delegate(Document document)
            {
                Editor editor = document.Editor;
                PromptPointResult centerResult = editor.GetPoint(new PromptPointOptions("\n指定椭圆中心点："));
                if (centerResult.Status != PromptStatus.OK)
                {
                    return;
                }

                PromptPointOptions majorOptions = new PromptPointOptions("\n指定长轴端点：");
                majorOptions.UseBasePoint = true;
                majorOptions.BasePoint = centerResult.Value;
                PromptPointResult majorResult = editor.GetPoint(majorOptions);
                if (majorResult.Status != PromptStatus.OK)
                {
                    return;
                }

                double a = Math.Sqrt(
                    Math.Pow(majorResult.Value.X - centerResult.Value.X, 2D)
                    + Math.Pow(majorResult.Value.Y - centerResult.Value.Y, 2D));
                if (a <= 0D)
                {
                    editor.WriteMessage("\n长轴长度无效，命令结束。\n");
                    return;
                }

                double b = PromptRadius(editor, centerResult.Value, "\n指定短轴半径 <" + (a / 2D).ToString("0.##") + ">：");
                if (b <= 0D)
                {
                    b = a / 2D;
                }

                if (b > a)
                {
                    // 短轴不能大于长轴：自动交换长短轴，保证可绘制。
                    double temp = a;
                    a = b;
                    b = temp;
                }

                Vector3d majorVector = new Vector3d(
                    majorResult.Value.X - centerResult.Value.X,
                    majorResult.Value.Y - centerResult.Value.Y,
                    majorResult.Value.Z - centerResult.Value.Z);
                double ratio = b / a;
                AppendEntity(document, new Ellipse(
                    centerResult.Value, Vector3d.ZAxis, majorVector, ratio, 0D, 2D * Math.PI));
                editor.WriteMessage("\n椭圆绘制完成。\n");
            });
        }

        // ---------- 三维实体 ----------

        /// <summary>圆锥：底面中心 + 半径 + 高度。</summary>
        [CommandMethod("DLCONE")]
        public void DrawCone()
        {
            DrawFrustum("圆锥", 0D);
        }

        /// <summary>圆柱：底面中心 + 半径 + 高度。</summary>
        [CommandMethod("DLCYLINDER")]
        public void DrawCylinder()
        {
            DrawFrustum("圆柱", -1D);
        }

        private static void DrawFrustum(string shapeName, double topRadiusFlag)
        {
            Run(delegate(Document document)
            {
                Editor editor = document.Editor;
                PromptPointResult baseResult = editor.GetPoint(
                    new PromptPointOptions("\n指定" + shapeName + "底面中心点："));
                if (baseResult.Status != PromptStatus.OK)
                {
                    return;
                }

                double radius = PromptRadius(editor, baseResult.Value, "\n指定底面半径：");
                if (radius <= 0D)
                {
                    editor.WriteMessage("\n未输入有效半径，命令结束。\n");
                    return;
                }

                double height = PromptDistance(editor, baseResult.Value, "\n指定高度：");
                if (height <= 0D)
                {
                    editor.WriteMessage("\n未输入有效高度，命令结束。\n");
                    return;
                }

                Solid3d solid = new Solid3d();
                if (topRadiusFlag < 0D)
                {
                    // 圆柱：顶半径 = 底半径
                    solid.CreateFrustum(height, radius, radius, radius);
                }
                else
                {
                    // 圆锥：顶半径 = 0
                    solid.CreateFrustum(height, radius, radius, 0D);
                }

                AlignSolid(solid, SolidReference.BottomCenter, baseResult.Value);
                AppendEntity(document, solid);
                ApplyConceptualLook(document);
                editor.WriteMessage("\n" + shapeName + "绘制完成（半径 " + radius.ToString("0.##") + "，高度 " + height.ToString("0.##") + "）。\n");
            });
        }

        /// <summary>长方体：底面角点 + 对角点 + 高度。</summary>
        [CommandMethod("DLBOX")]
        public void DrawBox()
        {
            Run(delegate(Document document)
            {
                Editor editor = document.Editor;
                PromptPointResult cornerResult = editor.GetPoint(
                    new PromptPointOptions("\n指定长方体底面第一角点："));
                if (cornerResult.Status != PromptStatus.OK)
                {
                    return;
                }

                PromptPointOptions otherOptions = new PromptPointOptions("\n指定底面对角点：");
                otherOptions.UseBasePoint = true;
                otherOptions.BasePoint = cornerResult.Value;
                PromptPointResult otherResult = editor.GetPoint(otherOptions);
                if (otherResult.Status != PromptStatus.OK)
                {
                    return;
                }

                double sizeX = Math.Abs(otherResult.Value.X - cornerResult.Value.X);
                double sizeY = Math.Abs(otherResult.Value.Y - cornerResult.Value.Y);
                if (sizeX <= 0D || sizeY <= 0D)
                {
                    editor.WriteMessage("\n底面尺寸无效，命令结束。\n");
                    return;
                }

                double height = PromptDistance(editor, cornerResult.Value, "\n指定高度：");
                if (height <= 0D)
                {
                    editor.WriteMessage("\n未输入有效高度，命令结束。\n");
                    return;
                }

                Solid3d solid = new Solid3d();
                solid.CreateBox(sizeX, sizeY, height);
                AlignSolid(solid, SolidReference.MinCorner, new Point3d(
                    Math.Min(cornerResult.Value.X, otherResult.Value.X),
                    Math.Min(cornerResult.Value.Y, otherResult.Value.Y),
                    Math.Min(cornerResult.Value.Z, otherResult.Value.Z)));
                AppendEntity(document, solid);
                ApplyConceptualLook(document);
                editor.WriteMessage("\n长方体绘制完成（"
                    + sizeX.ToString("0.##") + " × " + sizeY.ToString("0.##") + " × " + height.ToString("0.##") + "）。\n");
            });
        }

        /// <summary>球体：中心点 + 半径。</summary>
        [CommandMethod("DLSPHERE")]
        public void DrawSphere()
        {
            Run(delegate(Document document)
            {
                Editor editor = document.Editor;
                PromptPointResult centerResult = editor.GetPoint(
                    new PromptPointOptions("\n指定球体中心点："));
                if (centerResult.Status != PromptStatus.OK)
                {
                    return;
                }

                double radius = PromptRadius(editor, centerResult.Value, "\n指定球体半径：");
                if (radius <= 0D)
                {
                    editor.WriteMessage("\n未输入有效半径，命令结束。\n");
                    return;
                }

                Solid3d solid = new Solid3d();
                solid.CreateSphere(radius);
                AlignSolid(solid, SolidReference.Center, centerResult.Value);
                AppendEntity(document, solid);
                ApplyConceptualLook(document);
                editor.WriteMessage("\n球体绘制完成（半径 " + radius.ToString("0.##") + "）。\n");
            });
        }

        /// <summary>空心球：中心点 + 外半径 + 壁厚（外球减内球的壳体）。</summary>
        [CommandMethod("DLHSPHERE")]
        public void DrawHollowSphere()
        {
            Run(delegate(Document document)
            {
                Editor editor = document.Editor;
                PromptPointResult centerResult = editor.GetPoint(
                    new PromptPointOptions("\n指定空心球中心点："));
                if (centerResult.Status != PromptStatus.OK)
                {
                    return;
                }

                double outerRadius = PromptRadius(editor, centerResult.Value, "\n指定外半径：");
                if (outerRadius <= 0D)
                {
                    editor.WriteMessage("\n未输入有效半径，命令结束。\n");
                    return;
                }

                double wall = PromptDistance(editor, centerResult.Value, "\n指定壁厚 <" + (outerRadius / 10D).ToString("0.##") + ">：");
                if (wall <= 0D || wall >= outerRadius)
                {
                    wall = outerRadius / 10D;
                }

                double innerRadius = outerRadius - wall;
                if (innerRadius <= 0D)
                {
                    editor.WriteMessage("\n壁厚不小于外半径，无法生成空心球。\n");
                    return;
                }

                Solid3d shell = new Solid3d();
                shell.CreateSphere(outerRadius);
                Solid3d core = new Solid3d();
                core.CreateSphere(innerRadius);
                shell.BooleanOperation(BooleanOperationType.BoolSubtract, core);
                core.Dispose();
                AlignSolid(shell, SolidReference.Center, centerResult.Value);
                AppendEntity(document, shell);
                ApplyConceptualLook(document);
                editor.WriteMessage("\n空心球绘制完成（外半径 " + outerRadius.ToString("0.##")
                    + "，壁厚 " + wall.ToString("0.##") + "）。\n");
            });
        }

        /// <summary>圆环（平面填充圆环）：中心点 + 内径 + 外径（同 CAD 的 DONUT 交互）。</summary>
        [CommandMethod("DLDONUT")]
        public void DrawDonut()
        {
            Run(delegate(Document document)
            {
                Editor editor = document.Editor;
                PromptPointResult centerResult = editor.GetPoint(
                    new PromptPointOptions("\n指定圆环中心点："));
                if (centerResult.Status != PromptStatus.OK)
                {
                    return;
                }

                PromptDistanceOptions innerOptions = new PromptDistanceOptions("\n指定内径 <0.5>：");
                innerOptions.UseBasePoint = true;
                innerOptions.BasePoint = centerResult.Value;
                innerOptions.DefaultValue = 0.5D;
                innerOptions.UseDefaultValue = true;
                innerOptions.AllowZero = true;
                innerOptions.AllowNegative = false;
                PromptDoubleResult innerResult = editor.GetDistance(innerOptions);
                if (innerResult.Status != PromptStatus.OK)
                {
                    return;
                }

                PromptDistanceOptions outerOptions = new PromptDistanceOptions("\n指定外径 <1>：");
                outerOptions.UseBasePoint = true;
                outerOptions.BasePoint = centerResult.Value;
                outerOptions.DefaultValue = 1D;
                outerOptions.UseDefaultValue = true;
                outerOptions.AllowZero = false;
                outerOptions.AllowNegative = false;
                PromptDoubleResult outerResult = editor.GetDistance(outerOptions);
                if (outerResult.Status != PromptStatus.OK)
                {
                    return;
                }

                double inner = innerResult.Value;
                double outer = outerResult.Value;
                if (outer <= inner)
                {
                    editor.WriteMessage("\n外径必须大于内径，命令结束。\n");
                    return;
                }

                // 两条半圆弧（凸度=1）+ 全局宽度 = CAD 原生 DONUT 的本质结构。
                // 凸度用 SetBulgeAt 显式设置（部分宿主不识别 AddVertexAt 的凸度参数）。
                double midRadius = (outer + inner) / 4D;
                double width = (outer - inner) / 2D;
                Polyline polyline = new Polyline(2);
                polyline.AddVertexAt(0, new Point2d(centerResult.Value.X - midRadius, centerResult.Value.Y), 0D, 0D, 0D);
                polyline.AddVertexAt(1, new Point2d(centerResult.Value.X + midRadius, centerResult.Value.Y), 0D, 0D, 0D);
                polyline.SetBulgeAt(0, 1D);
                polyline.SetBulgeAt(1, 1D);
                polyline.Closed = true;
                polyline.ConstantWidth = width;
                AppendEntity(document, polyline);
                editor.WriteMessage("\n圆环绘制完成（内径 " + inner.ToString("0.##")
                    + "，外径 " + outer.ToString("0.##") + "）。\n");
            });
        }

        /// <summary>立体圆环（三维圆环实体）：中心点 + 圆环半径 + 管半径。</summary>
        [CommandMethod("DLTORUS")]
        public void DrawTorus()
        {
            Run(delegate(Document document)
            {
                Editor editor = document.Editor;
                PromptPointResult centerResult = editor.GetPoint(
                    new PromptPointOptions("\n指定立体圆环中心点："));
                if (centerResult.Status != PromptStatus.OK)
                {
                    return;
                }

                double majorRadius = PromptRadius(editor, centerResult.Value, "\n指定圆环半径（中心到管中心）：");
                if (majorRadius <= 0D)
                {
                    editor.WriteMessage("\n未输入有效半径，命令结束。\n");
                    return;
                }

                double minorRadius = PromptRadius(
                    editor, centerResult.Value,
                    "\n指定管半径 <" + (majorRadius / 4D).ToString("0.##") + ">：");
                if (minorRadius <= 0D)
                {
                    minorRadius = majorRadius / 4D;
                }

                if (minorRadius >= majorRadius)
                {
                    editor.WriteMessage("\n管半径必须小于圆环半径，命令结束。\n");
                    return;
                }

                Solid3d solid = new Solid3d();
                solid.CreateTorus(majorRadius, minorRadius);
                AlignSolid(solid, SolidReference.Center, centerResult.Value);
                AppendEntity(document, solid);
                ApplyConceptualLook(document);
                editor.WriteMessage("\n立体圆环绘制完成（圆环半径 " + majorRadius.ToString("0.##")
                    + "，管半径 " + minorRadius.ToString("0.##") + "）。\n");
            });
        }

        // ---------- 直线与连续曲线 ----------

        /// <summary>直线：连续两点连线，回车结束（每段一条独立直线）。</summary>
        [CommandMethod("DLLINE")]
        public void DrawLine()
        {
            Run(delegate(Document document)
            {
                Editor editor = document.Editor;
                PromptPointResult startResult = editor.GetPoint(new PromptPointOptions("\n指定直线起点："));
                if (startResult.Status != PromptStatus.OK)
                {
                    return;
                }

                Point3d current = startResult.Value;
                int count = 0;
                while (true)
                {
                    PromptPointOptions nextOptions = new PromptPointOptions("\n指定下一点（回车结束）：");
                    nextOptions.UseBasePoint = true;
                    nextOptions.BasePoint = current;
                    PromptPointResult nextResult = editor.GetPoint(nextOptions);
                    if (nextResult.Status != PromptStatus.OK)
                    {
                        break;
                    }

                    AppendEntity(document, new Line(current, nextResult.Value));
                    current = nextResult.Value;
                    count++;
                }

                editor.WriteMessage("\n直线绘制完成，共 " + count + " 段。\n");
            });
        }

        /// <summary>连续曲线：连续拾取拟合点，回车结束，生成一条样条曲线。</summary>
        [CommandMethod("DLSPLINE")]
        public void DrawSpline()
        {
            Run(delegate(Document document)
            {
                Editor editor = document.Editor;
                Point3dCollection points = new Point3dCollection();
                while (true)
                {
                    PromptPointOptions options = new PromptPointOptions(
                        points.Count == 0 ? "\n指定曲线起点：" : "\n指定下一点（至少 3 点，回车结束）：");
                    if (points.Count > 0)
                    {
                        options.UseBasePoint = true;
                        options.BasePoint = points[points.Count - 1];
                    }

                    PromptPointResult result = editor.GetPoint(options);
                    if (result.Status != PromptStatus.OK)
                    {
                        break;
                    }

                    points.Add(result.Value);
                }

                if (points.Count < 3)
                {
                    editor.WriteMessage("\n拟合点不足 3 个，连续曲线未生成。\n");
                    return;
                }

                // 拟合点生成三次样条曲线。
                AppendEntity(document, new Spline(points, 4, 0D));
                editor.WriteMessage("\n连续曲线绘制完成（拟合点 " + points.Count + " 个）。\n");
            });
        }

        // ---------- 梯形 ----------

        /// <summary>梯形：依次拾取 4 个顶点（左下 → 右下 → 右上 → 左上）。</summary>
        [CommandMethod("DLTRAPEZOID")]
        public void DrawTrapezoid()
        {
            Run(delegate(Document document)
            {
                Editor editor = document.Editor;
                Point3d[] corners = new Point3d[4];
                string[] hints = new string[]
                {
                    "左下点", "右下点", "右上点", "左上点"
                };

                Point3d? lastPoint = null;
                for (int i = 0; i < 4; i++)
                {
                    PromptPointOptions options = new PromptPointOptions("\n指定梯形" + hints[i] + "：");
                    if (lastPoint.HasValue)
                    {
                        options.UseBasePoint = true;
                        options.BasePoint = lastPoint.Value;
                    }

                    PromptPointResult result = editor.GetPoint(options);
                    if (result.Status != PromptStatus.OK)
                    {
                        editor.WriteMessage("\n顶点不足，梯形未绘制。\n");
                        return;
                    }

                    corners[i] = result.Value;
                    lastPoint = result.Value;
                }

                List<Point2d> vertices = new List<Point2d>();
                for (int i = 0; i < 4; i++)
                {
                    vertices.Add(new Point2d(corners[i].X, corners[i].Y));
                }

                AppendClosedPolyline(document, vertices);
                editor.WriteMessage("\n梯形绘制完成。\n");
            });
        }

        // ---------- 辅助方法 ----------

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

        private static double PromptRadius(Editor editor, Point3d basePoint, string message)
        {
            PromptDistanceOptions options = new PromptDistanceOptions(message);
            options.UseBasePoint = true;
            options.BasePoint = basePoint;
            options.AllowZero = false;
            options.AllowNegative = false;
            PromptDoubleResult result = editor.GetDistance(options);
            if (result.Status == PromptStatus.OK)
            {
                return result.Value;
            }

            return 0D;
        }

        private static double PromptDistance(Editor editor, Point3d basePoint, string message)
        {
            PromptDistanceOptions options = new PromptDistanceOptions(message);
            options.UseBasePoint = true;
            options.BasePoint = basePoint;
            options.AllowZero = false;
            options.AllowNegative = false;
            PromptDoubleResult result = editor.GetDistance(options);
            if (result.Status == PromptStatus.OK)
            {
                return result.Value;
            }

            return 0D;
        }

        private static void AppendClosedPolyline(Document document, List<Point2d> vertices)
        {
            Polyline polyline = new Polyline(vertices.Count);
            for (int i = 0; i < vertices.Count; i++)
            {
                polyline.AddVertexAt(i, vertices[i], 0D, 0D, 0D);
            }

            polyline.Closed = true;
            AppendEntity(document, polyline);
        }

        /// <summary>
        /// 三维实体绘制完成后应用立体显示：当前视口切“概念”视觉样式 + 西南等轴测视角，
        /// 否则二维线框模式下实体只显示轮廓线，看不出立体效果。
        /// </summary>
        private static void ApplyConceptualLook(Document document)
        {
            try
            {
                using (Transaction transaction = document.Database.TransactionManager.StartTransaction())
                {
                    ViewportTable viewportTable = (ViewportTable)transaction.GetObject(
                        document.Database.ViewportTableId, OpenMode.ForRead);
                    ViewportTableRecord viewport = (ViewportTableRecord)transaction.GetObject(
                        viewportTable["*Active"], OpenMode.ForWrite);
                    ObjectId styleId = FindConceptualStyleId(transaction, document.Database);
                    if (styleId != ObjectId.Null)
                    {
                        viewport.VisualStyleId = styleId;
                    }

                    // 西南等轴测视角（从东南上方观察）。
                    viewport.ViewDirection = new Vector3d(-1D, -1D, 1D);
                    transaction.Commit();
                }

                document.Editor.Regen();
            }
            catch
            {
                // 显示模式切换失败不影响实体绘制结果。
            }
        }

        /// <summary>从视觉样式字典中查找“概念”样式的 ObjectId。</summary>
        private static ObjectId FindConceptualStyleId(Transaction transaction, Database database)
        {
            try
            {
                DBDictionary dictionary = (DBDictionary)transaction.GetObject(
                    database.VisualStyleDictionaryId, OpenMode.ForRead);
                foreach (DBDictionaryEntry entry in dictionary)
                {
                    DBVisualStyle style = transaction.GetObject(entry.Value, OpenMode.ForRead) as DBVisualStyle;
                    if (style != null && style.Type == Gssoft.Gscad.GraphicsInterface.VisualStyleType.Conceptual)
                    {
                        return style.ObjectId;
                    }
                }
            }
            catch
            {
                // 字典遍历失败返回空。
            }

            return ObjectId.Null;
        }

        private enum SolidReference
        {
            /// <summary>实体几何中心（球、圆环等对称实体）。</summary>
            Center,
            /// <summary>包围盒底面中心（圆柱、圆锥，底面朝 -Z）。</summary>
            BottomCenter,
            /// <summary>包围盒最小角点（长方体）。</summary>
            MinCorner
        }

        /// <summary>
        /// 将实体按参考点对齐到目标点：创建后读取实际包围盒计算当前参考点，
        /// 平移使参考点落在目标位置——不依赖宿主 Create 系列的参考点约定（各实现存在差异）。
        /// </summary>
        private static void AlignSolid(Solid3d solid, SolidReference reference, Point3d target)
        {
            Extents3d extents = solid.GeometricExtents;
            double midX = (extents.MinPoint.X + extents.MaxPoint.X) / 2D;
            double midY = (extents.MinPoint.Y + extents.MaxPoint.Y) / 2D;
            Point3d current;
            if (reference == SolidReference.BottomCenter)
            {
                current = new Point3d(midX, midY, extents.MinPoint.Z);
            }
            else if (reference == SolidReference.MinCorner)
            {
                current = extents.MinPoint;
            }
            else
            {
                current = new Point3d(midX, midY, (extents.MinPoint.Z + extents.MaxPoint.Z) / 2D);
            }

            solid.TransformBy(Matrix3d.Displacement(new Vector3d(
                target.X - current.X, target.Y - current.Y, target.Z - current.Z)));
        }

        private static void AppendEntity(Document document, Entity entity)
        {
            using (Transaction transaction = document.Database.TransactionManager.StartTransaction())
            {
                BlockTableRecord currentSpace =
                    (BlockTableRecord)transaction.GetObject(
                        document.Database.CurrentSpaceId, OpenMode.ForWrite);
                currentSpace.AppendEntity(entity);
                transaction.AddNewlyCreatedDBObject(entity, true);
                transaction.Commit();
            }
        }
    }
}