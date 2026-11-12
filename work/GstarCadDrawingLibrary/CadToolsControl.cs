using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using Gssoft.Gscad.ApplicationServices;
using GcadApplication = Gssoft.Gscad.ApplicationServices.Application;

namespace GstarCadDrawingLibrary
{
    /// <summary>
    /// 辅助工具面板（折叠式）：默认只显示一行分组按钮，点击分组展开该组命令按钮行，
    /// 再次点击收起。不依赖宿主面板的折叠属性（部分宿主实现不完整，易导致闪退）。
    /// </summary>
    internal sealed class CadToolsControl : UserControl
    {
        private readonly ToolTip toolTip;
        private readonly FlowLayoutPanel groupBar;
        private readonly FlowLayoutPanel commandBar;
        private readonly List<GroupData> groups;
        private GroupData activeGroup;
        private readonly Action<int> heightChanged;

        public CadToolsControl(Action<int> heightChangedCallback)
        {
            this.heightChanged = heightChangedCallback;
            Font = new Font("Microsoft YaHei UI", 9F);
            BackColor = Color.FromArgb(245, 246, 247);
            toolTip = new ToolTip();
            groups = new List<GroupData>();
            activeGroup = null;

            TableLayoutPanel layout = new TableLayoutPanel();
            layout.Dock = DockStyle.Fill;
            layout.ColumnCount = 1;
            layout.RowCount = 2;
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.Padding = new Padding(6, 4, 6, 4);

            groupBar = new FlowLayoutPanel();
            groupBar.Dock = DockStyle.Fill;
            groupBar.AutoSize = true;
            groupBar.WrapContents = false;
            groupBar.AutoScroll = false;
            groupBar.Margin = new Padding(0);

            commandBar = new FlowLayoutPanel();
            commandBar.Dock = DockStyle.Fill;
            commandBar.AutoSize = true;
            commandBar.WrapContents = false;
            commandBar.AutoScroll = false;
            commandBar.Margin = new Padding(14, 4, 0, 0);

            layout.Controls.Add(groupBar, 0, 0);
            layout.Controls.Add(commandBar, 0, 1);
            Controls.Add(layout);

            BuildGroups();
            RebuildGroupBar();
            ApplyCollapsedState();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                toolTip.Dispose();
            }

            base.Dispose(disposing);
        }

        private void BuildGroups()
        {
            AddGroup("快速选择", new CommandButton[]
            {
                new CommandButton("按图层", "DLSELLAYER", "选择与指定对象处于同一图层的对象"),
                new CommandButton("按块名", "DLSELBLOCK", "选择与指定块同名的块参照"),
                new CommandButton("按颜色", "DLSELCOLOR", "选择颜色属性与指定对象相同的对象"),
                new CommandButton("按类型", "DLSELTYPE", "选择与指定对象类型相同的对象")
            });

            AddGroup("图层工具", new CommandButton[]
            {
                new CommandButton("隔离", "DLLAYERISOLATE", "只显示指定对象所在的图层"),
                new CommandButton("恢复", "DLLAYERRESTORE", "恢复隔离前的图层显示状态"),
                new CommandButton("冻结", "DLLAYERFREEZE", "冻结指定对象所在的图层"),
                new CommandButton("锁定", "DLLAYERLOCK", "锁定指定对象所在的图层"),
                new CommandButton("关闭层", "DLLAYEROFF", "关闭指定对象所在的图层"),
                new CommandButton("设当前层", "DLLAYERSETCURRENT", "将指定对象所在图层设为当前层"),
                new CommandButton("对象移层", "DLLAYERMOVE", "把所选对象移动到样板对象的图层"),
                new CommandButton("图层互换", "DLLAYERSWAP", "互换当前空间中两个图层的实体"),
                new CommandButton("全部打开", "DLLAYERONALL", "打开当前图纸全部本地图层"),
                new CommandButton("全部解冻", "DLLAYERTHAWALL", "解冻当前图纸全部本地图层"),
                new CommandButton("全部解锁", "DLLAYERUNLOCKALL", "解锁当前图纸的全部图层"),
                new CommandButton("只显示清单", "DLLAYERSHOW", "只显示指定图层清单，其余关闭"),
                new CommandButton("只关闭清单", "DLLAYERHIDEOFF", "只关闭指定图层清单"),
                new CommandButton("自动归层", "DLLAYERAUTO", "文字/标注/填充自动归入指定图层")
            });

            AddGroup("文字工具", new CommandButton[]
            {
                new CommandButton("加前缀", "DLTEXTPREFIX", "给所选单行或多行文字添加前缀"),
                new CommandButton("加后缀", "DLTEXTSUFFIX", "给所选单行或多行文字添加后缀"),
                new CommandButton("字高", "DLTEXTHEIGHT", "统一修改所选文字高度"),
                new CommandButton("字宽", "DLTEXTWIDTH", "修改所选单行文字宽度系数"),
                new CommandButton("字符互换", "DLTEXTSWAP", "互换所选文字中两个指定位置的等长字符组"),
                new CommandButton("内容互换", "DLTEXTSWAPCONTENT", "互换两个文字对象的内容"),
                new CommandButton("位置互换", "DLTEXTSWAPPLACE", "互换两个文字对象的位置"),
                new CommandButton("递增编号", "DLTEXTNUMBER", "按位置顺序生成递增文字编号")
            });

            AddGroup("统计工具", new CommandButton[]
            {
                new CommandButton("块数量", "DLBLOCKCOUNT", "按块名统计所选块参照数量"),
                new CommandButton("线长", "DLLENGTHSUM", "计算所选曲线的总长度"),
                new CommandButton("按颜色统计", "DLCOLORSTAT", "统计当前空间同色对象数量和曲线总长度"),
                new CommandButton("按块统计", "DLBLOCKSTAT", "统计当前空间同名块数量和块内曲线实际总长度"),
                new CommandButton("面积", "DLAREASUM", "计算封闭曲线、面域或填充的总面积"),
                new CommandButton("文字求和", "DLTEXTSUM", "提取所选文字中的数字并求和"),
                new CommandButton("图纸张数", "DLSTATSHEET", "统计每站图纸张数，可插入 CAD 原生表格或导出 CSV 台账")
            });

            AddGroup("图块工具", new CommandButton[]
            {
                new CommandButton("快速建块", "DLBLOCKCREATE", "将所选对象转换为一个新块参照"),
                new CommandButton("块改名", "DLBLOCKRENAME", "修改所选块的定义名称"),
                new CommandButton("块替换", "DLBLOCKREPLACE", "替换当前空间同名块并保留同名属性值"),
                new CommandButton("块缩放", "DLBLOCKSCALE", "按倍数批量缩放所选块参照"),
                new CommandButton("块旋转", "DLBLOCKROTATE", "按增量角度批量旋转所选块参照"),
                new CommandButton("置零层", "DLBLOCKZERO", "将所选块定义内的实体设为 0 层"),
                new CommandButton("块内改色", "DLBLOCKCOLOR", "修改所选块定义内实体的颜色"),
                new CommandButton("属性刷", "DLBLOCKBRUSH", "复制块参照的比例、角度、图层和颜色")
            });

            AddGroup("替换工具", new CommandButton[]
            {
                new CommandButton("内容替换", "DLREPLACETEXT", "把指定文字内容批量替换为新的内容，整图或框选"),
                new CommandButton("图号编排", "DLNUMSHEET", "按 Excel 台账（站名|图号|张数）逐站替换图号并重编页码 (n/N)"),
                new CommandButton("块放置", "DLPLACEBLOCK", "把所选块复制或移动到指定位置，支持连续复制"),
                new CommandButton("表格替换", "DLTABLEMAP", "按 Excel/CSV 台账映射，一键替换块属性/文字/块名")
            });

            AddGroup("数据工具", new CommandButton[]
            {
                new CommandButton("Excel 插入", "DLEXCEL", "选择 Excel 或 CSV 文件并插入为 CAD 原生表格"),
                new CommandButton("粘贴 Excel", "DLEXCELPASTE", "读取 Excel 复制的单元格并插入为 CAD 原生表格")
            });

            AddGroup("批量打印", new CommandButton[]
            {
                new CommandButton("批量打印", "DLPLOT", "按图框批量打印或输出 PDF/PLT 文件"),
                new CommandButton("单图框", "DLPLOTFRAME", "选择一个图框直接打印"),
                new CommandButton("生成布局", "DLPLOTLAYOUT", "按图框批量生成布局，便于逐张输出"),
                new CommandButton("多文件转 PDF", "DLBATCH", "多文件无人值守批量转 PDF")
            });

            AddGroup("标注工具", new CommandButton[]
            {
                new CommandButton("弧长", "DLDIMARC", "沿圆弧标注弧长文字"),
                new CommandButton("公差", "DLDIMTOL", "给所选标注添加上下偏差"),
                new CommandButton("还原测量值", "DLDIMRESTORE", "清除标注文字覆盖，恢复测量值"),
                new CommandButton("值缩放", "DLDIMSCALE", "按系数缩放标注测量值"),
                new CommandButton("标斜率", "DLDIMSLOPE", "两点标注坡度百分比或坡度比"),
                new CommandButton("坐标标注", "DLDIMCOORD", "连续标注点的 X/Y 坐标（带引线）"),
                new CommandButton("智能标高", "DLDIMELEV", "插入标高三角符号与正负标高值"),
                new CommandButton("样式字高", "DLDIMSTYLEFIT", "按字高按 ISO-25 比例调整当前标注样式"),
                new CommandButton("标注合并", "DLDIMMERGE", "合并共线连续标注为一个总标注")
            });

            AddGroup("坐标工具", new CommandButton[]
            {
                new CommandButton("提取坐标", "DLCODEOUT", "提取点/圆心/多段线顶点到剪贴板，可粘贴 Excel"),
                new CommandButton("还原坐标", "DLCODEIN", "从 Excel 复制的坐标生成点或多段线"),
                new CommandButton("Z轴归零", "DLZCOORD", "全图或所选对象 Z 坐标归零")
            });

            AddGroup("文字增强", new CommandButton[]
            {
                new CommandButton("Y对齐", "DLTEXTALIGNU", "把所选文字的 Y 坐标对齐到基准点"),
                new CommandButton("X对齐", "DLTEXTALIGNL", "把所选文字的 X 坐标对齐到基准点"),
                new CommandButton("合并文字", "DLTEXTMERGE", "按顺序合并多个单行文字为一个"),
                new CommandButton("拆分文字", "DLTEXTSPLIT", "按分隔符拆分单行文字为多行"),
                new CommandButton("四则运算", "DLTEXTMATH", "批量对文字中的数字加减乘除"),
                new CommandButton("去空格", "DLTEXTTRIM", "去除所选文字中的空格"),
                new CommandButton("删头尾", "DLTEXTDEL", "删除文字头部或尾部的指定字符数"),
                new CommandButton("找相同字", "DLTEXTSEARCH", "按内容选中全部匹配文字")
            });

            AddGroup("专业符号", new CommandButton[]
            {
                new CommandButton("粗糙度", "DLSYMROUGH", "参数化绘制粗糙度符号"),
                new CommandButton("折断线", "DLSYMBREAK", "两点绘制带断口的折断线"),
                new CommandButton("焊缝", "DLSYMWELD", "绘制角焊缝或 V 形焊缝符号"),
                new CommandButton("指北针", "DLSYMNORTH", "绘制指北针（圆+指针+N）"),
                new CommandButton("箭头", "DLSYMARROW", "连续绘制实心三角箭头"),
                new CommandButton("圆中心线", "DLSYMCENTER", "为圆/圆弧绘制十字中心线"),
                new CommandButton("剖切符号", "DLSYMSECTION", "绘制剖切位置线与编号"),
                new CommandButton("楼梯箭头", "DLSYMSTAIR", "绘制楼梯上下行指示线")
            });

            AddGroup("文件工具", new CommandButton[]
            {
                new CommandButton("图纸打散", "DLBREAK", "把图纸中的块递归炸开为散件并改写原文件（自动备份，打散后可直接合并）"),
                new CommandButton("OLE转图片", "DLOLE2IMG", "把图纸中的 OLE 表格/图片转为图片块并原位替换（解决拖动复制卡顿，自动导出Excel备份）"),
                new CommandButton("图纸合并", "DLMERGE", "把多个 DWG 文件合并为一个新图纸（每行一个站、图框左对齐，可标注站名）"),
                new CommandButton("去教育印记", "DLDEDU", "去除图纸中的教育版/演示版印记（自动备份原件）"),
                new CommandButton("批量文件处理", "DLFILEBATCH", "批量重命名、加编号、加前缀、局部替换文件名")
            });

            AddGroup("操作录制", new CommandButton[]
            {
                new CommandButton("开始录制", "DLRECORD", "录制实体改动为宏（再次执行选择参照实体结束保存）"),
                new CommandButton("重放宏", "DLREPLAY", "按参照实体+相对位置把宏重放到目标位置（先预览再执行）"),
                new CommandButton("宏目录", "DLREMACROS", "打开宏保存目录，可重命名或删除宏文件")
            });

            AddGroup("多边形绘制", new CommandButton[]
            {
                new CommandButton("三角形", "DLTRIANGLE", "中心点+半径绘制正三角形"),
                new CommandButton("四边形", "DLSQUARE", "中心点+半径绘制正四边形（正方形）"),
                new CommandButton("五边形", "DLPENTAGON", "中心点+半径绘制正五边形"),
                new CommandButton("六边形", "DLHEXA", "中心点+半径绘制正六边形"),
                new CommandButton("五角星", "DLSTAR", "中心点+外接圆半径绘制五角星"),
                new CommandButton("圆", "DLCIRCLE", "圆心+半径绘制圆"),
                new CommandButton("椭圆", "DLELLIPSE", "中心+长轴端点+短轴半径绘制椭圆"),
                new CommandButton("圆锥", "DLCONE", "底面中心+半径+高度绘制三维圆锥实体"),
                new CommandButton("圆柱", "DLCYLINDER", "底面中心+半径+高度绘制三维圆柱实体"),
                new CommandButton("长方体", "DLBOX", "底面两角点+高度绘制三维长方体实体"),
                new CommandButton("球体", "DLSPHERE", "中心点+半径绘制三维球体实体"),
                new CommandButton("空心球", "DLHSPHERE", "中心点+外半径+壁厚绘制空心球壳实体"),
                new CommandButton("圆环", "DLDONUT", "中心点+内径+外径绘制平面填充圆环（同 DONUT）"),
                new CommandButton("立体圆环", "DLTORUS", "中心点+圆环半径+管半径绘制三维圆环实体"),
                new CommandButton("直线", "DLLINE", "连续两点连线，回车结束"),
                new CommandButton("连续曲线", "DLSPLINE", "连续拾取拟合点，回车生成样条曲线"),
                new CommandButton("梯形", "DLTRAPEZOID", "依次拾取 4 个顶点绘制闭合梯形")
            });
        }

        private void AddGroup(string title, CommandButton[] commands)
        {
            groups.Add(new GroupData(title, commands));
        }

        private void RebuildGroupBar()
        {
            groupBar.Controls.Clear();
            foreach (GroupData group in groups)
            {
                Button button = new Button();
                button.Text = group.Title;
                button.Tag = group;
                button.AutoSize = true;
                button.AutoSizeMode = AutoSizeMode.GrowAndShrink;
                button.Height = 28;
                button.Margin = new Padding(0, 0, 6, 0);
                button.Padding = new Padding(8, 0, 8, 0);
                button.FlatStyle = FlatStyle.Flat;
                button.FlatAppearance.BorderColor = Color.FromArgb(180, 186, 190);
                button.BackColor = Color.White;
                button.ForeColor = Color.FromArgb(43, 50, 55);
                button.Cursor = Cursors.Hand;
                button.Click += OnGroupClick;
                toolTip.SetToolTip(button, "点击展开/收起「" + group.Title + "」命令");
                groupBar.Controls.Add(button);
            }
        }

        private void OnGroupClick(object sender, EventArgs e)
        {
            Button button = sender as Button;
            GroupData group = button == null ? null : button.Tag as GroupData;
            if (group == null)
            {
                return;
            }

            // 再次点击同一分组 = 收起；点击其他分组 = 切换。
            activeGroup = activeGroup == group ? null : group;
            ApplyCollapsedState();
        }

        /// <summary>根据当前选中分组刷新命令行与整体高度（收起 36px，展开 76px）。</summary>
        private void ApplyCollapsedState()
        {
            commandBar.Controls.Clear();
            if (activeGroup != null)
            {
                foreach (CommandButton command in activeGroup.Commands)
                {
                    Button button = new Button();
                    button.Text = command.Text;
                    button.Tag = command.Command;
                    button.AutoSize = true;
                    button.AutoSizeMode = AutoSizeMode.GrowAndShrink;
                    button.Height = 28;
                    button.Margin = new Padding(0, 0, 6, 0);
                    button.Padding = new Padding(8, 0, 8, 0);
                    button.FlatStyle = FlatStyle.Flat;
                    button.FlatAppearance.BorderColor = Color.FromArgb(38, 139, 98);
                    button.BackColor = Color.White;
                    button.ForeColor = Color.FromArgb(38, 90, 70);
                    button.Cursor = Cursors.Hand;
                    button.Click += OnCommandClick;
                    toolTip.SetToolTip(button, command.ToolTip + "（" + command.Command + "）");
                    commandBar.Controls.Add(button);
                }
            }

            int height = activeGroup == null ? 36 : 76;
            Height = height;
            if (heightChanged != null)
            {
                heightChanged(height);
            }
        }

        private void OnCommandClick(object sender, EventArgs e)
        {
            Button button = sender as Button;
            string command = button == null ? null : button.Tag as string;
            Document document = GcadApplication.DocumentManager.MdiActiveDocument;
            if (document == null || string.IsNullOrEmpty(command))
            {
                return;
            }

            document.SendStringToExecute(command + " ", true, false, false);
        }

        private sealed class GroupData
        {
            public GroupData(string title, CommandButton[] commands)
            {
                Title = title;
                Commands = commands;
            }

            public string Title { get; private set; }
            public CommandButton[] Commands { get; private set; }
        }

        private sealed class CommandButton
        {
            public CommandButton(string text, string command, string toolTip)
            {
                Text = text;
                Command = command;
                ToolTip = toolTip;
            }

            public string Text { get; private set; }
            public string Command { get; private set; }
            public string ToolTip { get; private set; }
        }
    }
}