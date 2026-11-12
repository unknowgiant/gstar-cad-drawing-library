using System;
using System.Drawing;
using System.Windows.Forms;
using Gssoft.Gscad.ApplicationServices;
using GcadApplication = Gssoft.Gscad.ApplicationServices.Application;

namespace GstarCadDrawingLibrary
{
    internal sealed class CadToolsControl : UserControl
    {
        private readonly ToolTip toolTip;
        private readonly Label statusLabel;

        public CadToolsControl()
        {
            Font = new Font("Microsoft YaHei UI", 9F);
            BackColor = Color.FromArgb(245, 246, 247);
            AutoScroll = true;
            toolTip = new ToolTip();

            TableLayoutPanel layout = new TableLayoutPanel();
            layout.Dock = DockStyle.Top;
            layout.AutoSize = true;
            layout.Padding = new Padding(10, 8, 10, 8);
            layout.ColumnCount = 1;
            layout.RowCount = 23;

            layout.Controls.Add(CreateHeading("快速选择"), 0, 0);
            layout.Controls.Add(CreateCommandPanel(new CommandButton[]
            {
                new CommandButton("按图层", "DLSELLAYER", "选择与指定对象处于同一图层的对象"),
                new CommandButton("按块名", "DLSELBLOCK", "选择与指定块同名的块参照"),
                new CommandButton("按颜色", "DLSELCOLOR", "选择颜色属性与指定对象相同的对象"),
                new CommandButton("按类型", "DLSELTYPE", "选择与指定对象类型相同的对象")
            }), 0, 1);

            layout.Controls.Add(CreateHeading("图层工具"), 0, 2);
            layout.Controls.Add(CreateCommandPanel(new CommandButton[]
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
                new CommandButton("全部解锁", "DLLAYERUNLOCKALL", "解锁当前图纸的全部图层")
            }), 0, 3);

            layout.Controls.Add(CreateHeading("文字工具"), 0, 4);
            layout.Controls.Add(CreateCommandPanel(new CommandButton[]
            {
                new CommandButton("加前缀", "DLTEXTPREFIX", "给所选单行或多行文字添加前缀"),
                new CommandButton("加后缀", "DLTEXTSUFFIX", "给所选单行或多行文字添加后缀"),
                new CommandButton("字高", "DLTEXTHEIGHT", "统一修改所选文字高度"),
                new CommandButton("字宽", "DLTEXTWIDTH", "修改所选单行文字宽度系数"),
                new CommandButton("字符互换", "DLTEXTSWAP", "互换所选文字中两个指定位置的等长字符组"),
                new CommandButton("内容互换", "DLTEXTSWAPCONTENT", "互换两个文字对象的内容"),
                new CommandButton("位置互换", "DLTEXTSWAPPLACE", "互换两个文字对象的位置"),
                new CommandButton("递增编号", "DLTEXTNUMBER", "按位置顺序生成递增文字编号")
            }), 0, 5);

            layout.Controls.Add(CreateHeading("统计工具"), 0, 6);
            layout.Controls.Add(CreateCommandPanel(new CommandButton[]
            {
                new CommandButton("块数量", "DLBLOCKCOUNT", "按块名统计所选块参照数量"),
                new CommandButton("线长", "DLLENGTHSUM", "计算所选曲线的总长度"),
                new CommandButton("按颜色统计", "DLCOLORSTAT", "统计当前空间同色对象数量和曲线总长度"),
                new CommandButton("按块统计", "DLBLOCKSTAT", "统计当前空间同名块数量和块内曲线实际总长度"),
                new CommandButton("面积", "DLAREASUM", "计算封闭曲线、面域或填充的总面积"),
                new CommandButton("文字求和", "DLTEXTSUM", "提取所选文字中的数字并求和")
            }), 0, 7);

            layout.Controls.Add(CreateHeading("图块工具"), 0, 8);
            layout.Controls.Add(CreateCommandPanel(new CommandButton[]
            {
                new CommandButton("快速建块", "DLBLOCKCREATE", "将所选对象转换为一个新块参照"),
                new CommandButton("块改名", "DLBLOCKRENAME", "修改所选块的定义名称"),
                new CommandButton("块替换", "DLBLOCKREPLACE", "替换当前空间同名块并保留同名属性值"),
                new CommandButton("块缩放", "DLBLOCKSCALE", "按倍数批量缩放所选块参照"),
                new CommandButton("块旋转", "DLBLOCKROTATE", "按增量角度批量旋转所选块参照"),
                new CommandButton("置零层", "DLBLOCKZERO", "将所选块定义内的实体设为 0 层"),
                new CommandButton("块内改色", "DLBLOCKCOLOR", "修改所选块定义内实体的颜色"),
                new CommandButton("属性刷", "DLBLOCKBRUSH", "复制块参照的比例、角度、图层和颜色")
            }), 0, 9);

            layout.Controls.Add(CreateHeading("数据工具"), 0, 10);
            layout.Controls.Add(CreateCommandPanel(new CommandButton[]
            {
                new CommandButton("Excel 插入", "DLEXCEL", "选择 Excel 或 CSV 文件并插入为 CAD 原生表格"),
                new CommandButton("粘贴 Excel", "DLEXCELPASTE", "读取 Excel 复制的单元格并插入为 CAD 原生表格")
            }), 0, 11);

            layout.Controls.Add(CreateHeading("批量打印"), 0, 12);
            layout.Controls.Add(CreateCommandPanel(new CommandButton[]
            {
                new CommandButton("批量打印", "DLPLOT", "按图框批量打印或输出 PLT 文件"),
                new CommandButton("单图框", "DLPLOTFRAME", "选择一个图框直接打印"),
                new CommandButton("生成布局", "DLPLOTLAYOUT", "按图框批量生成布局，便于逐张输出")
            }), 0, 13);

            layout.Controls.Add(CreateHeading("标注工具"), 0, 14);
            layout.Controls.Add(CreateCommandPanel(new CommandButton[]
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
            }), 0, 15);

            layout.Controls.Add(CreateHeading("坐标工具"), 0, 16);
            layout.Controls.Add(CreateCommandPanel(new CommandButton[]
            {
                new CommandButton("提取坐标", "DLCODEOUT", "提取点/圆心/多段线顶点到剪贴板，可粘贴 Excel"),
                new CommandButton("还原坐标", "DLCODEIN", "从 Excel 复制的坐标生成点或多段线"),
                new CommandButton("Z轴归零", "DLZCOORD", "全图或所选对象 Z 坐标归零")
            }), 0, 17);

            layout.Controls.Add(CreateHeading("文字增强"), 0, 18);
            layout.Controls.Add(CreateCommandPanel(new CommandButton[]
            {
                new CommandButton("Y对齐", "DLTEXTALIGNU", "把所选文字的 Y 坐标对齐到基准点"),
                new CommandButton("X对齐", "DLTEXTALIGNL", "把所选文字的 X 坐标对齐到基准点"),
                new CommandButton("合并文字", "DLTEXTMERGE", "按顺序合并多个单行文字为一个"),
                new CommandButton("拆分文字", "DLTEXTSPLIT", "按分隔符拆分单行文字为多行"),
                new CommandButton("四则运算", "DLTEXTMATH", "批量对文字中的数字加减乘除"),
                new CommandButton("去空格", "DLTEXTTRIM", "去除所选文字中的空格"),
                new CommandButton("删头尾", "DLTEXTDEL", "删除文字头部或尾部的指定字符数"),
                new CommandButton("找相同字", "DLTEXTSEARCH", "按内容选中全部匹配文字（含/等/前缀/后缀）")
            }), 0, 19);

            layout.Controls.Add(CreateHeading("专业符号"), 0, 20);
            layout.Controls.Add(CreateCommandPanel(new CommandButton[]
            {
                new CommandButton("粗糙度", "DLSYMROUGH", "参数化绘制粗糙度符号（去除/不去除材料）"),
                new CommandButton("折断线", "DLSYMBREAK", "两点绘制带断口的折断线"),
                new CommandButton("焊缝", "DLSYMWELD", "绘制角焊缝或 V 形焊缝符号"),
                new CommandButton("指北针", "DLSYMNORTH", "绘制指北针（圆+指针+N）"),
                new CommandButton("箭头", "DLSYMARROW", "连续绘制实心三角箭头"),
                new CommandButton("圆中心线", "DLSYMCENTER", "为圆/圆弧绘制十字中心线"),
                new CommandButton("剖切符号", "DLSYMSECTION", "绘制剖切位置线与编号"),
                new CommandButton("楼梯箭头", "DLSYMSTAIR", "绘制楼梯上下行指示线")
            }), 0, 21);

            statusLabel = new Label();
            statusLabel.AutoSize = false;
            statusLabel.Dock = DockStyle.Fill;
            statusLabel.Height = 30;
            statusLabel.Padding = new Padding(3, 6, 3, 3);
            statusLabel.ForeColor = Color.FromArgb(75, 82, 89);
            statusLabel.Text = "就绪";
            layout.Controls.Add(statusLabel, 0, 22);

            Controls.Add(layout);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                toolTip.Dispose();
            }

            base.Dispose(disposing);
        }

        private static Label CreateHeading(string text)
        {
            Label label = new Label();
            label.Text = text;
            label.AutoSize = false;
            label.Height = 30;
            label.Dock = DockStyle.Top;
            label.TextAlign = ContentAlignment.MiddleLeft;
            label.Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Bold);
            label.ForeColor = Color.FromArgb(52, 59, 64);
            return label;
        }

        private FlowLayoutPanel CreateCommandPanel(CommandButton[] commands)
        {
            FlowLayoutPanel panel = new FlowLayoutPanel();
            panel.Dock = DockStyle.Top;
            panel.AutoSize = true;
            panel.WrapContents = true;
            panel.Margin = new Padding(0, 0, 0, 10);
            panel.Padding = new Padding(0);

            foreach (CommandButton command in commands)
            {
                Button button = new Button();
                button.Text = command.Text;
                button.Tag = command.Command;
                button.Size = new Size(94, 32);
                button.Margin = new Padding(0, 0, 6, 6);
                button.FlatStyle = FlatStyle.Flat;
                button.FlatAppearance.BorderColor = Color.FromArgb(180, 186, 190);
                button.BackColor = Color.White;
                button.ForeColor = Color.FromArgb(43, 50, 55);
                button.Click += OnCommandClick;
                toolTip.SetToolTip(button, command.ToolTip);
                panel.Controls.Add(button);
            }

            return panel;
        }

        private void OnCommandClick(object sender, EventArgs e)
        {
            Button button = sender as Button;
            string command = button == null ? null : button.Tag as string;
            Document document = GcadApplication.DocumentManager.MdiActiveDocument;
            if (document == null || string.IsNullOrEmpty(command))
            {
                statusLabel.Text = "当前没有打开的图纸";
                return;
            }

            statusLabel.Text = "已启动：" + button.Text;
            document.SendStringToExecute(command + " ", true, false, false);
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
