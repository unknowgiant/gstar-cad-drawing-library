using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using Gssoft.Gscad.ApplicationServices;
using Gssoft.Gscad.DatabaseServices;
using Gssoft.Gscad.EditorInput;
using Gssoft.Gscad.Geometry;
using Gssoft.Gscad.Runtime;
using GcadApplication = Gssoft.Gscad.ApplicationServices.Application;

namespace GstarCadDrawingLibrary
{
    /// <summary>
    /// OLE 表格转图片块（v2.11.5）：逐个激活图纸中的 OLE 对象，由 Excel 导出高清 PNG，
    /// 再以光栅图像＋块的形式原位替换原 OLE，彻底消除 OLE 导致的拖动/复制卡顿。
    /// 同时可把每个 OLE 内嵌的工作簿另存为 xlsx 备份，保留可编辑数据。
    /// </summary>
    public sealed class OleTableCommands
    {
        /// <summary>验证阶段只处理前若干个（设为 0 表示不限，处理全部）。</summary>
        private const int TestLimit = 0;
        /// <summary>
        /// 把当前图纸中的 OLE 对象批量转换为图片块（原位替换）。
        /// 图片保存到图纸同目录「OLE图片」子目录，Excel 备份保存到「表格备份」子目录。
        /// </summary>
        [CommandMethod("DLOLE2IMG")]
        public void OleToImage()
        {
            Document document = GcadApplication.DocumentManager.MdiActiveDocument;
            if (document == null)
            {
                return;
            }

            try
            {
                File.AppendAllText(
                    Path.Combine(Path.GetTempPath(), "ole2img-trace.txt"),
                    DateTime.Now.ToString("HH:mm:ss") + " START " + document.Name + "\r\n");
            }
            catch
            {
            }

            Editor editor = document.Editor;
            List<ObjectId> ids;
            using (Transaction transaction = document.Database.TransactionManager.StartTransaction())
            {
                BlockTable blockTable = (BlockTable)transaction.GetObject(
                    document.Database.BlockTableId, OpenMode.ForRead);
                BlockTableRecord modelSpace = (BlockTableRecord)transaction.GetObject(
                    blockTable[BlockTableRecord.ModelSpace], OpenMode.ForRead);
                ids = new List<ObjectId>();
                foreach (ObjectId objectId in modelSpace)
                {
                    if (string.Equals(objectId.ObjectClass.DxfName, "OLE2FRAME", StringComparison.OrdinalIgnoreCase))
                    {
                        ids.Add(objectId);
                    }
                }

                transaction.Commit();
            }

            if (ids.Count == 0)
            {
                editor.WriteMessage("\n当前图纸中没有 OLE 对象。\n");
                return;
            }

            editor.WriteMessage("\n共 " + ids.Count + " 个 OLE 对象，开始逐个转换（会自动打开/关闭 Excel）……\n");
            OleConvertDriver.Start(document, ids, TestLimit);
        }

        /// <summary>实验命令：只导出前几个 OLE 的 xlsx 与 PNG，不做替换。</summary>
        [CommandMethod("DLOLETEST", CommandFlags.Session)]
        public void ExportTest()
        {
            Document document = GcadApplication.DocumentManager.MdiActiveDocument;
            if (document == null)
            {
                return;
            }

            List<ObjectId> ids = new List<ObjectId>();
            using (Transaction transaction = document.Database.TransactionManager.StartTransaction())
            {
                BlockTable blockTable = (BlockTable)transaction.GetObject(
                    document.Database.BlockTableId, OpenMode.ForRead);
                BlockTableRecord modelSpace = (BlockTableRecord)transaction.GetObject(
                    blockTable[BlockTableRecord.ModelSpace], OpenMode.ForRead);
                foreach (ObjectId objectId in modelSpace)
                {
                    if (string.Equals(objectId.ObjectClass.DxfName, "OLE2FRAME", StringComparison.OrdinalIgnoreCase))
                    {
                        ids.Add(objectId);
                    }
                }

                transaction.Commit();
            }

            document.Editor.WriteMessage("\n找到 " + ids.Count + " 个 OLE 对象，开始导出（仅前 5 个用于验证）……\n");
            OleConvertDriver.StartTest(document, ids, 5);
        }
    }

    /// <summary>OLE 转图片块的驱动（基于 Application.Idle 的逐项状态机）。</summary>
    internal static class OleConvertDriver
    {
        private static List<ObjectId> targets;
        private static int index;
        private static int limit;
        private static bool replaceMode;
        private static string imageDir;
        private static string excelDir;
        private static Document document;
        private static int idleTicks;
        private static bool running;
        private static int okCount;
        private static int failCount;
        private static readonly List<string> Log = new List<string>();

        public static void Start(Document doc, List<ObjectId> ids)
        {
            Setup(doc, ids, ids.Count, true);
        }

        public static void Start(Document doc, List<ObjectId> ids, int maxCount)
        {
            Setup(doc, ids, maxCount <= 0 ? ids.Count : Math.Min(maxCount, ids.Count), true);
        }

        public static void StartTest(Document doc, List<ObjectId> ids, int maxCount)
        {
            string tempRoot = Path.Combine(
                Path.GetTempPath(),
                "OleExport-" + DateTime.Now.ToString("yyyyMMdd-HHmmss"));
            Setup(doc, ids, Math.Min(maxCount, ids.Count), false);
            imageDir = tempRoot;
            excelDir = tempRoot;
            Directory.CreateDirectory(tempRoot);
        }

        private static void Setup(Document doc, List<ObjectId> ids, int maxCount, bool replace)
        {
            document = doc;
            targets = ids;
            limit = maxCount;
            replaceMode = replace;
            index = 0;
            okCount = 0;
            failCount = 0;
            running = true;
            Log.Clear();

            if (replace)
            {
                string dwg = string.Empty;
                try
                {
                    dwg = doc.Database.Filename;
                }
                catch
                {
                }

                string baseDir = string.IsNullOrEmpty(dwg)
                    ? Path.Combine(Path.GetTempPath(), "OleImages")
                    : Path.GetDirectoryName(dwg);
                if (string.IsNullOrEmpty(baseDir))
                {
                    baseDir = Path.Combine(Path.GetTempPath(), "OleImages");
                }

                imageDir = Path.Combine(baseDir, "OLE图片");
                excelDir = Path.Combine(baseDir, "表格备份");
            }

            Directory.CreateDirectory(imageDir);
            Directory.CreateDirectory(excelDir);
            Log.Add("imageDir=" + imageDir);
            Log.Add("excelDir=" + excelDir);
            Log.Add("count=" + limit);

            GcadApplication.Idle += OnIdle;
            NextOle();
        }

        private static void NextOle()
        {
            if (index >= limit)
            {
                Finish();
                return;
            }

            idleTicks = 0;
            try
            {
                document.Editor.WriteMessage("\n[" + (index + 1) + "/" + limit + "] 正在激活 OLE……");
                document.Editor.SetImpliedSelection(new ObjectId[] { targets[index] });
                document.SendStringToExecute("_.OLEOPEN ", true, false, false);
            }
            catch (System.Exception ex)
            {
                Log.Add("SEND_ERR " + index + " " + ex.Message);
                failCount++;
                index++;
                NextOle();
            }
        }

        private static void OnIdle(object sender, EventArgs e)
        {
            if (!running)
            {
                return;
            }

            idleTicks++;
            if (idleTicks < 4)
            {
                return;
            }

            try
            {
                object app = GetActiveExcel();
                if (app == null)
                {
                    if (idleTicks > 100)
                    {
                        Log.Add("NO_EXCEL " + index);
                        failCount++;
                        Advance();
                    }

                    return;
                }

                object workbook = GetProperty(app, "ActiveWorkbook");
                if (workbook == null)
                {
                    if (idleTicks > 100)
                    {
                        Log.Add("NO_WB " + index);
                        failCount++;
                        Advance();
                    }

                    return;
                }

                string stem = index.ToString("D3");
                string xlsx = Path.Combine(excelDir, stem + ".xlsx");
                string png = Path.Combine(imageDir, stem + ".png");

                try
                {
                    Invoke(workbook, "SaveCopyAs", new object[] { xlsx });
                }
                catch (System.Exception exs)
                {
                    Log.Add("XLSX_ERR " + index + " " + exs.Message);
                }

                bool pngOk = ExportSheetImage(app, workbook, png);
                if (!pngOk)
                {
                    System.Threading.Thread.Sleep(400);
                    pngOk = ExportSheetImage(app, workbook, png);
                }

                Log.Add((pngOk ? "PNG_OK " : "PNG_FAIL ") + index);

                try
                {
                    Invoke(workbook, "Close", new object[] { false });
                }
                catch
                {
                }

                if (pngOk && replaceMode)
                {
                    if (ReplaceOleWithImage(targets[index], png, stem))
                    {
                        okCount++;
                        Log.Add("REPLACED " + index);
                    }
                    else
                    {
                        failCount++;
                        Log.Add("REPLACE_FAIL " + index);
                    }
                }
                else
                {
                    okCount++;
                }

                Advance();
            }
            catch (System.Exception ex)
            {
                if (idleTicks > 40)
                {
                    Log.Add("FAIL " + index + " " + ex.Message);
                    failCount++;
                    Advance();
                }
            }
        }

        /// <summary>把 Excel 当前工作表的已用区域导出为放大 3 倍的 PNG。</summary>
        private static bool ExportSheetImage(object app, object workbook, string pngPath)
        {
            object tempWorkbook = null;
            try
            {
                object sheet = GetProperty(workbook, "ActiveSheet");
                object usedRange = GetProperty(sheet, "UsedRange");
                if (usedRange == null)
                {
                    return false;
                }

                double width = Convert.ToDouble(GetProperty(usedRange, "Width"));
                double height = Convert.ToDouble(GetProperty(usedRange, "Height"));
                if (width <= 0 || height <= 0)
                {
                    return false;
                }

                Invoke(usedRange, "Copy", null);
                System.Threading.Thread.Sleep(200);

                tempWorkbook = Invoke(GetProperty(app, "Workbooks"), "Add", null);
                object tempSheet = GetProperty(tempWorkbook, "ActiveSheet");
                object charts = GetProperty(tempSheet, "ChartObjects");
                object chartObject = Invoke(
                    charts, "Add", new object[] { 0, 0, width * 3D, height * 3D });
                object chart = GetProperty(chartObject, "Chart");
                Invoke(chart, "Paste", null);
                System.Threading.Thread.Sleep(200);
                Invoke(chart, "Export", new object[] { pngPath, "PNG" });
                return File.Exists(pngPath);
            }
            catch (System.Exception ex)
            {
                Log.Add("EXPORT_ERR " + ex.Message);
                return false;
            }
            finally
            {
                if (tempWorkbook != null)
                {
                    try
                    {
                        Invoke(tempWorkbook, "Close", new object[] { false });
                    }
                    catch
                    {
                    }
                }
            }
        }

        /// <summary>用 PNG 生成光栅图像块，插到原 OLE 位置并删除该 OLE。</summary>
        private static bool ReplaceOleWithImage(ObjectId oleId, string pngPath, string stem)
        {
            try
            {
                using (DocumentLock documentLock = document.LockDocument())
                {
                    Database database = document.Database;
                    using (Transaction transaction = database.TransactionManager.StartTransaction())
                    {
                        Entity ole = transaction.GetObject(oleId, OpenMode.ForRead, false) as Entity;
                        if (ole == null)
                        {
                            return false;
                        }

                        Extents3d extents = ole.GeometricExtents;
                        double width = extents.MaxPoint.X - extents.MinPoint.X;
                        double height = extents.MaxPoint.Y - extents.MinPoint.Y;
                        if (width <= 0 || height <= 0)
                        {
                            return false;
                        }

                        Mark("s1_before_load");

                        // 1) 光栅图像定义（先建对象，再入库；Load 放在事务外易崩，此处按事务内顺序执行）
                        RasterImageDef imageDef = new RasterImageDef();
                        imageDef.SourceFileName = pngPath;

                        Mark("s2_before_dict");
                        ObjectId imageDictId = RasterImageDef.GetImageDictionary(database);
                        if (imageDictId.IsNull)
                        {
                            imageDictId = RasterImageDef.CreateImageDictionary(database);
                        }

                        if (imageDictId.IsNull)
                        {
                            return false;
                        }

                        Mark("s3_before_load");
                        imageDef.Load();

                        Mark("s4_before_setat");
                        DBDictionary imageDictionary =
                            (DBDictionary)transaction.GetObject(imageDictId, OpenMode.ForWrite);
                        string dictKey = "OLEIMG" + stem + DateTime.Now.ToString("HHmmssff");
                        imageDictionary.SetAt(dictKey, imageDef);
                        transaction.AddNewlyCreatedDBObject(imageDef, true);

                        Mark("s5_before_block");
                        // 2) 块定义（内含一个光栅图像，原点在左下，尺寸＝原 OLE 包围盒）
                        BlockTable blockTable = (BlockTable)transaction.GetObject(
                            database.BlockTableId, OpenMode.ForRead);
                        blockTable.UpgradeOpen();
                        BlockTableRecord blockDefinition = new BlockTableRecord();
                        blockDefinition.Name = "OLE图片_" + stem;
                        ObjectId blockId = blockTable.Add(blockDefinition);
                        transaction.AddNewlyCreatedDBObject(blockDefinition, true);

                        Mark("s6_before_image");
                        RasterImage image = new RasterImage();
                        image.ImageDefId = imageDef.ObjectId;
                        image.Orientation = new CoordinateSystem3d(
                            new Point3d(0, 0, 0),
                            new Vector3d(width, 0, 0),
                            new Vector3d(0, height, 0));
                        image.ShowImage = true;
                        blockDefinition.AppendEntity(image);
                        transaction.AddNewlyCreatedDBObject(image, true);

                        Mark("s7_before_assoc");
                        image.AssociateRasterDef(imageDef);

                        Mark("s8_before_insert");
                        // 3) 模型空间插入块参照
                        BlockTableRecord modelSpace = (BlockTableRecord)transaction.GetObject(
                            blockTable[BlockTableRecord.ModelSpace], OpenMode.ForWrite);
                        BlockReference reference = new BlockReference(
                            new Point3d(extents.MinPoint.X, extents.MinPoint.Y, extents.MinPoint.Z),
                            blockId);
                        modelSpace.AppendEntity(reference);
                        transaction.AddNewlyCreatedDBObject(reference, true);

                        Mark("s9_before_erase");
                        // 4) 删除原 OLE
                        ole.UpgradeOpen();
                        ole.Erase();
                        transaction.Commit();
                        Mark("s10_done");
                    }
                }

                return true;
            }
            catch (System.Exception ex)
            {
                Mark("ERR " + stem + " " + ex.Message);
                return false;
            }
        }

        private static void Mark(string step)
        {
            try
            {
                File.AppendAllText(
                    Path.Combine(Path.GetTempPath(), "ole2img-trace.txt"),
                    DateTime.Now.ToString("HH:mm:ss.fff") + " " + step + "\r\n");
            }
            catch
            {
            }
        }

        private static void Advance()
        {
            index++;
            NextOle();
        }

        private static void Finish()
        {
            running = false;
            try
            {
                GcadApplication.Idle -= OnIdle;
            }
            catch
            {
            }

            Log.Add("DONE ok=" + okCount + " fail=" + failCount);
            try
            {
                File.WriteAllLines(Path.Combine(imageDir, "转换日志.txt"), Log.ToArray());
            }
            catch
            {
            }

            if (document != null && document.Editor != null)
            {
                document.Editor.WriteMessage(
                    "\nOLE 转换完成：成功 " + okCount + "，失败 " + failCount
                    + "。图片目录：" + imageDir + "，Excel 备份：" + excelDir + "\n");
            }
        }

        private static object GetActiveExcel()
        {
            try
            {
                Guid clsid;
                if (ClsidFromProgId("Excel.Application", out clsid) != 0)
                {
                    return null;
                }

                object app;
                if (GetActiveObjectApi(ref clsid, IntPtr.Zero, out app) != 0)
                {
                    return null;
                }

                return app;
            }
            catch
            {
                return null;
            }
        }

        [DllImport("ole32.dll", CharSet = CharSet.Unicode, EntryPoint = "CLSIDFromProgID")]
        private static extern int ClsidFromProgId(string progId, out Guid clsid);

        [DllImport("oleaut32.dll", EntryPoint = "GetActiveObject")]
        private static extern int GetActiveObjectApi(
            ref Guid clsid,
            IntPtr reserved,
            [MarshalAs(UnmanagedType.IUnknown)] out object activeObject);

        private static object GetProperty(object target, string name)
        {
            if (target == null)
            {
                return null;
            }

            return target.GetType().InvokeMember(name, BindingFlags.GetProperty, null, target, null);
        }

        private static object Invoke(object target, string name, object[] args)
        {
            if (target == null)
            {
                return null;
            }

            return target.GetType().InvokeMember(name, BindingFlags.InvokeMethod, null, target, args);
        }
    }
}