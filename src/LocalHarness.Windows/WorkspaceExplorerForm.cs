using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Text;
using System.Windows.Forms;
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
        }

        private readonly string _root;
        private readonly WorkspacePathPolicy _policy;
        private readonly TextBox _location;
        private readonly TextBox _search;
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
            toolbar.Height = 42;
            toolbar.Padding = new Padding(6);
            toolbar.WrapContents = false;

            Button up = new Button { Text = "上一级", Width = 76, Height = 28 };
            up.Click += delegate { NavigateUp(); };
            Button refresh = new Button { Text = "刷新", Width = 66, Height = 28 };
            refresh.Click += delegate { ShowDirectory(_currentRelative); };
            _location = new TextBox { ReadOnly = true, Width = 340, Height = 26 };
            _search = new TextBox { Width = 210, Height = 26 };
            Button search = new Button { Text = "搜索工作区", Width = 100, Height = 28 };
            search.Click += delegate { SearchWorkspace(); };
            Button clear = new Button { Text = "清除搜索", Width = 82, Height = 28 };
            clear.Click += delegate { _search.Clear(); ShowDirectory(_currentRelative); };
            toolbar.Controls.Add(up);
            toolbar.Controls.Add(refresh);
            toolbar.Controls.Add(_location);
            toolbar.Controls.Add(_search);
            toolbar.Controls.Add(search);
            toolbar.Controls.Add(clear);

            _items = new ListView();
            _items.Dock = DockStyle.Fill;
            _items.View = View.Details;
            _items.FullRowSelect = true;
            _items.HideSelection = false;
            _items.MultiSelect = false;
            _items.Columns.Add("名称", 300);
            _items.Columns.Add("类型", 90);
            _items.Columns.Add("大小", 100, HorizontalAlignment.Right);
            _items.Columns.Add("修改时间", 150);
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
            ShowDirectory(String.Empty);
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
                        if (IsExcluded(info.Name) || IsReparsePoint(file)) continue;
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
                            bool match = info.Name.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0;
                            if (!match && IsTextFile(info.Extension) && info.Length <= 512 * 1024 &&
                                contentBytes + info.Length <= MaxSearchContentBytes)
                            {
                                contentBytes += info.Length;
                                try
                                {
                                    using (StreamReader reader = new StreamReader(file, Encoding.UTF8, true))
                                        match = reader.ReadToEnd().IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0;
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
                                    Modified = info.LastWriteTime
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
                using (StreamReader reader = new StreamReader(path, Encoding.UTF8, true))
                    _preview.Text = reader.ReadToEnd();
                _status.Text = "预览：" + entry.RelativePath + "（只读）";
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