using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using Microsoft.VisualBasic.FileIO;
using LocalHarness.Tools;

namespace LocalHarness.Windows
{
    public sealed class WorkspaceExplorerForm : Form
    {
        private sealed class Entry
        {
            public string Name;
            public string RelativePath;
            public bool IsDirectory;
            public long Length;
            public DateTime Modified;
            public int MatchLine;
            public string MatchText;
        }

        private readonly string _root;
        private readonly WorkspacePathPolicy _policy;
        private readonly TextBox _location;
        private readonly TextBox _search;
        private readonly ComboBox _extensionFilter;
        private readonly ComboBox _favorites;
        private readonly List<string> _favoritePaths = new List<string>();
        private bool _updatingFavorites;
        private readonly ListView _items;
        private readonly RichTextBox _preview;
        private readonly Label _status;
        private string _currentRelative = String.Empty;
        private const int MaxPreviewBytes = 1024 * 1024;
        private const int MaxSearchResults = 500;
        private const int MaxSearchDirectories = 10000;
        private const int MaxSearchFiles = 5000;
        private const long MaxSearchContentBytes = 32L * 1024L * 1024L;

        public WorkspaceExplorerForm(string workspaceRoot)
        {
            _root = Path.GetFullPath(workspaceRoot);
            if (!Directory.Exists(_root)) throw new DirectoryNotFoundException(_root);
            _policy = new WorkspacePathPolicy(_root);

            Text = "工作区文件管理";
            Width = 1180;
            Height = 780;
            MinimumSize = new Size(850, 560);
            StartPosition = FormStartPosition.CenterParent;

            FlowLayoutPanel toolbar = new FlowLayoutPanel();
            toolbar.Dock = DockStyle.Top;
            toolbar.Height = 76;
            toolbar.Padding = new Padding(6);
            toolbar.WrapContents = true;

            Button up = new Button { Text = "上一级", Width = 76, Height = 28 };
            up.Click += delegate { NavigateUp(); };
            Button refresh = new Button { Text = "刷新", Width = 66, Height = 28 };
            refresh.Click += delegate { ShowDirectory(_currentRelative); };
            _location = new TextBox { ReadOnly = true, Width = 300, Height = 26 };
            _search = new TextBox { Width = 180, Height = 26 };
            _extensionFilter = new ComboBox { Width = 105, Height = 26, DropDownStyle = ComboBoxStyle.DropDownList };
            _extensionFilter.Items.AddRange(new object[] { "全部类型", ".cs", ".txt", ".md", ".json", ".xml", ".log" });
            _extensionFilter.SelectedIndex = 0;
            _favorites = new ComboBox { Width = 150, Height = 26, DropDownStyle = ComboBoxStyle.DropDownList };
            _favorites.SelectedIndexChanged += delegate { if (!_updatingFavorites) OpenFavorite(); };
            Button search = new Button { Text = "搜索工作区", Width = 100, Height = 28 };
            search.Click += delegate { SearchWorkspace(); };
            Button clear = new Button { Text = "清除搜索", Width = 82, Height = 28 };
            Button addFavorite = new Button { Text = "收藏当前目录", Width = 94, Height = 28 };
            addFavorite.Click += delegate { AddFavorite(); };
            Button removeFavorite = new Button { Text = "移除收藏", Width = 76, Height = 28 };
            removeFavorite.Click += delegate { RemoveFavorite(); };
            clear.Click += delegate { _search.Clear(); _extensionFilter.SelectedIndex = 0; ShowDirectory(_currentRelative); };
            Button newFolder = new Button { Text = "新建文件夹", Width = 92, Height = 28 };
            newFolder.Click += delegate { CreateFolder(); };
            Button rename = new Button { Text = "重命名", Width = 72, Height = 28 };
            rename.Click += delegate { RenameSelected(); };
            Button move = new Button { Text = "移动所选文件", Width = 104, Height = 28 };
            move.Click += delegate { MoveSelectedFiles(); };
            Button delete = new Button { Text = "删除所选文件", Width = 104, Height = 28 };
            delete.Click += delegate { DeleteSelectedFiles(); };
            Button backups = new Button { Text = "备份恢复", Width = 82, Height = 28 };
            backups.Click += delegate { using (WorkspaceBackupForm dialog = new WorkspaceBackupForm(_root)) dialog.ShowDialog(this); ShowDirectory(_currentRelative); };
            toolbar.Controls.Add(up);
            toolbar.Controls.Add(refresh);
            toolbar.Controls.Add(_location);
            toolbar.Controls.Add(_search);
            toolbar.Controls.Add(search);
            toolbar.Controls.Add(_extensionFilter);
            toolbar.Controls.Add(clear);
            toolbar.Controls.Add(_favorites);
            toolbar.Controls.Add(addFavorite);
            toolbar.Controls.Add(removeFavorite);
            toolbar.Controls.Add(newFolder);
            toolbar.Controls.Add(rename);
            toolbar.Controls.Add(move);
            Button copy = new Button { Text = "复制所选文件", Width = 104, Height = 28 };
            copy.Click += delegate { CopySelectedFiles(); };
            toolbar.Controls.Add(copy);
            toolbar.Controls.Add(delete);
            toolbar.Controls.Add(backups);

            _items = new ListView();
            _items.Dock = DockStyle.Fill;
            _items.View = View.Details;
            _items.FullRowSelect = true;
            _items.HideSelection = false;
            _items.MultiSelect = true;
            _items.Columns.Add("名称", 300);
            _items.Columns.Add("类型", 90);
            _items.Columns.Add("大小", 100, HorizontalAlignment.Right);
            _items.Columns.Add("修改时间", 150);
            _items.Columns.Add("匹配行", 76);
            _items.Columns.Add("匹配内容", 300);
            _items.SelectedIndexChanged += Items_SelectedIndexChanged;
            _items.DoubleClick += Items_DoubleClick;

            _preview = new RichTextBox();
            _preview.Dock = DockStyle.Fill;
            _preview.ReadOnly = true;
            _preview.WordWrap = false;
            _preview.DetectUrls = false;
            _preview.Font = new Font("Consolas", 9F);
            _preview.ScrollBars = RichTextBoxScrollBars.Both;
            _preview.Text = "选择文本文件以预览内容。此窗口只读，不会修改文件。";

            SplitContainer split = new SplitContainer();
            split.Dock = DockStyle.Fill;
            split.Orientation = Orientation.Vertical;
            split.Panel1.Controls.Add(_items);
            split.Panel2.Controls.Add(_preview);
            Shown += delegate
            {
                try
                {
                    BeginInvoke(new Action(delegate
                    {
                        int desired = split.Width * 2 / 5;
                        if (split.Width > 520)
                        {
                            split.SplitterDistance = Math.Max(250, Math.Min(desired, split.Width - 250));
                            split.Panel1MinSize = 250;
                            split.Panel2MinSize = 250;
                            split.SplitterDistance = Math.Max(split.Panel1MinSize,
                                Math.Min(desired, split.Width - split.Panel2MinSize));
                        }
                    }));
                }
                catch { }
            };

            _status = new Label();
            _status.Dock = DockStyle.Bottom;
            _status.Height = 26;
            _status.Padding = new Padding(8, 5, 0, 0);

            Controls.Add(split);
            Controls.Add(_status);
            Controls.Add(toolbar);
            RefreshFavorites();
            ShowDirectory(String.Empty);
        }

        private void AddFavorite()
        {
            string current = _currentRelative ?? String.Empty;
            try
            {
                string full = String.IsNullOrEmpty(current) ? _root : _policy.Resolve(current);
                if (!Directory.Exists(full)) throw new DirectoryNotFoundException("当前目录不存在。");
                _policy.RejectReparsePoints(full);
                if (_favoritePaths.Exists(x => String.Equals(x, current, StringComparison.OrdinalIgnoreCase)))
                {
                    _status.Text = "该目录已在本次窗口的常用目录列表中。";
                    return;
                }
                _favoritePaths.Add(current);
                RefreshFavorites();
                _status.Text = "已收藏目录（仅在当前文件管理窗口有效）：" +
                    (String.IsNullOrEmpty(current) ? "工作区根目录" : current);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "收藏目录失败：\r\n" + ex.Message, "操作失败",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void RemoveFavorite()
        {
            int index = _favorites.SelectedIndex;
            if (index < 0 || index >= _favoritePaths.Count)
            {
                MessageBox.Show(this, "请先从常用目录列表中选择一项。", "移除收藏",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            string removed = _favoritePaths[index];
            _favoritePaths.RemoveAt(index);
            RefreshFavorites();
            _status.Text = "已从本次窗口的常用目录列表移除：" +
                (String.IsNullOrEmpty(removed) ? "工作区根目录" : removed);
        }

        private void OpenFavorite()
        {
            int index = _favorites.SelectedIndex;
            if (index < 0 || index >= _favoritePaths.Count) return;
            string relative = _favoritePaths[index];
            try
            {
                string full = String.IsNullOrEmpty(relative) ? _root : _policy.Resolve(relative);
                if (!Directory.Exists(full))
                {
                    _favoritePaths.RemoveAt(index);
                    RefreshFavorites();
                    throw new DirectoryNotFoundException("收藏目录已不存在，已从列表中移除。");
                }
                _policy.RejectReparsePoints(full);
                ShowDirectory(relative);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "打开常用目录失败：\r\n" + ex.Message, "操作失败",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private void RefreshFavorites()
        {
            _updatingFavorites = true;
            try
            {
                _favorites.BeginUpdate();
                _favorites.Items.Clear();
                foreach (string path in _favoritePaths)
                    _favorites.Items.Add(String.IsNullOrEmpty(path) ? "工作区根目录" : path);
                _favorites.SelectedIndex = -1;
            }
            finally
            {
                _favorites.EndUpdate();
                _updatingFavorites = false;
            }
        }

        private void CreateFolder()
        {
            string name = PromptForText("新建文件夹", "文件夹名称（仅当前目录内）：", String.Empty);
            if (name == null) return;
            try
            {
                ValidateLeafName(name);
                string relative = CombineRelative(_currentRelative, name);
                string target = _policy.Resolve(relative);
                _policy.RejectReparsePoints(target);
                if (File.Exists(target) || Directory.Exists(target))
                    throw new IOException("目标名称已存在。");
                Directory.CreateDirectory(target);
                ShowDirectory(_currentRelative);
                _status.Text = "已创建文件夹：" + relative;
            }
            catch (Exception ex) { MessageBox.Show(this, "创建文件夹失败：\r\n" + ex.Message, "操作失败", MessageBoxButtons.OK, MessageBoxIcon.Error); }
        }

        private void RenameSelected()
        {
            List<Entry> selected = GetSelectedEntries();
            if (selected.Count != 1)
            {
                MessageBox.Show(this, "请只选择一个文件或文件夹进行重命名。", "需要选择一项", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            Entry entry = selected[0];
            string name = PromptForText("重命名", "新名称（不能包含路径分隔符）：", entry.Name);
            if (name == null || String.Equals(name, entry.Name, StringComparison.Ordinal)) return;
            try
            {
                ValidateLeafName(name);
                string parent = Parent(entry.RelativePath);
                string destinationRelative = CombineRelative(parent, name);
                string source = _policy.Resolve(entry.RelativePath);
                string destination = _policy.Resolve(destinationRelative);
                _policy.RejectReparsePoints(source);
                _policy.RejectReparsePoints(destination);
                if (File.Exists(destination) || Directory.Exists(destination))
                    throw new IOException("目标名称已存在。");
                if (entry.IsDirectory) Directory.Move(source, destination);
                else File.Move(source, destination);
                ShowDirectory(_currentRelative);
                _status.Text = "已重命名：" + entry.RelativePath + " → " + destinationRelative;
            }
            catch (Exception ex) { MessageBox.Show(this, "重命名失败：\r\n" + ex.Message, "操作失败", MessageBoxButtons.OK, MessageBoxIcon.Error); }
        }

        private void MoveSelectedFiles()
        {
            List<Entry> selected = GetSelectedEntries();
            if (selected.Count == 0 || selected.Exists(x => x.IsDirectory))
            {
                MessageBox.Show(this, "请选择一个或多个文件；批量移动暂不支持文件夹。", "选择文件", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            string destinationFolder = PromptForText("移动文件", "目标文件夹相对路径（留空表示工作区根目录）：", _currentRelative);
            if (destinationFolder == null) return;
            try
            {
                string destinationDirectory = String.IsNullOrWhiteSpace(destinationFolder)
                    ? _root : _policy.Resolve(destinationFolder);
                if (!Directory.Exists(destinationDirectory)) throw new DirectoryNotFoundException("目标文件夹不存在。");
                _policy.RejectReparsePoints(destinationDirectory);
                List<string> sources = new List<string>();
                List<string> targets = new List<string>();
                StringBuilder preview = new StringBuilder();
                foreach (Entry entry in selected)
                {
                    string source = _policy.Resolve(entry.RelativePath);
                    _policy.RejectReparsePoints(source);
                    string targetRelative = CombineRelative(destinationFolder, entry.Name);
                    string target = _policy.Resolve(targetRelative);
                    _policy.RejectReparsePoints(target);
                    if (File.Exists(target) || Directory.Exists(target)) throw new IOException("目标已存在，未移动任何文件：" + targetRelative);
                    sources.Add(source);
                    targets.Add(target);
                    preview.AppendLine(entry.RelativePath + "  →  " + targetRelative);
                }
                if (MessageBox.Show(this, "即将移动以下 " + selected.Count + " 个文件：\r\n\r\n" + preview +
                    "\r\n仅在全部目标可用时开始；失败时会尝试移回已移动文件。继续？",
                    "批量移动预览", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;

                int moved = 0;
                try
                {
                    for (int i = 0; i < sources.Count; i++)
                    {
                        _policy.RejectReparsePoints(sources[i]);
                        _policy.RejectReparsePoints(targets[i]);
                        if (!File.Exists(sources[i]))
                            throw new FileNotFoundException("源文件在移动前已不存在：" + sources[i]);
                        if (File.Exists(targets[i]) || Directory.Exists(targets[i]))
                            throw new IOException("目标在移动过程中已被创建：" + targets[i]);
                        File.Move(sources[i], targets[i]);
                        moved++;
                    }
                }
                catch (Exception moveError)
                {
                    List<string> rollbackFailures = new List<string>();
                    for (int i = moved - 1; i >= 0; i--)
                    {
                        try
                        {
                            _policy.RejectReparsePoints(targets[i]);
                            _policy.RejectReparsePoints(sources[i]);
                            if (File.Exists(targets[i]) && !File.Exists(sources[i]))
                                File.Move(targets[i], sources[i]);
                            else if (!File.Exists(sources[i]) || File.Exists(targets[i]))
                                throw new IOException("源/目标状态不符合安全回滚条件，文件可能已被外部移动或替换。");
                        }
                        catch (Exception rollbackError)
                        {
                            rollbackFailures.Add(Path.GetFileName(sources[i]) + "：" + rollbackError.Message);
                        }
                    }
                    if (rollbackFailures.Count > 0)
                        throw new IOException("批量移动失败：" + moveError.Message +
                            "。以下文件未能自动回滚，请检查源目录和目标目录：" +
                            String.Join("；", rollbackFailures.ToArray()), moveError);
                    throw new IOException("批量移动失败；已成功回滚此前移动的 " + moved + " 个文件。", moveError);
                }
                ShowDirectory(_currentRelative);
                _status.Text = "已移动 " + moved + " 个文件。";
            }
            catch (Exception ex) { MessageBox.Show(this, "移动失败：\r\n" + ex.Message, "操作失败", MessageBoxButtons.OK, MessageBoxIcon.Error); }
        }

        private void CopySelectedFiles()
        {
            List<Entry> selected = GetSelectedEntries();
            if (selected.Count == 0 || selected.Exists(x => x.IsDirectory))
            {
                MessageBox.Show(this, "请选择一个或多个文件；批量复制暂不支持文件夹。", "选择文件",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            string destinationFolder = PromptForText("复制文件",
                "目标文件夹相对路径（留空表示工作区根目录）：", _currentRelative);
            if (destinationFolder == null) return;
            destinationFolder = String.IsNullOrWhiteSpace(destinationFolder) ? String.Empty : destinationFolder.Trim();

            List<string> sources = new List<string>();
            List<string> targets = new List<string>();
            StringBuilder preview = new StringBuilder();
            try
            {
                string destinationDirectory = String.IsNullOrWhiteSpace(destinationFolder)
                    ? _root : _policy.Resolve(destinationFolder);
                if (!Directory.Exists(destinationDirectory))
                    throw new DirectoryNotFoundException("目标文件夹不存在。");
                _policy.RejectReparsePoints(destinationDirectory);

                HashSet<string> targetNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (Entry entry in selected)
                {
                    string source = _policy.Resolve(entry.RelativePath);
                    _policy.RejectReparsePoints(source);
                    if (!File.Exists(source))
                        throw new FileNotFoundException("源文件已不存在：" + entry.RelativePath);

                    string targetRelative = CombineRelative(destinationFolder, entry.Name);
                    string target = _policy.Resolve(targetRelative);
                    _policy.RejectReparsePoints(target);
                    if (!targetNames.Add(target))
                        throw new IOException("所选文件包含重复目标名称：" + entry.Name);
                    if (File.Exists(target) || Directory.Exists(target))
                        throw new IOException("目标已存在，未复制任何文件：" + targetRelative);

                    sources.Add(source);
                    targets.Add(target);
                    preview.AppendLine(entry.RelativePath + "  →  " + targetRelative);
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "复制预检查失败，未复制任何文件：\r\n" + ex.Message,
                    "操作取消", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            if (MessageBox.Show(this, "即将复制以下 " + selected.Count + " 个文件：\r\n\r\n" +
                preview + "\r\n不会覆盖已有文件。继续？", "批量复制预览",
                MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;

            List<string> completed = new List<string>();
            string activeTemporary = null;
            try
            {
                for (int i = 0; i < sources.Count; i++)
                {
                    _policy.RejectReparsePoints(sources[i]);
                    _policy.RejectReparsePoints(targets[i]);
                    if (!File.Exists(sources[i]))
                        throw new FileNotFoundException("源文件在复制前已不存在：" + selected[i].RelativePath);
                    if (File.Exists(targets[i]) || Directory.Exists(targets[i]))
                        throw new IOException("目标在复制过程中已被创建：" + selected[i].RelativePath);

                    string targetDirectory = Path.GetDirectoryName(targets[i]);
                    _policy.RejectReparsePoints(targetDirectory);
                    activeTemporary = _policy.Resolve(
                        CombineRelative(destinationFolder, ".localharness-copy-" +
                            Guid.NewGuid().ToString("N") + ".tmp"));
                    _policy.RejectReparsePoints(activeTemporary);
                    File.Copy(sources[i], activeTemporary, false);
                    _policy.RejectReparsePoints(targets[i]);
                    if (File.Exists(targets[i]) || Directory.Exists(targets[i]))
                        throw new IOException("目标在复制过程中已被创建：" + selected[i].RelativePath);
                    File.Move(activeTemporary, targets[i]);
                    activeTemporary = null;
                    completed.Add(targets[i]);
                }

                ShowDirectory(_currentRelative);
                _status.Text = "已复制 " + completed.Count + " 个文件。";
            }
            catch (Exception ex)
            {
                string cleanupWarning = String.Empty;
                if (!String.IsNullOrEmpty(activeTemporary))
                {
                    try
                    {
                        _policy.RejectReparsePoints(activeTemporary);
                        if (File.Exists(activeTemporary)) File.Delete(activeTemporary);
                    }
                    catch (Exception cleanupError)
                    {
                        cleanupWarning = "\r\n临时文件清理失败，请检查：" + activeTemporary +
                            "\r\n清理原因：" + cleanupError.Message;
                    }
                }
                ShowDirectory(_currentRelative);
                string partial = completed.Count == 0
                    ? "尚未完成任何文件复制。"
                    : "已成功复制 " + completed.Count + " 个文件；这些文件保留在目标目录中：\r\n" +
                        String.Join("\r\n", completed.ToArray());
                MessageBox.Show(this, "批量复制中断。\r\n" + partial + cleanupWarning + "\r\n\r\n原因：" + ex.Message,
                    "部分完成", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private void DeleteSelectedFiles()
        {
            List<Entry> selected = GetSelectedEntries();
            if (selected.Count == 0 || selected.Exists(x => x.IsDirectory))
            {
                MessageBox.Show(this, "请选择一个或多个文件；为避免误删，批量删除不包含文件夹。", "选择文件", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            List<string> paths = new List<string>();
            StringBuilder preview = new StringBuilder();
            try
            {
                foreach (Entry entry in selected)
                {
                    string path = _policy.Resolve(entry.RelativePath);
                    _policy.RejectReparsePoints(path);
                    if (!File.Exists(path)) throw new FileNotFoundException("文件已不存在：" + entry.RelativePath);
                    paths.Add(path);
                    preview.AppendLine("• " + entry.RelativePath);
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "预检查失败，未删除任何文件：\r\n" + ex.Message, "操作取消",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            if (MessageBox.Show(this, "以下 " + selected.Count + " 个文件将被移动到 Windows 回收站（不是永久删除）：\r\n\r\n" +
                preview + "\r\n确认继续？", "批量删除预览", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
            int deleted = 0;
            try
            {
                foreach (string path in paths)
                {
                    FileSystem.DeleteFile(path, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin);
                    deleted++;
                }
                ShowDirectory(_currentRelative);
                _status.Text = "已将 " + deleted + " 个文件移入回收站。";
            }
            catch (Exception ex)
            {
                ShowDirectory(_currentRelative);
                MessageBox.Show(this, "批量删除中断。已移入回收站：" + deleted + " 个文件。\r\n" + ex.Message,
                    "部分完成", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private List<Entry> GetSelectedEntries()
        {
            List<Entry> result = new List<Entry>();
            foreach (ListViewItem item in _items.SelectedItems)
            {
                Entry entry = item.Tag as Entry;
                if (entry != null && entry.Name != "..") result.Add(entry);
            }
            return result;
        }

        private static void ValidateLeafName(string name)
        {
            if (String.IsNullOrWhiteSpace(name) || name == "." || name == ".." ||
                name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
                name.IndexOf('/') >= 0 || name.IndexOf('\\') >= 0 ||
                name.EndsWith(".", StringComparison.Ordinal) || name.EndsWith(" ", StringComparison.Ordinal))
                throw new InvalidOperationException("名称无效；请使用单个文件名或文件夹名。");
        }

        private static string CombineRelative(string parent, string leaf)
        {
            return String.IsNullOrEmpty(parent) ? leaf : parent.TrimEnd('/') + "/" + leaf;
        }

        private static string PromptForText(string title, string prompt, string initial)
        {
            using (Form dialog = new Form())
            {
                dialog.Text = title;
                dialog.Width = 520;
                dialog.Height = 150;
                dialog.StartPosition = FormStartPosition.CenterParent;
                dialog.FormBorderStyle = FormBorderStyle.FixedDialog;
                dialog.MinimizeBox = false;
                dialog.MaximizeBox = false;
                Label label = new Label { Text = prompt, Dock = DockStyle.Top, Height = 28, Padding = new Padding(8, 7, 0, 0) };
                TextBox input = new TextBox { Text = initial ?? String.Empty, Dock = DockStyle.Top, Margin = new Padding(8) };
                FlowLayoutPanel buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 42, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(6) };
                Button ok = new Button { Text = "确定", DialogResult = DialogResult.OK, Width = 80 };
                Button cancel = new Button { Text = "取消", DialogResult = DialogResult.Cancel, Width = 80 };
                buttons.Controls.Add(ok);
                buttons.Controls.Add(cancel);
                dialog.Controls.Add(input);
                dialog.Controls.Add(label);
                dialog.Controls.Add(buttons);
                dialog.AcceptButton = ok;
                dialog.CancelButton = cancel;
                return dialog.ShowDialog() == DialogResult.OK ? input.Text.Trim() : null;
            }
        }

        private bool MatchesExtensionFilter(string name)
        {
            string filter = _extensionFilter.SelectedItem as string;
            return String.IsNullOrEmpty(filter) || filter == "全部类型" ||
                String.Equals(Path.GetExtension(name), filter, StringComparison.OrdinalIgnoreCase);
        }

        private void HighlightPreview(Entry entry)
        {
            string extension = Path.GetExtension(entry.Name);
            string text = _preview.Text;
            if (text.Length > 200000) return;
            _preview.SuspendLayout();
            try
            {
                _preview.SelectAll();
                _preview.SelectionColor = _preview.ForeColor;
                if (extension == ".cs" || extension == ".js" || extension == ".ts" || extension == ".ps1")
                {
                    Colorize(@"\b(abstract|as|async|await|bool|break|case|catch|class|const|continue|default|delegate|do|else|enum|event|false|finally|for|foreach|if|in|interface|internal|is|lock|namespace|new|null|object|out|override|private|protected|public|readonly|return|sealed|static|string|struct|switch|this|throw|true|try|using|var|void|while)\b", Color.Blue);
                }
                if (extension == ".json" || extension == ".cs" || extension == ".js" || extension == ".ts" || extension == ".ps1")
                    Colorize("\"([^\"\\\\]|\\\\.)*\"|'([^'\\\\]|\\\\.)*'", Color.Brown);
                if (extension == ".cs" || extension == ".js" || extension == ".ts" || extension == ".ps1")
                    Colorize(@"//[^\r\n]*|/\*[\s\S]*?\*/", Color.Green);
                if (extension == ".xml" || extension == ".xaml" || extension == ".html")
                    Colorize(@"</?[A-Za-z_:][A-Za-z0-9_.:-]*|[A-Za-z_:][A-Za-z0-9_.:-]*(?=\s*=)", Color.DarkCyan);
                _preview.Select(0, 0);
            }
            finally { _preview.ResumeLayout(); }
        }

        private void Colorize(string pattern, Color color)
        {
            foreach (Match match in Regex.Matches(_preview.Text, pattern))
            {
                _preview.Select(match.Index, match.Length);
                _preview.SelectionColor = color;
            }
        }

        private void NavigateUp()
        {
            if (String.IsNullOrEmpty(_currentRelative)) return;
            int slash = _currentRelative.LastIndexOf('/');
            ShowDirectory(slash < 0 ? String.Empty : _currentRelative.Substring(0, slash));
        }

        private void ShowDirectory(string relative)
        {
            try
            {
                string full = String.IsNullOrEmpty(relative) ? _root : _policy.Resolve(relative);
                if (!String.Equals(full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                _root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar), StringComparison.OrdinalIgnoreCase))
                _policy.RejectReparsePoints(full);
                if (!Directory.Exists(full)) throw new DirectoryNotFoundException(full);
                _currentRelative = relative ?? String.Empty;
                _location.Text = String.IsNullOrEmpty(_currentRelative) ? _root :
                    Path.Combine(_root, _currentRelative.Replace('/', Path.DirectorySeparatorChar));
                _items.BeginUpdate();
                try
                {
                    _items.Items.Clear();
                    if (!String.IsNullOrEmpty(_currentRelative))
                        AddEntry(new Entry { Name = "..", IsDirectory = true, RelativePath = Parent(_currentRelative) });

                    foreach (string directory in Directory.GetDirectories(full))
                    {
                        DirectoryInfo info = new DirectoryInfo(directory);
                        if (IsExcluded(info.Name) || IsReparsePoint(directory)) continue;
                        AddEntry(new Entry
                        {
                            Name = info.Name,
                            RelativePath = ToRelative(directory),
                            IsDirectory = true,
                            Modified = info.LastWriteTime
                        });
                    }

                    foreach (string file in Directory.GetFiles(full))
                    {
                        FileInfo info = new FileInfo(file);
                        if (IsExcluded(info.Name) || IsReparsePoint(file) || !MatchesExtensionFilter(info.Name)) continue;
                        AddEntry(new Entry
                        {
                            Name = info.Name,
                            RelativePath = ToRelative(file),
                            IsDirectory = false,
                            Length = info.Length,
                            Modified = info.LastWriteTime
                        });
                    }
                }
                finally { _items.EndUpdate(); }
                _preview.Text = "选择文本文件以预览内容。";
                _status.Text = "目录：" + (_items.Items.Count - (String.IsNullOrEmpty(_currentRelative) ? 0 : 1)) + " 项";
            }
            catch (Exception ex)
            {
                _status.Text = "读取目录失败：" + ex.Message;
            }
        }

        private void SearchWorkspace()
        {
            string query = (_search.Text ?? String.Empty).Trim();
            if (query.Length == 0) { ShowDirectory(_currentRelative); return; }

            List<Entry> found = new List<Entry>();
            Stack<string> pending = new Stack<string>();
            pending.Push(_root);
            int visited = 0;
            int inspectedFiles = 0;
            long contentBytes = 0;
            bool capped = false;
            _items.BeginUpdate();
            try
            {
                _items.Items.Clear();
                while (pending.Count > 0 && found.Count < MaxSearchResults && visited < MaxSearchDirectories &&
                    inspectedFiles < MaxSearchFiles && contentBytes < MaxSearchContentBytes)
                {
                    string directory = pending.Pop();
                    visited++;
                    try
                    {
                        foreach (string child in Directory.GetDirectories(directory))
                        {
                            DirectoryInfo info = new DirectoryInfo(child);
                            if (IsExcluded(info.Name) || IsReparsePoint(child)) continue;
                            pending.Push(child);
                        }

                        foreach (string file in Directory.GetFiles(directory))
                        {
                            inspectedFiles++;
                            FileInfo info = new FileInfo(file);
                            if (IsExcluded(info.Name) || IsReparsePoint(file)) continue;
                            bool extensionMatches = MatchesExtensionFilter(info.Name);
                            bool match = extensionMatches && info.Name.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0;
                            int matchLine = 0;
                            string matchText = String.Empty;
                            if (extensionMatches && !match && IsTextFile(info.Extension) && info.Length <= 512 * 1024 &&
                                contentBytes + info.Length <= MaxSearchContentBytes)
                            {
                                contentBytes += info.Length;
                                try
                                {
                                    string content;
                                    using (StreamReader reader = new StreamReader(file, Encoding.UTF8, true))
                                        content = reader.ReadToEnd();
                                    int matchIndex = content.IndexOf(query, StringComparison.OrdinalIgnoreCase);
                                    match = matchIndex >= 0;
                                    if (match)
                                    {
                                        int lineStart = content.LastIndexOf('\n', Math.Max(0, matchIndex - 1));
                                        lineStart = lineStart < 0 ? 0 : lineStart + 1;
                                        int lineEnd = content.IndexOf('\n', matchIndex);
                                        if (lineEnd < 0) lineEnd = content.Length;
                                        matchLine = 1;
                                        for (int position = 0; position < matchIndex; position++)
                                            if (content[position] == '\n') matchLine++;
                                        matchText = content.Substring(lineStart, lineEnd - lineStart).TrimEnd('\r');
                                        if (matchText.Length > 180) matchText = matchText.Substring(0, 177) + "...";
                                    }
                                }
                                catch { }
                            }
                            if (match)
                                found.Add(new Entry
                                {
                                    Name = info.Name,
                                    RelativePath = ToRelative(file),
                                    IsDirectory = false,
                                    Length = info.Length,
                                    Modified = info.LastWriteTime,
                                    MatchLine = matchLine,
                                    MatchText = matchText
                                });
                            if (found.Count >= MaxSearchResults) break;
                        }
                    }
                    catch (UnauthorizedAccessException) { }
                    catch (IOException) { }
                }
                capped = pending.Count > 0 || visited >= MaxSearchDirectories || found.Count >= MaxSearchResults ||
                    inspectedFiles >= MaxSearchFiles || contentBytes >= MaxSearchContentBytes;
                foreach (Entry entry in found) AddEntry(entry);
            }
            finally { _items.EndUpdate(); }
            _currentRelative = String.Empty;
            _location.Text = "搜索：" + query;
            _preview.Text = "搜索结果 " + found.Count + " 项。选择文件查看预览。";
            _status.Text = "已检查 " + visited + " 个目录、" + inspectedFiles + " 个文件；结果 " + found.Count +
                (capped ? "（达到安全搜索上限，结果可能不完整）" : "（搜索完成）");
        }

        private void AddEntry(Entry entry)
        {
            ListViewItem item = new ListViewItem(entry.Name);
            item.SubItems.Add(entry.IsDirectory ? "文件夹" : Path.GetExtension(entry.Name));
            item.SubItems.Add(entry.IsDirectory ? String.Empty : FormatSize(entry.Length));
            item.SubItems.Add(entry.Modified == DateTime.MinValue ? String.Empty : entry.Modified.ToString("yyyy-MM-dd HH:mm:ss"));
            item.SubItems.Add(entry.MatchLine > 0 ? entry.MatchLine.ToString() : String.Empty);
            item.SubItems.Add(entry.MatchText ?? String.Empty);
            item.Tag = entry;
            _items.Items.Add(item);
        }

        private void Items_SelectedIndexChanged(object sender, EventArgs e)
        {
            if (_items.SelectedItems.Count == 0) return;
            Entry entry = _items.SelectedItems[0].Tag as Entry;
            if (entry == null || entry.IsDirectory) return;
            PreviewFile(entry);
        }

        private void Items_DoubleClick(object sender, EventArgs e)
        {
            if (_items.SelectedItems.Count == 0) return;
            Entry entry = _items.SelectedItems[0].Tag as Entry;
            if (entry == null) return;
            if (entry.IsDirectory)
                ShowDirectory(entry.Name == ".." ? entry.RelativePath : entry.RelativePath);
            else
                PreviewFile(entry);
        }

        private void PreviewFile(Entry entry)
        {
            try
            {
                if (!IsTextFile(Path.GetExtension(entry.Name)))
                {
                    _preview.Text = "该文件类型不在文本预览白名单中。\r\n文件：" + entry.RelativePath;
                    return;
                }
                string path = _policy.Resolve(entry.RelativePath);
                _policy.RejectReparsePoints(path);
                FileInfo info = new FileInfo(path);
                if (info.Length > MaxPreviewBytes)
                {
                    _preview.Text = "文件超过 1 MB 预览上限。\r\n文件：" + entry.RelativePath;
                    return;
                }
                string encodingName;
                using (StreamReader reader = new StreamReader(path, Encoding.UTF8, true))
                {
                    _preview.Text = reader.ReadToEnd();
                    encodingName = reader.CurrentEncoding.WebName;
                }
                HighlightPreview(entry);
                if (entry.MatchLine > 0)
                {
                    int matchIndex = _preview.GetFirstCharIndexFromLine(entry.MatchLine - 1);
                    if (matchIndex >= 0)
                    {
                        _preview.Select(matchIndex, 0);
                        _preview.ScrollToCaret();
                    }
                }
                _status.Text = "预览：" + entry.RelativePath + "（只读；编码 " + encodingName + "；" +
                    _preview.Lines.Length + " 行" + (entry.MatchLine > 0 ? "；匹配第 " + entry.MatchLine + " 行" : String.Empty) + "）";
            }
            catch (Exception ex) { _preview.Text = "读取文件失败：" + ex.Message; }
        }

        private string ToRelative(string fullPath)
        {
            string full = Path.GetFullPath(fullPath);
            string prefix = _root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) +
                Path.DirectorySeparatorChar;
            if (!full.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("PATH_OUTSIDE_WORKSPACE");
            return full.Substring(prefix.Length).Replace(Path.DirectorySeparatorChar, '/');
        }

        private static string Parent(string relative)
        {
            int slash = relative.LastIndexOf('/');
            return slash < 0 ? String.Empty : relative.Substring(0, slash);
        }

        private static bool IsExcluded(string name)
        {
            return String.Equals(name, ".git", StringComparison.OrdinalIgnoreCase) ||
                String.Equals(name, ".localharness-backups", StringComparison.OrdinalIgnoreCase) ||
                String.Equals(name, "node_modules", StringComparison.OrdinalIgnoreCase) ||
                String.Equals(name, "bin", StringComparison.OrdinalIgnoreCase) ||
                String.Equals(name, "obj", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsReparsePoint(string path)
        {
            try { return (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0; }
            catch { return true; }
        }

        private static bool IsTextFile(string extension)
        {
            string[] allowed = { ".txt", ".md", ".cs", ".csproj", ".sln", ".config", ".json", ".xml",
                ".yml", ".yaml", ".props", ".targets", ".resx", ".xaml", ".sql", ".css", ".html",
                ".js", ".ts", ".py", ".ps1", ".bat", ".cmd", ".ini", ".log", ".gitignore" };
            foreach (string item in allowed)
                if (String.Equals(item, extension, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        private static string FormatSize(long bytes)
        {
            if (bytes < 1024) return bytes + " B";
            if (bytes < 1024 * 1024) return (bytes / 1024.0).ToString("0.0") + " KB";
            return (bytes / (1024.0 * 1024.0)).ToString("0.0") + " MB";
        }
    }
}