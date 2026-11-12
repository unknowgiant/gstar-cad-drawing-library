using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace GstarCadDrawingLibrary
{
    /// <summary>
    /// 多文件无人值守批量转换对话框：选择多个 DWG 文件，
    /// 确认后逐个自动打开、静默识别图框、输出 PDF（对齐快刀批量转 PDF 的无人值守体验）。
    /// </summary>
    internal sealed class BatchFileListDialog : Form
    {
        private readonly ListBox fileListBox;
        private readonly TextBox frameLayerBox;
        private readonly RadioButton frameSourceLayerRadio;
        private readonly RadioButton frameSourceBlockRadio;
        private readonly TextBox blockNamesBox;
        private readonly TextBox directoryBox;
        private readonly RadioButton fitScaleRadio;
        private readonly RadioButton fixedScaleRadio;
        private readonly TextBox scaleBox;

        public BatchFileListDialog()
        {
            Text = "批量转换 PDF（多文件无人值守）";
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MinimizeBox = false;
            MaximizeBox = false;
            ShowInTaskbar = false;
            ClientSize = new Size(560, 500);
            Font = new Font("Microsoft YaHei UI", 9F);

            int y = 14;

            Label hintLabel = new Label();
            hintLabel.Text = "选择多个 DWG 图纸，确认后自动逐个打开、识别图框并输出 PDF，全程无需人工干预。";
            hintLabel.Location = new Point(16, y);
            hintLabel.AutoSize = false;
            hintLabel.Size = new Size(524, 20);
            hintLabel.ForeColor = Color.FromArgb(75, 82, 89);
            y += 26;

            fileListBox = new ListBox();
            fileListBox.Location = new Point(16, y);
            fileListBox.Size = new Size(396, 148);
            fileListBox.SelectionMode = SelectionMode.MultiExtended;
            y += 156;

            Button addButton = new Button();
            addButton.Text = "添加文件...";
            addButton.Location = new Point(424, 44);
            addButton.Size = new Size(118, 28);
            addButton.Click += OnAddFiles;

            Button removeButton = new Button();
            removeButton.Text = "移除选中";
            removeButton.Location = new Point(424, 78);
            removeButton.Size = new Size(118, 28);
            removeButton.Click += OnRemoveSelected;

            Button clearButton = new Button();
            clearButton.Text = "清空列表";
            clearButton.Location = new Point(424, 112);
            clearButton.Size = new Size(118, 28);
            clearButton.Click += OnClearList;

            Label frameSourceLabel = CreateLabel("图框来源：", 16, y);
            frameSourceLayerRadio = CreateCheckRadio("图层（闭合矩形多段线）", 110, y, true);
            frameSourceBlockRadio = CreateCheckRadio("图块（块参照）", 330, y, false);
            y += 34;

            Label frameLabel = CreateLabel("图框图层（图层模式生效）：", 16, y);
            frameLayerBox = CreateTextBox(190, y - 3, 250);
            y += 34;

            Label blockLabel = CreateLabel("图块名称（图块模式，逗号分隔可通配）：", 16, y);
            blockNamesBox = CreateTextBox(190, y - 3, 250);
            y += 34;

            Label directoryLabel = CreateLabel("输出目录（留空=各图纸目录）：", 16, y);
            directoryBox = CreateTextBox(190, y - 3, 184);
            Button directoryButton = new Button();
            directoryButton.Text = "浏览...";
            directoryButton.Location = new Point(380, y - 4);
            directoryButton.Size = new Size(70, 26);
            directoryButton.Click += OnBrowseDirectory;
            y += 36;

            GroupBox scaleGroup = new GroupBox();
            scaleGroup.Text = "打印比例";
            scaleGroup.Location = new Point(16, y);
            scaleGroup.Size = new Size(524, 62);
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

            Label pdfHintLabel = new Label();
            pdfHintLabel.Text = "说明：PDF 文件名取 CAD 图纸名加序号（如 图纸名-01.pdf），页面纵横与图框方向自动一致。";
            pdfHintLabel.Location = new Point(16, y);
            pdfHintLabel.AutoSize = false;
            pdfHintLabel.Size = new Size(524, 20);
            pdfHintLabel.ForeColor = Color.FromArgb(75, 82, 89);
            y += 30;

            Button okButton = new Button();
            okButton.Text = "开始无人值守转换";
            okButton.DialogResult = DialogResult.OK;
            okButton.Location = new Point(296, y);
            okButton.Size = new Size(150, 30);
            okButton.BackColor = Color.FromArgb(38, 139, 98);
            okButton.ForeColor = Color.White;
            okButton.FlatStyle = FlatStyle.Flat;

            Button cancelButton = new Button();
            cancelButton.Text = "取消";
            cancelButton.DialogResult = DialogResult.Cancel;
            cancelButton.Location = new Point(458, y);
            cancelButton.Size = new Size(82, 30);

            Controls.Add(hintLabel);
            Controls.Add(fileListBox);
            Controls.Add(addButton);
            Controls.Add(removeButton);
            Controls.Add(clearButton);
            Controls.Add(frameSourceLabel);
            Controls.Add(frameSourceLayerRadio);
            Controls.Add(frameSourceBlockRadio);
            Controls.Add(frameLabel);
            Controls.Add(frameLayerBox);
            Controls.Add(blockLabel);
            Controls.Add(blockNamesBox);
            Controls.Add(directoryLabel);
            Controls.Add(directoryBox);
            Controls.Add(directoryButton);
            Controls.Add(pdfHintLabel);
            Controls.Add(okButton);
            Controls.Add(cancelButton);

            AcceptButton = okButton;
            CancelButton = cancelButton;
        }

        /// <summary>获取待转换的 DWG 文件列表。</summary>
        public List<string> GetFiles()
        {
            List<string> files = new List<string>();
            foreach (object item in fileListBox.Items)
            {
                string path = item as string;
                if (!string.IsNullOrEmpty(path) && File.Exists(path) && !files.Contains(path))
                {
                    files.Add(path);
                }
            }

            return files;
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

        public string OutputDirectoryText
        {
            get { return directoryBox.Text == null ? string.Empty : directoryBox.Text.Trim(); }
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

        private void OnAddFiles(object sender, EventArgs e)
        {
            using (OpenFileDialog dialog = new OpenFileDialog())
            {
                dialog.Title = "选择要批量转换的 DWG 图纸";
                dialog.Filter = "CAD 图纸 (*.dwg;*.dxf)|*.dwg;*.dxf|所有文件 (*.*)|*.*";
                dialog.Multiselect = true;
                if (dialog.ShowDialog(this) != DialogResult.OK)
                {
                    return;
                }

                foreach (string file in dialog.FileNames)
                {
                    if (!fileListBox.Items.Contains(file))
                    {
                        fileListBox.Items.Add(file);
                    }
                }
            }
        }

        private void OnRemoveSelected(object sender, EventArgs e)
        {
            List<object> selected = new List<object>();
            foreach (object item in fileListBox.SelectedItems)
            {
                selected.Add(item);
            }

            foreach (object item in selected)
            {
                fileListBox.Items.Remove(item);
            }
        }

        private void OnClearList(object sender, EventArgs e)
        {
            fileListBox.Items.Clear();
        }

        private void OnBrowseDirectory(object sender, EventArgs e)
        {
            using (FolderBrowserDialog dialog = new FolderBrowserDialog())
            {
                dialog.Description = "选择 PDF 输出目录";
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

        private static RadioButton CreateCheckRadio(string text, int x, int y, bool isChecked)
        {
            RadioButton radio = new RadioButton();
            radio.Text = text;
            radio.Location = new Point(x, y);
            radio.AutoSize = true;
            radio.Checked = isChecked;
            return radio;
        }

        private static TextBox CreateTextBox(int x, int y, int width)
        {
            TextBox box = new TextBox();
            box.Location = new Point(x, y);
            box.Size = new Size(width, 23);
            return box;
        }
    }
}
