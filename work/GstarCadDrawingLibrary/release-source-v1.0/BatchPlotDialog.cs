using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using Gssoft.Gscad.PlottingServices;

namespace GstarCadDrawingLibrary
{
    /// <summary>批量打印参数设置对话框。</summary>
    internal sealed class BatchPlotDialog : Form
    {
        private readonly TextBox frameLayerBox;
        private readonly ComboBox deviceCombo;
        private readonly ComboBox mediaCombo;
        private readonly RadioButton fitScaleRadio;
        private readonly RadioButton fixedScaleRadio;
        private readonly TextBox scaleBox;
        private readonly CheckBox autoRotateCheck;
        private readonly CheckBox centerCheck;
        private readonly NumericUpDown copiesBox;
        private readonly RadioButton printerRadio;
        private readonly RadioButton pltRadio;
        private readonly TextBox directoryBox;
        private readonly TextBox prefixBox;
        private readonly Label directoryLabel;
        private readonly Button directoryButton;
        private readonly Label prefixLabel;
        private bool layoutOnlyMode;

        public BatchPlotDialog()
        {
            Text = "批量打印设置";
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MinimizeBox = false;
            MaximizeBox = false;
            ShowInTaskbar = false;
            ClientSize = new Size(460, 372);
            Font = new Font("Microsoft YaHei UI", 9F);

            int y = 16;

            Label frameLabel = CreateLabel("图框图层（留空则不过滤）：", 16, y);
            frameLayerBox = CreateTextBox(190, y - 3, 250);
            y += 34;

            Label deviceLabel = CreateLabel("打印设备：", 16, y);
            deviceCombo = CreateCombo(190, y - 3, 250);
            y += 34;

            Label mediaLabel = CreateLabel("纸张规格：", 16, y);
            mediaCombo = CreateCombo(190, y - 3, 250);
            y += 38;

            GroupBox scaleGroup = new GroupBox();
            scaleGroup.Text = "打印比例";
            scaleGroup.Location = new Point(16, y);
            scaleGroup.Size = new Size(424, 62);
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

            autoRotateCheck = CreateCheck("按图框方向自动旋转纸张", 16, y, true);
            y += 28;
            centerCheck = CreateCheck("图形在纸张上居中", 16, y, true);
            y += 30;

            Label copiesLabel = CreateLabel("打印份数：", 16, y);
            copiesBox = new NumericUpDown();
            copiesBox.Location = new Point(190, y - 3);
            copiesBox.Size = new Size(64, 23);
            copiesBox.Minimum = 1;
            copiesBox.Maximum = 99;
            copiesBox.Value = 1;
            Controls.Add(copiesBox);
            y += 34;

            printerRadio = CreateCheckRadio("直接打印到设备", 16, y, true);
            y += 28;
            pltRadio = CreateCheckRadio("输出打印文件（PLT）", 16, y, false);
            y += 28;

            directoryLabel = CreateLabel("输出目录：", 40, y);
            directoryBox = CreateTextBox(112, y - 3, 260);
            directoryBox.Text = "";
            directoryButton = new Button();
            directoryButton.Text = "浏览...";
            directoryButton.Location = new Point(376, y - 4);
            directoryButton.Size = new Size(62, 26);
            directoryButton.Click += OnBrowseDirectory;
            y += 34;

            prefixLabel = CreateLabel("文件名前缀：", 40, y);
            prefixBox = CreateTextBox(190, y - 3, 130);
            prefixBox.Text = "图框";
            y += 44;

            Button okButton = new Button();
            okButton.Text = "开始批量打印";
            okButton.DialogResult = DialogResult.OK;
            okButton.Location = new Point(240, y);
            okButton.Size = new Size(98, 30);
            okButton.BackColor = Color.FromArgb(38, 139, 98);
            okButton.ForeColor = Color.White;
            okButton.FlatStyle = FlatStyle.Flat;

            Button cancelButton = new Button();
            cancelButton.Text = "取消";
            cancelButton.DialogResult = DialogResult.Cancel;
            cancelButton.Location = new Point(344, y);
            cancelButton.Size = new Size(94, 30);

            Controls.Add(frameLabel);
            Controls.Add(frameLayerBox);
            Controls.Add(deviceLabel);
            Controls.Add(deviceCombo);
            Controls.Add(mediaLabel);
            Controls.Add(mediaCombo);
            Controls.Add(autoRotateCheck);
            Controls.Add(centerCheck);
            Controls.Add(copiesLabel);
            Controls.Add(printerRadio);
            Controls.Add(pltRadio);
            Controls.Add(directoryLabel);
            Controls.Add(directoryBox);
            Controls.Add(directoryButton);
            Controls.Add(prefixLabel);
            Controls.Add(prefixBox);
            Controls.Add(okButton);
            Controls.Add(cancelButton);

            AcceptButton = okButton;
            CancelButton = cancelButton;

            Load += OnLoad;
            deviceCombo.SelectedIndexChanged += OnDeviceChanged;
            pltRadio.CheckedChanged += OnOutputModeChanged;
        }

        public string FrameLayerText
        {
            get { return frameLayerBox.Text == null ? string.Empty : frameLayerBox.Text.Trim(); }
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
            options.FitToPaper = fitScaleRadio.Checked;
            options.ScaleDenominator = ScaleDenominatorValue;
            options.AutoRotate = autoRotateCheck.Checked;
            options.CenterOnPaper = centerCheck.Checked;
            options.Copies = (int)copiesBox.Value;
            options.OutputDirectory = directoryBox.Text == null ? string.Empty : directoryBox.Text.Trim();
            options.FileNamePrefix = prefixBox.Text == null ? string.Empty : prefixBox.Text.Trim();
            options.OutputMode = pltRadio.Checked ? BatchPlotOutputMode.PltFile : BatchPlotOutputMode.Printer;
            return options;
        }

        public void SetLayoutOnlyMode()
        {
            layoutOnlyMode = true;
            Text = "批量生成布局设置";
            printerRadio.Visible = false;
            pltRadio.Visible = false;
            directoryLabel.Visible = false;
            directoryBox.Visible = false;
            directoryButton.Visible = false;
            prefixLabel.Visible = false;
            prefixBox.Visible = false;
            copiesBox.Visible = false;
            ClientSize = new Size(460, 252);
        }

        private void OnLoad(object sender, EventArgs e)
        {
            try
            {
                foreach (PlotConfigInfo info in PlotConfigManager.Devices)
                {
                    deviceCombo.Items.Add(info.DeviceName);
                }
            }
            catch
            {
                // 设备枚举失败时保留手动输入能力。
            }

            deviceCombo.Items.Add("默认系统打印机");
            if (deviceCombo.Items.Count > 0)
            {
                deviceCombo.SelectedIndex = 0;
            }
        }

        private void OnDeviceChanged(object sender, EventArgs e)
        {
            mediaCombo.Items.Clear();
            string device = SelectedDeviceName;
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
                    mediaCombo.SelectedIndex = 0;
                }
            }
            catch
            {
                // 设备不可用时保持纸张列表为空，用户可另选设备。
            }
        }

        private void OnOutputModeChanged(object sender, EventArgs e)
        {
            bool pltMode = pltRadio.Checked;
            directoryLabel.Visible = pltMode;
            directoryBox.Visible = pltMode;
            directoryButton.Visible = pltMode;
            prefixLabel.Visible = pltMode;
            prefixBox.Visible = pltMode;
            if (layoutOnlyMode)
            {
                directoryLabel.Visible = false;
                directoryBox.Visible = false;
                directoryButton.Visible = false;
                prefixLabel.Visible = false;
                prefixBox.Visible = false;
            }
        }

        private void OnBrowseDirectory(object sender, EventArgs e)
        {
            using (FolderBrowserDialog dialog = new FolderBrowserDialog())
            {
                dialog.Description = "选择打印文件输出目录";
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
