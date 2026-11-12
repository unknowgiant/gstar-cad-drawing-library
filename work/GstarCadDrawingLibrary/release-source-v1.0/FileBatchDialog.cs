using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace GstarCadDrawingLibrary
{
    /// <summary>文件批量处理对话框：重命名加编号、加前缀、局部替换。只重命名，不删除任何文件。</summary>
    internal sealed class FileBatchDialog : Form
    {
        private readonly ComboBox modeCombo;
        private readonly TextBox directoryBox;
        private readonly TextBox patternBox;
        private readonly TextBox nameBox;
        private readonly ComboBox digitsCombo;
        private readonly TextBox prefixBox;
        private readonly TextBox sourceBox;
        private readonly TextBox targetBox;
        private readonly Label nameLabel;
        private readonly Label digitsLabel;
        private readonly Label prefixLabel;
        private readonly Label sourceLabel;
        private readonly Label targetLabel;
        private readonly ListView previewList;
        private readonly Label statusLabel;

        public FileBatchDialog()
        {
            Text = "文件批量处理（只重命名，不删除文件）";
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.Sizable;
            MinimizeBox = false;
            MaximizeBox = false;
            ShowInTaskbar = false;
            ClientSize = new Size(640, 520);
            Font = new Font("Microsoft YaHei UI", 9F);

            int y = 14;
            Label modeLabel = CreateLabel("处理模式：", 14, y + 3);
            modeCombo = new ComboBox();
            modeCombo.DropDownStyle = ComboBoxStyle.DropDownList;
            modeCombo.Location = new Point(96, y);
            modeCombo.Size = new Size(180, 23);
            modeCombo.Items.Add("重命名并加编号");
            modeCombo.Items.Add("文件名加前缀");
            modeCombo.Items.Add("文件名局部替换");
            modeCombo.SelectedIndex = 0;
            modeCombo.SelectedIndexChanged += OnModeChanged;
            y += 34;

            Label directoryLabel = CreateLabel("目录：", 14, y + 3);
            directoryBox = new TextBox();
            directoryBox.Location = new Point(96, y);
            directoryBox.Size = new Size(440, 23);
            Button browseButton = new Button();
            browseButton.Text = "浏览...";
            browseButton.Location = new Point(544, y - 1);
            browseButton.Size = new Size(80, 26);
            browseButton.Click += OnBrowse;
            y += 34;

            Label patternLabel = CreateLabel("文件类型：", 14, y + 3);
            patternBox = new TextBox();
            patternBox.Location = new Point(96, y);
            patternBox.Size = new Size(180, 23);
            patternBox.Text = "*.dwg";
            y += 34;

            nameLabel = CreateLabel("新文件名：", 14, y + 3);
            nameBox = new TextBox();
            nameBox.Location = new Point(96, y);
            nameBox.Size = new Size(180, 23);
            y += 34;

            digitsLabel = CreateLabel("编号格式：", 14, y + 3);
            digitsCombo = new ComboBox();
            digitsCombo.DropDownStyle = ComboBoxStyle.DropDownList;
            digitsCombo.Location = new Point(96, y);
            digitsCombo.Size = new Size(80, 23);
            digitsCombo.Items.Add("1");
            digitsCombo.Items.Add("01");
            digitsCombo.Items.Add("001");
            digitsCombo.Items.Add("0001");
            digitsCombo.SelectedIndex = 2;
            y += 34;

            prefixLabel = CreateLabel("前缀：", 14, y + 3);
            prefixBox = new TextBox();
            prefixBox.Location = new Point(96, y);
            prefixBox.Size = new Size(180, 23);
            y += 34;

            sourceLabel = CreateLabel("原内容：", 14, y + 3);
            sourceBox = new TextBox();
            sourceBox.Location = new Point(96, y);
            sourceBox.Size = new Size(180, 23);
            y += 34;

            targetLabel = CreateLabel("替换为：", 14, y + 3);
            targetBox = new TextBox();
            targetBox.Location = new Point(96, y);
            targetBox.Size = new Size(180, 23);
            y += 36;

            Button refreshButton = new Button();
            refreshButton.Text = "刷新预览";
            refreshButton.Location = new Point(96, y);
            refreshButton.Size = new Size(96, 28);
            refreshButton.Click += OnRefreshPreview;

            Button applyButton = new Button();
            applyButton.Text = "执行重命名";
            applyButton.Location = new Point(204, y);
            applyButton.Size = new Size(110, 28);
            applyButton.BackColor = Color.FromArgb(38, 139, 98);
            applyButton.ForeColor = Color.White;
            applyButton.FlatStyle = FlatStyle.Flat;
            applyButton.Click += OnApply;
            y += 38;

            previewList = new ListView();
            previewList.View = View.Details;
            previewList.FullRowSelect = true;
            previewList.Location = new Point(14, y);
            previewList.Size = new Size(610, 260);
            previewList.Columns.Add("原文件名", 280);
            previewList.Columns.Add("新文件名", 280);
            previewList.Columns.Add("状态", 120);
            y += 268;

            statusLabel = new Label();
            statusLabel.Location = new Point(14, y);
            statusLabel.Size = new Size(610, 24);
            statusLabel.ForeColor = Color.FromArgb(75, 82, 89);
            statusLabel.Text = "提示：执行前会检查重名冲突，冲突文件自动跳过。";

            Controls.Add(modeLabel);
            Controls.Add(modeCombo);
            Controls.Add(directoryLabel);
            Controls.Add(directoryBox);
            Controls.Add(browseButton);
            Controls.Add(patternLabel);
            Controls.Add(patternBox);
            Controls.Add(nameLabel);
            Controls.Add(nameBox);
            Controls.Add(digitsLabel);
            Controls.Add(digitsCombo);
            Controls.Add(prefixLabel);
            Controls.Add(prefixBox);
            Controls.Add(sourceLabel);
            Controls.Add(sourceBox);
            Controls.Add(targetLabel);
            Controls.Add(targetBox);
            Controls.Add(refreshButton);
            Controls.Add(applyButton);
            Controls.Add(previewList);
            Controls.Add(statusLabel);

            OnModeChanged(null, EventArgs.Empty);
        }

        private string Mode
        {
            get { return modeCombo.SelectedItem == null ? string.Empty : modeCombo.SelectedItem.ToString(); }
        }

        private void OnModeChanged(object sender, EventArgs e)
        {
            string mode = Mode;
            bool renameMode = mode == "重命名并加编号";
            bool prefixMode = mode == "文件名加前缀";
            bool replaceMode = mode == "文件名局部替换";
            nameLabel.Visible = renameMode;
            nameBox.Visible = renameMode;
            digitsLabel.Visible = renameMode;
            digitsCombo.Visible = renameMode;
            prefixLabel.Visible = prefixMode;
            prefixBox.Visible = prefixMode;
            sourceLabel.Visible = replaceMode;
            sourceBox.Visible = replaceMode;
            targetLabel.Visible = replaceMode;
            targetBox.Visible = replaceMode;
        }

        private void OnBrowse(object sender, EventArgs e)
        {
            using (FolderBrowserDialog dialog = new FolderBrowserDialog())
            {
                dialog.Description = "选择要批量处理的文件夹";
                if (dialog.ShowDialog(this) == DialogResult.OK)
                {
                    directoryBox.Text = dialog.SelectedPath;
                }
            }
        }

        private List<FileInfo> CollectFiles()
        {
            List<FileInfo> files = new List<FileInfo>();
            string directory = directoryBox.Text == null ? string.Empty : directoryBox.Text.Trim();
            if (directory.Length == 0 || !Directory.Exists(directory))
            {
                return files;
            }

            string pattern = patternBox.Text == null || patternBox.Text.Trim().Length == 0
                ? "*.*"
                : patternBox.Text.Trim();
            string[] patterns = pattern.Split(new char[] { ';' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (string single in patterns)
            {
                files.AddRange(new DirectoryInfo(directory).GetFiles(single.Trim()));
            }

            files.Sort(delegate(FileInfo a, FileInfo b) { return string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase); });

            List<FileInfo> unique = new List<FileInfo>();
            foreach (FileInfo file in files)
            {
                if (!unique.Exists(delegate(FileInfo other) { return other.FullName == file.FullName; }))
                {
                    unique.Add(file);
                }
            }

            return unique;
        }

        private string BuildNewName(FileInfo file, int sequence)
        {
            string mode = Mode;
            if (mode == "重命名并加编号")
            {
                string baseName = nameBox.Text == null ? string.Empty : nameBox.Text.Trim();
                if (baseName.Length == 0)
                {
                    baseName = "文件";
                }

                int digits;
                if (!int.TryParse(digitsCombo.SelectedItem as string, out digits) || digits < 1)
                {
                    digits = 3;
                }

                return baseName + sequence.ToString(new string('0', digits)) + file.Extension;
            }

            if (mode == "文件名加前缀")
            {
                string prefix = prefixBox.Text == null ? string.Empty : prefixBox.Text.Trim();
                return prefix + file.Name;
            }

            string source = sourceBox.Text == null ? string.Empty : sourceBox.Text;
            string target = targetBox.Text == null ? string.Empty : targetBox.Text;
            if (source.Length == 0)
            {
                return file.Name;
            }

            return file.Name.Replace(source, target);
        }

        private void OnRefreshPreview(object sender, EventArgs e)
        {
            previewList.Items.Clear();
            List<FileInfo> files = CollectFiles();
            if (files.Count == 0)
            {
                statusLabel.Text = "目录为空或不存在，请检查目录与文件类型。";
                return;
            }

            for (int i = 0; i < files.Count; i++)
            {
                string newName = BuildNewName(files[i], i + 1);
                ListViewItem item = new ListViewItem(files[i].Name);
                item.SubItems.Add(newName);
                item.SubItems.Add(string.Equals(files[i].Name, newName, StringComparison.OrdinalIgnoreCase) ? "无变化" : "待重命名");
                previewList.Items.Add(item);
            }

            statusLabel.Text = "共 " + files.Count + " 个文件。确认无误后点击“执行重命名”。";
        }

        private void OnApply(object sender, EventArgs e)
        {
            List<FileInfo> files = CollectFiles();
            if (files.Count == 0)
            {
                statusLabel.Text = "目录为空或不存在，请检查目录与文件类型。";
                return;
            }

            previewList.Items.Clear();
            int renamed = 0;
            int unchanged = 0;
            int conflict = 0;

            Dictionary<string, bool> pendingNames = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
            foreach (FileInfo file in files)
            {
                pendingNames[file.FullName] = true;
            }

            for (int i = 0; i < files.Count; i++)
            {
                string newName = BuildNewName(files[i], i + 1);
                string newPath = Path.Combine(files[i].DirectoryName, newName);
                ListViewItem item = new ListViewItem(files[i].Name);
                item.SubItems.Add(newName);

                if (string.Equals(files[i].Name, newName, StringComparison.OrdinalIgnoreCase))
                {
                    item.SubItems.Add("无变化");
                    unchanged++;
                }
                else if (File.Exists(newPath) && !string.Equals(files[i].FullName, newPath, StringComparison.OrdinalIgnoreCase))
                {
                    item.SubItems.Add("冲突跳过");
                    conflict++;
                }
                else if (pendingNames.ContainsKey(newPath))
                {
                    item.SubItems.Add("冲突跳过");
                    conflict++;
                }
                else
                {
                    try
                    {
                        File.Move(files[i].FullName, newPath);
                        pendingNames.Remove(files[i].FullName);
                        pendingNames[newPath] = true;
                        item.SubItems.Add("成功");
                        renamed++;
                    }
                    catch (System.Exception ex)
                    {
                        item.SubItems.Add("失败：" + ex.Message);
                        conflict++;
                    }
                }

                previewList.Items.Add(item);
            }

            statusLabel.Text = "执行完成：重命名 " + renamed + " 个，无变化 " + unchanged + " 个，跳过/失败 " + conflict + " 个。";
        }

        private static Label CreateLabel(string text, int x, int y)
        {
            Label label = new Label();
            label.Text = text;
            label.Location = new Point(x, y);
            label.AutoSize = true;
            return label;
        }
    }
}
