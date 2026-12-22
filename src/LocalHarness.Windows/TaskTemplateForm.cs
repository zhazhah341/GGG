using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Windows.Forms;
using System.Xml;
using System.Xml.Serialization;

namespace LocalHarness.Windows
{
    [Serializable]
    public sealed class TaskTemplate
    {
        public string Name { get; set; }
        public string Content { get; set; }
    }

    public sealed class TaskTemplateForm : Form
    {
        private readonly string _storagePath;
        private readonly string _currentTask;
        private readonly List<TaskTemplate> _templates = new List<TaskTemplate>();
        private readonly ListBox _items;
        private readonly TextBox _name;
        private readonly TextBox _content;
        private readonly Button _save;
        private readonly Button _delete;
        public string SelectedTask { get; private set; }

        public TaskTemplateForm(string currentTask, string storagePath)
        {
            _currentTask = currentTask ?? String.Empty;
            _storagePath = storagePath;
            Text = "任务模板";
            Width = 760;
            Height = 520;
            MinimumSize = new System.Drawing.Size(620, 420);
            StartPosition = FormStartPosition.CenterParent;

            TableLayoutPanel root = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                Padding = new Padding(10),
                ColumnCount = 2,
                RowCount = 4
            };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 210));
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));

            Label hint = new Label
            {
                Text = "选择模板后可载入任务输入框；模板只填充内容，不会自动发送或执行。",
                Dock = DockStyle.Fill,
                TextAlign = System.Drawing.ContentAlignment.MiddleLeft
            };
            root.Controls.Add(hint, 0, 0);
            root.SetColumnSpan(hint, 2);

            Label nameLabel = new Label { Text = "模板名称：", Dock = DockStyle.Fill,
                TextAlign = System.Drawing.ContentAlignment.MiddleLeft };
            _name = new TextBox { Dock = DockStyle.Fill };
            root.Controls.Add(nameLabel, 0, 1);
            root.Controls.Add(_name, 1, 1);

            _items = new ListBox { Dock = DockStyle.Fill };
            _items.SelectedIndexChanged += ItemSelected;
            root.Controls.Add(_items, 0, 2);

            _content = new TextBox
            {
                Dock = DockStyle.Fill,
                Multiline = true,
                AcceptsReturn = true,
                ScrollBars = ScrollBars.Both,
                WordWrap = false,
                MaxLength = 50000
            };
            root.Controls.Add(_content, 1, 2);

            FlowLayoutPanel actions = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.RightToLeft,
                WrapContents = false
            };
            Button use = new Button { Text = "载入任务", Width = 100, Height = 30, DialogResult = DialogResult.OK };
            use.Click += UseSelected;
            Button close = new Button { Text = "关闭", Width = 80, Height = 30, DialogResult = DialogResult.Cancel };
            _save = new Button { Text = "保存模板", Width = 90, Height = 30 };
            _save.Click += SaveTemplate;
            _delete = new Button { Text = "删除模板", Width = 90, Height = 30 };
            _delete.Click += DeleteTemplate;
            Button add = new Button { Text = "从当前任务新增", Width = 125, Height = 30 };
            add.Click += AddCurrentTask;
            actions.Controls.Add(use);
            actions.Controls.Add(close);
            actions.Controls.Add(_save);
            actions.Controls.Add(_delete);
            actions.Controls.Add(add);
            Button import = new Button { Text = "导入模板", Width = 90, Height = 30 };
            import.Click += ImportTemplates;
            Button export = new Button { Text = "导出模板", Width = 90, Height = 30 };
            export.Click += ExportTemplates;
            actions.Controls.Add(import);
            actions.Controls.Add(export);
            root.Controls.Add(actions, 0, 3);
            root.SetColumnSpan(actions, 2);
            Controls.Add(root);
            AcceptButton = use;
            CancelButton = close;

            LoadTemplates();
            RefreshItems();
        }

        private void LoadTemplates()
        {
            if (!File.Exists(_storagePath)) return;
            try
            {
                XmlSerializer serializer = new XmlSerializer(typeof(List<TaskTemplate>));
                using (FileStream stream = File.OpenRead(_storagePath))
                {
                    List<TaskTemplate> loaded = serializer.Deserialize(stream) as List<TaskTemplate>;
                    if (loaded != null)
                    {
                        foreach (TaskTemplate item in loaded)
                            if (item != null && !String.IsNullOrWhiteSpace(item.Name) &&
                                !String.IsNullOrWhiteSpace(item.Content) && item.Content.Length <= 50000 &&
                                _templates.Count < 100)
                                _templates.Add(item);
                    }
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "读取任务模板失败，当前未加载已有模板：\r\n" + ex.Message,
                    "模板读取失败", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private void RefreshItems()
        {
            int selected = _items.SelectedIndex;
            _items.BeginUpdate();
            _items.Items.Clear();
            foreach (TaskTemplate item in _templates) _items.Items.Add(item.Name);
            _items.EndUpdate();
            if (_items.Items.Count > 0)
                _items.SelectedIndex = Math.Min(Math.Max(selected, 0), _items.Items.Count - 1);
            else
            {
                _name.Clear();
                _content.Clear();
            }
        }

        private void ItemSelected(object sender, EventArgs e)
        {
            int index = _items.SelectedIndex;
            if (index < 0 || index >= _templates.Count) return;
            _name.Text = _templates[index].Name;
            _content.Text = _templates[index].Content;
        }

        private void AddCurrentTask(object sender, EventArgs e)
        {
            if (String.IsNullOrWhiteSpace(_currentTask))
            {
                MessageBox.Show(this, "主窗口当前没有可保存的任务内容。", "无法新增",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            _name.Text = "新任务模板";
            _content.Text = _currentTask;
            _items.ClearSelected();
            _content.Focus();
        }

        private void SaveTemplate(object sender, EventArgs e)
        {
            string name = _name.Text.Trim();
            string content = _content.Text;
            if (String.IsNullOrWhiteSpace(name) || String.IsNullOrWhiteSpace(content))
            {
                MessageBox.Show(this, "模板名称和任务内容都不能为空。", "信息不完整",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            if (content.Length > 50000)
            {
                MessageBox.Show(this, "模板内容不能超过 50000 个字符。", "内容过长",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            int index = _items.SelectedIndex;
            TaskTemplate previous = null;
            bool added = false;
            if (index >= 0 && index < _templates.Count)
            {
                previous = _templates[index];
                _templates[index] = new TaskTemplate { Name = name, Content = content };
            }
            else
            {
                if (_templates.Count >= 100)
                {
                    MessageBox.Show(this, "最多保存 100 个模板。", "数量已达上限",
                        MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                _templates.Add(new TaskTemplate { Name = name, Content = content });
                index = _templates.Count - 1;
                added = true;
            }

            if (!PersistTemplates())
            {
                // Keep the in-memory list consistent with disk when persistence fails.
                if (added) _templates.RemoveAt(index);
                else _templates[index] = previous;
                RefreshItems();
                if (_items.Items.Count > 0)
                    _items.SelectedIndex = Math.Min(Math.Max(index, 0), _items.Items.Count - 1);
                return;
            }
            RefreshItems();
            _items.SelectedIndex = index;
        }

        private void DeleteTemplate(object sender, EventArgs e)
        {
            int index = _items.SelectedIndex;
            if (index < 0 || index >= _templates.Count) return;
            if (MessageBox.Show(this, "确定删除模板“" + _templates[index].Name + "”？此操作不会影响已执行的任务或文件。",
                "确认删除", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
            TaskTemplate removed = _templates[index];
            _templates.RemoveAt(index);
            if (!PersistTemplates())
            {
                _templates.Insert(index, removed);
                return;
            }
            RefreshItems();
        }

        private void ExportTemplates(object sender, EventArgs e)
        {
            if (_templates.Count == 0)
            {
                MessageBox.Show(this, "当前没有可导出的模板。", "没有模板",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            using (SaveFileDialog dialog = new SaveFileDialog())
            {
                dialog.Title = "导出任务模板";
                dialog.Filter = "LocalHarness 模板文件 (*.xml)|*.xml|所有文件 (*.*)|*.*";
                dialog.DefaultExt = "xml";
                dialog.AddExtension = true;
                dialog.FileName = "LocalHarness-TaskTemplates.xml";
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                try
                {
                    XmlSerializer serializer = new XmlSerializer(typeof(List<TaskTemplate>));
                    using (FileStream stream = new FileStream(dialog.FileName, FileMode.Create, FileAccess.Write, FileShare.None))
                        serializer.Serialize(stream, _templates);
                    MessageBox.Show(this, "已导出 " + _templates.Count + " 个任务模板。",
                        "导出完成", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                catch (Exception ex)
                {
                    MessageBox.Show(this, "导出任务模板失败：\r\n" + ex.Message,
                        "导出失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
        }

        private void ImportTemplates(object sender, EventArgs e)
        {
            using (OpenFileDialog dialog = new OpenFileDialog())
            {
                dialog.Title = "导入任务模板";
                dialog.Filter = "LocalHarness 模板文件 (*.xml)|*.xml|所有文件 (*.*)|*.*";
                dialog.CheckFileExists = true;
                if (dialog.ShowDialog(this) != DialogResult.OK) return;

                List<TaskTemplate> imported;
                try
                {
                    FileInfo info = new FileInfo(dialog.FileName);
                    if (info.Length > 5 * 1024 * 1024)
                        throw new InvalidDataException("模板文件不能超过 5 MB。");
                    XmlSerializer serializer = new XmlSerializer(typeof(List<TaskTemplate>));
                    XmlReaderSettings settings = new XmlReaderSettings
                    {
                        DtdProcessing = DtdProcessing.Prohibit,
                        XmlResolver = null,
                        MaxCharactersInDocument = 5 * 1024 * 1024
                    };
                    using (FileStream stream = new FileStream(dialog.FileName, FileMode.Open, FileAccess.Read, FileShare.Read))
                    using (XmlReader reader = XmlReader.Create(stream, settings))
                        imported = serializer.Deserialize(reader) as List<TaskTemplate>;

                    if (imported == null || imported.Count == 0)
                        throw new InvalidDataException("文件中没有任务模板。");
                    if (imported.Count > 100)
                        throw new InvalidDataException("单个导入文件最多包含 100 个模板。");
                    foreach (TaskTemplate item in imported)
                        if (item == null || String.IsNullOrWhiteSpace(item.Name) ||
                            String.IsNullOrWhiteSpace(item.Content) || item.Content.Length > 50000)
                            throw new InvalidDataException("导入文件包含无效模板；现有模板未更改。");
                }
                catch (Exception ex)
                {
                    MessageBox.Show(this, "无法导入模板，现有模板未更改：\r\n" + ex.Message,
                        "导入失败", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }

                List<TaskTemplate> additions = new List<TaskTemplate>();
                foreach (TaskTemplate item in imported)
                {
                    bool duplicate = false;
                    foreach (TaskTemplate existing in _templates)
                        if (String.Equals(existing.Name.Trim(), item.Name.Trim(), StringComparison.OrdinalIgnoreCase))
                        {
                            duplicate = true;
                            break;
                        }
                    foreach (TaskTemplate pending in additions)
                        if (String.Equals(pending.Name, item.Name.Trim(), StringComparison.OrdinalIgnoreCase))
                        {
                            duplicate = true;
                            break;
                        }
                    if (!duplicate) additions.Add(new TaskTemplate { Name = item.Name.Trim(), Content = item.Content });
                }

                if (additions.Count == 0)
                {
                    MessageBox.Show(this, "文件中的模板名称均已存在，没有新增模板。", "无需导入",
                        MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                if (_templates.Count + additions.Count > 100)
                {
                    MessageBox.Show(this, "导入后将超过 100 个模板上限。现有模板未更改。", "数量超限",
                        MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
                if (MessageBox.Show(this, "文件包含 " + imported.Count + " 个模板，可新增 " +
                    additions.Count + " 个；同名模板将跳过。是否导入？",
                    "确认导入", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;

                _templates.AddRange(additions);
                if (!PersistTemplates())
                {
                    _templates.RemoveRange(_templates.Count - additions.Count, additions.Count);
                    RefreshItems();
                    return;
                }
                RefreshItems();
                if (_items.Items.Count > 0) _items.SelectedIndex = _items.Items.Count - 1;
                MessageBox.Show(this, "成功导入 " + additions.Count + " 个模板。",
                    "导入完成", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
        }

        private bool PersistTemplates()
        {
            string directory = Path.GetDirectoryName(_storagePath);
            string temporary = _storagePath + ".tmp";
            try
            {
                Directory.CreateDirectory(directory);
                XmlSerializer serializer = new XmlSerializer(typeof(List<TaskTemplate>));
                using (FileStream stream = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
                    serializer.Serialize(stream, _templates);
                if (File.Exists(_storagePath)) File.Replace(temporary, _storagePath, null);
                else File.Move(temporary, _storagePath);
                return true;
            }
            catch (Exception ex)
            {
                try { if (File.Exists(temporary)) File.Delete(temporary); } catch { }
                MessageBox.Show(this, "保存任务模板失败：\r\n" + ex.Message, "保存失败",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
                return false;
            }
        }

        private void UseSelected(object sender, EventArgs e)
        {
            int index = _items.SelectedIndex;
            if (index < 0 || index >= _templates.Count)
            {
                DialogResult = DialogResult.None;
                MessageBox.Show(this, "请先选择一个任务模板。", "尚未选择",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            SelectedTask = _templates[index].Content;
        }
    }
}
