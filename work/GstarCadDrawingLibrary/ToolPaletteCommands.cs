using System;
using Gssoft.Gscad.ApplicationServices;
using Gssoft.Gscad.EditorInput;
using Gssoft.Gscad.Runtime;

namespace GstarCadDrawingLibrary
{
    /// <summary>辅助工具面板开关命令。</summary>
    public sealed class ToolPaletteCommands
    {
        [CommandMethod("DLTOOL")]
        public void ShowTools()
        {
            Document document = Gssoft.Gscad.ApplicationServices.Application.DocumentManager.MdiActiveDocument;
            if (document == null)
            {
                return;
            }

            PluginEntry.ShowPalette();
        }
    }
}