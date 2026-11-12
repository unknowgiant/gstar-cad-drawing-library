using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using Gssoft.Gscad.ApplicationServices;
using Gssoft.Gscad.DatabaseServices;
using Gssoft.Gscad.Geometry;
using GcadApplication = Gssoft.Gscad.ApplicationServices.Application;

namespace GstarCadDrawingLibrary
{
    /// <summary>宏数据模型：参照实体 + 一组相对位置上的实体改动步骤。</summary>
    public sealed class RecorderMacro
    {
        public string Name { get; set; }
        public string CreatedAt { get; set; }
        public string SourceDwg { get; set; }
        public RecorderAnchor Anchor { get; set; }
        public List<RecorderStep> Steps { get; set; }
    }

    public sealed class RecorderAnchor
    {
        public string DxfName { get; set; }
        public string Layer { get; set; }
        public string Displayed { get; set; }
        public double Height { get; set; }
        public double StartX { get; set; }
        public double StartY { get; set; }
    }

    public sealed class RecorderStep
    {
        public string Kind { get; set; }          // TextChange / Move / Erase / AppendText / AppendOther
        public string EntityType { get; set; }
        public double OldOffsetX { get; set; }
        public double OldOffsetY { get; set; }
        public double NewOffsetX { get; set; }
        public double NewOffsetY { get; set; }
        public string OldRaw { get; set; }
        public string OldDisplayed { get; set; }
        public string NewRaw { get; set; }
        public string NewDisplayed { get; set; }
        public double Height { get; set; }
        public double Rotation { get; set; }
        public double WidthFactor { get; set; }
        public string Layer { get; set; }
        public string TextStyle { get; set; }
        public int Justify { get; set; }
        public double AlignOffsetX { get; set; }
        public double AlignOffsetY { get; set; }
        public double MTextWidth { get; set; }
        public int ColorIndex { get; set; }
        public string CommandName { get; set; }
    }

    internal sealed class EntitySnapshot
    {
        public long Handle;
        public string DxfName;
        public string Layer;
        public int ColorIndex;
        public bool IsText;
        public string RawText;
        public string DisplayedText;
        public double Height;
        public double WidthFactor;
        public double Rotation;
        public string TextStyle;
        public int Justify;
        public bool DefaultAlignment;
        public double KeyX;
        public double KeyY;
        public bool HasPoint;
        public double AlignX;
        public double AlignY;
        public double MTextWidth;
    }

    /// <summary>回放候选实体（回放时的一次性快照）。</summary>
    internal sealed class ReplayCandidate
    {
        public ObjectId Id;
        public string DxfName;
        public string Layer;
        public bool IsText;
        public string Displayed;
        public double KeyX;
        public double KeyY;
        public double Height;
    }

    internal sealed class ReplayPlanItem
    {
        public int InstanceIndex;
        public double AnchorX;
        public double AnchorY;
        public RecorderStep Step;
        public string Action;
        public string Status;
        public string Detail;
        public ObjectId TargetId;
        public ObjectId AnchorId;
        public double TargetX;
        public double TargetY;
    }

    internal sealed class StepDraft
    {
        public string Kind;
        public string EntityType;
        public string CommandName;
        public double OldX, OldY;
        public double NewX, NewY;
        public double AlignNewX, AlignNewY;
        public string OldRaw, OldDisplayed, NewRaw, NewDisplayed;
        public double Height, Rotation, WidthFactor, MTextWidth;
        public string Layer, TextStyle;
        public int Justify, ColorIndex;
    }

    /// <summary>操作录制/重放引擎（v2.8 新增）：录制实体改动，按参照实体+相对位置重放。</summary>
    internal static class OperationRecorderEngine
    {
        public const string MacroExtension = ".macro.json";
        private static readonly string[] IgnoredCommands = new string[]
        {
            "U", "UNDO", "REDO", "MREDO", "OOPS",
            "DLRECORD", "DLREPLAY", "DLREMACROS", "DLTOOL", "DLIB"
        };

        private static Document boundDocument;
        private static List<StepDraft> drafts;
        private static Dictionary<long, EntitySnapshot> startSnapshots;
        private static Dictionary<long, EntitySnapshot> liveSnapshots;
        private static string currentCommand;

        public static bool IsRecording { get; private set; }
        public static bool Suspended { get; set; }

        private static void Trace(string message)
        {
            try
            {
                if (!File.Exists("C:\\Temp\\dlrecorder-debug.flag"))
                {
                    return;
                }
                File.AppendAllText("C:\\Temp\\dlrecorder-trace.log",
                    DateTime.Now.ToString("HH:mm:ss.fff ") + message + Environment.NewLine);
            }
            catch
            {
            }
        }

        /// <summary>按图元句柄在模型/布局空间中定位实体（脚本化锚点输入用）。</summary>
        public static ObjectId FindEntityByHandle(Database database, long handleValue)
        {
            using (Transaction transaction = database.TransactionManager.StartTransaction())
            {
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
                        try
                        {
                            Entity entity = transaction.GetObject(objectId, OpenMode.ForRead, false) as Entity;
                            if (entity != null && entity.Handle.Value == handleValue)
                            {
                                transaction.Commit();
                                return objectId;
                            }
                        }
                        catch
                        {
                        }
                    }
                }
                transaction.Commit();
            }
            return ObjectId.Null;
        }

        public static string MacroDirectory
        {
            get
            {
                return Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "GstarCadDrawingLibrary",
                    "macros");
            }
        }

        // ---------- 文字显示值 ----------

        private static readonly Regex MTextCodeRegex = new Regex("\\\\[A-Za-z][^;\\\\{}]*;");
        private static readonly Regex MTextToggleRegex = new Regex("\\\\[LOlKk]");

        public static string GetDisplayedText(string raw, string dxfName)
        {
            if (raw == null)
            {
                return null;
            }
            if (!string.Equals(dxfName, "MTEXT", StringComparison.OrdinalIgnoreCase))
            {
                return raw;
            }
            string s = MTextCodeRegex.Replace(raw, string.Empty);
            s = MTextToggleRegex.Replace(s, string.Empty);
            s = s.Replace("{", string.Empty).Replace("}", string.Empty);
            s = s.Replace("\\P", string.Empty).Replace("\\~", " ").Replace("\\\\", "\\");
            return s;
        }

        // ---------- 快照 ----------

        private static EntitySnapshot ReadSnapshot(Entity entity)
        {
            EntitySnapshot s = new EntitySnapshot();
            s.Handle = entity.Handle.Value;
            s.DxfName = entity.Id.ObjectClass.DxfName;
            s.Layer = entity.Layer;
            s.ColorIndex = entity.ColorIndex;
            s.IsText = string.Equals(s.DxfName, "TEXT", StringComparison.OrdinalIgnoreCase) ||
                       string.Equals(s.DxfName, "MTEXT", StringComparison.OrdinalIgnoreCase) ||
                       string.Equals(s.DxfName, "ATTRIB", StringComparison.OrdinalIgnoreCase);

            DBText dbText = entity as DBText;
            MText mText = entity as MText;
            AttributeReference attrib = entity as AttributeReference;
            if (dbText != null)
            {
                s.RawText = dbText.TextString;
                s.Height = dbText.Height;
                s.WidthFactor = dbText.WidthFactor;
                s.Rotation = dbText.Rotation;
                s.TextStyle = dbText.TextStyleName;
                s.Justify = (int)dbText.Justify;
                s.DefaultAlignment = dbText.IsDefaultAlignment;
                s.AlignX = dbText.AlignmentPoint.X;
                s.AlignY = dbText.AlignmentPoint.Y;
            }
            else if (mText != null)
            {
                s.RawText = mText.Contents;
                s.Height = mText.TextHeight;
                s.WidthFactor = 0;
                s.Rotation = mText.Rotation;
                s.TextStyle = mText.TextStyleName;
                s.Justify = (int)mText.Attachment;
                s.DefaultAlignment = false;
                s.MTextWidth = mText.Width;
            }
            else if (attrib != null)
            {
                s.RawText = attrib.TextString;
                s.Height = attrib.Height;
            }
            if (s.IsText)
            {
                s.DisplayedText = GetDisplayedText(s.RawText, s.DxfName);
            }

            if (dbText != null)
            {
                s.HasPoint = true;
                if (s.DefaultAlignment)
                {
                    s.KeyX = dbText.Position.X;
                    s.KeyY = dbText.Position.Y;
                }
                else
                {
                    s.KeyX = s.AlignX;
                    s.KeyY = s.AlignY;
                }
            }
            else if (mText != null)
            {
                s.HasPoint = true;
                s.KeyX = mText.Location.X;
                s.KeyY = mText.Location.Y;
            }
            else
            {
                try
                {
                    Extents3d? bounds = entity.Bounds;
                    if (bounds.HasValue)
                    {
                        Extents3d ext = bounds.Value;
                        s.KeyX = (ext.MinPoint.X + ext.MaxPoint.X) / 2.0;
                        s.KeyY = (ext.MinPoint.Y + ext.MaxPoint.Y) / 2.0;
                        s.HasPoint = true;
                    }
                }
                catch
                {
                    s.HasPoint = false;
                }
            }
            return s;
        }

        // ---------- 录制 ----------

        public static int StartRecording(Document document)
        {
            Database database = document.Database;
            Trace("StartRecording enter doc=" + document.Name);
            Dictionary<long, EntitySnapshot> snapshots = new Dictionary<long, EntitySnapshot>();
            using (Transaction transaction = database.TransactionManager.StartTransaction())
            {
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
                        try
                        {
                            Entity entity = transaction.GetObject(objectId, OpenMode.ForRead, false) as Entity;
                            if (entity == null)
                            {
                                continue;
                            }
                            EntitySnapshot snapshot = ReadSnapshot(entity);
                            if (snapshot.HasPoint || snapshot.IsText)
                            {
                                snapshots[snapshot.Handle] = snapshot;
                            }
                        }
                        catch
                        {
                        }
                    }
                }
                transaction.Commit();
            }

            startSnapshots = snapshots;
            liveSnapshots = new Dictionary<long, EntitySnapshot>(snapshots);
            drafts = new List<StepDraft>();
            currentCommand = null;
            boundDocument = document;

            database.ObjectAppended += OnObjectAppended;
            database.ObjectModified += OnObjectModified;
            database.ObjectErased += OnObjectErased;
            database.ObjectUnappended += OnObjectUnappended;
            database.ObjectReappended += OnObjectReappended;
            document.CommandWillStart += OnCommandWillStart;
            document.CommandEnded += OnCommandEnded;
            IsRecording = true;
            Trace("StartRecording exit snapshots=" + snapshots.Count);
            return snapshots.Count;
        }

        public static RecorderMacro StopRecording(Document document, ObjectId anchorId, string macroName)
        {
            Database database = document.Database;
            Trace("StopRecording enter anchor=" + (anchorId.IsNull ? "null" : anchorId.Handle.Value.ToString("X")) +
                " drafts=" + (drafts == null ? -1 : drafts.Count));
            database.ObjectAppended -= OnObjectAppended;
            database.ObjectModified -= OnObjectModified;
            database.ObjectErased -= OnObjectErased;
            database.ObjectUnappended -= OnObjectUnappended;
            database.ObjectReappended -= OnObjectReappended;
            document.CommandWillStart -= OnCommandWillStart;
            document.CommandEnded -= OnCommandEnded;
            IsRecording = false;

            EntitySnapshot anchorCurrent;
            using (Transaction transaction = database.TransactionManager.StartTransaction())
            {
                Entity anchorEntity = transaction.GetObject(anchorId, OpenMode.ForRead, false) as Entity;
                if (anchorEntity == null)
                {
                    throw new InvalidOperationException("参照实体无效。");
                }
                anchorCurrent = ReadSnapshot(anchorEntity);
                transaction.Commit();
            }
            EntitySnapshot anchorStart;
            if (!startSnapshots.TryGetValue(anchorCurrent.Handle, out anchorStart))
            {
                anchorStart = anchorCurrent;
            }

            RecorderMacro macro = new RecorderMacro();
            macro.Name = macroName;
            macro.CreatedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
            macro.SourceDwg = document.Name;
            macro.Anchor = new RecorderAnchor();
            macro.Anchor.DxfName = anchorCurrent.DxfName;
            macro.Anchor.Layer = anchorCurrent.Layer;
            macro.Anchor.Displayed = anchorStart.DisplayedText;
            macro.Anchor.Height = anchorStart.Height;
            macro.Anchor.StartX = anchorStart.KeyX;
            macro.Anchor.StartY = anchorStart.KeyY;

            List<RecorderStep> steps = new List<RecorderStep>();
            foreach (StepDraft draft in drafts)
            {
                if (!string.IsNullOrEmpty(draft.CommandName) && Array.IndexOf(IgnoredCommands, draft.CommandName) >= 0)
                {
                    continue;
                }
                RecorderStep step = new RecorderStep();
                step.Kind = draft.Kind;
                step.EntityType = draft.EntityType;
                step.CommandName = draft.CommandName;
                step.OldOffsetX = draft.OldX - anchorStart.KeyX;
                step.OldOffsetY = draft.OldY - anchorStart.KeyY;
                step.NewOffsetX = draft.NewX - anchorStart.KeyX;
                step.NewOffsetY = draft.NewY - anchorStart.KeyY;
                step.AlignOffsetX = draft.AlignNewX - anchorStart.KeyX;
                step.AlignOffsetY = draft.AlignNewY - anchorStart.KeyY;
                step.OldRaw = draft.OldRaw;
                step.OldDisplayed = draft.OldDisplayed;
                step.NewRaw = draft.NewRaw;
                step.NewDisplayed = draft.NewDisplayed;
                step.Height = draft.Height;
                step.Rotation = draft.Rotation;
                step.WidthFactor = draft.WidthFactor;
                step.Layer = draft.Layer;
                step.TextStyle = draft.TextStyle;
                step.Justify = draft.Justify;
                step.MTextWidth = draft.MTextWidth;
                step.ColorIndex = draft.ColorIndex;
                steps.Add(step);
            }
            macro.Steps = steps;
            Trace("StopRecording steps=" + steps.Count);
            drafts = null;
            startSnapshots = null;
            liveSnapshots = null;
            boundDocument = null;
            return macro;
        }

        public static void CancelRecording(Document document)
        {
            if (!IsRecording)
            {
                return;
            }
            Database database = document.Database;
            database.ObjectAppended -= OnObjectAppended;
            database.ObjectModified -= OnObjectModified;
            database.ObjectErased -= OnObjectErased;
            database.ObjectUnappended -= OnObjectUnappended;
            database.ObjectReappended -= OnObjectReappended;
            document.CommandWillStart -= OnCommandWillStart;
            document.CommandEnded -= OnCommandEnded;
            IsRecording = false;
            drafts = null;
            startSnapshots = null;
            liveSnapshots = null;
            boundDocument = null;
        }

        private static void OnCommandWillStart(object sender, CommandEventArgs e)
        {
            if (!IsRecording)
            {
                return;
            }
            currentCommand = GetCommandName(e);
        }

        private static void OnCommandEnded(object sender, CommandEventArgs e)
        {
            if (!IsRecording)
            {
                return;
            }
            currentCommand = null;
        }

        private static string GetCommandName(CommandEventArgs e)
        {
            return e.GlobalCommandName;
        }

        private static StepDraft NewDraft(string kind, EntitySnapshot snapshot)
        {
            StepDraft draft = new StepDraft();
            draft.Kind = kind;
            draft.EntityType = snapshot.DxfName;
            draft.CommandName = currentCommand;
            draft.Layer = snapshot.Layer;
            draft.ColorIndex = snapshot.ColorIndex;
            draft.Height = snapshot.Height;
            draft.Rotation = snapshot.Rotation;
            draft.WidthFactor = snapshot.WidthFactor;
            draft.TextStyle = snapshot.TextStyle;
            draft.Justify = snapshot.Justify;
            draft.MTextWidth = snapshot.MTextWidth;
            return draft;
        }

        private static void OnObjectAppended(object sender, ObjectEventArgs e)
        {
            if (!IsRecording || Suspended)
            {
                return;
            }
            try
            {
                Entity entity = e.DBObject as Entity;
                if (entity == null)
                {
                    return;
                }
                EntitySnapshot snapshot = ReadSnapshot(entity);
                if (!snapshot.HasPoint && !snapshot.IsText)
                {
                    return;
                }
                startSnapshots[snapshot.Handle] = snapshot;
                liveSnapshots[snapshot.Handle] = snapshot;
                StepDraft draft = NewDraft(snapshot.IsText ? "AppendText" : "AppendOther", snapshot);
                draft.NewX = snapshot.KeyX;
                draft.NewY = snapshot.KeyY;
                draft.AlignNewX = snapshot.AlignX;
                draft.AlignNewY = snapshot.AlignY;
                draft.NewRaw = snapshot.RawText;
                draft.NewDisplayed = snapshot.DisplayedText;
                drafts.Add(draft);
            }
            catch
            {
            }
        }

        private static void OnObjectModified(object sender, ObjectEventArgs e)
        {
            if (!IsRecording || Suspended)
            {
                return;
            }
            try
            {
                Entity entity = e.DBObject as Entity;
                if (entity == null)
                {
                    return;
                }
                EntitySnapshot snapshot = ReadSnapshot(entity);
                EntitySnapshot previous;
                if (!liveSnapshots.TryGetValue(snapshot.Handle, out previous))
                {
                    // 会话开始后未登记的实体（异常情况）→ 只建立基线
                    startSnapshots[snapshot.Handle] = snapshot;
                    liveSnapshots[snapshot.Handle] = snapshot;
                    return;
                }
                liveSnapshots[snapshot.Handle] = snapshot;

                bool textChanged = snapshot.IsText && previous.IsText &&
                    !string.Equals(previous.RawText, snapshot.RawText, StringComparison.Ordinal);
                bool moved = snapshot.HasPoint && previous.HasPoint &&
                    Math.Abs(previous.KeyX - snapshot.KeyX) + Math.Abs(previous.KeyY - snapshot.KeyY) > 1e-9;

                if (textChanged)
                {
                    StepDraft draft = NewDraft("TextChange", snapshot);
                    draft.OldX = previous.KeyX;
                    draft.OldY = previous.KeyY;
                    draft.NewX = snapshot.KeyX;
                    draft.NewY = snapshot.KeyY;
                    draft.AlignNewX = snapshot.AlignX;
                    draft.AlignNewY = snapshot.AlignY;
                    draft.OldRaw = previous.RawText;
                    draft.OldDisplayed = previous.DisplayedText;
                    draft.NewRaw = snapshot.RawText;
                    draft.NewDisplayed = snapshot.DisplayedText;
                    drafts.Add(draft);
                }
                else if (moved)
                {
                    StepDraft draft = NewDraft("Move", snapshot);
                    draft.OldX = previous.KeyX;
                    draft.OldY = previous.KeyY;
                    draft.NewX = snapshot.KeyX;
                    draft.NewY = snapshot.KeyY;
                    draft.AlignNewX = snapshot.AlignX;
                    draft.AlignNewY = snapshot.AlignY;
                    drafts.Add(draft);
                }
            }
            catch
            {
            }
        }

        private static void OnObjectErased(object sender, ObjectErasedEventArgs e)
        {
            if (!IsRecording || Suspended)
            {
                return;
            }
            try
            {
                if (!e.Erased)
                {
                    // 撤销擦除（恢复显示）→ 恢复基线，不记录
                    Entity entity = e.DBObject as Entity;
                    if (entity != null)
                    {
                        long handle = entity.Handle.Value;
                        EntitySnapshot restored;
                        if (!liveSnapshots.ContainsKey(handle))
                        {
                            restored = startSnapshots.ContainsKey(handle)
                                ? startSnapshots[handle]
                                : ReadSnapshot(entity);
                            startSnapshots[handle] = restored;
                            liveSnapshots[handle] = restored;
                        }
                    }
                    return;
                }
                Entity erased = e.DBObject as Entity;
                if (erased == null)
                {
                    return;
                }
                EntitySnapshot snapshot;
                if (!liveSnapshots.TryGetValue(erased.Handle.Value, out snapshot))
                {
                    snapshot = ReadSnapshot(erased);
                }
                if (!startSnapshots.ContainsKey(snapshot.Handle))
                {
                    return; // 本会话新增又删除 → 忽略
                }
                StepDraft draft = NewDraft("Erase", snapshot);
                draft.OldX = snapshot.KeyX;
                draft.OldY = snapshot.KeyY;
                draft.OldRaw = snapshot.RawText;
                draft.OldDisplayed = snapshot.DisplayedText;
                drafts.Add(draft);
                liveSnapshots.Remove(snapshot.Handle);
            }
            catch
            {
            }
        }

        private static void OnObjectUnappended(object sender, ObjectEventArgs e)
        {
            if (!IsRecording || Suspended)
            {
                return;
            }
            try
            {
                Entity entity = e.DBObject as Entity;
                if (entity == null)
                {
                    return;
                }
                long handle = entity.Handle.Value;
                liveSnapshots.Remove(handle);
                startSnapshots.Remove(handle);
            }
            catch
            {
            }
        }

        private static void OnObjectReappended(object sender, ObjectEventArgs e)
        {
            if (!IsRecording || Suspended)
            {
                return;
            }
            try
            {
                Entity entity = e.DBObject as Entity;
                if (entity == null)
                {
                    return;
                }
                EntitySnapshot snapshot = ReadSnapshot(entity);
                if (startSnapshots.ContainsKey(snapshot.Handle))
                {
                    liveSnapshots[snapshot.Handle] = startSnapshots[snapshot.Handle];
                }
                else
                {
                    startSnapshots[snapshot.Handle] = snapshot;
                    liveSnapshots[snapshot.Handle] = snapshot;
                }
            }
            catch
            {
            }
        }

        // ---------- 宏存取 ----------

        public static void EnsureDirectory()
        {
            if (!Directory.Exists(MacroDirectory))
            {
                Directory.CreateDirectory(MacroDirectory);
            }
        }

        public static string SaveMacro(RecorderMacro macro)
        {
            EnsureDirectory();
            string safeName = MakeSafeFileName(macro.Name);
            if (string.IsNullOrEmpty(safeName))
            {
                safeName = "macro";
            }
            string path = Path.Combine(MacroDirectory, safeName + MacroExtension);
            JsonSerializerOptions options = new JsonSerializerOptions();
            options.WriteIndented = true;
            options.Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping;
            File.WriteAllText(path, JsonSerializer.Serialize<RecorderMacro>(macro, options), new UTF8Encoding(false));
            Trace("SaveMacro path=" + path);
            return path;
        }

        public static RecorderMacro LoadMacro(string path)
        {
            return JsonSerializer.Deserialize<RecorderMacro>(File.ReadAllText(path));
        }

        private static string MakeSafeFileName(string name)
        {
            if (string.IsNullOrEmpty(name))
            {
                return string.Empty;
            }
            char[] invalid = Path.GetInvalidFileNameChars();
            StringBuilder builder = new StringBuilder();
            foreach (char c in name)
            {
                builder.Append(Array.IndexOf(invalid, c) >= 0 ? '_' : c);
            }
            return builder.ToString().Trim();
        }

        // ---------- 回放 ----------

        /// <summary>收集回放范围内的实体快照（文字 + 全部）。</summary>
        public static List<ReplayCandidate> CollectCandidates(Database database, ObjectId[] selectionIds)
        {
            List<ReplayCandidate> candidates = new List<ReplayCandidate>();
            Dictionary<string, bool> skipLayers = CollectUnusableLayers(database);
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
                        bool unusable;
                        if (skipLayers.TryGetValue(entity.Layer, out unusable) && unusable)
                        {
                            continue;
                        }
                        EntitySnapshot snapshot = ReadSnapshot(entity);
                        if (!snapshot.HasPoint && !snapshot.IsText)
                        {
                            continue;
                        }
                        ReplayCandidate candidate = new ReplayCandidate();
                        candidate.Id = objectId;
                        candidate.DxfName = snapshot.DxfName;
                        candidate.Layer = snapshot.Layer;
                        candidate.IsText = snapshot.IsText;
                        candidate.Displayed = snapshot.DisplayedText;
                        candidate.KeyX = snapshot.KeyX;
                        candidate.KeyY = snapshot.KeyY;
                        candidate.Height = snapshot.Height;
                        candidates.Add(candidate);
                    }
                    catch
                    {
                    }
                }
                transaction.Commit();
            }
            return candidates;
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

        /// <summary>找参照实例：按类型/图层/显示值/字高匹配。</summary>
        public static List<ReplayCandidate> FindAnchorInstances(List<ReplayCandidate> candidates, RecorderAnchor anchor)
        {
            List<ReplayCandidate> found = new List<ReplayCandidate>();
            bool matchText = anchor.Displayed != null && anchor.Displayed.Length > 0;
            foreach (ReplayCandidate candidate in candidates)
            {
                if (!string.Equals(candidate.DxfName, anchor.DxfName, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                if (!string.Equals(candidate.Layer, anchor.Layer, StringComparison.Ordinal))
                {
                    continue;
                }
                if (matchText)
                {
                    if (!candidate.IsText)
                    {
                        continue;
                    }
                    if (!string.Equals(candidate.Displayed, anchor.Displayed, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }
                }
                if (anchor.Height > 0 && candidate.Height > 0)
                {
                    double ratio = candidate.Height / anchor.Height;
                    if (ratio < 0.85 || ratio > 1.18)
                    {
                        continue;
                    }
                }
                found.Add(candidate);
            }
            return found;
        }

        public static double ComputeTolerance(RecorderMacro macro)
        {
            List<double> xs = new List<double>();
            List<double> ys = new List<double>();
            foreach (RecorderStep step in macro.Steps)
            {
                if (step.Kind == "Erase" || step.Kind == "Move")
                {
                    xs.Add(step.OldOffsetX);
                    ys.Add(step.OldOffsetY);
                }
                else
                {
                    xs.Add(step.NewOffsetX);
                    ys.Add(step.NewOffsetY);
                }
            }
            if (xs.Count < 2)
            {
                return 2.5;
            }
            double min = double.MaxValue;
            for (int i = 0; i < xs.Count; i++)
            {
                for (int j = i + 1; j < xs.Count; j++)
                {
                    double d = Math.Sqrt((xs[i] - xs[j]) * (xs[i] - xs[j]) + (ys[i] - ys[j]) * (ys[i] - ys[j]));
                    if (d < min && d > 1e-9)
                    {
                        min = d;
                    }
                }
            }
            if (min == double.MaxValue)
            {
                return 2.5;
            }
            double tol = min / 3.0;
            if (tol < 1.0)
            {
                tol = 1.0;
            }
            if (tol > 5.0)
            {
                tol = 5.0;
            }
            return tol;
        }
    }
}
