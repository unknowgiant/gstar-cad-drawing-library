using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Windows.Forms;
using Gssoft.Gscad.PlottingServices;

namespace GstarCadDrawingLibrary
{
    /// <summary>批量打印参数设置对话框：直接打印 / 输出 PDF / 输出 PLT，PDF 设备自动探测。</summary>
    internal sealed class BatchPlotDialog : Form
    {
        private readonly TextBox frameLayerBox;
        private readonly RadioButton frameSourceLayerRadio;
        private readonly RadioButton frameSourceBlockRadio;
        private readonly TextBox blockNamesBox;
        private readonly ComboBox deviceCombo;
        private readonly ComboBox mediaCombo;
        private readonly RadioButton fitScaleRadio;
        private readonly RadioButton fixedScaleRadio;
        private readonly TextBox scaleBox;
        private readonly CheckBox autoRotateCheck;
        private readonly CheckBox centerCheck;
        private readonly NumericUpDown copiesBox;
        private readonly RadioButton printerRadio;
        private readonly RadioButton pdfRadio;
        private readonly RadioButton mergeRadio;
        private readonly RadioButton pltRadio;
        private readonly TextBox directoryBox;
        private readonly Label presetLabel;
        private readonly ComboBox presetCombo;
        private readonly Label startLabel;
        private readonly NumericUpDown startNumberBox;
        private readonly ComboBox digitsCombo;
        private readonly TextBox prefixBox;
        private readonly Label directoryLabel;
        private readonly Button directoryButton;
        private readonly Label prefixLabel;
        private readonly Label pdfHintLabel;
        private readonly Label copiesLabel;
        private readonly Button okButton;
        private readonly Button cancelButton;
        private bool layoutOnlyMode;

        public BatchPlotDialog()
        {
            Text = "批量打印设置（选中图框后全自动输出）";
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MinimizeBox = false;
            MaximizeBox = false;
            ShowInTaskbar = false;
            ClientSize = new Size(470, 686);
            Font = new Font("Microsoft YaHei UI", 9F);

            int y = 16;

            Label frameLabel = CreateLabel("图框图层（留空则不过滤）：", 16, y);
            frameLayerBox = CreateTextBox(190, y - 3, 260);
            y += 34;

            Label sourceLabel = CreateLabel("图框来源：", 16, y);
            frameSourceLayerRadio = CreateCheckRadio("图层（闭合矩形多段线）", 110, y, true);
            frameSourceBlockRadio = CreateCheckRadio("图块（块参照）", 330, y, false);
            y += 34;

            Label blockLabel = CreateLabel("图块名称（逗号分隔可通配）：", 16, y);
            blockNamesBox = CreateTextBox(190, y - 3, 260);
            y += 34;

            Label deviceLabel = CreateLabel("打印设备：", 16, y);
            deviceCombo = CreateCombo(190, y - 3, 260);
            y += 34;

            Label mediaLabel = CreateLabel("纸张规格：", 16, y);
            mediaCombo = CreateCombo(190, y - 3, 260);
            y += 38;

            GroupBox scaleGroup = new GroupBox();
            scaleGroup.Text = "打印比例";
            scaleGroup.Location = new Point(16, y);
            scaleGroup.Size = new Size(434, 62);
            fitScaleRadio = new RadioButton();
            fitScaleRadio.Text = "自动适应图纸";
            fitScaleRadio.Location = new Point(14, 24);
            fitScaleRadio.AutoSize = true;
            fitScaleRadio.Checked = true;
            fixedScaleRadio = new RadioButton();
            fixedScaleRadio.Text = "固定 1:";
            fixedScaleRadio.Location = new Point(150, 24);
            fixedScaleRadio.AutoSize = true;
            scaleBox = new TextBox();
            scaleBox.Text = "100";
            scaleBox.Location = new Point(228, 21);
            scaleBox.Size = new Size(64, 23);
            scaleGroup.Controls.Add(fitScaleRadio);
            scaleGroup.Controls.Add(fixedScaleRadio);
            scaleGroup.Controls.Add(scaleBox);
            Controls.Add(scaleGroup);
            y += 74;

            autoRotateCheck = CreateCheck("按图框方向自动旋转纸张（保证页面纵横与图框一致）", 16, y, true);
            y += 28;
            centerCheck = CreateCheck("图形在纸张上居中", 16, y, true);
            y += 30;

            Label copiesLabelLocal = CreateLabel("打印份数（直接打印时有效）：", 16, y);
            copiesLabel = copiesLabelLocal;
            copiesBox = new NumericUpDown();
            copiesBox.Location = new Point(222, y - 3);
            copiesBox.Size = new Size(64, 23);
            copiesBox.Minimum = 1;
            copiesBox.Maximum = 99;
            copiesBox.Value = 1;
            Controls.Add(copiesBox);
            y += 34;

            printerRadio = CreateCheckRadio("直接打印到设备", 16, y, false);
            y += 28;
            pdfRadio = CreateCheckRadio("输出 PDF 文件（自动命名，无人值守）", 16, y, true);
            y += 28;
            mergeRadio = CreateCheckRadio("合并为一个 PDF（全部图框按顺序写入单个文件）", 16, y, false);
            y += 28;
            pltRadio = CreateCheckRadio("输出打印文件（PLT）", 16, y, false);
            y += 28;

            pdfHintLabel = new Label();
            pdfHintLabel.Text = "提示：输出 PDF 使用含 PDF 的打印设备（如 DWG To PDF），文件名取图纸名加序号。";
            pdfHintLabel.Location = new Point(40, y);
            pdfHintLabel.AutoSize = false;
            pdfHintLabel.Size = new Size(410, 30);
            pdfHintLabel.ForeColor = Color.FromArgb(75, 82, 89);
            y += 36;

            directoryLabel = CreateLabel("输出目录（自定义目录时生效）：", 16, y);
            directoryBox = CreateTextBox(190, y - 3, 184);
            directoryButton = new Button();
            directoryButton.Text = "浏览...";
            directoryButton.Location = new Point(380, y - 4);
            directoryButton.Size = new Size(70, 26);
            directoryButton.Click += OnBrowseDirectory;
            y += 34;

            presetLabel = CreateLabel("保存位置预设：", 16, y);
            presetCombo = CreateCombo(190, y - 3, 184);
            presetCombo.Items.Add("源文件路径");
            presetCombo.Items.Add("源文件路径\\PDF");
            presetCombo.Items.Add("自定义目录");
            presetCombo.SelectedIndexChanged += delegate
            {
                bool custom = presetCombo.SelectedIndex == 2;
                directoryBox.Enabled = custom;
                directoryButton.Enabled = custom;
                directoryBox.Text = custom
                    ? string.Empty
                    : (presetCombo.SelectedIndex == 1 ? "（自动：图纸所在目录\\PDF）" : "（自动：图纸所在目录）");
            };
            presetCombo.SelectedIndex = 0;
            y += 34;

            prefixLabel = CreateLabel("文件名前缀（留空=图纸名）：", 16, y);
            prefixBox = CreateTextBox(190, y - 3, 130);
            y += 34;

            startLabel = CreateLabel("起始编号与位数：", 16, y);
            startNumberBox = new NumericUpDown();
            startNumberBox.Location = new Point(190, y - 3);
            startNumberBox.Size = new Size(60, 23);
            startNumberBox.Minimum = 1;
            startNumberBox.Maximum = 9999;
            startNumberBox.Value = 1;
            startNumberBox.TextAlign = HorizontalAlignment.Center;
            digitsCombo = CreateCombo(300, y - 3, 74);
            digitsCombo.Items.Add("1 位");
            digitsCombo.Items.Add("2 位");
            digitsCombo.Items.Add("3 位");
            digitsCombo.Items.Add("4 位");
            digitsCombo.SelectedIndex = 1;
            y += 34;

            okButton = new Button();
            okButton.Text = "选择图框并全自动输出";
            okButton.DialogResult = DialogResult.OK;
            okButton.Location = new Point(220, y);
            okButton.Size = new Size(140, 30);
            okButton.BackColor = Color.FromArgb(38, 139, 98);
            okButton.ForeColor = Color.White;
            okButton.FlatStyle = FlatStyle.Flat;

            cancelButton = new Button();
            cancelButton.Text = "取消";
            cancelButton.DialogResult = DialogResult.Cancel;
            cancelButton.Location = new Point(368, y);
            cancelButton.Size = new Size(82, 30);

            Controls.Add(frameLabel);
            Controls.Add(frameLayerBox);
            Controls.Add(sourceLabel);
            Controls.Add(frameSourceLayerRadio);
            Controls.Add(frameSourceBlockRadio);
            Controls.Add(blockLabel);
            Controls.Add(blockNamesBox);
            Controls.Add(deviceLabel);
            Controls.Add(deviceCombo);
            Controls.Add(mediaLabel);
            Controls.Add(mediaCombo);
            Controls.Add(autoRotateCheck);
            Controls.Add(centerCheck);
            Controls.Add(copiesLabel);
            Controls.Add(printerRadio);
            Controls.Add(pdfRadio);
            Controls.Add(mergeRadio);
            Controls.Add(pltRadio);
            Controls.Add(pdfHintLabel);
            Controls.Add(directoryLabel);
            Controls.Add(directoryBox);
            Controls.Add(directoryButton);
            Controls.Add(presetLabel);
            Controls.Add(presetCombo);
            Controls.Add(startLabel);
            Controls.Add(startNumberBox);
            Controls.Add(digitsCombo);
            Controls.Add(prefixLabel);
            Controls.Add(prefixBox);
            Controls.Add(okButton);
            Controls.Add(cancelButton);

            AcceptButton = okButton;
            CancelButton = cancelButton;

            Load += OnLoad;
            deviceCombo.SelectedIndexChanged += OnDeviceChanged;
            pdfRadio.CheckedChanged += OnOutputModeChanged;
            mergeRadio.CheckedChanged += OnOutputModeChanged;
            pltRadio.CheckedChanged += OnOutputModeChanged;
            printerRadio.CheckedChanged += OnOutputModeChanged;
        }

        public string FrameLayerText
        {
            get { return frameLayerBox.Text == null ? string.Empty : frameLayerBox.Text.Trim(); }
        }

        /// <summary>图框来源是否为图块模式。</summary>
        public bool UseBlockFrames
        {
            get { return frameSourceBlockRadio.Checked; }
        }

        /// <summary>图块模式下的块名过滤串（逗号分隔可通配）。</summary>
        public string BlockNamesText
        {
            get { return blockNamesBox.Text == null ? string.Empty : blockNamesBox.Text.Trim(); }
        }

        public string SelectedDeviceName
        {
            get { return deviceCombo.SelectedItem == null ? string.Empty : deviceCombo.SelectedItem.ToString(); }
        }

        public string SelectedMediaName
        {
            get { return mediaCombo.SelectedItem == null ? string.Empty : mediaCombo.SelectedItem.ToString(); }
        }

        public bool FitToPaperSelected
        {
            get { return fitScaleRadio.Checked; }
        }

        public double ScaleDenominatorValue
        {
            get
            {
                double value;
                if (double.TryParse(scaleBox.Text, out value) && value > 0D)
                {
                    return value;
                }

                return 100D;
            }
        }

        public BatchPlotOptions BuildOptions()
        {
            BatchPlotOptions options = new BatchPlotOptions();
            string device = SelectedDeviceName;
            if (device == "默认系统打印机")
            {
                device = string.Empty;
            }

            options.DeviceName = device;
            options.MediaName = SelectedMediaName;
            options.FrameLayer = FrameLayerText;
            options.UseBlockFrames = frameSourceBlockRadio.Checked;
            options.BlockNames = blockNamesBox.Text == null ? string.Empty : blockNamesBox.Text.Trim();
            options.FitToPaper = fitScaleRadio.Checked;
            options.ScaleDenominator = ScaleDenominatorValue;
            options.AutoRotate = autoRotateCheck.Checked;
            options.CenterOnPaper = centerCheck.Checked;
            options.Copies = (int)copiesBox.Value;
            options.OutputDirectory = directoryBox.Text == null || directoryBox.Text.StartsWith("（自动", StringComparison.Ordinal)
                ? string.Empty
                : directoryBox.Text.Trim();
            options.DirectoryPreset = presetCombo.SelectedItem == null ? "源文件路径" : presetCombo.SelectedItem.ToString();
            options.FileNamePrefix = prefixBox.Text == null ? string.Empty : prefixBox.Text.Trim();
            options.StartNumber = (int)startNumberBox.Value;
            options.NumberDigits = digitsCombo.SelectedIndex + 1;
            if (options.NumberDigits < 1)
            {
                options.NumberDigits = 2;
            }
            if (pdfRadio.Checked)
            {
                options.OutputMode = BatchPlotOutputMode.PdfFile;
                // 用户显式选择含 PDF 的设备则尊重选择；选“默认系统打印机”或非 PDF 设备时自动探测。
                if (string.IsNullOrEmpty(device)
                    || device == "默认系统打印机"
                    || device.IndexOf("PDF", StringComparison.OrdinalIgnoreCase) < 0)
                {
                    options.DeviceName = BatchPlotCommands.DetectPdfDevice();
                }
                else
                {
                    options.DeviceName = device;
                }
            }
            else if (mergeRadio.Checked)
            {
                options.OutputMode = BatchPlotOutputMode.MergedPdf;
                // 合并输出必须是 PDF 设备
                if (string.IsNullOrEmpty(device)
                    || device == "默认系统打印机"
                    || device.IndexOf("PDF", StringComparison.OrdinalIgnoreCase) < 0)
                {
                    options.DeviceName = BatchPlotCommands.DetectPdfDevice();
                }
                else
                {
                    options.DeviceName = device;
                }
            }
            else if (pltRadio.Checked)
            {
                options.OutputMode = BatchPlotOutputMode.PltFile;
            }
            else
            {
                options.OutputMode = BatchPlotOutputMode.Printer;
            }

            return options;
        }

        public void SetLayoutOnlyMode()
        {
            layoutOnlyMode = true;
            Text = "批量生成布局设置";
            printerRadio.Visible = false;
            pdfRadio.Visible = false;
            mergeRadio.Visible = false;
            pltRadio.Visible = false;
            pdfHintLabel.Visible = false;
            directoryLabel.Visible = false;
            directoryBox.Visible = false;
            directoryButton.Visible = false;
            presetLabel.Visible = false;
            presetCombo.Visible = false;
            prefixLabel.Visible = false;
            prefixBox.Visible = false;
            startLabel.Visible = false;
            startNumberBox.Visible = false;
            digitsCombo.Visible = false;
            copiesBox.Visible = false;
            // 隐藏底部控件后重排按钮与窗口高度，避免按钮被挤出窗口外。
            okButton.Location = new Point(220, 328);
            cancelButton.Location = new Point(368, 328);
            ClientSize = new Size(470, 374);
        }
        private void OnLoad(object sender, EventArgs e)
        {
            // “默认系统打印机”固定放最前：选中它即始终跟随 Windows 当前默认打印机。
            deviceCombo.Items.Add("默认系统打印机");
            List<string> seen = new List<string>();
            seen.Add("默认系统打印机");
            int pdfIndex = -1;
            try
            {
                foreach (PlotConfigInfo info in PlotConfigManager.Devices)
                {
                    string name = info.DeviceName;
                    if (string.IsNullOrEmpty(name) || seen.Contains(name))
                    {
                        continue;
                    }

                    seen.Add(name);
                    deviceCombo.Items.Add(name);
                }
            }
            catch
            {
                // 设备枚举失败时保留手动输入能力。
            }

            try
            {
                foreach (string printer in System.Drawing.Printing.PrinterSettings.InstalledPrinters)
                {
                    if (string.IsNullOrEmpty(printer) || seen.Contains(printer))
                    {
                        continue;
                    }

                    seen.Add(printer);
                    deviceCombo.Items.Add(printer);
                }
            }
            catch
            {
                // 系统打印机枚举失败时忽略。
            }

            if (deviceCombo.Items.Count > 0)
            {
                // 自动探测 PDF 设备（DWG To PDF 等），对齐快刀批量转 PDF 的默认体验。
                for (int i = 0; i < deviceCombo.Items.Count; i++)
                {
                    string name = deviceCombo.Items[i] as string;
                    if (!string.IsNullOrEmpty(name)
                        && name != "默认系统打印机"
                        && name.IndexOf("PDF", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        pdfIndex = i;
                        break;
                    }
                }

                deviceCombo.SelectedIndex = pdfIndex >= 0 ? pdfIndex : 0;
            }

            if (pdfRadio.Checked && pdfIndex >= 0)
            {
                BeginInvoke(new MethodInvoker(delegate
                {
                    LoadMediaList(SelectedDeviceName);
                }));
            }
        }

        private void LoadMediaList(string device)
        {
            mediaCombo.Items.Clear();
            if (string.IsNullOrEmpty(device))
            {
                return;
            }

            try
            {
                PlotConfig config = PlotConfigManager.SetCurrentConfig(device);
                System.Collections.Specialized.StringCollection mediaNames = config.CanonicalMediaNames;
                if (mediaNames != null)
                {
                    foreach (string name in mediaNames)
                    {
                        mediaCombo.Items.Add(name);
                    }
                }

                if (mediaCombo.Items.Count > 0)
                {
                    // PDF 设备默认选 A3 横向相关纸张，找不到则取第一项。
                    int preferred = -1;
                    for (int i = 0; i < mediaCombo.Items.Count; i++)
                    {
                        string name = mediaCombo.Items[i] as string;
                        if (!string.IsNullOrEmpty(name)
                            && name.IndexOf("A3", StringComparison.OrdinalIgnoreCase) >= 0
                            && name.IndexOf("(0,0)", StringComparison.OrdinalIgnoreCase) < 0)
                        {
                            preferred = i;
                            break;
                        }
                    }

                    mediaCombo.SelectedIndex = preferred >= 0 ? preferred : 0;
                }
            }
            catch
            {
                // 设备不可用时保持纸张列表为空，用户可另选设备。
            }
        }

        private void OnDeviceChanged(object sender, EventArgs e)
        {
            // 延迟到消息处理完成后再读设备纸张：避免在 ComboBox 消息栈内同步调用
            // PlotConfigManager 原生接口（曾触发 Win32 消息反射访问冲突导致 CAD 崩溃）。
            BeginInvoke(new MethodInvoker(delegate
            {
                LoadMediaList(SelectedDeviceName);
            }));
        }

        private void OnOutputModeChanged(object sender, EventArgs e)
        {
            bool fileMode = pdfRadio.Checked || pltRadio.Checked || mergeRadio.Checked;
            bool needDirectory = pdfRadio.Checked || pltRadio.Checked;
            bool needNaming = pdfRadio.Checked || pltRadio.Checked;
            directoryLabel.Visible = needDirectory;
            directoryBox.Visible = needDirectory;
            directoryButton.Visible = needDirectory;
            presetLabel.Visible = needDirectory;
            presetCombo.Visible = needDirectory;
            prefixLabel.Visible = needNaming;
            prefixBox.Visible = needNaming;
            startLabel.Visible = needNaming;
            startNumberBox.Visible = needNaming;
            digitsCombo.Visible = needNaming;
            pdfHintLabel.Visible = fileMode;
            pdfHintLabel.Text = mergeRadio.Checked
                ? "提示：合并模式在选完图框后选择保存位置与文件名，多页写入同一个 PDF。"
                : "提示：输出 PDF 使用含 PDF 的打印设备（如 DWG To PDF），文件名取图纸名加序号。";
            copiesLabel.Visible = printerRadio.Visible && printerRadio.Checked;
            if (layoutOnlyMode)
            {
                directoryLabel.Visible = false;
                directoryBox.Visible = false;
                directoryButton.Visible = false;
                presetLabel.Visible = false;
                presetCombo.Visible = false;
                prefixLabel.Visible = false;
                prefixBox.Visible = false;
                startLabel.Visible = false;
                startNumberBox.Visible = false;
                digitsCombo.Visible = false;
                pdfHintLabel.Visible = false;
            }
        }

        private void OnBrowseDirectory(object sender, EventArgs e)
        {
            using (FolderBrowserDialog dialog = new FolderBrowserDialog())
            {
                dialog.Description = "选择输出目录";
                if (dialog.ShowDialog(this) == DialogResult.OK)
                {
                    directoryBox.Text = dialog.SelectedPath;
                }
            }
        }

        private static Label CreateLabel(string text, int x, int y)
        {
            Label label = new Label();
            label.Text = text;
            label.Location = new Point(x, y);
            label.AutoSize = true;
            return label;
        }

        private static TextBox CreateTextBox(int x, int y, int width)
        {
            TextBox box = new TextBox();
            box.Location = new Point(x, y);
            box.Size = new Size(width, 23);
            return box;
        }

        private static ComboBox CreateCombo(int x, int y, int width)
        {
            ComboBox combo = new ComboBox();
            combo.Location = new Point(x, y);
            combo.Size = new Size(width, 23);
            combo.DropDownStyle = ComboBoxStyle.DropDownList;
            return combo;
        }

        private static CheckBox CreateCheck(string text, int x, int y, bool isChecked)
        {
            CheckBox check = new CheckBox();
            check.Text = text;
            check.Location = new Point(x, y);
            check.AutoSize = true;
            check.Checked = isChecked;
            return check;
        }

        private static RadioButton CreateCheckRadio(string text, int x, int y, bool isChecked)
        {
            RadioButton radio = new RadioButton();
            radio.Text = text;
            radio.Location = new Point(x, y);
            radio.AutoSize = true;
            radio.Checked = isChecked;
            return radio;
        }
    }
}
