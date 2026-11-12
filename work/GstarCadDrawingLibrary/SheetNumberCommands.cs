using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Text;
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
    /// 图号编排（v2.9 新增）：按 Excel 台账（站名|图号|张数）逐站替换图号基号，
    /// 并按站内横向顺序逐张重编页码 (n/N)，页码保留原有全角/半角与补零风格。
    /// </summary>
    public sealed class SheetNumberCommands
    {
        private static readonly Regex NumberPatternRegex = new Regex("^\\d{4}[A-Za-z]{2,8}\\d{2,}");
        private static readonly Regex PagePartRegex = new Regex("[（(](\\d{1,3})([/_])(\\d{1,3})[）)]\\s*$");

        /// <summary>最近一次扫描的块内文字样本（诊断用，仅参数文件模式输出到跟踪日志）。</summary>
        private static readonly List<string> LastScanSamples = new List<string>();
        private static readonly Regex MTextWrapperRegex = new Regex("^(\\{\\\\[^;}]{1,40};)(.*)\\}$", RegexOptions.Singleline);

        internal sealed class LabelInfo
        {
            public double X;
            public double Y;
            public string Name;
        }

        internal sealed class FrameInfo
        {
            public double X;
            public double Y;
        }

        internal sealed class SheetEntry
        {
            public ObjectId Id;
            public bool IsMText;
            public string Raw;
            public string Displayed;
            public double X;
            public double Y;
            public string PageStyle;   // 原页码风格描述
            public string OpenParen = "(";
            public string CloseParen = ")";
            public string Separator = "/";
            public int PadWidth = 1;
            public bool HasPage;
        }

        internal sealed class StationRow
        {
            public double Y;
            public List<SheetEntry> Sheets = new List<SheetEntry>();
            public string StationName;

            /// <summary>该站图框数（闭合矩形外层多段线，图号缺失时兜底计数）。</summary>
            public int FrameCount;
        }

        internal sealed class MapRow
        {
            public string Station;
            public string BaseNumber;
            public int? Count;
            // 台账若直接填了带页码的完整图号（如 ...-001(1/8)），剥离后保留其页码风格供图面未带页码时沿用
            public bool HasPageStyle;
            public string OpenParen = "(";
            public string CloseParen = ")";
            public string Separator = "/";
            public int PadWidth = 1;
        }

        internal sealed class PlanItem
        {
            public string Station;
            public int SheetIndex;
            public int Total;
            public ObjectId TargetId;
            public bool IsMText;
            public string OldDisplay;
            public string NewDisplay;
            public string NewRaw;
            public string Status;
            public string Detail;
        }

#if TEST_CMDS10
        [CommandMethod("DLNUMS8")]
#elif TEST_CMDS9
        [CommandMethod("DLNUMS7")]
#elif TEST_CMDS5
        [CommandMethod("DLNUMS6")]
#elif TEST_CMDS4
        [CommandMethod("DLNUMS5")]
#elif TEST_CMDS3
        [CommandMethod("DLNUMS4")]
#elif TEST_CMDS
        [CommandMethod("DLNUMS2")]
#else
        [CommandMethod("DLNUMSHEET")]
#endif
        public void ArrangeSheetNumbers()
        {
            Run(delegate(Document document)
            {
                string filePath;
                bool wholeDrawing;
                bool containsMatch;
                bool skipPreview;
                int startPage;
                bool useOrder;
                // 自动化钩子：存在参数文件时跳过对话框（key=value：doc/csv/scope/match/preview/start/order）
                string expectedDoc;
                if (TryLoadArgsFile(out filePath, out wholeDrawing, out containsMatch, out skipPreview, out startPage, out useOrder, out expectedDoc))
                {
                    string actualDoc = document.Name;
                    try
                    {
                        actualDoc = Path.GetFileName(document.Name);
                    }
                    catch
                    {
                    }
                    if (string.IsNullOrEmpty(actualDoc))
                    {
                        actualDoc = document.Name;
                    }
                    string expectedShort = expectedDoc;
                    try
                    {
                        expectedShort = Path.GetFileName(expectedDoc);
                    }
                    catch
                    {
                    }
                    if (string.IsNullOrEmpty(expectedShort))
                    {
                        expectedShort = expectedDoc;
                    }
                    if (!string.IsNullOrEmpty(expectedShort) &&
                        !string.Equals(actualDoc, expectedShort, StringComparison.OrdinalIgnoreCase))
                    {
                        document.Editor.WriteMessage(
                            "\n[图号编排] 目标文档不匹配（当前 " + document.Name + "，要求 " + expectedDoc + "），已取消。\n");
                        return;
                    }
                }
                else
                {
                    using (SheetNumberDialog dialog = new SheetNumberDialog())
                    {
                        if (dialog.ShowDialog() != DialogResult.OK)
                        {
                            return;
                        }
                        filePath = dialog.DataFilePath;
                        wholeDrawing = dialog.WholeDrawing;
                        containsMatch = dialog.ContainsMatch;
                        startPage = dialog.StartPage;
                        useOrder = dialog.UseOrder;
                        skipPreview = false;
                    }
                }

                if (startPage < 1)
                {
                    startPage = 1;
                }

                List<MapRow> mapping = LoadMapping(filePath);
                if (mapping.Count == 0)
                {
                    MessageBox.Show("数据源中没有有效行（需要：站名、图号两列，张数可选）。", "图号编排",
                        MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }

                Editor editor = document.Editor;
                ObjectId[] selectionIds = null;
                if (!wholeDrawing)
                {
                    PromptSelectionOptions selectionOptions = new PromptSelectionOptions();
                    selectionOptions.MessageForAdding = "\n框选要编排图号的范围：";
                    selectionOptions.MessageForRemoval = "\n移除对象：";
                    selectionOptions.RejectObjectsOnLockedLayers = true;
                    PromptSelectionResult selectionResult = editor.GetSelection(selectionOptions);
                    if (selectionResult.Status != PromptStatus.OK || selectionResult.Value == null)
                    {
                        return;
                    }
                    selectionIds = selectionResult.Value.GetObjectIds();
                }

                List<SheetEntry> sheets;
                List<LabelInfo> labels;
                List<FrameInfo> frames;
                CollectSheetData(document.Database, selectionIds, out sheets, out labels, out frames);

                if (labels.Count == 0 && !useOrder)
                {
                    MessageBox.Show("未找到「站名标注」图层的文字。\n\n本功能按合并图纸时标注的站名对应 Excel 行；请先用「图纸合并」生成带站名标注的图纸，或勾选「按台账顺序直接编排」。",
                        "图号编排", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }

                List<StationRow> rows = ClusterRows(sheets, labels, useOrder);
                if (rows.Count == 0)
                {
                    MessageBox.Show("范围内没有识别到图号文字（需以 4 位年份+字母开头的项目编号样式，如 2025HACT0048...）。", "图号编排",
                        MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }

                // 统一按图面从上到下排序，顺序对齐时即按此顺序对台账行
                rows.Sort(delegate(StationRow a, StationRow b) { return b.Y.CompareTo(a.Y); });

                List<PlanItem> items = BuildPlan(rows, mapping, containsMatch, startPage, useOrder);
                int executable = 0;
                foreach (PlanItem item in items)
                {
                    if (item.Status == "将执行")
                    {
                        executable++;
                    }
                }
                if (executable == 0)
                {
                    MessageBox.Show(useOrder
                            ? "没有可执行的改动（台账行数不足，或图号已与台账一致，详见日志）。"
                            : "没有可执行的改动（站名与 Excel 数据源不匹配，详见日志）。",
                        "图号编排", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    WriteLog(items, mapping, rows);
                    return;
                }

                DialogResult dialogResult = DialogResult.OK;
                if (!skipPreview)
                {
                    using (SheetNumberPreviewDialog preview = new SheetNumberPreviewDialog(items, executable))
                    {
                        dialogResult = preview.ShowDialog();
                    }
                    if (dialogResult != DialogResult.OK)
                    {
                        return;
                    }
                }

                int applied = ApplyItems(document, items);
                string logPath = WriteLog(items, mapping, rows);
                if (useOrder && labels.Count == 0)
                {
                    editor.WriteMessage("\n[图号编排] 未找到站名标注，已按图面自上而下的行序直接对齐台账。\n");
                }
                if (useOrder && rows.Count != mapping.Count)
                {
                    editor.WriteMessage("[图号编排] 注意：图面站点行数 " + rows.Count + "，台账 " + mapping.Count +
                        " 行，数量不一致，请核对处理日志。\n");
                }
                editor.WriteMessage(
                    "\n图号编排完成：更新 " + applied + " 处，未执行 " + (items.Count - applied) +
                    " 处。\n处理日志：" + logPath + "\n");
            });
        }

        private static bool TryLoadArgsFile(out string filePath, out bool wholeDrawing, out bool containsMatch,
            out bool skipPreview, out int startPage, out bool useOrder, out string expectedDoc)
        {
            filePath = null;
            wholeDrawing = true;
            containsMatch = true;
            skipPreview = false;
            startPage = 1;
            useOrder = true;
            expectedDoc = null;
            string path = "C:\\Temp\\dlnumsheet-args.txt";
            if (!File.Exists(path))
            {
                return false;
            }
            try
            {
                string[] lines = File.ReadAllLines(path);
                File.Delete(path);
                foreach (string rawLine in lines)
                {
                    string line = rawLine == null ? string.Empty : rawLine.Trim();
                    if (line.Length == 0)
                    {
                        continue;
                    }
                    int eq = line.IndexOf('=');
                    if (eq <= 0)
                    {
                        continue;
                    }
                    string key = line.Substring(0, eq).Trim().ToLowerInvariant();
                    string value = line.Substring(eq + 1).Trim();
                    if (key == "csv")
                    {
                        filePath = value;
                    }
                    else if (key == "scope")
                    {
                        wholeDrawing = value != "框选";
                    }
                    else if (key == "match")
                    {
                        containsMatch = value != "精确";
                    }
                    else if (key == "preview")
                    {
                        skipPreview = value == "skip";
                    }
                    else if (key == "start")
                    {
                        int parsed;
                        if (int.TryParse(value, out parsed) && parsed >= 1)
                        {
                            startPage = parsed;
                        }
                    }
                    else if (key == "doc")
                    {
                        expectedDoc = value;
                    }
                    else if (key == "order")
                    {
                        useOrder = value != "0" && value != "off" && value != "false";
                    }
                }
                return !string.IsNullOrEmpty(filePath);
            }
            catch
            {
                return false;
            }
        }

#if TEST_CMDS10
        [CommandMethod("DLSTATS8")]
#elif TEST_CMDS9
        [CommandMethod("DLSTATS7")]
#elif TEST_CMDS5
        [CommandMethod("DLSTATS6")]
#elif TEST_CMDS4
        [CommandMethod("DLSTATS5")]
#elif TEST_CMDS3
        [CommandMethod("DLSTATS4")]
#elif TEST_CMDS
        [CommandMethod("DLSTATS2")]
#else
        [CommandMethod("DLSTATSHEET")]
#endif
        public void StatisticsSheetCount()
        {
            Run(delegate(Document document)
            {
                string autoCsv;
                string expectedDoc;
                List<string> externalFiles;
                if (TryLoadStatsArgsFile(out autoCsv, out expectedDoc, out externalFiles))
                {
                    string message;
                    if (externalFiles != null && externalFiles.Count > 0)
                    {
                        TraceLog("run external files=" + externalFiles.Count);
                        List<StatsRow> fileStats = ScanExternalFiles(externalFiles);
                        TraceLog("fileStats=" + fileStats.Count);
                        if (fileStats.Count == 0)
                        {
                            TraceLog("no stats from files, cancelled");
                            document.Editor.WriteMessage("\n[图纸张数] 所选图纸没有识别到图号文字。\n");
                            return;
                        }
                        ExportStatsCsv(autoCsv, fileStats, out message);
                        TraceLog("export=" + (message == null ? string.Empty : message.Replace("\n", " ").Trim()));
                    }
                    else
                    {
                        string actualDoc = document.Name;
                        try
                        {
                            actualDoc = Path.GetFileName(document.Name);
                        }
                        catch
                        {
                        }
                        if (string.IsNullOrEmpty(actualDoc))
                        {
                            actualDoc = document.Name;
                        }
                        string expectedShort = expectedDoc;
                        try
                        {
                            expectedShort = Path.GetFileName(expectedDoc);
                        }
                        catch
                        {
                        }
                        if (string.IsNullOrEmpty(expectedShort))
                        {
                            expectedShort = expectedDoc;
                        }
                        TraceLog("run actual=[" + actualDoc + "] csv=[" + autoCsv + "] expected=[" + expectedShort + "]");
                        if (!string.IsNullOrEmpty(expectedShort) &&
                            !string.Equals(actualDoc, expectedShort, StringComparison.OrdinalIgnoreCase))
                        {
                            TraceLog("doc mismatch, cancelled");
                            document.Editor.WriteMessage(
                                "\n[图纸张数] 目标文档不匹配（当前 " + document.Name + "，要求 " + expectedDoc + "），已取消。\n");
                            return;
                        }
                    List<SheetEntry> sheets;
                    List<LabelInfo> labels;
                    List<FrameInfo> frames;
                    CollectSheetData(document.Database, null, out sheets, out labels, out frames);
                        TraceLog("collected sheets=" + sheets.Count + " labels=" + labels.Count + " samples=" + LastScanSamples.Count);
                        StringBuilder sampleDump = new StringBuilder();
                        int sampleLimit = Math.Min(80, LastScanSamples.Count);
                        for (int i = 0; i < sampleLimit; i++)
                        {
                            sampleDump.AppendLine("sample " + LastScanSamples[i]);
                        }
                        if (sampleDump.Length > 0)
                        {
                            TraceLog(sampleDump.ToString().TrimEnd());
                        }
                    List<StationRow> currentRows = ClusterRows(sheets, labels);
                    ClusterFrames(frames, labels, currentRows);
                    List<StatsRow> stats = BuildStats(currentRows);
                    TraceLog("stats=" + stats.Count);
                        if (stats.Count == 0)
                        {
                            TraceLog("no stats, cancelled");
                            document.Editor.WriteMessage("\n[图纸张数] 没有识别到图号文字。\n");
                            return;
                        }
                        ExportStatsCsv(autoCsv, stats, out message);
                        TraceLog("export=" + (message == null ? string.Empty : message.Replace("\n", " ").Trim()));
                    }
                    document.Editor.WriteMessage(message);
                    return;
                }

                Editor editor = document.Editor;
                List<string> pickedFiles = null;
                using (SheetScopeDialog scopeDialog = new SheetScopeDialog())
                {
                    if (scopeDialog.ShowDialog() != DialogResult.OK)
                    {
                        return;
                    }
                    if (!scopeDialog.UseCurrentDrawing)
                    {
                        pickedFiles = scopeDialog.SelectedFiles;
                    }
                }

                if (pickedFiles != null && pickedFiles.Count > 0)
                {
                    List<StatsRow> fileStats2 = ScanExternalFiles(pickedFiles);
                    if (fileStats2.Count == 0)
                    {
                        MessageBox.Show("所选图纸没有识别到图号文字（需以 4 位年份+字母开头的项目编号样式，如 2025HACT0048...）。",
                            "图纸张数统计", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        return;
                    }
                    ShowStatsAndExport(document, fileStats2, editor, true);
                    return;
                }

                PromptKeywordOptions scopeOptions = new PromptKeywordOptions("\n统计范围：");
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
                    selectionOptions.MessageForAdding = "\n框选要统计的图纸范围：";
                    selectionOptions.MessageForRemoval = "\n移除对象：";
                    selectionOptions.RejectObjectsOnLockedLayers = true;
                    PromptSelectionResult selectionResult = editor.GetSelection(selectionOptions);
                    if (selectionResult.Status != PromptStatus.OK || selectionResult.Value == null)
                    {
                        return;
                    }
                    selectionIds = selectionResult.Value.GetObjectIds();
                }

                List<SheetEntry> sheets2;
                List<LabelInfo> labels2;
                List<FrameInfo> frames2;
                CollectSheetData(document.Database, selectionIds, out sheets2, out labels2, out frames2);
                if (labels2.Count == 0)
                {
                    MessageBox.Show(
                        "未找到「站名标注」图层的文字，各站将显示为「(未标注)」。\n\n该图层由「图纸合并」生成；确认无误可继续。",
                        "图纸张数统计", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                List<StationRow> rows2 = ClusterRows(sheets2, labels2);
                ClusterFrames(frames2, labels2, rows2);
                List<StatsRow> stats2 = BuildStats(rows2);
                if (stats2.Count == 0)
                {
                    MessageBox.Show("范围内没有识别到图号文字（需以 4 位年份+字母开头的项目编号样式，如 2025HACT0048...）。",
                        "图纸张数统计", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }

                ShowStatsAndExport(document, stats2, editor, false);
            });
        }

        /// <summary>弹出统计预览并按选择插入表格或导出 CSV。</summary>
        private static void ShowStatsAndExport(Document document, List<StatsRow> stats, Editor editor, bool multiFile)
        {
            string action;
            using (SheetStatsDialog dialog = new SheetStatsDialog(stats, multiFile))
            {
                if (dialog.ShowDialog() != DialogResult.OK)
                {
                    return;
                }
                action = dialog.Action;
            }

            if (string.Equals(action, "CSV", StringComparison.Ordinal))
            {
                SaveFileDialog saver = new SaveFileDialog();
                saver.Title = "导出图纸张数统计";
                saver.Filter = "CSV 文件 (*.csv)|*.csv";
                saver.FileName = "图纸张数统计-" + DateTime.Now.ToString("yyyyMMdd-HHmm") + ".csv";
                if (saver.ShowDialog() != DialogResult.OK)
                {
                    return;
                }
                string message;
                ExportStatsCsv(saver.FileName, stats, out message);
                editor.WriteMessage(message);
            }
            else
            {
                InsertStatsTable(document, stats, editor);
            }
        }

        /// <summary>逐个读取外部 DWG（进程内侧数据库，只读），统计各文件的站点张数。</summary>
        private static List<StatsRow> ScanExternalFiles(List<string> files)
        {
            List<StatsRow> all = new List<StatsRow>();
            foreach (string file in files)
            {
                string displayName;
                try
                {
                    displayName = Path.GetFileName(file);
                }
                catch
                {
                    displayName = file;
                }
                try
                {
                    if (!File.Exists(file))
                    {
                        throw new FileNotFoundException("文件不存在", file);
                    }
                    List<SheetEntry> sheets;
                    List<LabelInfo> labels;
                    List<StatsRow> fileStats = null;
                    using (Database sideDatabase = new Database(false, true))
                    {
                        sideDatabase.ReadDwgFile(file, FileShare.Read, false, null);
                        sideDatabase.CloseInput(true);
                        List<FrameInfo> sideFrames;
                        CollectSheetData(sideDatabase, null, out sheets, out labels, out sideFrames);
                        List<StationRow> sideRows;
                        if (labels.Count == 0)
                        {
                            // 无站名标注（典型为单站原始图纸）：整个文件视为一站，
                            // 站名取文件名去“-图纸”后缀，张数=max(图号数,图框数)。
                            StationRow singleRow = new StationRow();
                            string stationName = displayName;
                            if (stationName.EndsWith("-图纸.dwg", StringComparison.OrdinalIgnoreCase))
                            {
                                stationName = stationName.Substring(0, stationName.Length - "-图纸.dwg".Length);
                            }
                            else if (stationName.EndsWith(".dwg", StringComparison.OrdinalIgnoreCase))
                            {
                                stationName = stationName.Substring(0, stationName.Length - ".dwg".Length);
                            }
                            singleRow.StationName = stationName;
                            double ySum = 0D;
                            int yCount = 0;
                            foreach (SheetEntry sheet in sheets)
                            {
                                singleRow.Sheets.Add(sheet);
                                ySum += sheet.Y;
                                yCount++;
                            }
                            if (yCount > 0)
                            {
                                singleRow.Y = ySum / yCount;
                            }
                            else
                            {
                                foreach (FrameInfo sideFrame in sideFrames)
                                {
                                    ySum += sideFrame.Y;
                                    yCount++;
                                }
                                if (yCount > 0)
                                {
                                    singleRow.Y = ySum / yCount;
                                }
                            }
                            singleRow.FrameCount = sideFrames.Count;
                            sideRows = new List<StationRow>();
                            sideRows.Add(singleRow);
                        }
                        else
                        {
                            sideRows = ClusterRows(sheets, labels);
                            ClusterFrames(sideFrames, labels, sideRows);
                        }
                        fileStats = BuildStats(sideRows);
                    }
                    TraceLog("scan file=[" + file + "] stations=" + fileStats.Count + " sheets=" + sheets.Count +
                        " labels=" + labels.Count + " samples=" + LastScanSamples.Count);
                    StringBuilder scanDump = new StringBuilder();
                    int scanLimit = Math.Min(3000, LastScanSamples.Count);
                    for (int i = 0; i < scanLimit; i++)
                    {
                        scanDump.AppendLine("sample[" + displayName + "] " + LastScanSamples[i]);
                    }
                    if (scanDump.Length > 0)
                    {
                        TraceLog(scanDump.ToString().TrimEnd());
                    }
                    if (fileStats.Count == 0)
                    {
                        StatsRow empty = new StatsRow();
                        empty.Source = displayName;
                        empty.Station = "(无图号)";
                        empty.Base = string.Empty;
                        empty.Count = 0;
                        empty.Remark = "未识别到项目编号样式图号";
                        all.Add(empty);
                    }
                    else
                    {
                        foreach (StatsRow row in fileStats)
                        {
                            row.Source = displayName;
                        }
                        all.AddRange(fileStats);
                    }
                }
                catch (System.Exception ex)
                {
                    TraceLog("scan fail=[" + file + "] " + ex.GetType().Name + ": " + ex.Message);
                    StatsRow fail = new StatsRow();
                    fail.Source = displayName;
                    fail.Station = "(读取失败)";
                    fail.Base = string.Empty;
                    fail.Count = 0;
                    fail.Remark = ex.Message.Length > 60 ? ex.Message.Substring(0, 60) : ex.Message;
                    all.Add(fail);
                }
            }
            return all;
        }

        /// <summary>扫描图纸中的图号文字与站名标注（图号编排/图纸张数统计共用）。</summary>
        private static void CollectSheetData(Database database, ObjectId[] selectionIds,
            out List<SheetEntry> sheets, out List<LabelInfo> labels, out List<FrameInfo> frames)
        {
            Dictionary<string, bool> skipLayers = CollectUnusableLayers(database);
            sheets = new List<SheetEntry>();
            labels = new List<LabelInfo>();
            frames = new List<FrameInfo>();
            List<Extents3d> candidateFrames = new List<Extents3d>();
            int polylineSeen = 0;
            int closedSeen = 0;
            int sizePassed = 0;
            int extentsFailed = 0;
            LastScanSamples.Clear();
            using (Transaction transaction = database.TransactionManager.StartTransaction())
            {
                IEnumerable<ObjectId> ids = selectionIds != null
                    ? (IEnumerable<ObjectId>)selectionIds
                    : IterateLayoutEntities(transaction, database);
                foreach (ObjectId objectId in ids)
                {
                    try
                    {
                        Entity entity = transaction.GetObject(objectId, OpenMode.ForRead, false) as Entity;
                        if (entity == null)
                        {
                            continue;
                        }
                        Polyline frameCandidate = entity as Polyline;
                        if (frameCandidate != null)
                        {
                            polylineSeen++;
                            if (frameCandidate.Closed
                                && (frameCandidate.NumberOfVertices == 4 || frameCandidate.NumberOfVertices == 5))
                            {
                                closedSeen++;
                                Extents3d frameExtents;
                                if (TryGetEntityExtents(frameCandidate, out frameExtents))
                                {
                                    double frameWidth = frameExtents.MaxPoint.X - frameExtents.MinPoint.X;
                                    double frameHeight = frameExtents.MaxPoint.Y - frameExtents.MinPoint.Y;
                                    if (LastScanSamples.Count < 400)
                                    {
                                        LastScanSamples.Add("[图框候选] nv=" + frameCandidate.NumberOfVertices +
                                            " w=" + frameWidth.ToString("0.0") + " h=" + frameHeight.ToString("0.0") +
                                            " L=" + entity.Layer);
                                    }
                                    if (frameWidth >= 100D && frameHeight >= 100D)
                                    {
                                        sizePassed++;
                                        candidateFrames.Add(frameExtents);
                                    }
                                }
                                else
                                {
                                    extentsFailed++;
                                }
                            }
                        }
                        bool unusable;
                        if (skipLayers.TryGetValue(entity.Layer, out unusable) && unusable)
                        {
                            continue;
                        }
                        BlockReference blockReference = entity as BlockReference;
                        if (blockReference != null)
                        {
                            CollectNestedTexts(transaction, blockReference, Matrix3d.Identity, skipLayers, sheets, labels, 0);
                            continue;
                        }
                        if (string.Equals(entity.Layer, "站名标注", StringComparison.Ordinal))
                        {
                            DBText labelText = entity as DBText;
                            MText labelMText = entity as MText;
                            string text = labelText != null
                                ? labelText.TextString
                                : (labelMText != null ? StripMText(labelMText.Contents) : null);
                            if (!string.IsNullOrEmpty(text))
                            {
                                Point3d labelPos = labelText != null ? labelText.Position : labelMText.Location;
                                LabelInfo info = new LabelInfo();
                                info.X = labelPos.X;
                                info.Y = labelPos.Y;
                                info.Name = text.Trim();
                                labels.Add(info);
                            }
                            continue;
                        }
                        DBText dbText = entity as DBText;
                        MText mText = entity as MText;
                        string raw = dbText != null ? dbText.TextString : (mText != null ? mText.Contents : null);
                        if (raw == null)
                        {
                            continue;
                        }
                        string displayed = raw;
                        if (mText != null)
                        {
                            displayed = StripMText(raw);
                        }
                        string trimmed = displayed == null ? string.Empty : displayed.Trim();
                        if (LastScanSamples.Count < 600)
                        {
                            LastScanSamples.Add("[顶层] L=" + entity.Layer + " " + trimmed);
                        }
                        if (!NumberPatternRegex.IsMatch(trimmed))
                        {
                            continue;
                        }
                        SheetEntry entry = new SheetEntry();
                        entry.Id = objectId;
                        entry.IsMText = mText != null;
                        entry.Raw = raw;
                        entry.Displayed = trimmed;
                        Point3d position = dbText != null ? dbText.Position : mText.Location;
                        entry.X = position.X;
                        entry.Y = position.Y;
                        Match page = PagePartRegex.Match(trimmed);
                        if (page.Success)
                        {
                            entry.HasPage = true;
                            entry.OpenParen = page.Value.StartsWith("（", StringComparison.Ordinal) ? "（" : "(";
                            entry.CloseParen = entry.OpenParen == "（" ? "）" : ")";
                            entry.Separator = page.Groups[2].Value;
                            entry.PadWidth = Math.Max(1, page.Groups[3].Value.Length);
                        }
                        sheets.Add(entry);
                    }
                    catch
                    {
                    }
                }
                List<Extents3d> outerFrames = FilterNestedFrames(candidateFrames);
                foreach (Extents3d outer in outerFrames)
                {
                    FrameInfo frame = new FrameInfo();
                    frame.X = (outer.MinPoint.X + outer.MaxPoint.X) / 2D;
                    frame.Y = (outer.MinPoint.Y + outer.MaxPoint.Y) / 2D;
                    frames.Add(frame);
                }
                transaction.Commit();
            }
            TraceLog("frameDiag poly=" + polylineSeen + " closed=" + closedSeen + " sizeOK=" + sizePassed +
                " extentsFail=" + extentsFailed + " outer=" + frames.Count);
        }

        private static bool TryGetEntityExtents(Entity entity, out Extents3d extents)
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

        /// <summary>从候选矩形中剔除被更大矩形包含的（图例框/表格框），保留最外层图框。</summary>
        private static List<Extents3d> FilterNestedFrames(List<Extents3d> candidates)
        {
            List<Extents3d> kept = new List<Extents3d>();
            List<Extents3d> sorted = new List<Extents3d>(candidates);
            sorted.Sort(delegate(Extents3d a, Extents3d b)
            {
                double areaA = (a.MaxPoint.X - a.MinPoint.X) * (a.MaxPoint.Y - a.MinPoint.Y);
                double areaB = (b.MaxPoint.X - b.MinPoint.X) * (b.MaxPoint.Y - b.MinPoint.Y);
                return areaB.CompareTo(areaA);
            });
            foreach (Extents3d candidate in sorted)
            {
                bool contained = false;
                foreach (Extents3d outer in kept)
                {
                    if (candidate.MinPoint.X >= outer.MinPoint.X - 1D
                        && candidate.MaxPoint.X <= outer.MaxPoint.X + 1D
                        && candidate.MinPoint.Y >= outer.MinPoint.Y - 1D
                        && candidate.MaxPoint.Y <= outer.MaxPoint.Y + 1D)
                    {
                        contained = true;
                        break;
                    }
                }
                if (!contained)
                {
                    kept.Add(candidate);
                }
            }
            return kept;
        }

        /// <summary>构建图号条目（顶层扫描与块内递归扫描共用）。</summary>
        private static SheetEntry CreateSheetEntry(ObjectId id, string raw, bool isMText, string displayed, Point3d position)
        {
            SheetEntry entry = new SheetEntry();
            entry.Id = id;
            entry.IsMText = isMText;
            entry.Raw = raw;
            entry.Displayed = displayed;
            entry.X = position.X;
            entry.Y = position.Y;
            Match page = PagePartRegex.Match(displayed);
            if (page.Success)
            {
                entry.HasPage = true;
                entry.OpenParen = page.Value.StartsWith("（", StringComparison.Ordinal) ? "（" : "(";
                entry.CloseParen = entry.OpenParen == "（" ? "）" : ")";
                entry.Separator = page.Groups[2].Value;
                entry.PadWidth = Math.Max(1, page.Groups[3].Value.Length);
            }
            return entry;
        }

        /// <summary>递归收集块引用内部的图号文字与站名标注（文字坐标按插入变换矩阵换算到图纸空间；
        /// 属性文字的 Position 已是图纸空间实际位置，不再变换）。</summary>
        private static void CollectNestedTexts(Transaction transaction, BlockReference reference,
            Matrix3d parentTransform, Dictionary<string, bool> skipLayers,
            List<SheetEntry> sheets, List<LabelInfo> labels, int depth)
        {
            if (depth > 6)
            {
                return;
            }
            Matrix3d transform = parentTransform * reference.BlockTransform;
            BlockTableRecord record;
            try
            {
                record = transaction.GetObject(reference.BlockTableRecord, OpenMode.ForRead, false) as BlockTableRecord;
            }
            catch
            {
                return;
            }
            if (record == null)
            {
                return;
            }
            string blockName = reference.Name;
            try
            {
                foreach (ObjectId attributeId in reference.AttributeCollection)
                {
                    AttributeReference attribute = transaction.GetObject(attributeId, OpenMode.ForRead, false) as AttributeReference;
                    if (attribute == null)
                    {
                        continue;
                    }
                    string attributeText = attribute.TextString == null ? string.Empty : attribute.TextString.Trim();
                    if (LastScanSamples.Count < 400)
                    {
                        LastScanSamples.Add("[属性@" + blockName + "] " + attributeText);
                    }
                    if (!NumberPatternRegex.IsMatch(attributeText))
                    {
                        continue;
                    }
                    sheets.Add(CreateSheetEntry(attributeId, attribute.TextString, false, attributeText, attribute.Position));
                }
            }
            catch
            {
            }
            foreach (ObjectId objectId in record)
            {
                Entity entity;
                try
                {
                    entity = transaction.GetObject(objectId, OpenMode.ForRead, false) as Entity;
                }
                catch
                {
                    continue;
                }
                if (entity == null)
                {
                    continue;
                }
                BlockReference nested = entity as BlockReference;
                if (nested != null)
                {
                    CollectNestedTexts(transaction, nested, transform, skipLayers, sheets, labels, depth + 1);
                    continue;
                }
                bool unusable;
                if (skipLayers.TryGetValue(entity.Layer, out unusable) && unusable)
                {
                    continue;
                }
                if (string.Equals(entity.Layer, "站名标注", StringComparison.Ordinal))
                {
                    DBText labelText = entity as DBText;
                    MText labelMText = entity as MText;
                    string text = labelText != null
                        ? labelText.TextString
                        : (labelMText != null ? StripMText(labelMText.Contents) : null);
                    if (!string.IsNullOrEmpty(text))
                    {
                        Point3d labelPos = (labelText != null ? labelText.Position : labelMText.Location).TransformBy(transform);
                        LabelInfo info = new LabelInfo();
                        info.X = labelPos.X;
                        info.Y = labelPos.Y;
                        info.Name = text.Trim();
                        labels.Add(info);
                    }
                    continue;
                }
                DBText dbText = entity as DBText;
                MText mText = entity as MText;
                string raw = dbText != null ? dbText.TextString : (mText != null ? mText.Contents : null);
                if (raw == null)
                {
                    continue;
                }
                        string displayed = mText != null ? StripMText(raw) : raw;
                        string trimmed = displayed == null ? string.Empty : displayed.Trim();
                        if (LastScanSamples.Count < 3000)
                        {
                            LastScanSamples.Add("[顶层] L=" + entity.Layer + " " + trimmed);
                        }
                        if (!NumberPatternRegex.IsMatch(trimmed))
                        {
                            continue;
                        }
                        Point3d position = dbText != null ? dbText.Position : mText.Location;
                        sheets.Add(CreateSheetEntry(objectId, raw, mText != null, trimmed, position));
            }
        }

        internal sealed class StatsRow
        {
            public string Station;
            public string Base;
            public int Count;
            public string Remark;
            public double SortY;

            /// <summary>来源文件显示名（多文件统计时非空，当前图纸为空）。</summary>
            public string Source;
        }

        /// <summary>按站统计图纸张数，返回按图纸从上到下排序的清单；
        /// 张数取图号数与图框数较大值，图号缺失时按图框兜底并在备注标注。</summary>
        internal static List<StatsRow> BuildStats(List<StationRow> rows)
        {
            List<StatsRow> stats = new List<StatsRow>();
            foreach (StationRow row in rows)
            {
                StatsRow stat = new StatsRow();
                stat.Station = string.IsNullOrEmpty(row.StationName) ? "(未标注)" : row.StationName;
                string firstBase = string.Empty;
                double ySum = 0D;
                foreach (SheetEntry sheet in row.Sheets)
                {
                    string display = sheet.Displayed == null ? string.Empty : sheet.Displayed;
                    ySum += sheet.Y;
                }
                if (row.Sheets.Count > 0)
                {
                    firstBase = PagePartRegex.Replace(
                        row.Sheets[0].Displayed == null ? string.Empty : row.Sheets[0].Displayed,
                        string.Empty).Trim();
                }
                HashSet<string> bases = new HashSet<string>(StringComparer.Ordinal);
                foreach (SheetEntry sheet in row.Sheets)
                {
                    string display = sheet.Displayed == null ? string.Empty : sheet.Displayed;
                    bases.Add(PagePartRegex.Replace(display, string.Empty).Trim());
                }
                stat.Base = firstBase;
                stat.Count = Math.Max(row.Sheets.Count, row.FrameCount);
                stat.SortY = row.Sheets.Count > 0 ? ySum / row.Sheets.Count : row.Y;
                if (row.FrameCount > row.Sheets.Count)
                {
                    stat.Remark = "图号缺失" + (row.FrameCount - row.Sheets.Count) + "张(按图框计)";
                }
                stat.Remark = (stat.Remark == null ? string.Empty : stat.Remark)
                    + (bases.Count > 1 ? (stat.Remark == null || stat.Remark.Length == 0 ? string.Empty : "；") + "多基号(" + bases.Count + "种)" : string.Empty);
                if (string.IsNullOrEmpty(row.StationName))
                {
                    stat.Remark = stat.Remark.Length == 0
                        ? "缺站名标注"
                        : stat.Remark + "；缺站名标注";
                }
                stats.Add(stat);
            }
            stats.Sort(delegate(StatsRow a, StatsRow b) { return b.SortY.CompareTo(a.SortY); });
            return stats;
        }

        /// <summary>导出张数统计 CSV（单文件：站名,图号,张数,备注，前三列与图号台账格式一致；
        /// 多文件（任一行带来源）：文件,站名,图号,张数,备注，按文件分组并输出小计与总计）。</summary>
        private static void ExportStatsCsv(string path, List<StatsRow> stats, out string message)
        {
            bool multiFile = false;
            foreach (StatsRow stat in stats)
            {
                if (!string.IsNullOrEmpty(stat.Source))
                {
                    multiFile = true;
                    break;
                }
            }
            List<string> lines = new List<string>();
            if (multiFile)
            {
                lines.Add("文件,站名,图号,张数,备注");
                string currentFile = null;
                int fileTotal = 0;
                int fileStations = 0;
                int grandTotal = 0;
                int stationCount = 0;
                foreach (StatsRow stat in stats)
                {
                    if (!string.Equals(currentFile, stat.Source, StringComparison.Ordinal))
                    {
                        if (currentFile != null)
                        {
                            lines.Add(EscapeCsv(currentFile) + ",【小计】,," +
                                fileTotal.ToString(System.Globalization.CultureInfo.InvariantCulture));
                        }
                        currentFile = stat.Source;
                        fileTotal = 0;
                        fileStations = 0;
                    }
                    fileTotal += stat.Count;
                    fileStations++;
                    stationCount++;
                    grandTotal += stat.Count;
                    lines.Add(EscapeCsv(stat.Source ?? string.Empty) + "," + EscapeCsv(stat.Station) + "," +
                        EscapeCsv(stat.Base) + "," +
                        stat.Count.ToString(System.Globalization.CultureInfo.InvariantCulture) +
                        (string.IsNullOrEmpty(stat.Remark) ? string.Empty : "," + EscapeCsv(stat.Remark)));
                }
                if (currentFile != null)
                {
                    lines.Add(EscapeCsv(currentFile) + ",【小计】,," +
                        fileTotal.ToString(System.Globalization.CultureInfo.InvariantCulture));
                }
                lines.Add("【总计】,共 " + stationCount.ToString(System.Globalization.CultureInfo.InvariantCulture) + " 站,," +
                    grandTotal.ToString(System.Globalization.CultureInfo.InvariantCulture));
            }
            else
            {
                int total = 0;
                lines.Add("站名,图号,张数,备注");
                foreach (StatsRow stat in stats)
                {
                    total += stat.Count;
                    lines.Add(EscapeCsv(stat.Station) + "," + EscapeCsv(stat.Base) + "," +
                        stat.Count.ToString(System.Globalization.CultureInfo.InvariantCulture) +
                        (string.IsNullOrEmpty(stat.Remark) ? string.Empty : "," + EscapeCsv(stat.Remark)));
                }
                lines.Add("合计,," + total.ToString(System.Globalization.CultureInfo.InvariantCulture));
            }
            string dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            {
                Directory.CreateDirectory(dir);
            }
            File.WriteAllText(path, string.Join("\r\n", lines.ToArray()), new UTF8Encoding(true));
            if (multiFile)
            {
                int grandTotal2 = 0;
                int stationTotal = 0;
                foreach (StatsRow stat in stats)
                {
                    grandTotal2 += stat.Count;
                    stationTotal++;
                }
                message = "\n图纸张数统计：共 " + stationTotal + " 站 / " + grandTotal2 + " 张。\n已导出：" + path + "\n";
            }
            else
            {
                int total2 = 0;
                foreach (StatsRow stat in stats)
                {
                    total2 += stat.Count;
                }
                message = "\n图纸张数统计：共 " + stats.Count + " 站 / " + total2 + " 张。\n已导出：" + path +
                    "\n（CSV 前三列与图号台账格式一致，可直接用于 DLNUMSHEET）\n";
            }
        }

        private static string EscapeCsv(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return string.Empty;
            }
            if (value.IndexOf(',') >= 0 || value.IndexOf('"') >= 0 ||
                value.IndexOf('\n') >= 0 || value.IndexOf('\r') >= 0)
            {
                return "\"" + value.Replace("\"", "\"\"") + "\"";
            }
            return value;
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
                    Path.Combine(dir, "statsheet-trace.log"),
                    DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + " " + line + Environment.NewLine,
                    new UTF8Encoding(false));
            }
            catch
            {
            }
        }

        private static bool TryLoadStatsArgsFile(out string csvPath, out string expectedDoc, out List<string> externalFiles)
        {
            csvPath = null;
            expectedDoc = null;
            externalFiles = null;
            string path = "C:\\Temp\\dlstatsheet-args.txt";
            if (!File.Exists(path))
            {
                return false;
            }
            try
            {
                string[] lines = File.ReadAllLines(path);
                File.Delete(path);
                foreach (string rawLine in lines)
                {
                    string line = rawLine == null ? string.Empty : rawLine.Trim();
                    if (line.Length == 0)
                    {
                        continue;
                    }
                    int eq = line.IndexOf('=');
                    if (eq <= 0)
                    {
                        continue;
                    }
                    string key = line.Substring(0, eq).Trim().ToLowerInvariant();
                    string value = line.Substring(eq + 1).Trim();
                    if (key == "csv")
                    {
                        csvPath = value;
                    }
                    else if (key == "doc")
                    {
                        expectedDoc = value;
                    }
                    else if (key == "files")
                    {
                        List<string> parsed = new List<string>();
                        foreach (string part in value.Split(new char[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
                        {
                            string trimmed = part.Trim();
                            if (trimmed.Length > 0)
                            {
                                parsed.Add(trimmed);
                            }
                        }
                        if (parsed.Count > 0)
                        {
                            externalFiles = parsed;
                        }
                    }
                }
                return !string.IsNullOrEmpty(csvPath);
            }
            catch
            {
                return false;
            }
        }

        /// <summary>把张数统计插入为 CAD 原生表格（含表头、数据、合计行）。</summary>
        private static void InsertStatsTable(Document document, List<StatsRow> stats, Editor editor)
        {
            PromptPointResult pointResult = editor.GetPoint("\n指定表格插入点（左上角）：");
            if (pointResult.Status != PromptStatus.OK)
            {
                return;
            }

            PromptDoubleOptions heightOptions = new PromptDoubleOptions("\n输入表格文字高度 <2.5>：");
            heightOptions.AllowNegative = false;
            heightOptions.AllowZero = false;
            heightOptions.AllowNone = true;
            heightOptions.DefaultValue = 2.5D;
            heightOptions.UseDefaultValue = true;
            PromptDoubleResult heightResult = editor.GetDouble(heightOptions);
            if (heightResult.Status != PromptStatus.OK && heightResult.Status != PromptStatus.None)
            {
                return;
            }
            double textHeight = heightResult.Status == PromptStatus.OK ? heightResult.Value : 2.5D;

            bool anyRemark = false;
            bool anySource = false;
            int total = 0;
            foreach (StatsRow stat in stats)
            {
                total += stat.Count;
                if (!string.IsNullOrEmpty(stat.Remark))
                {
                    anyRemark = true;
                }
                if (!string.IsNullOrEmpty(stat.Source))
                {
                    anySource = true;
                }
            }
            int columns = 4 + (anySource ? 1 : 0) + (anyRemark ? 1 : 0);
            int rowCount = stats.Count + 2;
            string[,] values = new string[rowCount, columns];
            int col = 0;
            values[0, col++] = "序号";
            if (anySource)
            {
                values[0, col++] = "文件";
            }
            values[0, col++] = "站名";
            values[0, col++] = "图号";
            values[0, col++] = "张数";
            if (anyRemark)
            {
                values[0, col++] = "备注";
            }
            for (int i = 0; i < stats.Count; i++)
            {
                col = 0;
                values[i + 1, col++] = (i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture);
                if (anySource)
                {
                    values[i + 1, col++] = stats[i].Source == null ? string.Empty : stats[i].Source;
                }
                values[i + 1, col++] = stats[i].Station;
                values[i + 1, col++] = stats[i].Base;
                values[i + 1, col++] = stats[i].Count.ToString(System.Globalization.CultureInfo.InvariantCulture);
                if (anyRemark)
                {
                    values[i + 1, col++] = stats[i].Remark;
                }
            }
            col = 0;
            values[rowCount - 1, col++] = "合计";
            if (anySource)
            {
                values[rowCount - 1, col++] = string.Empty;
            }
            values[rowCount - 1, col++] = string.Empty;
            values[rowCount - 1, col++] = string.Empty;
            values[rowCount - 1, col++] = total.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (anyRemark)
            {
                values[rowCount - 1, col++] = string.Empty;
            }

            Database database = document.Database;
            using (Transaction transaction = database.TransactionManager.StartTransaction())
            {
                Table table = new Table();
                table.TableStyle = database.Tablestyle;
                table.Position = pointResult.Value;
                table.SetSize(rowCount, columns);
                table.SetRowHeight(textHeight * 1.8D);
                table.Cells.TextHeight = textHeight;

                for (int column = 0; column < columns; column++)
                {
                    int maximumLength = 0;
                    for (int row = 0; row < rowCount; row++)
                    {
                        maximumLength = Math.Max(maximumLength, GetDisplayLength(values[row, column]));
                    }
                    double width = textHeight * Math.Max(6D, Math.Min(34D, maximumLength + 2D)) * 0.8D;
                    table.Columns[column].Width = width;
                }

                for (int row = 0; row < rowCount; row++)
                {
                    for (int column = 0; column < columns; column++)
                    {
                        table.Cells[row, column].TextString = EscapeTableText(values[row, column]);
                    }
                }

                table.GenerateLayout();
                BlockTableRecord currentSpace = (BlockTableRecord)transaction.GetObject(
                    database.CurrentSpaceId,
                    OpenMode.ForWrite);
                ObjectId tableId = currentSpace.AppendEntity(table);
                transaction.AddNewlyCreatedDBObject(table, true);
                table.RecomputeTableBlock(true);
                transaction.Commit();

                editor.SetImpliedSelection(new ObjectId[] { tableId });
            }
            editor.WriteMessage("\n已插入图纸张数统计表：" + stats.Count + " 站 / " + total + " 张。\n");
        }

        private static int GetDisplayLength(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return 0;
            }
            return value.Replace("\r", string.Empty).Replace("\n", string.Empty).Length;
        }

        private static string EscapeTableText(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return string.Empty;
            }
            return value
                .Replace("\\", "\\\\")
                .Replace("{", "\\{")
                .Replace("}", "\\}")
                .Replace("\r\n", "\\P")
                .Replace("\n", "\\P")
                .Replace("\r", "\\P");
        }

        // ---------- 数据源 ----------

        internal static List<MapRow> LoadMapping(string filePath)
        {
            List<MapRow> mapping = new List<MapRow>();
            string[,] values;
            if (string.Equals(Path.GetExtension(filePath), ".csv", StringComparison.OrdinalIgnoreCase))
            {
                values = ReadCsv(filePath);
            }
            else
            {
                IList<ExcelSheetData> workbook = ExcelWorkbookReader.Read(filePath);
                if (workbook == null || workbook.Count == 0)
                {
                    return mapping;
                }
                values = workbook[0].Values;
            }
            for (int row = 0; row < values.GetLength(0); row++)
            {
                string station = GetCell(values, row, 0);
                string number = GetCell(values, row, 1);
                string countText = GetCell(values, row, 2);
                if (string.IsNullOrWhiteSpace(station) || string.IsNullOrWhiteSpace(number))
                {
                    continue;
                }
                if (row == 0 && (station.Contains("站名") || station.Contains("站点")))
                {
                    continue; // 表头行
                }
                MapRow mapRow = new MapRow();
                mapRow.Station = station.Trim();
                int parsed;
                if (int.TryParse(Regex.Replace(countText ?? string.Empty, "[^0-9]", string.Empty), out parsed) && parsed > 0)
                {
                    mapRow.Count = parsed;
                }
                // 台账允许直接填完整图号（带页码）：剥离尾部页码后作为基号，
                // 并沿用其括号/分隔符/补零风格，避免出现 (1/8)（8/8） 双重页码
                string numberText = number.Trim();
                Match pageSuffix = PagePartRegex.Match(numberText);
                if (pageSuffix.Success)
                {
                    string stripped = PagePartRegex.Replace(numberText, string.Empty).Trim();
                    if (stripped.Length > 0)
                    {
                        numberText = stripped;
                        mapRow.HasPageStyle = true;
                        mapRow.OpenParen = pageSuffix.Value.StartsWith("（", StringComparison.Ordinal) ? "（" : "(";
                        mapRow.CloseParen = mapRow.OpenParen == "（" ? "）" : ")";
                        mapRow.Separator = pageSuffix.Groups[2].Value;
                        mapRow.PadWidth = Math.Max(1, pageSuffix.Groups[3].Value.Length);
                        if (!mapRow.Count.HasValue)
                        {
                            int denom;
                            if (int.TryParse(pageSuffix.Groups[3].Value, out denom) && denom > 0)
                            {
                                mapRow.Count = denom;
                            }
                        }
                    }
                }
                mapRow.BaseNumber = numberText;
                mapping.Add(mapRow);
            }
            return mapping;
        }

        private static string GetCell(string[,] values, int row, int column)
        {
            if (row < 0 || column < 0 || row >= values.GetLength(0) || column >= values.GetLength(1))
            {
                return string.Empty;
            }
            return values[row, column] ?? string.Empty;
        }

        private static Encoding GetCsvEncoding(byte[] bytes)
        {
            if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
            {
                return new UTF8Encoding(false);
            }

            if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
            {
                return Encoding.Unicode;
            }

            if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
            {
                return Encoding.BigEndianUnicode;
            }

#if NET8_0_OR_GREATER
            try
            {
                Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            }
            catch
            {
            }
#endif
            try
            {
                return Encoding.GetEncoding("GBK");
            }
            catch
            {
            }

            try
            {
                return Encoding.GetEncoding(936);
            }
            catch
            {
            }

            return new UTF8Encoding(false);
        }

        private static string[,] ReadCsv(string filePath)
        {
            byte[] bytes = File.ReadAllBytes(filePath);
            Encoding encoding = GetCsvEncoding(bytes);
            List<List<string>> rows = new List<List<string>>();
            using (MemoryStream stream = new MemoryStream(bytes))
            using (Microsoft.VisualBasic.FileIO.TextFieldParser parser = new Microsoft.VisualBasic.FileIO.TextFieldParser(stream, encoding))
            {
                parser.HasFieldsEnclosedInQuotes = true;
                parser.SetDelimiters(",");
                parser.TrimWhiteSpace = false;
                while (!parser.EndOfData)
                {
                    string[] fields = parser.ReadFields();
                    if (fields != null)
                    {
                        rows.Add(new List<string>(fields));
                    }
                }
            }
            int maxColumns = 0;
            foreach (List<string> row in rows)
            {
                if (row.Count > maxColumns)
                {
                    maxColumns = row.Count;
                }
            }
            string[,] values = new string[rows.Count, Math.Max(maxColumns, 3)];
            for (int r = 0; r < rows.Count; r++)
            {
                for (int c = 0; c < rows[r].Count; c++)
                {
                    values[r, c] = rows[r][c];
                }
            }
            return values;
        }

        // ---------- 识别与聚类 ----------

        /// <summary>图框按最近的站名标注归属到站（与图号聚类同法），供图号缺失时兜底计数；
        /// 无标注时归入唯一的伪站行，多个伪站时按 Y 距离最近归属。</summary>
        private static void ClusterFrames(List<FrameInfo> frames, List<LabelInfo> labels, List<StationRow> ordered)
        {
            if (frames == null || frames.Count == 0)
            {
                return;
            }
            Dictionary<string, StationRow> rows = new Dictionary<string, StationRow>();
            foreach (StationRow row in ordered)
            {
                if (row.StationName != null)
                {
                    rows[row.StationName] = row;
                }
            }
            foreach (FrameInfo frame in frames)
            {
                string station = null;
                StationRow pseudoRow = null;
                double bestDistance = double.MaxValue;
                foreach (LabelInfo label in labels)
                {
                    double distance = Math.Abs(label.Y - frame.Y);
                    if (distance < bestDistance)
                    {
                        bestDistance = distance;
                        station = label.Name;
                    }
                }
                if (station != null)
                {
                    StationRow row;
                    if (rows.TryGetValue(station, out row))
                    {
                        row.FrameCount++;
                    }
                    continue;
                }
                foreach (StationRow candidate in ordered)
                {
                    if (candidate.StationName != null)
                    {
                        continue;
                    }
                    double distance = Math.Abs(candidate.Y - frame.Y);
                    if (distance < bestDistance)
                    {
                        bestDistance = distance;
                        pseudoRow = candidate;
                    }
                }
                if (pseudoRow != null)
                {
                    pseudoRow.FrameCount++;
                }
            }
        }

        private static List<StationRow> ClusterRows(List<SheetEntry> sheets, List<LabelInfo> labels, bool allowRowFallback = false)
        {
            if ((labels == null || labels.Count == 0) && allowRowFallback)
            {
                // 顺序编排且无站名标注：按图面 Y 分行（每行一站，自上而下），行内按 X 排序
                return ClusterRowsByY(sheets);
            }
            // 按最近的站名标注 Y 归属：标注 Y 在行中心、行距约 397，
            // 自身行的图号 |dy| 恒小于相邻行，无需阈值
            Dictionary<string, StationRow> rows = new Dictionary<string, StationRow>();
            List<StationRow> ordered = new List<StationRow>();
            foreach (SheetEntry entry in sheets)
            {
                string station = null;
                double bestDistance = double.MaxValue;
                foreach (LabelInfo label in labels)
                {
                    double distance = Math.Abs(label.Y - entry.Y);
                    if (distance < bestDistance)
                    {
                        bestDistance = distance;
                        station = label.Name;
                    }
                }
                if (station == null)
                {
                    station = "??" + entry.X.ToString("0") + "_" + entry.Y.ToString("0");
                }
                StationRow row;
                if (!rows.TryGetValue(station, out row))
                {
                    row = new StationRow();
                    row.StationName = station == null || !station.StartsWith("??", StringComparison.Ordinal) ? station : null;
                    row.Y = entry.Y;
                    rows[station] = row;
                    ordered.Add(row);
                }
                row.Sheets.Add(entry);
            }
            foreach (StationRow row in ordered)
            {
                row.Sheets.Sort(delegate(SheetEntry a, SheetEntry b) { return a.X.CompareTo(b.X); });
            }
            return ordered;
        }

        /// <summary>无站名标注时按 Y 分行聚类：自上而下逐行成站，行内容差 100mm 内视为同一行。</summary>
        private static List<StationRow> ClusterRowsByY(List<SheetEntry> sheets)
        {
            List<SheetEntry> sorted = new List<SheetEntry>(sheets);
            sorted.Sort(delegate(SheetEntry a, SheetEntry b) { return b.Y.CompareTo(a.Y); });
            List<StationRow> ordered = new List<StationRow>();
            StationRow current = null;
            foreach (SheetEntry entry in sorted)
            {
                if (current == null || Math.Abs(current.Y - entry.Y) > 100D)
                {
                    current = new StationRow();
                    current.StationName = null;
                    current.Y = entry.Y;
                    ordered.Add(current);
                }
                current.Sheets.Add(entry);
            }
            foreach (StationRow row in ordered)
            {
                row.Sheets.Sort(delegate(SheetEntry a, SheetEntry b) { return a.X.CompareTo(b.X); });
            }
            return ordered;
        }

        // ---------- 计划构建 ----------

        internal static List<PlanItem> BuildPlan(List<StationRow> rows, List<MapRow> mapping, bool containsMatch, int startPage, bool useOrder)
        {
            if (startPage < 1)
            {
                startPage = 1;
            }
            List<PlanItem> items = new List<PlanItem>();
            HashSet<int> usedMapRows = new HashSet<int>();
            int orderCursor = 0;
            foreach (StationRow row in rows)
            {
                int mapIndex;
                if (useOrder)
                {
                    // 顺序对齐：按图面从上到下的站点顺序，依次取台账第 N 行，不做站名比对
                    mapIndex = orderCursor < mapping.Count ? orderCursor : -1;
                    orderCursor++;
                }
                else
                {
                    mapIndex = FindMappingIndex(mapping, row.StationName, containsMatch, usedMapRows);
                }
                if (mapIndex < 0)
                {
                    foreach (SheetEntry entry in row.Sheets)
                    {
                        PlanItem item = new PlanItem();
                        item.Station = row.StationName;
                        item.SheetIndex = 0;
                        item.Total = row.Sheets.Count;
                        item.TargetId = entry.Id;
                        item.IsMText = entry.IsMText;
                        item.OldDisplay = entry.Displayed;
                        item.Status = "未匹配数据源";
                        item.Detail = useOrder
                            ? "台账行数不足（图面站点数 " + rows.Count + "，台账 " + mapping.Count + " 行）"
                            : "Excel 中没有对应站名：" + row.StationName;
                        items.Add(item);
                    }
                    continue;
                }
                usedMapRows.Add(mapIndex);
                MapRow map = mapping[mapIndex];
                int rawTotal = map.Count.HasValue ? map.Count.Value : row.Sheets.Count;
                // 起始张号：每站站内页码都从 startPage 起编，分母随之为 startPage + 本站张数 - 1
                int total = startPage + rawTotal - 1;
                // 防御：台账基号若仍带页码（如自动化传入的完整图号），先剥离，避免双重页码
                string baseNumber = map.BaseNumber ?? string.Empty;
                if (PagePartRegex.IsMatch(baseNumber))
                {
                    string strippedBase = PagePartRegex.Replace(baseNumber, string.Empty).Trim();
                    if (strippedBase.Length > 0)
                    {
                        baseNumber = strippedBase;
                    }
                }
                if (map.Count.HasValue && map.Count.Value != row.Sheets.Count)
                {
                    // 张数不一致仍按 Excel 编排，但在明细里标注
                }
                for (int i = 0; i < row.Sheets.Count; i++)
                {
                    SheetEntry entry = row.Sheets[i];
                    int page = startPage + i;
                    PlanItem item = new PlanItem();
                    // 顺序模式下站名取台账值（图面可能无标注），便于预览对照
                    item.Station = string.IsNullOrEmpty(row.StationName) ? map.Station : row.StationName;
                    item.SheetIndex = page;
                    item.Total = total;
                    item.TargetId = entry.Id;
                    item.IsMText = entry.IsMText;
                    item.OldDisplay = entry.Displayed;
                    string pageText = BuildPageText(entry, map, page, total);
                    item.NewDisplay = baseNumber + pageText;
                    string newDisplay = item.NewDisplay;
                    if (entry.IsMText)
                    {
                        Match wrapper = MTextWrapperRegex.Match(entry.Raw);
                        item.NewRaw = wrapper.Success
                            ? wrapper.Groups[1].Value + newDisplay + "}"
                            : newDisplay;
                        if (newDisplay != entry.Displayed || !wrapper.Success)
                        {
                            item.Status = "将执行";
                        }
                        else
                        {
                            item.Status = "无需修改";
                        }
                    }
                    else
                    {
                        item.NewRaw = newDisplay;
                        item.Status = newDisplay != entry.Displayed ? "将执行" : "无需修改";
                    }
                    if (map.Count.HasValue && rawTotal != row.Sheets.Count)
                    {
                        item.Detail = "张数异常：Excel=" + rawTotal + " 识别=" + row.Sheets.Count;
                        if (page > total)
                        {
                            item.Status = "张数异常";
                        }
                    }
                    items.Add(item);
                }
            }
            return items;
        }

        private static int FindMappingIndex(List<MapRow> mapping, string stationName, bool containsMatch, HashSet<int> used)
        {
            if (string.IsNullOrEmpty(stationName))
            {
                return -1;
            }
            for (int i = 0; i < mapping.Count; i++)
            {
                if (used.Contains(i))
                {
                    continue;
                }
                if (string.Equals(mapping[i].Station, stationName, StringComparison.Ordinal))
                {
                    return i;
                }
            }
            if (containsMatch)
            {
                for (int i = 0; i < mapping.Count; i++)
                {
                    if (used.Contains(i))
                    {
                        continue;
                    }
                    string station = mapping[i].Station;
                    if (station.IndexOf(stationName, StringComparison.OrdinalIgnoreCase) >= 0 ||
                        stationName.IndexOf(station, StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        return i;
                    }
                }
            }
            return -1;
        }

        private static string BuildPageText(SheetEntry entry, MapRow map, int page, int total)
        {
            // 优先沿图面原页码风格；图面没有页码而台账写的是带页码完整图号时，沿用台账的风格
            bool useEntry = entry.HasPage;
            bool useMap = !useEntry && map != null && map.HasPageStyle;
            string open = useEntry ? entry.OpenParen : (useMap ? map.OpenParen : "(");
            string close = useEntry ? entry.CloseParen : (useMap ? map.CloseParen : ")");
            string separator = useEntry ? entry.Separator : (useMap ? map.Separator : "/");
            int padWidth = useEntry ? entry.PadWidth : (useMap ? map.PadWidth : 1);
            return open + PadNumber(page, padWidth) + separator + PadNumber(total, padWidth) + close;
        }

        private static string PadNumber(int value, int width)
        {
            string text = value.ToString(System.Globalization.CultureInfo.InvariantCulture);
            while (text.Length < width)
            {
                text = "0" + text;
            }
            return text;
        }

        private static string StripMText(string raw)
        {
            if (raw == null)
            {
                return string.Empty;
            }
            if (raw.IndexOf('{') < 0 && raw.IndexOf('\\') < 0)
            {
                return raw;
            }
            string s = Regex.Replace(raw, "\\\\[A-Za-z][^;\\\\{}]*;", string.Empty);
            s = Regex.Replace(s, "\\\\[LOlKk]", string.Empty);
            s = s.Replace("{", string.Empty).Replace("}", string.Empty);
            s = s.Replace("\\P", string.Empty).Replace("\\~", " ");
            return s;
        }

        // ---------- 执行 ----------

        private static int ApplyItems(Document document, List<PlanItem> items)
        {
            int applied = 0;
            using (Transaction transaction = document.Database.TransactionManager.StartTransaction())
            {
                foreach (PlanItem item in items)
                {
                    if (item.Status != "将执行")
                    {
                        continue;
                    }
                    try
                    {
                        Entity entity = transaction.GetObject(item.TargetId, OpenMode.ForWrite, false) as Entity;
                        DBText dbText = entity as DBText;
                        MText mText = entity as MText;
                        if (dbText != null)
                        {
                            dbText.TextString = item.NewRaw;
                            applied++;
                        }
                        else if (mText != null)
                        {
                            mText.Contents = item.NewRaw;
                            applied++;
                        }
                        item.Detail = "已更新";
                    }
                    catch (System.Exception ex)
                    {
                        item.Status = "执行失败";
                        item.Detail = ex.Message;
                    }
                }
                transaction.Commit();
            }
            return applied;
        }

        private static string WriteLog(List<PlanItem> items, List<MapRow> mapping, List<StationRow> rows)
        {
            string dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "GstarCadDrawingLibrary",
                "logs");
            if (!Directory.Exists(dir))
            {
                Directory.CreateDirectory(dir);
            }
            string path = Path.Combine(dir, "numsheet-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".log");
            StringBuilder builder = new StringBuilder();
            builder.AppendLine("图号编排 " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            builder.AppendLine("数据源站名 " + mapping.Count + " 行；识别图纸行 " + rows.Count + " 组、图号 " + items.Count + " 处");
            builder.AppendLine("----------------------------------------");
            foreach (PlanItem item in items)
            {
                builder.AppendLine("[" + item.Station + "] 第" + item.SheetIndex + "/" + item.Total + "张 " +
                    item.Status + (string.IsNullOrEmpty(item.Detail) ? string.Empty : "：" + item.Detail));
                builder.AppendLine("    原: " + item.OldDisplay);
                builder.AppendLine("    新: " + item.NewDisplay);
            }
            File.WriteAllText(path, builder.ToString(), new UTF8Encoding(false));
            return path;
        }

        private static IEnumerable<ObjectId> IterateLayoutEntities(Transaction transaction, Database database)
        {
            List<ObjectId> ids = new List<ObjectId>();
            BlockTable blockTable = (BlockTable)transaction.GetObject(database.BlockTableId, OpenMode.ForRead);
            foreach (ObjectId blockId in blockTable)
            {
                BlockTableRecord record = (BlockTableRecord)transaction.GetObject(blockId, OpenMode.ForRead);
                if (!record.IsLayout)
                {
                    continue;
                }
                foreach (ObjectId objectId in record)
                {
                    ids.Add(objectId);
                }
            }
            return ids;
        }

        private static Dictionary<string, bool> CollectUnusableLayers(Database database)
        {
            Dictionary<string, bool> map = new Dictionary<string, bool>();
            using (Transaction transaction = database.TransactionManager.StartTransaction())
            {
                LayerTable layerTable = (LayerTable)transaction.GetObject(database.LayerTableId, OpenMode.ForRead);
                foreach (ObjectId layerId in layerTable)
                {
                    LayerTableRecord record = (LayerTableRecord)transaction.GetObject(layerId, OpenMode.ForRead);
                    map[record.Name] = record.IsLocked || record.IsFrozen || record.IsOff;
                }
                transaction.Commit();
            }
            return map;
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
                TraceLog("exception " + ex.GetType().Name + ": " + ex.Message + " | " + ex.StackTrace);
                document.Editor.WriteMessage("\n操作失败：" + ex.Message + "\n");
            }
        }
    }

    /// <summary>图号编排数据源选择对话框。</summary>
    internal sealed class SheetNumberDialog : Form
    {
        private readonly TextBox pathBox;
        private readonly ListView previewList;
        private readonly RadioButton wholeButton;
        private readonly RadioButton windowButton;
        private readonly RadioButton exactButton;
        private readonly RadioButton containsButton;
        private readonly NumericUpDown startPageBox;
        private readonly CheckBox orderCheck;

        public SheetNumberDialog()
        {
            Text = "图号编排（按站名替换图号并重编页码）";
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MinimizeBox = false;
            MaximizeBox = false;
            ShowInTaskbar = false;
            ClientSize = new Size(640, 470);
            Font = new System.Drawing.Font("Microsoft YaHei UI", 9F);
            BackColor = Color.White;

            Label fileLabel = new Label();
            fileLabel.Text = "数据源（Excel/CSV，列：站名 | 图号基号 | 张数可选）：";
            fileLabel.Location = new Point(12, 12);
            fileLabel.Size = new Size(420, 22);

            pathBox = new TextBox();
            pathBox.Location = new Point(12, 38);
            pathBox.Size = new Size(500, 23);

            Button browseButton = new Button();
            browseButton.Text = "浏览...";
            browseButton.Location = new Point(522, 37);
            browseButton.Size = new Size(100, 25);
            browseButton.Click += OnBrowseClick;

            Label hintLabel = new Label();
            hintLabel.Text = "页码按站内横向顺序重编为 基号(n/N)，保留每张图原有的全角/半角与补零风格；张数以 Excel 为准，缺失时按识别张数。";
            hintLabel.Location = new Point(12, 66);
            hintLabel.Size = new Size(610, 34);
            hintLabel.ForeColor = Color.FromArgb(90, 96, 100);

            previewList = new ListView();
            previewList.View = View.Details;
            previewList.FullRowSelect = true;
            previewList.Location = new Point(12, 104);
            previewList.Size = new Size(610, 180);
            previewList.Columns.Add("站名", 240);
            previewList.Columns.Add("图号基号", 260);
            previewList.Columns.Add("张数", 90);

            Label scopeLabel = new Label();
            scopeLabel.Text = "识别范围：";
            scopeLabel.Location = new Point(12, 296);
            scopeLabel.Size = new Size(80, 22);

            wholeButton = new RadioButton();
            wholeButton.Text = "全图";
            wholeButton.Checked = true;
            wholeButton.Location = new Point(100, 294);
            wholeButton.Size = new Size(80, 24);

            windowButton = new RadioButton();
            windowButton.Text = "框选";
            windowButton.Location = new Point(190, 294);
            windowButton.Size = new Size(80, 24);

            Label matchLabel = new Label();
            matchLabel.Text = "站名匹配：";
            matchLabel.Location = new Point(300, 296);
            matchLabel.Size = new Size(80, 22);

            exactButton = new RadioButton();
            exactButton.Text = "精确";
            exactButton.Location = new Point(385, 294);
            exactButton.Size = new Size(70, 24);

            containsButton = new RadioButton();
            containsButton.Text = "包含";
            containsButton.Checked = true;
            containsButton.Location = new Point(460, 294);
            containsButton.Size = new Size(70, 24);

            Label startLabel = new Label();
            startLabel.Text = "起始张号：";
            startLabel.Location = new Point(12, 332);
            startLabel.Size = new Size(80, 22);

            startPageBox = new NumericUpDown();
            startPageBox.Location = new Point(100, 330);
            startPageBox.Size = new Size(70, 23);
            startPageBox.Minimum = 1;
            startPageBox.Maximum = 9999;
            startPageBox.Value = 1;
            startPageBox.TextAlign = HorizontalAlignment.Center;

            Label startHint = new Label();
            startHint.Text = "每站都从该张号开始编号，分母同步为「起始张号 + 本站张数 - 1」。前面不参与编号的张无需删图，填 1 即保持原规则。";
            startHint.Location = new Point(180, 332);
            startHint.Size = new Size(442, 40);
            startHint.ForeColor = Color.FromArgb(90, 96, 100);

            orderCheck = new CheckBox();
            orderCheck.Text = "按台账顺序直接编排（不核对站名，图面站点须与台账同序）";
            orderCheck.Checked = true;
            orderCheck.Location = new Point(12, 378);
            orderCheck.Size = new Size(610, 24);
            ToolTip orderTip = new ToolTip();
            orderTip.SetToolTip(orderCheck,
                "勾选后按图面自上而下的站点顺序依次取台账行，不再按站名匹配。" +
                "图纸中没有「站名标注」图层时，自动按图面 Y 方向分行，每行一站。" +
                "取消勾选则恢复原逻辑：按站名（精确/包含）匹配台账行。");
            orderCheck.CheckedChanged += delegate
            {
                bool matchEnabled = !orderCheck.Checked;
                matchLabel.Enabled = matchEnabled;
                exactButton.Enabled = matchEnabled;
                containsButton.Enabled = matchEnabled;
            };

            Button okButton = new Button();
            okButton.Text = "开始编排";
            okButton.Location = new Point(430, 424);
            okButton.Size = new Size(92, 30);
            okButton.FlatStyle = FlatStyle.Flat;
            okButton.BackColor = Color.FromArgb(38, 139, 98);
            okButton.ForeColor = Color.White;
            okButton.DialogResult = DialogResult.OK;

            Button cancelButton = new Button();
            cancelButton.Text = "取消";
            cancelButton.Location = new Point(530, 424);
            cancelButton.Size = new Size(92, 30);
            cancelButton.FlatStyle = FlatStyle.Flat;
            cancelButton.DialogResult = DialogResult.Cancel;

            Controls.Add(fileLabel);
            Controls.Add(pathBox);
            Controls.Add(browseButton);
            Controls.Add(hintLabel);
            Controls.Add(previewList);
            Controls.Add(scopeLabel);
            Controls.Add(wholeButton);
            Controls.Add(windowButton);
            Controls.Add(matchLabel);
            Controls.Add(exactButton);
            Controls.Add(containsButton);
            Controls.Add(startLabel);
            Controls.Add(startPageBox);
            Controls.Add(startHint);
            Controls.Add(orderCheck);
            Controls.Add(okButton);
            Controls.Add(cancelButton);
            CancelButton = cancelButton;
        }

        public string DataFilePath
        {
            get { return pathBox.Text.Trim(); }
        }

        public bool WholeDrawing
        {
            get { return wholeButton.Checked; }
        }

        public bool ContainsMatch
        {
            get { return containsButton.Checked; }
        }

        public int StartPage
        {
            get { return (int)startPageBox.Value; }
        }

        public bool UseOrder
        {
            get { return orderCheck.Checked; }
        }

        private void OnBrowseClick(object sender, EventArgs e)
        {
            OpenFileDialog picker = new OpenFileDialog();
            picker.Title = "选择图号数据源";
            picker.Filter = "Excel/CSV (*.xlsx;*.xls;*.csv)|*.xlsx;*.xls;*.csv|全部文件 (*.*)|*.*";
            if (picker.ShowDialog() == DialogResult.OK)
            {
                pathBox.Text = picker.FileName;
                LoadPreview(picker.FileName);
            }
        }

        private void LoadPreview(string path)
        {
            previewList.Items.Clear();
            try
            {
                List<SheetNumberCommands.MapRow> mapping = SheetNumberCommands.LoadMapping(path);
                for (int i = 0; i < mapping.Count && i < 8; i++)
                {
                    ListViewItem row = new ListViewItem(mapping[i].Station);
                    row.SubItems.Add(mapping[i].BaseNumber);
                    row.SubItems.Add(mapping[i].Count.HasValue ? mapping[i].Count.Value.ToString() : "自动");
                    previewList.Items.Add(row);
                }
                if (mapping.Count == 0)
                {
                    MessageBox.Show("没有读取到有效数据行。", "图号编排", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            }
            catch (System.Exception ex)
            {
                MessageBox.Show("读取失败：" + ex.Message, "图号编排", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }
    }

    /// <summary>图纸张数统计预览对话框（选择输出方式）。</summary>
    internal sealed class SheetStatsDialog : Form
    {
        private string action;

        public SheetStatsDialog(List<SheetNumberCommands.StatsRow> stats, bool multiFile)
        {
            action = null;
            int total = 0;
            List<string> sources = new List<string>();
            foreach (SheetNumberCommands.StatsRow stat in stats)
            {
                total += stat.Count;
                if (!string.IsNullOrEmpty(stat.Source) && !sources.Contains(stat.Source))
                {
                    sources.Add(stat.Source);
                }
            }

            Text = "图纸张数统计";
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.Sizable;
            MinimizeBox = false;
            MaximizeBox = false;
            ShowInTaskbar = false;
            ClientSize = new Size(760, 470);
            Font = new System.Drawing.Font("Microsoft YaHei UI", 9F);
            BackColor = Color.White;

            Label summary = new Label();
            summary.Text = multiFile
                ? ("共 " + sources.Count + " 个文件 / " + stats.Count + " 站 / " + total + " 张图纸（按图纸从上到下排序）")
                : ("共 " + stats.Count + " 站 / " + total + " 张图纸（按图纸从上到下排序）");
            summary.Location = new Point(12, 10);
            summary.Size = new Size(720, 24);
            summary.ForeColor = Color.FromArgb(38, 90, 70);

            ListView list = new ListView();
            list.View = View.Details;
            list.FullRowSelect = true;
            list.Location = new Point(12, 40);
            list.Size = new Size(720, 380);
            if (multiFile)
            {
                list.Columns.Add("文件", 150);
            }
            list.Columns.Add("站名", 200);
            list.Columns.Add("图号", 280);
            list.Columns.Add("张数", 60);
            list.Columns.Add("备注", 110);
            for (int i = 0; i < stats.Count; i++)
            {
                SheetNumberCommands.StatsRow stat = stats[i];
                ListViewItem row = multiFile
                    ? new ListViewItem(stat.Source == null ? string.Empty : stat.Source)
                    : new ListViewItem((i + 1).ToString(
                        System.Globalization.CultureInfo.InvariantCulture));
                if (multiFile)
                {
                    row.SubItems.Add((i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture));
                }
                row.SubItems.Add(stat.Station);
                row.SubItems.Add(stat.Base);
                row.SubItems.Add(stat.Count.ToString(System.Globalization.CultureInfo.InvariantCulture));
                row.SubItems.Add(stat.Remark);
                list.Items.Add(row);
            }

            Button tableButton = new Button();
            tableButton.Text = "插入CAD表格";
            tableButton.Location = new Point(440, 428);
            tableButton.Size = new Size(100, 30);
            tableButton.FlatStyle = FlatStyle.Flat;
            tableButton.BackColor = Color.FromArgb(38, 139, 98);
            tableButton.ForeColor = Color.White;
            tableButton.Click += delegate
            {
                action = "表格";
                DialogResult = DialogResult.OK;
            };

            Button csvButton = new Button();
            csvButton.Text = "导出CSV";
            csvButton.Location = new Point(550, 428);
            csvButton.Size = new Size(88, 30);
            csvButton.FlatStyle = FlatStyle.Flat;
            csvButton.Click += delegate
            {
                action = "CSV";
                DialogResult = DialogResult.OK;
            };

            Button cancelButton = new Button();
            cancelButton.Text = "取消";
            cancelButton.Location = new Point(648, 428);
            cancelButton.Size = new Size(84, 30);
            cancelButton.FlatStyle = FlatStyle.Flat;
            cancelButton.DialogResult = DialogResult.Cancel;

            Controls.Add(summary);
            Controls.Add(list);
            Controls.Add(tableButton);
            Controls.Add(csvButton);
            Controls.Add(cancelButton);
            CancelButton = cancelButton;
        }

        public string Action
        {
            get { return action; }
        }
    }

    /// <summary>图纸张数统计范围选择对话框：当前图纸或外部 DWG 文件（可多选）。</summary>
    internal sealed class SheetScopeDialog : Form
    {
        private readonly RadioButton currentButton;
        private readonly RadioButton fileButton;
        private readonly Label fileLabel;
        private List<string> selectedFiles = new List<string>();

        public SheetScopeDialog()
        {
            Text = "图纸张数统计";
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MinimizeBox = false;
            MaximizeBox = false;
            ShowInTaskbar = false;
            ClientSize = new Size(480, 170);
            Font = new System.Drawing.Font("Microsoft YaHei UI", 9F);
            BackColor = Color.White;

            Label prompt = new Label();
            prompt.Text = "请选择要统计的图纸范围：";
            prompt.Location = new Point(16, 14);
            prompt.Size = new Size(440, 22);

            currentButton = new RadioButton();
            currentButton.Text = "当前打开的图纸";
            currentButton.Location = new Point(24, 44);
            currentButton.Size = new Size(430, 22);
            currentButton.Checked = true;

            fileButton = new RadioButton();
            fileButton.Text = "其他图纸文件（可按住 Ctrl 多选）";
            fileButton.Location = new Point(24, 72);
            fileButton.Size = new Size(430, 22);

            fileLabel = new Label();
            fileLabel.Text = "未选择文件";
            fileLabel.Location = new Point(44, 100);
            fileLabel.Size = new Size(360, 22);
            fileLabel.ForeColor = Color.Gray;

            Button browseButton = new Button();
            browseButton.Text = "选择文件…";
            browseButton.Location = new Point(404, 98);
            browseButton.Size = new Size(60, 26);
            browseButton.FlatStyle = FlatStyle.Flat;
            browseButton.Click += delegate
            {
                OpenFileDialog picker = new OpenFileDialog();
                picker.Title = "选择要统计张数的 DWG 图纸";
                picker.Filter = "DWG 图纸 (*.dwg)|*.dwg|全部文件 (*.*)|*.*";
                picker.Multiselect = true;
                if (picker.ShowDialog() == DialogResult.OK && picker.FileNames.Length > 0)
                {
                    selectedFiles = new List<string>(picker.FileNames);
                    fileButton.Checked = true;
                    if (selectedFiles.Count == 1)
                    {
                        fileLabel.Text = selectedFiles[0];
                    }
                    else
                    {
                        fileLabel.Text = "已选 " + selectedFiles.Count + " 个文件";
                    }
                    fileLabel.ForeColor = Color.FromArgb(38, 90, 70);
                }
            };

            Button okButton = new Button();
            okButton.Text = "开始统计";
            okButton.Location = new Point(276, 134);
            okButton.Size = new Size(92, 28);
            okButton.FlatStyle = FlatStyle.Flat;
            okButton.BackColor = Color.FromArgb(38, 139, 98);
            okButton.ForeColor = Color.White;
            okButton.Click += delegate
            {
                if (!currentButton.Checked && selectedFiles.Count == 0)
                {
                    MessageBox.Show("请先选择要统计的 DWG 文件。", "图纸张数统计",
                        MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
                DialogResult = DialogResult.OK;
            };

            Button cancelButton = new Button();
            cancelButton.Text = "取消";
            cancelButton.Location = new Point(378, 134);
            cancelButton.Size = new Size(86, 28);
            cancelButton.FlatStyle = FlatStyle.Flat;
            cancelButton.DialogResult = DialogResult.Cancel;

            Controls.Add(prompt);
            Controls.Add(currentButton);
            Controls.Add(fileButton);
            Controls.Add(fileLabel);
            Controls.Add(browseButton);
            Controls.Add(okButton);
            Controls.Add(cancelButton);
            CancelButton = cancelButton;
            AcceptButton = okButton;
        }

        public bool UseCurrentDrawing
        {
            get { return currentButton.Checked; }
        }

        public List<string> SelectedFiles
        {
            get { return selectedFiles; }
        }
    }

    /// <summary>图号编排预览对话框。</summary>
    internal sealed class SheetNumberPreviewDialog : Form
    {
        public SheetNumberPreviewDialog(List<SheetNumberCommands.PlanItem> items, int executable)
        {
            Text = "图号编排预览";
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.Sizable;
            MinimizeBox = false;
            MaximizeBox = false;
            ShowInTaskbar = false;
            ClientSize = new Size(900, 520);
            Font = new System.Drawing.Font("Microsoft YaHei UI", 9F);
            BackColor = Color.White;

            Label summary = new Label();
            summary.Text = "共 " + items.Count + " 处，将更新 " + executable + " 处；其余为未匹配/无需修改/张数异常（详见日志）";
            summary.Location = new Point(12, 10);
            summary.Size = new Size(860, 24);
            summary.ForeColor = Color.FromArgb(38, 90, 70);

            ListView list = new ListView();
            list.View = View.Details;
            list.FullRowSelect = true;
            list.Location = new Point(12, 40);
            list.Size = new Size(860, 410);
            list.Columns.Add("站名", 150);
            list.Columns.Add("页码", 60);
            list.Columns.Add("原图号", 240);
            list.Columns.Add("新图号", 260);
            list.Columns.Add("状态", 120);

            int shown = 0;
            foreach (SheetNumberCommands.PlanItem item in items)
            {
                if (shown >= 400)
                {
                    break;
                }
                ListViewItem row = new ListViewItem(item.Station == null ? string.Empty : item.Station);
                row.SubItems.Add(item.SheetIndex + "/" + item.Total);
                string oldDisplay = item.OldDisplay ?? string.Empty;
                row.SubItems.Add(oldDisplay.Length > 36 ? oldDisplay.Substring(0, 36) + "…" : oldDisplay);
                string newDisplay = item.NewDisplay ?? string.Empty;
                row.SubItems.Add(newDisplay.Length > 40 ? newDisplay.Substring(0, 40) + "…" : newDisplay);
                row.SubItems.Add(item.Status);
                row.ForeColor = item.Status == "将执行" ? Color.FromArgb(30, 90, 60) : Color.Gray;
                list.Items.Add(row);
                shown++;
            }

            Button applyButton = new Button();
            applyButton.Text = "应用 (" + executable + ")";
            applyButton.Location = new Point(690, 470);
            applyButton.Size = new Size(88, 30);
            applyButton.FlatStyle = FlatStyle.Flat;
            applyButton.BackColor = Color.FromArgb(38, 139, 98);
            applyButton.ForeColor = Color.White;
            applyButton.DialogResult = DialogResult.OK;

            Button cancelButton = new Button();
            cancelButton.Text = "取消";
            cancelButton.Location = new Point(786, 470);
            cancelButton.Size = new Size(86, 30);
            cancelButton.FlatStyle = FlatStyle.Flat;
            cancelButton.DialogResult = DialogResult.Cancel;

            Controls.Add(summary);
            Controls.Add(list);
            Controls.Add(applyButton);
            Controls.Add(cancelButton);
            CancelButton = cancelButton;
        }
    }
}
