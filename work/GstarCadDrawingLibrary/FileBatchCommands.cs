using System;
using Gssoft.Gscad.ApplicationServices;
using Gssoft.Gscad.Runtime;
using GcadApplication = Gssoft.Gscad.ApplicationServices.Application;

namespace GstarCadDrawingLibrary
{
    /// <summary>文件批处理命令入口：弹出文件批量处理对话框（与 CAD 图形无关，纯文件操作）。</summary>
    public sealed class FileBatchCommands
    {
        [CommandMethod("DLFILEBATCH")]
        public void BatchProcessFiles()
        {
            Document document = GcadApplication.DocumentManager.MdiActiveDocument;
            try
            {
                using (FileBatchDialog dialog = new FileBatchDialog())
                {
                    dialog.ShowDialog();
                }
            }
            catch (System.Exception ex)
            {
                if (document != null)
                {
                    document.Editor.WriteMessage("\n文件批处理窗口打开失败：" + ex.Message + "\n");
                }
            }
        }
    }
}
