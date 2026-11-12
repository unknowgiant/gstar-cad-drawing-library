using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using Gssoft.Gscad.ApplicationServices;
using Gssoft.Gscad.DatabaseServices;
using Gssoft.Gscad.EditorInput;
using Gssoft.Gscad.Runtime;
using GcadApplication = Gssoft.Gscad.ApplicationServices.Application;

namespace GstarCadDrawingLibrary
{
    /// <summary>图层与选择增强：一键显隐、自动归层、按类型批量换层、选择集保存与调用。</summary>
    public sealed class LayerEnhancedCommands
    {
        private static readonly Dictionary<string, ObjectIdCollection> StoredSelections =
            new Dictionary<string, ObjectIdCollection>(StringComparer.CurrentCultureIgnoreCase);

        [CommandMethod("DLLAYERSHOW")]
        public void ShowOnlyLayers()
        {
            Run(delegate(Document document)
            {
                ChangeLayerVisibility(document, true);
            });
        }

        [CommandMethod("DLLAYERHIDEOFF")]
        public void HideOnlyLayers()
        {
            Run(delegate(Document document)
            {
                ChangeLayerVisibility(document, false);
            });
        }

        [CommandMethod("DLLAYERAUTO")]
        public void AutoSortLayers()
        {
            Run(delegate(Document document)
            {
                Editor editor = document.Editor;
                string textLayer;
                if (!TryGetString(editor, "\n文字归入图层 <文字>：", true, out textLayer))
                {
                    return;
                }

                string dimLayer;
                if (!TryGetString(editor, "\n标注归入图层 <标注>：", true, out dimLayer))
                {
                    return;
                }

                string hatchLayer;
                if (!TryGetString(editor, "\n填充归入图层 <填充>：", true, out hatchLayer))
                {
                    return;
                }

                Database database = document.Database;
                int textMoved = 0;
                int dimMoved = 0;
                int hatchMoved = 0;

                using (Transaction transaction = database.TransactionManager.StartTransaction())
                {
                    ObjectId textLayerId = EnsureLayer(database, transaction, textLayer);
                    ObjectId dimLayerId = EnsureLayer(database, transaction, dimLayer);
                    ObjectId hatchLayerId = EnsureLayer(database, transaction, hatchLayer);

                    BlockTableRecord currentSpace = (BlockTableRecord)transaction.GetObject(database.CurrentSpaceId, OpenMode.ForRead);
                    List<ObjectId> entityIds = new List<ObjectId>();
                    foreach (ObjectId objectId in currentSpace)
                    {
                        entityIds.Add(objectId);
                    }

                    foreach (ObjectId objectId in entityIds)
                    {
                        Entity entity = transaction.GetObject(objectId, OpenMode.ForWrite, false) as Entity;
                        if (entity == null)
                        {
                            continue;
                        }

                        string dxfName = objectId.ObjectClass.DxfName;
                        bool isText = string.Equals(dxfName, "TEXT", StringComparison.OrdinalIgnoreCase)
                            || string.Equals(dxfName, "MTEXT", StringComparison.OrdinalIgnoreCase);
                        bool isDimension = entity is Dimension || string.Equals(dxfName, "LEADER", StringComparison.OrdinalIgnoreCase)
                            || string.Equals(dxfName, "MULTILEADER", StringComparison.OrdinalIgnoreCase)
                            || string.Equals(dxfName, "TOLERANCE", StringComparison.OrdinalIgnoreCase);
                        bool isHatch = string.Equals(dxfName, "HATCH", StringComparison.OrdinalIgnoreCase);

                        if (isText)
                        {
                            entity.LayerId = textLayerId;
                            textMoved++;
                        }
                        else if (isDimension)
                        {
                            entity.LayerId = dimLayerId;
                            dimMoved++;
                        }
                        else if (isHatch)
                        {
                            entity.LayerId = hatchLayerId;
                            hatchMoved++;
                        }
                    }

                    transaction.Commit();
                }

                editor.Regen();
                editor.WriteMessage(
                    "\n自动归层完成：文字 " + textMoved + " 个 →“" + textLayer
                    + "”，标注 " + dimMoved + " 个 →“" + dimLayer
                    + "”，填充 " + hatchMoved + " 个 →“" + hatchLayer + "”。\n");
            });
        }

        [CommandMethod("DLSELKEEP")]
        public void SaveSelection()
        {
            Run(delegate(Document document)
            {
                Editor editor = document.Editor;
                ObjectId[] selectedIds = GetSelection(document, "选择要保存的对象");
                if (selectedIds == null)
                {
                    return;
                }

                string name;
                if (!TryGetString(editor, "\n为该选择集命名：", false, out name))
                {
                    return;
                }

                ObjectIdCollection collection = new ObjectIdCollection();
                foreach (ObjectId objectId in selectedIds)
                {
                    collection.Add(objectId);
                }

                StoredSelections[name] = collection;
                editor.WriteMessage(
                    "\n已保存选择集“" + name + "”（" + collection.Count + " 个对象，会话内有效）。用 DLSELCALL 调用。\n");
            });
        }

        [CommandMethod("DLSELCALL")]
        public void RecallSelection()
        {
            Run(delegate(Document document)
            {
                Editor editor = document.Editor;
                if (StoredSelections.Count == 0)
                {
                    editor.WriteMessage("\n当前会话还没有保存过选择集。\n");
                    return;
                }

                string name;
                if (!TryGetString(editor, "\n输入要调用的选择集名称（可用 DLSECLIST 查看清单）：", false, out name))
                {
                    return;
                }

                ObjectIdCollection collection;
                if (!StoredSelections.TryGetValue(name, out collection))
                {
                    editor.WriteMessage("\n没有名为“" + name + "”的选择集。输入 DLSECLIST 查看清单。\n");
                    return;
                }

                List<ObjectId> valid = new List<ObjectId>();
                foreach (ObjectId objectId in collection)
                {
                    if (objectId.IsValid && !objectId.IsErased)
                    {
                        valid.Add(objectId);
                    }
                }

                editor.SetImpliedSelection(valid.ToArray());
                editor.WriteMessage("\n已选中 “" + name + "” 中的 " + valid.Count + " 个对象。\n");
            });
        }

        [CommandMethod("DLSECLIST")]
        public void ListSelections()
        {
            Run(delegate(Document document)
            {
                if (StoredSelections.Count == 0)
                {
                    document.Editor.WriteMessage("\n当前会话还没有保存过选择集。\n");
                    return;
                }

                document.Editor.WriteMessage("\n已保存的选择集：");
                foreach (KeyValuePair<string, ObjectIdCollection> pair in StoredSelections)
                {
                    document.Editor.WriteMessage("\n  " + pair.Key + "（" + pair.Value.Count + " 个对象）");
                }

                document.Editor.WriteMessage("\n");
            });
        }

        private static void ChangeLayerVisibility(Document document, bool showMode)
        {
            Editor editor = document.Editor;
            string names;
            if (!TryGetString(editor, showMode
                    ? "\n输入要显示的图层清单（英文逗号分隔，如 0,图层1）："
                    : "\n输入要关闭的图层清单（英文逗号分隔）：",
                false,
                out names))
            {
                return;
            }

            string[] wanted = names.Split(new char[] { ',', '，' }, StringSplitOptions.RemoveEmptyEntries);
            if (wanted.Length == 0)
            {
                editor.WriteMessage("\n未输入任何图层名。\n");
                return;
            }

            Database database = document.Database;
            string currentLayerName = string.Empty;
            int toggled = 0;
            int missing = 0;
            using (Transaction transaction = database.TransactionManager.StartTransaction())
            {
                LayerTableRecord currentLayer = transaction.GetObject(database.Clayer, OpenMode.ForRead) as LayerTableRecord;
                currentLayerName = currentLayer == null ? string.Empty : currentLayer.Name;

                LayerTable layerTable = (LayerTable)transaction.GetObject(database.LayerTableId, OpenMode.ForRead);
                foreach (ObjectId layerId in layerTable)
                {
                    LayerTableRecord layer = transaction.GetObject(layerId, OpenMode.ForWrite) as LayerTableRecord;
                    if (layer == null)
                    {
                        continue;
                    }

                    bool inList = false;
                    foreach (string wantedName in wanted)
                    {
                        if (string.Equals(layer.Name, wantedName.Trim(), StringComparison.OrdinalIgnoreCase))
                        {
                            inList = true;
                            break;
                        }
                    }

                    if (showMode)
                    {
                        bool shouldOff = !inList;
                        if (layer.IsOff != shouldOff)
                        {
                            if (shouldOff && string.Equals(layer.Name, currentLayerName, StringComparison.OrdinalIgnoreCase))
                            {
                                continue;
                            }

                            layer.IsOff = shouldOff;
                            toggled++;
                        }
                    }
                    else
                    {
                        if (layer.IsOff != inList)
                        {
                            if (inList && string.Equals(layer.Name, currentLayerName, StringComparison.OrdinalIgnoreCase))
                            {
                                continue;
                            }

                            layer.IsOff = inList;
                            toggled++;
                        }
                    }
                }

                foreach (string wantedName in wanted)
                {
                    string trimmed = wantedName.Trim();
                    if (trimmed.Length > 0 && !layerTable.Has(trimmed))
                    {
                        missing++;
                        editor.WriteMessage("\n提示：图层“" + trimmed + "”不存在。");
                    }
                }

                transaction.Commit();
            }

            editor.Regen();
            editor.WriteMessage(
                "\n图层状态切换完成：调整 " + toggled + " 个图层" + (missing > 0 ? "，缺失 " + missing + " 个图层名" : string.Empty) + "。\n");
        }

        internal static ObjectId EnsureLayer(Database database, Transaction transaction, string layerName)
        {
            LayerTable layerTable = (LayerTable)transaction.GetObject(database.LayerTableId, OpenMode.ForRead);
            if (layerTable.Has(layerName))
            {
                return layerTable[layerName];
            }

            LayerTableRecord layer = new LayerTableRecord();
            layer.Name = layerName;
            ObjectId layerId = layerTable.Add(layer);
            transaction.AddNewlyCreatedDBObject(layer, true);
            return layerId;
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

        private static ObjectId[] GetSelection(Document document, string message)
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
