using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Security.Cryptography;
using System.Windows.Forms;
using LocalHarness.Tools;

namespace LocalHarness.Windows
{
    public sealed class WorkspaceBackupForm : Form
    {
        private sealed class BackupEntry
        {
            public string BackupRelativePath;
            public string OriginalRelativePath;
            public string Batch;
            public long Length;
            public DateTime Modified;
        }

        private readonly string _root;
        private readonly WorkspacePathPolicy _policy;
        private readonly ListView _items;
        private readonly Label _status;
        private readonly Button _restore;

        public WorkspaceBackupForm(string workspaceRoot)
        {
            _root = Path.GetFullPath(workspaceRoot);
            _policy = new WorkspacePathPolicy(_root);
            Text = "文件备份与恢复";
            Width = 900;
            Height = 620;
            MinimumSize = new Size(680, 420);
            StartPosition = FormStartPosition.CenterParent;

            _items = new ListView
            {
                Dock = DockStyle.Fill,
                View = View.Details,
                FullRowSelect = true,
                HideSelection = false,
                MultiSelect = false
            };
            _items.Columns.Add("备份批次", 190);
            _items.Columns.Add("原文件路径", 390);
            _items.Columns.Add("大小", 90, HorizontalAlignment.Right);
            _items.Columns.Add("备份时间", 150);
            _items.SelectedIndexChanged += delegate { _restore.Enabled = _items.SelectedItems.Count == 1; };

            FlowLayoutPanel toolbar = new FlowLayoutPanel
            {
                Dock = DockStyle.Top,
                Height = 42,
                Padding = new Padding(6),
                WrapContents = false
            };
            Button refresh = new Button { Text = "刷新", Width = 72, Height = 28 };
            refresh.Click += delegate { RefreshBackups(); };
            _restore = new Button { Text = "恢复所选备份", Width = 120, Height = 28, Enabled = false };
            _restore.Click += delegate { RestoreSelected(); };
            toolbar.Controls.Add(refresh);
            toolbar.Controls.Add(_restore);

            _status = new Label { Dock = DockStyle.Bottom, Height = 28, Padding = new Padding(8, 6, 0, 0) };
            Controls.Add(_items);
            Controls.Add(_status);
            Controls.Add(toolbar);
            RefreshBackups();
        }

        private void RefreshBackups()
        {
            _items.Items.Clear();
            string backupRoot = Path.Combine(_root, ".localharness-backups");
            if (!Directory.Exists(backupRoot))
            {
                _status.Text = "尚无备份。";
                _restore.Enabled = false;
                return;
            }

            try
            {
                _policy.RejectReparsePoints(backupRoot);
                Stack<string> pending = new Stack<string>();
                pending.Push(backupRoot);
                int scanned = 0;
                int added = 0;
                while (pending.Count > 0 && scanned < 10000 && added < 5000)
                {
                    string directory = pending.Pop();
                    _policy.RejectReparsePoints(directory);
                    scanned++;
                    foreach (string child in Directory.GetDirectories(directory))
                    {
                        if (IsReparsePoint(child)) continue;
                        pending.Push(child);
                    }
                    foreach (string file in Directory.GetFiles(directory))
                    {
                        if (added >= 5000 || IsReparsePoint(file)) continue;
                        string relativeToBackup = file.Substring(backupRoot.TrimEnd(Path.DirectorySeparatorChar) .Length + 1)
                            .Replace(Path.DirectorySeparatorChar, '/');
                        int slash = relativeToBackup.IndexOf('/');
                        if (slash <= 0 || slash == relativeToBackup.Length - 1) continue;
                        string original = relativeToBackup.Substring(slash + 1);
                        if (!IsAllowedRestorePath(original)) continue;
                        try { _policy.Resolve(original); }
                        catch { continue; }

                        FileInfo info = new FileInfo(file);
                        BackupEntry entry = new BackupEntry
                        {
                            BackupRelativePath = ".localharness-backups/" + relativeToBackup,
                            OriginalRelativePath = original,
                            Batch = relativeToBackup.Substring(0, slash),
                            Length = info.Length,
                            Modified = info.LastWriteTime
                        };
                        ListViewItem item = new ListViewItem(entry.Batch);
                        item.SubItems.Add(entry.OriginalRelativePath);
                        item.SubItems.Add(FormatSize(entry.Length));
                        item.SubItems.Add(entry.Modified.ToString("yyyy-MM-dd HH:mm:ss"));
                        item.Tag = entry;
                        _items.Items.Add(item);
                        added++;
                    }
                }
                _status.Text = "找到 " + added + " 个可恢复备份。" +
                    (pending.Count > 0 ? " 已达到扫描上限，列表可能不完整。" : String.Empty);
            }
            catch (Exception ex)
            {
                _status.Text = "读取备份失败：" + ex.Message;
            }
            _restore.Enabled = false;
        }

        private void RestoreSelected()
        {
            if (_items.SelectedItems.Count != 1) return;
            BackupEntry entry = _items.SelectedItems[0].Tag as BackupEntry;
            if (entry == null) return;

            string backup;
            string target;
            try
            {
                backup = _policy.Resolve(entry.BackupRelativePath);
                target = _policy.Resolve(entry.OriginalRelativePath);
                _policy.RejectReparsePoints(backup);
                _policy.RejectReparsePoints(target);
                if (!File.Exists(backup)) throw new FileNotFoundException("备份文件不存在。");
                if (new FileInfo(backup).Length > 2 * 1024 * 1024)
                    throw new InvalidOperationException("备份文件超过 2 MB 恢复上限。");
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "无法恢复此备份：\r\n" + ex.Message, "恢复失败",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            bool targetExists = File.Exists(target);
            string prompt = "将备份恢复到：\r\n" + entry.OriginalRelativePath +
                (targetExists
                    ? "\r\n\r\n当前文件将先备份到 .localharness-backups，然后被恢复内容替换。"
                    : "\r\n\r\n目标文件当前不存在，将创建该文件。") +
                "\r\n\r\n继续恢复？";
            if (MessageBox.Show(this, prompt, "确认恢复", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes)
                return;

            string temp = null;
            try
            {
                string directory = Path.GetDirectoryName(target);
                _policy.RejectReparsePoints(directory);
                Directory.CreateDirectory(directory);
                _policy.RejectReparsePoints(directory);
                _policy.RejectReparsePoints(target);
                if (File.Exists(target) != targetExists)
                    throw new IOException("目标文件状态已变化，请刷新后重试。");

                if (File.Exists(target))
                {
                    string restoreBatch = ".localharness-backups/restore_" +
                        DateTime.Now.ToString("yyyyMMdd_HHmmss_fff") + "_" + Guid.NewGuid().ToString("N");
                    string currentBackupRelative = restoreBatch + "/" + entry.OriginalRelativePath;
                    string currentBackup = _policy.Resolve(currentBackupRelative);
                    string currentBackupDirectory = Path.GetDirectoryName(currentBackup);
                    _policy.RejectReparsePoints(currentBackupDirectory);
                    Directory.CreateDirectory(currentBackupDirectory);
                    _policy.RejectReparsePoints(currentBackupDirectory);
                    _policy.RejectReparsePoints(currentBackup);
                    File.Copy(target, currentBackup, false);
                    if (!String.Equals(ComputeSha256(target), ComputeSha256(currentBackup), StringComparison.OrdinalIgnoreCase))
                        throw new IOException("恢复前备份校验失败，已停止覆盖目标文件。");
                }

                temp = Path.Combine(directory, ".lh-restore-" + Guid.NewGuid().ToString("N") + ".tmp");
                string backupHash = ComputeSha256(backup);
                File.Copy(backup, temp, false);
                if (new FileInfo(temp).Length != entry.Length ||
                    !String.Equals(ComputeSha256(temp), backupHash, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("临时恢复文件校验失败，已停止覆盖目标文件。");
                _policy.RejectReparsePoints(target);
                if (File.Exists(target)) File.Replace(temp, target, null);
                else File.Move(temp, target);
                temp = null;

                MessageBox.Show(this, "备份已恢复：" + entry.OriginalRelativePath, "恢复完成",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                RefreshBackups();
            }
            catch (Exception ex)
            {
                _status.Text = "恢复失败：" + ex.Message;
                MessageBox.Show(this, "恢复未完成：\r\n" + ex.Message, "恢复失败",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                try { if (temp != null && File.Exists(temp)) File.Delete(temp); } catch { }
            }
        }

        private static string ComputeSha256(string path)
        {
            using (SHA256 sha = SHA256.Create())
            using (FileStream stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                byte[] hash = sha.ComputeHash(stream);
                return BitConverter.ToString(hash).Replace("-", String.Empty);
            }
        }

        private static bool IsAllowedRestorePath(string relative)
        {
            string first = relative.Split('/')[0];
            if (String.Equals(first, ".git", StringComparison.OrdinalIgnoreCase) ||
                String.Equals(first, ".localharness-backups", StringComparison.OrdinalIgnoreCase))
                return false;
            string extension = Path.GetExtension(relative);
            string[] allowed = { ".cs", ".csproj", ".sln", ".config", ".json", ".xml", ".md", ".txt",
                ".yml", ".yaml", ".props", ".targets", ".resx", ".xaml", ".sql", ".css", ".html" };
            foreach (string item in allowed)
                if (String.Equals(item, extension, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        private static bool IsReparsePoint(string path)
        {
            try { return (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0; }
            catch { return true; }
        }

        private static string FormatSize(long bytes)
        {
            if (bytes < 1024) return bytes + " B";
            if (bytes < 1024 * 1024) return (bytes / 1024.0).ToString("0.0") + " KB";
            return (bytes / (1024.0 * 1024.0)).ToString("0.0") + " MB";
        }
    }
}
