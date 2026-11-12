using System;
using System.Collections.Generic;
using System.IO;
using System.Windows.Forms;
using Gssoft.Gscad.ApplicationServices;
using Gssoft.Gscad.DatabaseServices;
using Gssoft.Gscad.EditorInput;
using Gssoft.Gscad.Runtime;
using GcadApplication = Gssoft.Gscad.ApplicationServices.Application;

namespace GstarCadDrawingLibrary
{
    /// <summary>
    /// 去除教育版 / 演示版图纸印记：通过 DXF 中转重建图纸文件，
    /// 消除打开或打印时的“由教育版创建”等提示。可单文件或多文件批量处理。
    /// </summary>
    public sealed class FileCleanCommands
    {
        /// <summary>去除所选 DWG 图纸中的教育版/演示版印记（自动备份原件）。</summary>
        [CommandMethod("DLDEDU")]
        public void RemoveEducationalMark()
        {
            Document document = GcadApplication.DocumentManager.MdiActiveDocument;
            if (document == null)
            {
                return;
            }

            Editor editor = document.Editor;
            using (OpenFileDialog dialog = new OpenFileDialog())
            {
                dialog.Title = "选择要去除教育版/演示版印记的 DWG 图纸（可多选）";
                dialog.Filter = "CAD 图纸 (*.dwg)|*.dwg|所有文件 (*.*)|*.*";
                dialog.Multiselect = true;
                if (dialog.ShowDialog() != DialogResult.OK)
                {
                    return;
                }

                string[] files = dialog.FileNames;
                if (files == null || files.Length == 0)
                {
                    return;
                }

                int ok = 0;
                int failed = 0;
                int skipped = 0;
                foreach (string file in files)
                {
                    if (IsOpenInDocuments(file))
                    {
                        skipped++;
                        editor.WriteMessage("\n已跳过（当前已打开）：" + Path.GetFileName(file) + "\n");
                        continue;
                    }

                    try
                    {
                        CleanSingleFile(file);
                        ok++;
                        editor.WriteMessage("\n已清除印记：" + Path.GetFileName(file) + "\n");
                    }
                    catch (System.Exception ex)
                    {
                        failed++;
                        editor.WriteMessage("\n处理失败：" + Path.GetFileName(file) + "（" + ex.Message + "）\n");
                    }
                }

                editor.WriteMessage(
                    "\n去教育印记完成：共处理 " + files.Length + " 个文件，成功 "
                    + ok + "，失败 " + failed + "，跳过 " + skipped + "。每个成功文件在原目录保留 .dedu.bak 备份。\n");
            }
        }

        /// <summary>
        /// 通过 DXF 中转重建单个 DWG 文件，清除教育版/演示版印记。
        /// 流程：读原图 → 另存 DXF（印记丢失）→ 读回 DXF → 覆盖写回原路径。
        /// </summary>
        private static void CleanSingleFile(string sourcePath)
        {
            string backupPath = sourcePath + ".dedu.bak";
            string tempDir = Path.Combine(
                Path.GetTempPath(),
                "GstarDedu-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            string dxfPath = Path.Combine(tempDir, Path.GetFileNameWithoutExtension(sourcePath) + ".dxf");

            try
            {
                // 1) 备份原文件。
                File.Copy(sourcePath, backupPath, true);

                // 2) 原图 → DXF（DXF 不保存教育印记）。
                using (Database sourceDb = new Database(false, true))
                {
                    sourceDb.ReadDwgFile(sourcePath, FileShare.ReadWrite, true, "");
                    sourceDb.DxfOut(dxfPath, 15, true);
                }

                // 3) DXF → 新库 → 写回原路径（教育印记已清除）。
                using (Database cleanDb = new Database(false, true))
                {
                    cleanDb.DxfIn(dxfPath, "");
                    cleanDb.SaveAs(sourcePath, DwgVersion.Current);
                }
            }
            finally
            {
                try
                {
                    if (Directory.Exists(tempDir))
                    {
                        Directory.Delete(tempDir, true);
                    }
                }
                catch
                {
                    // 临时目录清理失败不影响结果。
                }
            }
        }

        private static bool IsOpenInDocuments(string path)
        {
            try
            {
                string full = Path.GetFullPath(path);
                DocumentCollection documents = GcadApplication.DocumentManager;
                foreach (Document document in documents)
                {
                    if (document == null)
                    {
                        continue;
                    }

                    try
                    {
                        string name = document.Name;
                        if (!string.IsNullOrEmpty(name)
                            && string.Equals(Path.GetFullPath(name), full, StringComparison.OrdinalIgnoreCase))
                        {
                            return true;
                        }
                    }
                    catch
                    {
                        // 单个文档名异常时忽略。
                    }
                }
            }
            catch
            {
                // 文档遍历失败时按未打开处理。
            }

            return false;
        }
    }
}