using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace LocalHarness.Windows
{
    public sealed class GitIntegrationForm : Form
    {
        private readonly string _workspace;
        private readonly Label _repositoryLabel;
        private readonly ListView _changedFiles;
        private readonly RichTextBox _diff;
        private readonly TextBox _history;
        private readonly TextBox _branches;
        private readonly Label _status;
        private bool _repositoryReady;

        public GitIntegrationForm(string workspaceRoot)
        {
            _workspace = Path.GetFullPath(workspaceRoot);
            Text = "Git 集成（只读）";
            Width = 1120;
            Height = 780;
            MinimumSize = new Size(850, 560);
            StartPosition = FormStartPosition.CenterParent;

            FlowLayoutPanel toolbar = new FlowLayoutPanel();
            toolbar.Dock = DockStyle.Top;
            toolbar.Height = 42;
            toolbar.Padding = new Padding(6);
            _repositoryLabel = new Label { AutoSize = true, Text = "正在检查 Git 仓库……", Margin = new Padding(8, 7, 8, 0) };
            Button refresh = new Button { Text = "刷新", Width = 72, Height = 28 };
            refresh.Click += delegate { RefreshRepository(); };
            toolbar.Controls.Add(_repositoryLabel);
            toolbar.Controls.Add(refresh);

            TabControl tabs = new TabControl { Dock = DockStyle.Fill };
            TabPage statusPage = new TabPage("工作区状态与 Diff");
            TabPage historyPage = new TabPage("提交历史");
            TabPage branchesPage = new TabPage("分支");

            _changedFiles = new ListView();
            _changedFiles.Dock = DockStyle.Fill;
            _changedFiles.View = View.Details;
            _changedFiles.FullRowSelect = true;
            _changedFiles.HideSelection = false;
            _changedFiles.MultiSelect = false;
            _changedFiles.Columns.Add("状态", 70);
            _changedFiles.Columns.Add("文件路径", 620);
            _changedFiles.SelectedIndexChanged += ChangedFiles_SelectedIndexChanged;

            _diff = new RichTextBox();
            _diff.Dock = DockStyle.Fill;
            _diff.ReadOnly = true;
            _diff.WordWrap = false;
            _diff.Font = new Font("Consolas", 9F);
            _diff.ScrollBars = RichTextBoxScrollBars.Both;
            _diff.Text = "选择已修改文件以查看 Git Diff。";

            SplitContainer split = new SplitContainer { Dock = DockStyle.Fill, Orientation = Orientation.Horizontal };
            split.Panel1.Controls.Add(_changedFiles);
            split.Panel2.Controls.Add(_diff);
            statusPage.Controls.Add(split);

            _history = CreateReadOnlyTextBox();
            historyPage.Controls.Add(_history);
            _branches = CreateReadOnlyTextBox();
            branchesPage.Controls.Add(_branches);
            tabs.TabPages.Add(statusPage);
            tabs.TabPages.Add(historyPage);
            tabs.TabPages.Add(branchesPage);

            _status = new Label { Dock = DockStyle.Bottom, Height = 26, Padding = new Padding(8, 5, 0, 0) };
            Controls.Add(tabs);
            Controls.Add(_status);
            Controls.Add(toolbar);
            Shown += delegate
            {
                try
                {
                    BeginInvoke(new Action(delegate
                    {
                        if (split.Height > 260)
                        {
                            int desired = split.Height * 2 / 5;
                            split.SplitterDistance = Math.Max(100, Math.Min(desired, split.Height - 120));
                            split.Panel1MinSize = 100;
                            split.Panel2MinSize = 120;
                            split.SplitterDistance = Math.Max(split.Panel1MinSize,
                                Math.Min(desired, split.Height - split.Panel2MinSize));
                        }
                    }));
                }
                catch { }
            };
            Load += delegate { RefreshRepository(); };
        }

        private static TextBox CreateReadOnlyTextBox()
        {
            return new TextBox
            {
                Dock = DockStyle.Fill,
                Multiline = true,
                ReadOnly = true,
                WordWrap = false,
                ScrollBars = ScrollBars.Both,
                Font = new Font("Consolas", 9F)
            };
        }

        private void RefreshRepository()
        {
            try
            {
                GitResult root = RunGit("rev-parse", "--show-toplevel");
                if (root.ExitCode != 0)
                {
                    _repositoryReady = false;
                    _repositoryLabel.Text = "当前工作区不是 Git 仓库，或未安装 Git";
                    _changedFiles.Items.Clear();
                    _diff.Text = root.Output + root.Error;
                    _status.Text = "Git 不可用；请确认 Git 已安装且工作区根目录就是仓库根目录。";
                    return;
                }

                string actualRoot = Path.GetFullPath(root.Output.Trim());
                string expectedRoot = _workspace.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                if (!String.Equals(actualRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                    expectedRoot, StringComparison.OrdinalIgnoreCase))
                {
                    _repositoryReady = false;
                    _repositoryLabel.Text = "仓库根目录与工作区不一致";
                    _changedFiles.Items.Clear();
                    _diff.Text = "为避免越出工作区，Git 功能要求 Git 仓库根目录与当前工作区完全一致。\r\n" +
                        "工作区：" + expectedRoot + "\r\n仓库根目录：" + actualRoot;
                    _status.Text = "未执行其他 Git 操作。";
                    return;
                }

                _repositoryReady = true;
                GitResult branch = RunGit("branch", "--show-current");
                _repositoryLabel.Text = "仓库：" + actualRoot + "    分支：" +
                    (branch.ExitCode == 0 ? branch.Output.Trim() : "(未知)");
                GitResult status = RunGit("status", "--porcelain=v1", "--untracked-files=all");
                if (status.ExitCode != 0) throw new InvalidOperationException(status.Output + status.Error);
                _changedFiles.Items.Clear();
                string[] lines = status.Output.Replace("\r\n", "\n").Split('\n');
                foreach (string line in lines)
                {
                    if (String.IsNullOrWhiteSpace(line)) continue;
                    string code = line.Length >= 2 ? line.Substring(0, 2) : line;
                    string file = line.Length > 3 ? line.Substring(3) : String.Empty;
                    ListViewItem item = new ListViewItem(code);
                    item.SubItems.Add(file);
                    item.Tag = file;
                    _changedFiles.Items.Add(item);
                }
                if (_changedFiles.Items.Count == 0)
                    _diff.Text = "工作区干净，没有未提交的文件变更。";
                _history.Text = RunGit("log", "-n", "30", "--date=short", "--pretty=format:%h%x09%ad%x09%s").Output;
                GitResult branches = RunGit("branch", "--list");
                _branches.Text = branches.ExitCode == 0 ? branches.Output : branches.Error;
                _status.Text = "Git 状态已刷新。检测到 " + _changedFiles.Items.Count + " 个变更条目。此版本仅执行只读 Git 查询。";
            }
            catch (Exception ex)
            {
                _repositoryReady = false;
                _status.Text = "Git 查询失败：" + ex.Message;
                _diff.Text = ex.ToString();
            }
        }

        private void ChangedFiles_SelectedIndexChanged(object sender, EventArgs e)
        {
            if (!_repositoryReady || _changedFiles.SelectedItems.Count == 0) return;
            string path = _changedFiles.SelectedItems[0].Tag as string;
            if (String.IsNullOrWhiteSpace(path)) return;
            try
            {
                string statusCode = _changedFiles.SelectedItems[0].Text;
                bool untracked = statusCode.IndexOf("?", StringComparison.Ordinal) >= 0;
                GitResult result = untracked
                    ? RunGit("diff", "--no-index", "--no-ext-diff", "--no-textconv", "--no-color", "--", "/dev/null", path)
                    : RunGit("diff", "HEAD", "--no-ext-diff", "--no-textconv", "--no-color", "--", path);
                bool expectedDiffExit = untracked && result.ExitCode == 1;
                if (result.ExitCode != 0 && !expectedDiffExit)
                    _diff.Text = result.Output + result.Error;
                else if (String.IsNullOrEmpty(result.Output))
                    _diff.Text = "该条目没有可显示的 Diff。\r\n路径：" + path;
                else
                    _diff.Text = result.Output;
                _status.Text = "Diff：" + path;
            }
            catch (Exception ex) { _diff.Text = "读取 Diff 失败：" + ex.Message; }
        }

        private sealed class GitResult
        {
            public int ExitCode;
            public string Output;
            public string Error;
        }

        private GitResult RunGit(params string[] arguments)
        {
            ProcessStartInfo start = new ProcessStartInfo();
            start.FileName = "git.exe";
            start.EnvironmentVariables["GIT_OPTIONAL_LOCKS"] = "0";
            start.WorkingDirectory = _workspace;
            start.UseShellExecute = false;
            start.CreateNoWindow = true;
            start.RedirectStandardOutput = true;
            start.RedirectStandardError = true;
            start.StandardOutputEncoding = Encoding.UTF8;
            start.StandardErrorEncoding = Encoding.UTF8;
            StringBuilder commandLine = new StringBuilder();
            commandLine.Append("--no-pager -c core.fsmonitor=false");
            foreach (string argument in arguments)
            {
                if (commandLine.Length > 0) commandLine.Append(' ');
                commandLine.Append(QuoteArgument(argument ?? String.Empty));
            }
            start.Arguments = commandLine.ToString();

            using (Process process = new Process())
            {
                process.StartInfo = start;
                if (!process.Start())
                    throw new InvalidOperationException("无法启动 git.exe。");
                Task<string> stdout = process.StandardOutput.ReadToEndAsync();
                Task<string> stderr = process.StandardError.ReadToEndAsync();
                if (!process.WaitForExit(15000))
                {
                    try { process.Kill(); } catch { }
                    throw new TimeoutException("Git 命令超过 15 秒，已终止。");
                }
                Task.WaitAll(new Task[] { stdout, stderr }, 3000);
                return new GitResult
                {
                    ExitCode = process.ExitCode,
                    Output = stdout.IsCompleted ? stdout.Result : String.Empty,
                    Error = stderr.IsCompleted ? stderr.Result : String.Empty
                };
            }
        }

        private static string QuoteArgument(string value)
        {
            if (value.Length > 0 && value.IndexOfAny(new[] { ' ', '\t', '\n', '\v', '"' }) < 0)
                return value;
            StringBuilder result = new StringBuilder("\"");
            int slashes = 0;
            foreach (char c in value)
            {
                if (c == '\\') { slashes++; continue; }
                if (c == '"')
                {
                    result.Append('\\', slashes * 2 + 1);
                    result.Append('"');
                    slashes = 0;
                    continue;
                }
                if (slashes > 0) { result.Append('\\', slashes); slashes = 0; }
                result.Append(c);
            }
            if (slashes > 0) result.Append('\\', slashes * 2);
            result.Append('"');
            return result.ToString();
        }
    }
}