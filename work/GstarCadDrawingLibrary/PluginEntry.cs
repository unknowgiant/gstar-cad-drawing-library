using System;
using System.Drawing;
using System.Windows.Forms;
using Gssoft.Gscad.ApplicationServices;
using Gssoft.Gscad.Runtime;
using Gssoft.Gscad.Windows;
using GcadApplication = Gssoft.Gscad.ApplicationServices.Application;

namespace GstarCadDrawingLibrary
{
    /// <summary>
    /// 插件入口。辅助工具面板：默认折叠为一行分组按钮，底部停靠（延迟设置、失败自动降级为浮动），
    /// 不使用宿主的卷起/自动收起属性（部分宿主实现不完整，易导致进程崩溃）。
    /// </summary>
    public sealed class PluginEntry : IExtensionApplication
    {
        private static readonly Guid PaletteId = new Guid("A78645AA-DDF3-4B0D-AEC3-FCCEC769D39D");
        private static PaletteSet palette;
        private static Timer dockTimer;

        public void Initialize()
        {
            Document document = GcadApplication.DocumentManager.MdiActiveDocument;
            if (document != null)
            {
                document.Editor.WriteMessage("\n辅助工具已加载。输入 DLTOOL 打开辅助工具面板。\n");
            }
        }

        public void Terminate()
        {
            if (dockTimer != null)
            {
                dockTimer.Stop();
                dockTimer.Dispose();
                dockTimer = null;
            }

            if (palette != null)
            {
                palette.Dispose();
                palette = null;
            }
        }

        internal static void ShowPalette()
        {
            EnsurePalette();
            palette.Visible = true;
        }

        /// <summary>面板内容高度变化回调：收起 36px / 展开 76px，同步调整停靠面板高度。</summary>
        private static void OnPanelHeightChanged(int contentHeight)
        {
            try
            {
                if (palette != null)
                {
                    // 标题栏约 26px，加边距得到面板总高。
                    palette.Size = new Size(palette.Size.Width, contentHeight + 26);
                }
            }
            catch
            {
                // 高度调整失败保持原状。
            }
        }

        private static void EnsurePalette()
        {
            if (palette != null)
            {
                return;
            }

            CadToolsControl toolsControl = new CadToolsControl(OnPanelHeightChanged);
            palette = new PaletteSet("辅助工具", PaletteId);
            palette.Style = PaletteSetStyles.ShowAutoHideButton
                | PaletteSetStyles.ShowCloseButton
                | PaletteSetStyles.Snappable;
            palette.DockEnabled = DockSides.Top | DockSides.Bottom | DockSides.Left | DockSides.Right;
            palette.MinimumSize = new Size(300, 60);
            palette.Size = new Size(1500, 62);
            palette.Add("辅助工具", toolsControl);
            palette.Visible = true;

            // 停靠设置延后到面板完成首次布局后执行，避免宿主未就绪时崩溃；
            // 失败则保持浮动，不影响使用。
            dockTimer = new Timer();
            dockTimer.Interval = 400;
            dockTimer.Tick += delegate
            {
                dockTimer.Stop();
                dockTimer.Dispose();
                dockTimer = null;
                try
                {
                    palette.Dock = DockSides.Bottom;
                }
                catch
                {
                    // 底部停靠不可用时保持浮动窗口。
                }
            };
            dockTimer.Start();
        }
    }
}