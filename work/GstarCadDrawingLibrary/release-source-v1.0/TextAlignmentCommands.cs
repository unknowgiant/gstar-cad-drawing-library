using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using Gssoft.Gscad.ApplicationServices;
using Gssoft.Gscad.DatabaseServices;
using Gssoft.Gscad.EditorInput;
using Gssoft.Gscad.Geometry;
using Gssoft.Gscad.Runtime;
using GcadApplication = Gssoft.Gscad.ApplicationServices.Application;

namespace GstarCadDrawingLibrary
{
    /// <summary>文字增强：对齐、合并、拆分、四则运算、去空格、删头尾、按内容选择。</summary>
    public sealed class TextAlignmentCommands
    {
        private static readonly Regex NumberPattern = new Regex(
            "[-+]?(?:\\d+(?:\\.\\d*)?|\\.\\d+)",
            RegexOptions.Compiled);

        [CommandMethod("DLTEXTALIGNU")]
        public void AlignTextHorizontal()
        {
            Run(delegate(Document document)
            {
                AlignTextByAxis(document, "\n指定对齐基准点（所有文字的 Y 坐标对齐到该点）：", true);
            });
        }

        [CommandMethod("DLTEXTALIGNL")]
        public void AlignTextVertical()
        {
            Run(delegate(Document document)
            {
                AlignTextByAxis(document, "\n指定对齐基准点（所有文字的 X 坐标对齐到该点）：", false);
            });
        }

        [CommandMethod("DLTEXTMERGE")]
        public void MergeTexts()
        {
            Run(delegate(Document document)
            {
                ObjectId[] selectedIds = GetSelection(document, "按连接顺序选择要合并的单行文字", false);
                if (selectedIds == null || selectedIds.Length < 2)
                {
                    document.Editor.WriteMessage("\n请至少选择两个单行文字。\n");
                    return;
                }

                string separator;
                if (!TryGetString(document.Editor, "\n输入连接符（直接回车使用空格）<>：", true, out separator))
                {
                    return;
                }

                string joined;
                Point3d anchor;
                double height;
                double rotation;
                string layer;
                bool ready = MergeTextsCore(document, selectedIds, separator, out joined, out anchor, out height, out rotation, out layer);
                if (!ready)
                {
                    document.Editor.WriteMessage("\n所选对象中缺少单行文字，合并已取消。\n");
                    return;
                }

                using (Transaction transaction = document.Database.TransactionManager.StartTransaction())
                {
                    BlockTableRecord currentSpace = (BlockTableRecord)transaction.GetObject(document.Database.CurrentSpaceId, OpenMode.ForWrite);
                    DBText merged = new DBText();
                    merged.Position = anchor;
                    merged.TextString = joined;
                    merged.Height = height;
                    merged.Rotation = rotation;
                    merged.Layer = layer;
                    currentSpace.AppendEntity(merged);
                    transaction.AddNewlyCreatedDBObject(merged, true);

                    foreach (ObjectId objectId in selectedIds)
                    {
                        DBText old = transaction.GetObject(objectId, OpenMode.ForWrite, false) as DBText;
                        if (old != null)
                        {
                            old.Erase();
                        }
                    }

                    transaction.Commit();
                }

                document.Editor.Regen();
                document.Editor.WriteMessage("\n已合并 " + selectedIds.Length + " 个文字：" + joined + "\n");
            });
        }

        [CommandMethod("DLTEXTSPLIT")]
        public void SplitText()
        {
            Run(delegate(Document document)
            {
                Editor editor = document.Editor;
                PromptEntityOptions entityOptions = new PromptEntityOptions("\n选择要拆分的单行文字：");
                entityOptions.SetRejectMessage("\n所选对象不是单行文字。");
                entityOptions.AddAllowedClass(typeof(DBText), true);
                PromptEntityResult entityResult = editor.GetEntity(entityOptions);
                if (entityResult.Status != PromptStatus.OK)
                {
                    return;
                }

                string separator;
                if (!TryGetString(editor, "\n输入分隔符（直接回车使用空格）<>：", true, out separator))
                {
                    return;
                }

                if (separator.Length == 0)
                {
                    separator = " ";
                }

                double gap;
                if (!TryGetPositiveDouble(editor, "\n行间距系数（字高的倍数）<1.6>：", true, 1.6D, out gap))
                {
                    return;
                }

                using (Transaction transaction = document.Database.TransactionManager.StartTransaction())
                {
                    DBText source = transaction.GetObject(entityResult.ObjectId, OpenMode.ForWrite, false) as DBText;
                    if (source == null)
                    {
                        editor.WriteMessage("\n所选对象无效。\n");
                        return;
                    }

                    string[] parts = source.TextString.Split(new string[] { separator }, StringSplitOptions.RemoveEmptyEntries);
                    if (parts.Length < 2)
                    {
                        editor.WriteMessage("\n文字中没有分隔符，无需拆分。\n");
                        return;
                    }

                    BlockTableRecord currentSpace = (BlockTableRecord)transaction.GetObject(document.Database.CurrentSpaceId, OpenMode.ForWrite);
                    double lineStep = source.Height * gap;
                    Vector3d down = Vector3d.YAxis.Negate().RotateBy(source.Rotation, Vector3d.ZAxis);
                    Point3d cursor = source.Position;
                    foreach (string part in parts)
                    {
                        DBText piece = new DBText();
                        piece.Position = cursor;
                        piece.TextString = part;
                        piece.Height = source.Height;
                        piece.Rotation = source.Rotation;
                        piece.WidthFactor = source.WidthFactor;
                        piece.Layer = source.Layer;
                        piece.TextStyleId = source.TextStyleId;
                        currentSpace.AppendEntity(piece);
                        transaction.AddNewlyCreatedDBObject(piece, true);
                        cursor = cursor + down * lineStep;
                    }

                    source.Erase();
                    transaction.Commit();
                    editor.WriteMessage("\n已拆分为 " + parts.Length + " 个文字。\n");
                }

                editor.Regen();
            });
        }

        [CommandMethod("DLTEXTMATH")]
        public void TextMath()
        {
            Run(delegate(Document document)
            {
                Editor editor = document.Editor;
                PromptKeywordOptions opOptions = new PromptKeywordOptions("\n选择运算 [加(+)/减(-)/乘(*)/除(/)] <加>：");
                opOptions.Keywords.Add("+", "+", "加");
                opOptions.Keywords.Add("-", "-", "减");
                opOptions.Keywords.Add("*", "*", "乘");
                opOptions.Keywords.Add("/", "/", "除");
                opOptions.AllowNone = true;
                PromptResult opResult = editor.GetKeywords(opOptions);
                if (opResult.Status != PromptStatus.OK && opResult.Status != PromptStatus.None)
                {
                    return;
                }

                string op = opResult.Status == PromptStatus.OK ? opResult.StringResult : "+";
                double operand;
                if (!TryGetDouble(editor, "\n输入操作数 <1000>：", true, 1000D, out operand))
                {
                    return;
                }

                int decimals;
                if (!TryGetPositiveInteger(editor, "\n结果保留小数位 <3>：", true, 3, out decimals) || decimals > 6)
                {
                    return;
                }

                ObjectId[] selectedIds = GetSelection(document, "选择要参与运算的文字", false);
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
                        DBObject value = transaction.GetObject(objectId, OpenMode.ForWrite, false);
                        DBText dbText = value as DBText;
                        MText mText = value as MText;
                        string original = dbText != null ? dbText.TextString : (mText == null ? null : mText.Contents);
                        if (string.IsNullOrEmpty(original))
                        {
                            skipped++;
                            continue;
                        }

                        string converted = ConvertNumbers(original, op, operand, decimals);
                        if (converted == null)
                        {
                            skipped++;
                            continue;
                        }

                        if (dbText != null)
                        {
                            dbText.TextString = converted;
                        }
                        else
                        {
                            mText.Contents = converted;
                        }

                        changed++;
                    }

                    transaction.Commit();
                }

                editor.Regen();
                editor.WriteMessage("\n四则运算完成：处理 " + changed + " 个文字，跳过 " + skipped + " 个（无数字或无法计算）。\n");
            });
        }

        [CommandMethod("DLTEXTTRIM")]
        public void TrimTextSpaces()
        {
            Run(delegate(Document document)
            {
                ObjectId[] selectedIds = GetSelection(document, "选择要去空格的文字", false);
                if (selectedIds == null)
                {
                    return;
                }

                int changed = 0;
                using (Transaction transaction = document.Database.TransactionManager.StartTransaction())
                {
                    foreach (ObjectId objectId in selectedIds)
                    {
                        DBObject value = transaction.GetObject(objectId, OpenMode.ForWrite, false);
                        DBText dbText = value as DBText;
                        MText mText = value as MText;
                        if (dbText != null)
                        {
                            string replaced = dbText.TextString.Replace(" ", string.Empty).Replace("\u3000", string.Empty);
                            if (replaced != dbText.TextString)
                            {
                                dbText.TextString = replaced;
                                changed++;
                            }
                        }
                        else if (mText != null)
                        {
                            string replaced = mText.Contents.Replace(" ", string.Empty).Replace("\u3000", string.Empty);
                            if (replaced != mText.Contents)
                            {
                                mText.Contents = replaced;
                                changed++;
                            }
                        }
                    }

                    transaction.Commit();
                }

                document.Editor.Regen();
                document.Editor.WriteMessage("\n已去除 " + changed + " 个文字中的空格。\n");
            });
        }

        [CommandMethod("DLTEXTDEL")]
        public void DeleteTextPart()
        {
            Run(delegate(Document document)
            {
                Editor editor = document.Editor;
                PromptKeywordOptions sideOptions = new PromptKeywordOptions("\n删除位置 [头部(Head)/尾部(Tail)] <尾部>：");
                sideOptions.Keywords.Add("H", "H", "头部");
                sideOptions.Keywords.Add("T", "T", "尾部");
                sideOptions.AllowNone = true;
                PromptResult sideResult = editor.GetKeywords(sideOptions);
                if (sideResult.Status != PromptStatus.OK && sideResult.Status != PromptStatus.None)
                {
                    return;
                }

                bool fromHead = sideResult.Status == PromptStatus.OK
                    && string.Equals(sideResult.StringResult, "H", StringComparison.OrdinalIgnoreCase);

                int count;
                if (!TryGetPositiveInteger(editor, "\n要删除的字符数 <1>：", true, 1, out count))
                {
                    return;
                }

                ObjectId[] selectedIds = GetSelection(document, "选择要删除头尾字符的文字", false);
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
                        DBObject value = transaction.GetObject(objectId, OpenMode.ForWrite, false);
                        DBText dbText = value as DBText;
                        MText mText = value as MText;
                        string original = dbText != null ? dbText.TextString : (mText == null ? null : mText.Contents);
                        if (string.IsNullOrEmpty(original) || (mText != null && mText.Contents.IndexOf("\\", StringComparison.Ordinal) >= 0))
                        {
                            skipped++;
                            continue;
                        }

                        string converted;
                        if (fromHead)
                        {
                            converted = original.Length <= count ? string.Empty : original.Substring(count);
                        }
                        else
                        {
                            converted = original.Length <= count ? string.Empty : original.Substring(0, original.Length - count);
                        }

                        if (dbText != null)
                        {
                            dbText.TextString = converted;
                        }
                        else
                        {
                            mText.Contents = converted;
                        }

                        changed++;
                    }

                    transaction.Commit();
                }

                editor.Regen();
                editor.WriteMessage("\n已处理 " + changed + " 个文字，跳过 " + skipped + " 个（文字过短或含格式代码）。\n");
            });
        }

        [CommandMethod("DLTEXTSEARCH")]
        public void SelectTextByContent()
        {
            Run(delegate(Document document)
            {
                Editor editor = document.Editor;
                string keyword;
                if (!TryGetString(editor, "\n输入查找内容：", false, out keyword))
                {
                    return;
                }

                PromptKeywordOptions modeOptions = new PromptKeywordOptions("\n匹配方式 [包含(C)/等于(E)/前缀(P)/后缀(S)] <包含>：");
                modeOptions.Keywords.Add("C", "C", "包含");
                modeOptions.Keywords.Add("E", "E", "等于");
                modeOptions.Keywords.Add("P", "P", "前缀");
                modeOptions.Keywords.Add("S", "S", "后缀");
                modeOptions.AllowNone = true;
                PromptResult modeResult = editor.GetKeywords(modeOptions);
                if (modeResult.Status != PromptStatus.OK && modeResult.Status != PromptStatus.None)
                {
                    return;
                }

                string mode = modeResult.Status == PromptStatus.OK ? modeResult.StringResult : "C";

                PromptSelectionResult allResult = editor.SelectAll();
                if (allResult.Status != PromptStatus.OK || allResult.Value == null)
                {
                    editor.WriteMessage("\n当前空间没有可选择的对象。\n");
                    return;
                }

                List<ObjectId> matches = new List<ObjectId>();
                using (Transaction transaction = document.Database.TransactionManager.StartTransaction())
                {
                    foreach (ObjectId objectId in allResult.Value.GetObjectIds())
                    {
                        DBObject value = transaction.GetObject(objectId, OpenMode.ForRead, false);
                        DBText dbText = value as DBText;
                        MText mText = value as MText;
                        string content = dbText != null ? dbText.TextString : (mText == null ? null : mText.Text);
                        if (string.IsNullOrEmpty(content))
                        {
                            continue;
                        }

                        if (IsMatch(content, keyword, mode))
                        {
                            matches.Add(objectId);
                        }
                    }

                    transaction.Commit();
                }

                editor.SetImpliedSelection(matches.ToArray());
                editor.WriteMessage("\n已选中 " + matches.Count + " 个包含“" + keyword + "”的文字对象。\n");
            });
        }

        private static bool IsMatch(string content, string keyword, string mode)
        {
            if (string.Equals(mode, "E", StringComparison.OrdinalIgnoreCase))
            {
                return string.Equals(content, keyword, StringComparison.CurrentCultureIgnoreCase);
            }

            if (string.Equals(mode, "P", StringComparison.OrdinalIgnoreCase))
            {
                return content.StartsWith(keyword, StringComparison.CurrentCultureIgnoreCase);
            }

            if (string.Equals(mode, "S", StringComparison.OrdinalIgnoreCase))
            {
                return content.EndsWith(keyword, StringComparison.CurrentCultureIgnoreCase);
            }

            return content.IndexOf(keyword, StringComparison.CurrentCultureIgnoreCase) >= 0;
        }

        private static string ConvertNumbers(string text, string op, double operand, int decimals)
        {
            bool anyConverted = false;
            string result = NumberPattern.Replace(
                text,
                delegate(Match match)
                {
                    double number;
                    if (!double.TryParse(
                        match.Value,
                        NumberStyles.Float,
                        CultureInfo.InvariantCulture,
                        out number))
                    {
                        return match.Value;
                    }

                    double calculated = number;
                    if (op == "+")
                    {
                        calculated = number + operand;
                    }
                    else if (op == "-")
                    {
                        calculated = number - operand;
                    }
                    else if (op == "*")
                    {
                        calculated = number * operand;
                    }
                    else if (op == "/")
                    {
                        if (Math.Abs(operand) < 1E-12)
                        {
                            return match.Value;
                        }

                        calculated = number / operand;
                    }

                    anyConverted = true;
                    return calculated.ToString("F" + decimals, CultureInfo.InvariantCulture);
                });

            return anyConverted ? result : null;
        }

        private static void AlignTextByAxis(Document document, string prompt, bool alignY)
        {
            Editor editor = document.Editor;
            PromptPointOptions baseOptions = new PromptPointOptions(prompt);
            PromptPointResult baseResult = editor.GetPoint(baseOptions);
            if (baseResult.Status != PromptStatus.OK)
            {
                return;
            }

            ObjectId[] selectedIds = GetSelection(document, "选择要对齐的文字", false);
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
                    DBObject value = transaction.GetObject(objectId, OpenMode.ForWrite, false);
                    DBText dbText = value as DBText;
                    MText mText = value as MText;
                    if (dbText != null)
                    {
                        Point3d position = dbText.Position;
                        Point3d moved = alignY
                            ? new Point3d(position.X, baseResult.Value.Y, position.Z)
                            : new Point3d(baseResult.Value.X, position.Y, position.Z);
                        dbText.Position = moved;
                        if (dbText.Justify != AttachmentPoint.BaseLeft)
                        {
                            Point3d alignment = dbText.AlignmentPoint;
                            dbText.AlignmentPoint = alignY
                                ? new Point3d(alignment.X, baseResult.Value.Y, alignment.Z)
                                : new Point3d(baseResult.Value.X, alignment.Y, alignment.Z);
                        }

                        changed++;
                    }
                    else if (mText != null)
                    {
                        Point3d location = mText.Location;
                        mText.Location = alignY
                            ? new Point3d(location.X, baseResult.Value.Y, location.Z)
                            : new Point3d(baseResult.Value.X, location.Y, location.Z);
                        changed++;
                    }
                    else
                    {
                        skipped++;
                    }
                }

                transaction.Commit();
            }

            editor.Regen();
            editor.WriteMessage(
                "\n文字对齐完成：调整 " + changed + " 个文字到基准"
                + (alignY ? "Y" : "X") + " = " + (alignY ? baseResult.Value.Y : baseResult.Value.X).ToString("0.###")
                + "，跳过 " + skipped + " 个非文字对象。\n");
        }

        private static bool MergeTextsCore(
            Document document,
            ObjectId[] selectedIds,
            string separator,
            out string joined,
            out Point3d anchor,
            out double height,
            out double rotation,
            out string layer)
        {
            joined = string.Empty;
            anchor = Point3d.Origin;
            height = 2.5D;
            rotation = 0D;
            layer = "0";

            List<string> parts = new List<string>();
            bool first = true;
            using (Transaction transaction = document.Database.TransactionManager.StartTransaction())
            {
                foreach (ObjectId objectId in selectedIds)
                {
                    DBText text = transaction.GetObject(objectId, OpenMode.ForRead, false) as DBText;
                    if (text == null)
                    {
                        continue;
                    }

                    if (first)
                    {
                        anchor = text.Position;
                        height = text.Height;
                        rotation = text.Rotation;
                        layer = text.Layer;
                        first = false;
                    }

                    parts.Add(text.TextString);
                }

                transaction.Commit();
            }

            if (parts.Count == 0 || first)
            {
                return false;
            }

            joined = string.Join(separator, parts.ToArray());
            return true;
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
