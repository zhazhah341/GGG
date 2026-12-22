using System;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using Microsoft.Web.WebView2.WinForms;
using Microsoft.Web.WebView2.Core;
using Markdig;
using LocalHarness.Tools;
using LocalHarness.Browser;

namespace LocalHarness.Windows
{
    public sealed class MainForm : Form
    {
        private readonly TextBox _log;
        private readonly string _logDirectorySettingsFile;
        private string _logDirectory;
        private bool _fileLogErrorShown;
        private readonly RichTextBox _latestReply;
        private readonly WebView2 _replyBrowser;
        private bool _replyBrowserReady;
        private int _replyRenderVersion;
        private int _replyRecoveryVersion = -1;
        private string _latestReplyHtml;
        private readonly List<RenderedCodeBlock> _renderedCodeBlocks = new List<RenderedCodeBlock>();
        private readonly Label _status;
        private string _workspace;
        private readonly string _workspaceSettingsFile;
        private readonly Button _autoApprovalSettingsButton;
        private bool _autoApproveL0;
        private bool _autoApproveL1;
        private bool _autoApproveL2;
        private bool _autoApproveL3;
        private readonly Label _workspaceLabel;
        private readonly Button _edgeButton;
        private readonly Button _settingsButton;
        private readonly string _edgeProfileSettingsFile;
        private string _edgeProfileDirectory;
        private readonly Button _connectButton;
        private readonly Button _refreshButton;
        private readonly Button _disconnectButton;
        private readonly Button _selectConversationButton;
        private CdpPage _page;
        private string _selectedConversationUrl;
        private CancellationTokenSource _connectCts;
        private bool _closing;
        private const int MaxLogChars = 1000000;
        private const int PreviewChars = 1000000;
        private readonly TextBox _taskInput;
        private readonly Button _sendTaskButton;
        private readonly Button _cancelTaskButton;
        private CancellationTokenSource _taskCts;
        private readonly SplitContainer _mainSplit;
        private readonly Button _toggleLogButton;
        private readonly List<CommandHistoryEntry> _commandHistory = new List<CommandHistoryEntry>();

        private sealed class RenderedCodeBlock
        {
            public string Language;
            public string Content;
        }

        public MainForm()
        {
            Text = "Local Harness v" + typeof(MainForm).Assembly.GetName().Version.ToString(3);
            Width = 1100;
            Height = 760;
            MinimumSize = new System.Drawing.Size(820, 560);
            StartPosition = FormStartPosition.CenterScreen;
            string appDataDirectory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LocalHarness");
            Directory.CreateDirectory(appDataDirectory);
            _workspaceSettingsFile = Path.Combine(appDataDirectory, "workspace.path");
            _edgeProfileSettingsFile = Path.Combine(appDataDirectory, "edge-profile.path");
            _logDirectorySettingsFile = Path.Combine(appDataDirectory, "log-directory.path");
            _logDirectory = LoadLogDirectory(_logDirectorySettingsFile, appDataDirectory);
            _edgeProfileDirectory = LoadEdgeProfileDirectory(_edgeProfileSettingsFile, appDataDirectory);
            _workspace = LoadWorkspacePath(_workspaceSettingsFile);
            if (String.IsNullOrWhiteSpace(_workspace))
                _workspace = Path.Combine(appDataDirectory, "Workspace");
            _workspace = Path.GetFullPath(_workspace);
            Directory.CreateDirectory(_workspace);

            FlowLayoutPanel bar = new FlowLayoutPanel();
            bar.Dock = DockStyle.Top;
            bar.Height = 82;
            bar.Padding = new Padding(8, 7, 8, 4);
            bar.WrapContents = true;
            _workspaceLabel = new Label();
            _workspaceLabel.AutoSize = false;
            _workspaceLabel.AutoEllipsis = true;
            _workspaceLabel.Width = 360;
            _workspaceLabel.Height = 30;
            _workspaceLabel.TextAlign = System.Drawing.ContentAlignment.MiddleLeft;
            _workspaceLabel.Margin = new Padding(6, 7, 3, 3);
            _workspaceLabel.Text = "工作区：" + _workspace;
            bar.Controls.Add(_workspaceLabel);
            bar.Controls.Add(MakeButton("检查工作区", CheckWorkspace));
            bar.Controls.Add(MakeButton("打开工作区", OpenWorkspace));
            bar.Controls.Add(MakeButton("文件管理", OpenWorkspaceExplorer));
            bar.Controls.Add(MakeButton("Git 状态", OpenGitIntegration));
            _settingsButton = MakeButton("设置", OpenSettings);
            bar.Controls.Add(_settingsButton);
            bar.Controls.Add(MakeButton("一键启动 Edge", LaunchEdge));
            _edgeButton = MakeButton("检查 Edge 连接", CheckEdge);
            bar.Controls.Add(_edgeButton);
            bar.Controls.Add(MakeButton("清空日志", ClearLog));
            bar.Controls.Add(MakeButton("命令历史", OpenCommandHistory));
            bar.Controls.Add(MakeButton("任务模板", OpenTaskTemplates));
            _taskInput = new TextBox();
            _taskInput.Multiline = true;
            _taskInput.AcceptsReturn = true;
            _taskInput.ScrollBars = ScrollBars.Vertical;
            _taskInput.KeyDown += TaskInput_KeyDown;
            _taskInput.Dock = DockStyle.Fill;
            _taskInput.MaxLength = 50000;
            _autoApprovalSettingsButton = MakeButton("自动审批策略", OpenAutoApprovalSettings);
            ToolTip autoApproveTip = new ToolTip();
            autoApproveTip.SetToolTip(_autoApprovalSettingsButton,
                "配置本次程序会话的 L0/L1/L2/L3 自动审批级别；关闭程序后全部恢复关闭。");
            bar.Controls.Add(_autoApprovalSettingsButton);
            _sendTaskButton = MakeButton("发送任务并等待回复", SendTask);
            _sendTaskButton.Width = 175;
            _sendTaskButton.Enabled = false;
            _cancelTaskButton = MakeButton("取消当前任务", CancelTask);
            _cancelTaskButton.Enabled = false;
            _connectButton = MakeButton("连接 ChatGPT", ConnectChatGpt);
            bar.Controls.Add(_connectButton);
            _selectConversationButton = MakeButton("选择对话", SelectConversation);
            bar.Controls.Add(_selectConversationButton);
            _refreshButton = MakeButton("刷新页面信息", RefreshPage);
            _refreshButton.Enabled = false;
            bar.Controls.Add(_refreshButton);
            _disconnectButton = MakeButton("断开连接", DisconnectPage);
            _disconnectButton.Enabled = false;
            bar.Controls.Add(_disconnectButton);

            _status = new Label();
            _status.Dock = DockStyle.Top;
            _status.Height = 30;
            _status.Padding = new Padding(10, 7, 0, 0);
            _status.Text = "状态：就绪（尚未连接 Edge）";

            _log = new TextBox();
            _log.Dock = DockStyle.Fill;
            _log.Multiline = true;
            _log.ReadOnly = true;
            _log.ScrollBars = ScrollBars.Both;
            _log.WordWrap = false;
            _log.MaxLength = 1000000;
            _log.Font = new System.Drawing.Font("Consolas", 9F);

            Panel bottom = new Panel();
            bottom.Dock = DockStyle.Bottom;
            bottom.Height = 126;
            bottom.Padding = new Padding(8);
            Label taskLabel = new Label();
            taskLabel.Text = "任务内容（点击发送后才会提交）：";
            taskLabel.Dock = DockStyle.Top;
            taskLabel.Height = 22;
            FlowLayoutPanel taskActions = new FlowLayoutPanel();
            taskActions.Dock = DockStyle.Right;
            taskActions.Width = 190;
            taskActions.FlowDirection = FlowDirection.TopDown;
            taskActions.WrapContents = false;
            taskActions.Controls.Add(_sendTaskButton);
            taskActions.Controls.Add(_cancelTaskButton);
            bottom.Controls.Add(_taskInput);
            bottom.Controls.Add(taskActions);
            bottom.Controls.Add(taskLabel);

            GroupBox latestGroup = new GroupBox();
            latestGroup.Text = "当前对话消息（按顺序显示）";
            latestGroup.Dock = DockStyle.Fill;
            latestGroup.Padding = new Padding(8);

            _latestReply = new RichTextBox();
            _latestReply.Dock = DockStyle.Fill;
            _latestReply.ReadOnly = true;
            _latestReply.WordWrap = true;
            _latestReply.ScrollBars = RichTextBoxScrollBars.Vertical;
            _latestReply.DetectUrls = true;
            _latestReply.Font = new System.Drawing.Font("Microsoft YaHei UI", 9F);
            _latestReply.BackColor = System.Drawing.SystemColors.Window;
            _latestReply.Visible = false;
            _latestReply.Text = "回复显示区域初始化中……";

            _replyBrowser = new WebView2();
            _replyBrowser.Dock = DockStyle.Fill;
            latestGroup.Controls.Add(_replyBrowser);
            latestGroup.Controls.Add(_latestReply);

            _mainSplit = new SplitContainer();
            _mainSplit.Dock = DockStyle.Fill;
            _mainSplit.Orientation = Orientation.Horizontal;
            _mainSplit.FixedPanel = FixedPanel.Panel1;
            _mainSplit.SplitterWidth = 6;
            _mainSplit.Panel1.Controls.Add(latestGroup);
            _mainSplit.Panel2.Controls.Add(_log);
            _mainSplit.Panel2Collapsed = true;

            _toggleLogButton = MakeButton("显示日志", ToggleLogWindow);
            _toggleLogButton.Width = 95;
            bar.Controls.Add(_toggleLogButton);

            Controls.Add(_mainSplit);
            Controls.Add(bottom);
            Controls.Add(_status);
            Controls.Add(bar);
            FormClosing += MainForm_FormClosing;
            Load += MainForm_Load;


            Log("Local Harness v" + typeof(MainForm).Assembly.GetName().Version.ToString(3) + " 已启动。");
            Log("Workspace: " + _workspace);
            Log("当前功能：连接 Edge ChatGPT、发送任务、等待回复、保存结果、预览并确认本地文件变更。");
        }

        private static Button MakeButton(string text, EventHandler handler)
        {
            Button b = new Button();
            b.Text = text;
            b.Width = 145;
            b.Height = 30;
            b.Margin = new Padding(3);
            b.Click += handler;
            return b;
        }

        private static string LoadWorkspacePath(string settingsFile)
        {
            try
            {
                if (!File.Exists(settingsFile)) return null;
                string path = File.ReadAllText(settingsFile, Encoding.UTF8).Trim();
                if (String.IsNullOrWhiteSpace(path) || !Path.IsPathRooted(path) || !Directory.Exists(path))
                    return null;
                return Path.GetFullPath(path);
            }
            catch { return null; }
        }

        private void SetWorkspace(object sender, EventArgs e)
        {
            if (_taskCts != null)
            {
                MessageBox.Show(this, "当前任务执行期间不能切换工作区。", "工作区正在使用",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            using (FolderBrowserDialog dialog = new FolderBrowserDialog())
            {
                dialog.Description = "选择 LocalHarness 工作区根目录。该目录会用于文件操作，并自动写入每次任务提示词。";
                dialog.ShowNewFolderButton = true;
                dialog.SelectedPath = Directory.Exists(_workspace)
                    ? _workspace
                    : Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
                if (dialog.ShowDialog(this) != DialogResult.OK) return;

                string temporarySettingsFile = _workspaceSettingsFile + ".tmp";
                try
                {
                    string selectedPath = Path.GetFullPath(dialog.SelectedPath);
                    Directory.CreateDirectory(selectedPath);
                    Directory.CreateDirectory(Path.GetDirectoryName(_workspaceSettingsFile));
                    File.WriteAllText(temporarySettingsFile, selectedPath, new UTF8Encoding(true));
                    if (File.Exists(_workspaceSettingsFile))
                        File.Replace(temporarySettingsFile, _workspaceSettingsFile, null);
                    else
                        File.Move(temporarySettingsFile, _workspaceSettingsFile);

                    _workspace = selectedPath;
                    _workspaceLabel.Text = "工作区：" + _workspace;
                    Log("工作区已更新并保存设置：" + _workspace);
                    _status.Text = "状态：工作区已更新";
                }
                catch (Exception ex)
                {
                    try { if (File.Exists(temporarySettingsFile)) File.Delete(temporarySettingsFile); } catch { }
                    Log("设置工作区失败：" + ex.Message);
                    MessageBox.Show(this, "无法设置工作区：\r\n" + ex.Message, "设置失败",
                        MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
        }

        private void CheckWorkspace(object sender, EventArgs e)
        {
            try
            {
                WorkspacePathPolicy policy = new WorkspacePathPolicy(_workspace);
                Log("路径策略检查通过：" + policy.Resolve("sample.txt"));
                _status.Text = "状态：工作区检查通过";
            }
            catch (Exception ex) { Log("工作区检查失败：" + ex.Message); _status.Text = "状态：工作区检查失败"; }
        }

        private void OpenWorkspace(object sender, EventArgs e)
        {
            try { Directory.CreateDirectory(_workspace); Process.Start("explorer.exe", _workspace); Log("已打开工作区目录。"); }
            catch (Exception ex) { Log("打开工作区失败：" + ex.Message); }
        }

        private void OpenWorkspaceExplorer(object sender, EventArgs e)
        {
            if (_taskCts != null)
            {
                MessageBox.Show(this, "当前任务执行期间不能打开文件管理器。", "任务正在执行",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            try
            {
                using (WorkspaceExplorerForm dialog = new WorkspaceExplorerForm(_workspace))
                    dialog.ShowDialog(this);
            }
            catch (Exception ex)
            {
                Log("打开工作区文件管理器失败：" + ex.Message);
                MessageBox.Show(this, "无法打开文件管理器：\r\n" + ex.Message, "操作失败",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void OpenGitIntegration(object sender, EventArgs e)
        {
            if (_taskCts != null)
            {
                MessageBox.Show(this, "当前任务执行期间不能打开 Git 管理器。", "任务正在执行",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            try
            {
                using (GitIntegrationForm dialog = new GitIntegrationForm(_workspace))
                    dialog.ShowDialog(this);
            }
            catch (Exception ex)
            {
                Log("打开 Git 集成窗口失败：" + ex.Message);
                MessageBox.Show(this, "无法打开 Git 集成窗口：\r\n" + ex.Message, "操作失败",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void OpenSettings(object sender, EventArgs e)
        {
            using (SettingsForm dialog = new SettingsForm(
                SetWorkspace, SetEdgeProfileDirectory, SetLogDirectory))
            {
                dialog.ShowDialog(this);
            }
        }

        private static string LoadLogDirectory(string settingsFile, string appDataDirectory)
        {
            string defaultDirectory = Path.Combine(appDataDirectory, "Logs");
            try
            {
                if (!File.Exists(settingsFile)) return defaultDirectory;
                string configured = File.ReadAllText(settingsFile, Encoding.UTF8).Trim();
                if (String.IsNullOrWhiteSpace(configured) || !Path.IsPathRooted(configured))
                    return defaultDirectory;
                return Path.GetFullPath(configured);
            }
            catch { return defaultDirectory; }
        }

        private void SetLogDirectory(object sender, EventArgs e)
        {
            using (FolderBrowserDialog dialog = new FolderBrowserDialog())
            {
                dialog.Description = "选择 LocalHarness 日志文件保存目录。日志将按日期写入文本文件；不会移动或删除原有日志。";
                dialog.ShowNewFolderButton = true;
                dialog.SelectedPath = Directory.Exists(_logDirectory) ? _logDirectory :
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                if (dialog.ShowDialog(this) != DialogResult.OK) return;

                string selected = Path.GetFullPath(dialog.SelectedPath);
                string temporary = _logDirectorySettingsFile + ".tmp";
                try
                {
                    Directory.CreateDirectory(selected);
                    string probe = Path.Combine(selected, ".localharness-log-write-test-" + Guid.NewGuid().ToString("N") + ".tmp");
                    File.WriteAllText(probe, "write test", new UTF8Encoding(false));
                    File.Delete(probe);

                    Directory.CreateDirectory(Path.GetDirectoryName(_logDirectorySettingsFile));
                    File.WriteAllText(temporary, selected, new UTF8Encoding(true));
                    if (File.Exists(_logDirectorySettingsFile))
                        File.Replace(temporary, _logDirectorySettingsFile, null);
                    else
                        File.Move(temporary, _logDirectorySettingsFile);

                    _logDirectory = selected;
                    _fileLogErrorShown = false;
                    Log("日志目录已更新并保存：" + _logDirectory);
                    _status.Text = "状态：日志目录设置已保存";
                }
                catch (Exception ex)
                {
                    try { if (File.Exists(temporary)) File.Delete(temporary); } catch { }
                    Log("设置日志目录失败：" + ex.Message);
                    MessageBox.Show(this, "无法设置日志目录：\r\n" + ex.Message, "设置失败",
                        MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
        }

        private static string LoadEdgeProfileDirectory(string settingsFile, string appDataDirectory)
        {
            string defaultDirectory = Path.Combine(appDataDirectory, "ChromeProfile");
            try
            {
                if (!File.Exists(settingsFile)) return defaultDirectory;
                string configured = File.ReadAllText(settingsFile, Encoding.UTF8).Trim();
                if (String.IsNullOrWhiteSpace(configured) || !Path.IsPathRooted(configured))
                    return defaultDirectory;
                return Path.GetFullPath(configured);
            }
            catch { return defaultDirectory; }
        }

        private void SetEdgeProfileDirectory(object sender, EventArgs e)
        {
            using (FolderBrowserDialog dialog = new FolderBrowserDialog())
            {
                dialog.Description = "选择 Edge 专用用户数据目录。LocalHarness 将使用该目录启动独立浏览器配置，不会修改 Edge 默认个人配置。";
                dialog.ShowNewFolderButton = true;
                dialog.SelectedPath = _edgeProfileDirectory;
                if (dialog.ShowDialog(this) != DialogResult.OK) return;

                string selected = Path.GetFullPath(dialog.SelectedPath);
                string temporary = _edgeProfileSettingsFile + ".tmp";
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(_edgeProfileSettingsFile));
                    File.WriteAllText(temporary, selected, new UTF8Encoding(true));
                    if (File.Exists(_edgeProfileSettingsFile))
                        File.Replace(temporary, _edgeProfileSettingsFile, null);
                    else
                        File.Move(temporary, _edgeProfileSettingsFile);
                    _edgeProfileDirectory = selected;
                    Log("Edge 专用用户目录已保存：" + _edgeProfileDirectory);
                    _status.Text = "状态：浏览器目录设置已保存";
                }
                catch (Exception ex)
                {
                    try { if (File.Exists(temporary)) File.Delete(temporary); } catch { }
                    Log("保存 Edge 用户目录失败：" + ex.Message);
                    MessageBox.Show(this, "无法保存浏览器目录：\r\n" + ex.Message, "设置失败",
                        MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
        }

        private void LaunchEdge(object sender, EventArgs e)
        {
            const string edgeExecutable = @"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe";
            try
            {
                if (!File.Exists(edgeExecutable))
                {
                    MessageBox.Show(this, "找不到 Microsoft Edge：\r\n" + edgeExecutable, "浏览器不存在",
                        MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    Log("启动 Edge 失败：找不到浏览器程序 " + edgeExecutable);
                    return;
                }

                Directory.CreateDirectory(_edgeProfileDirectory);
                ProcessStartInfo start = new ProcessStartInfo();
                start.FileName = edgeExecutable;
                start.UseShellExecute = false;
                start.Arguments = "--remote-debugging-address=127.0.0.1 --remote-debugging-port=9222 --user-data-dir=" + QuoteProcessArgument(_edgeProfileDirectory) +
                    " --no-first-run --no-default-browser-check https://chatgpt.com/";
                Process process = Process.Start(start);
                if (process == null)
                    throw new InvalidOperationException("Windows 未返回浏览器进程。");

                Log("已请求启动 Microsoft Edge。");
                Log("浏览器程序：" + edgeExecutable);
                Log("专用用户目录：" + _edgeProfileDirectory);
                Log("CDP 调试端口：127.0.0.1:9222");
                _status.Text = "状态：已启动 Edge（等待浏览器就绪）";
            }
            catch (Exception ex)
            {
                Log("启动 Edge 失败：" + ex.Message);
                MessageBox.Show(this, "启动 Edge 失败：\r\n" + ex.Message, "启动失败",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private static string QuoteProcessArgument(string value)
        {
            return "\"" + (value ?? String.Empty).Replace("\"", "\\\"") + "\"";
        }

        private async void CheckEdge(object sender, EventArgs e)
        {
            _edgeButton.Enabled = false;
            try
            {
                using (HttpClient client = new HttpClient())
                {
                    client.Timeout = TimeSpan.FromSeconds(3);
                    string response = await client.GetStringAsync("http://127.0.0.1:9222/json/version");
                    if (_closing || IsDisposed) return;
                    Log("Edge CDP 调试端口可访问。");
                    Log(response.Length > 500 ? response.Substring(0, 500) : response);
                    _status.Text = "状态：Edge 调试端口可访问（尚未建立会话）";
                }
            }
            catch (Exception ex)
            {
                if (!_closing) { Log("Edge CDP 未连接。请使用独立用户目录启动 Edge，并开放本机 9222 端口。"); Log("详情：" + ex.Message); _status.Text = "状态：Edge 未连接"; }
            }
            finally { if (!_closing && !_edgeButton.IsDisposed) _edgeButton.Enabled = true; }
        }

        private async void ConnectChatGpt(object sender, EventArgs e)
        {
            if (_closing) return;
            _connectButton.Enabled = false;
            _refreshButton.Enabled = false;
            _disconnectButton.Enabled = false;
            _sendTaskButton.Enabled = false;
            _selectedConversationUrl = null;
            CancellationTokenSource cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            _connectCts = cts;
            CdpPage previous = _page;
            _page = null;
            if (previous != null) { try { previous.Dispose(); } catch { } }
            try
            {
                Log("正在查找本机 Edge 中的 ChatGPT 页面……");
                CdpPage page = await ChatGptConnectionFactory.ConnectReadOnlyAsync(cts.Token);
                if (_closing || IsDisposed) { page.Dispose(); return; }
                _page = page;
                _selectedConversationUrl = await page.ReadCurrentUrlAsync(cts.Token);
                string summary = await page.ReadPageSummaryAsync(cts.Token);
                if (_closing || IsDisposed) return;
                Log("ChatGPT 页面连接成功。");
                LogPageSummary(summary);
                _status.Text = "状态：已连接 ChatGPT（可发送任务）";
                _refreshButton.Enabled = true;
                _disconnectButton.Enabled = true;
                _sendTaskButton.Enabled = true;
            }
            catch (OperationCanceledException) { if (!_closing) { Log("连接操作已取消或超时。"); _status.Text = "状态：连接已取消"; } }
            catch (Exception ex) { if (!_closing) { Log("ChatGPT 连接失败：" + ex.Message); Log("请确认 Edge 已使用 9222 端口启动，并已登录 ChatGPT。"); _status.Text = "状态：ChatGPT 连接失败"; } }
            finally
            {
                if (Object.ReferenceEquals(_connectCts, cts)) _connectCts = null;
                cts.Dispose();
                if (!_closing && !IsDisposed)
                {
                    _connectButton.Enabled = true;
                    if (_page == null) { _refreshButton.Enabled = false; _disconnectButton.Enabled = false; _sendTaskButton.Enabled = false; }
                }
            }
        }

        private async void RefreshPage(object sender, EventArgs e)
        {
            CdpPage page = _page;
            if (page == null || _closing) return;
            _refreshButton.Enabled = false;
            using (CancellationTokenSource cts = new CancellationTokenSource(TimeSpan.FromSeconds(20)))
            {
                try
                {
                    string currentUrl = await page.ReadCurrentUrlAsync(cts.Token);
                    if (!ConfirmConversationChange(page, currentUrl)) return;
                    string summary = await page.ReadPageSummaryAsync(cts.Token);
                    if (_closing || IsDisposed || !Object.ReferenceEquals(page, _page)) return;
                    Log("页面信息已刷新。"); LogPageSummary(summary);
                    _status.Text = "状态：ChatGPT 已连接（只读）";
                }
                catch (Exception ex) { if (!_closing) { Log("刷新页面失败：" + ex.Message); _status.Text = "状态：页面刷新失败"; } }
                finally { if (!_closing && !IsDisposed && Object.ReferenceEquals(page, _page)) _refreshButton.Enabled = true; }
            }
        }

        private async void SelectConversation(object sender, EventArgs e)
        {
            if (_closing || _taskCts != null) return;
            _selectConversationButton.Enabled = false;
            using (CancellationTokenSource cts = new CancellationTokenSource(TimeSpan.FromSeconds(15)))
            {
                try
                {
                    Log("正在枚举 Edge 中已打开的 ChatGPT 标签页……");
                    IList<CdpTarget> targets = await new CdpTargetDiscovery().FindChatGptPagesAsync(cts.Token);
                    if (_closing || IsDisposed) return;
                    if (targets.Count == 0)
                    {
                        MessageBox.Show(this, "没有找到已打开的 ChatGPT 页面。请先在 Edge 中打开 ChatGPT。", "没有可选对话",
                            MessageBoxButtons.OK, MessageBoxIcon.Information);
                        return;
                    }

                    using (Form picker = new Form())
                    using (ListBox list = new ListBox())
                    using (Button choose = new Button())
                    using (Button cancel = new Button())
                    {
                        picker.Text = "选择要连接的 ChatGPT 对话";
                        picker.StartPosition = FormStartPosition.CenterParent;
                        picker.Width = 760;
                        picker.Height = 390;
                        picker.MinimizeBox = false;
                        picker.MaximizeBox = false;
                        list.Dock = DockStyle.Fill;
                        list.HorizontalScrollbar = true;
                        list.Font = new System.Drawing.Font("Microsoft YaHei UI", 9F);
                        foreach (CdpTarget target in targets)
                            list.Items.Add((String.IsNullOrWhiteSpace(target.Title) ? "(无标题)" : target.Title) +
                                Environment.NewLine + target.Url);
                        list.SelectedIndex = 0;

                        FlowLayoutPanel buttons = new FlowLayoutPanel();
                        buttons.Dock = DockStyle.Bottom;
                        buttons.Height = 48;
                        buttons.FlowDirection = FlowDirection.RightToLeft;
                        buttons.Padding = new Padding(6);
                        choose.Text = "连接所选对话";
                        choose.Width = 120;
                        choose.DialogResult = DialogResult.OK;
                        cancel.Text = "取消";
                        cancel.Width = 90;
                        cancel.DialogResult = DialogResult.Cancel;
                        buttons.Controls.Add(choose);
                        buttons.Controls.Add(cancel);
                        picker.Controls.Add(list);
                        picker.Controls.Add(buttons);
                        picker.AcceptButton = choose;
                        picker.CancelButton = cancel;

                        if (picker.ShowDialog(this) != DialogResult.OK || list.SelectedIndex < 0)
                            return;

                        CdpTarget selected = targets[list.SelectedIndex];
                        CdpPage previous = _page;
                        _page = null;
                        _selectedConversationUrl = null;
                        _refreshButton.Enabled = false;
                        _disconnectButton.Enabled = false;
                        _sendTaskButton.Enabled = false;
                        if (previous != null) previous.Dispose();

                        Log("用户选择 ChatGPT 对话：" + selected.Title + " | " + selected.Url);
                        CdpPage page = await ChatGptConnectionFactory.ConnectReadOnlyAsync(selected, cts.Token);
                        if (_closing || IsDisposed) { page.Dispose(); return; }

                        _page = page;
                        _selectedConversationUrl = await page.ReadCurrentUrlAsync(cts.Token);
                        string summary = await page.ReadPageSummaryAsync(cts.Token);
                        if (_closing || IsDisposed || !Object.ReferenceEquals(page, _page)) return;

                        Log("已切换到手动选择的 ChatGPT 对话。");
                        LogPageSummary(summary);
                        _refreshButton.Enabled = true;
                        _disconnectButton.Enabled = true;
                        _sendTaskButton.Enabled = true;
                        _status.Text = "状态：已连接所选 ChatGPT 对话";
                    }
                }
                catch (Exception ex)
                {
                    if (!_closing)
                    {
                        Log("选择 ChatGPT 对话失败：" + ex.Message);
                        if (_page == null)
                        {
                            _selectedConversationUrl = null;
                            _refreshButton.Enabled = false;
                            _disconnectButton.Enabled = false;
                            _sendTaskButton.Enabled = false;
                        }
                        _status.Text = "状态：选择对话失败";
                    }
                }
                finally
                {
                    if (!_closing && !IsDisposed)
                        _selectConversationButton.Enabled = true;
                }
            }
        }

        private bool ConfirmConversationChange(CdpPage page, string currentUrl)
        {
            if (page == null || String.IsNullOrWhiteSpace(currentUrl))
                return false;

            if (String.IsNullOrWhiteSpace(_selectedConversationUrl))
            {
                _selectedConversationUrl = currentUrl;
                return true;
            }

            if (String.Equals(_selectedConversationUrl, currentUrl, StringComparison.OrdinalIgnoreCase))
                return true;

            DialogResult answer = MessageBox.Show(this,
                "当前 Edge 标签页的 ChatGPT 对话地址已经变化：\r\n\r\n" +
                "原对话：\r\n" + _selectedConversationUrl + "\r\n\r\n" +
                "当前对话：\r\n" + currentUrl + "\r\n\r\n" +
                "是否将当前对话设为 LocalHarness 的工作对话？",
                "检测到对话切换", MessageBoxButtons.YesNo, MessageBoxIcon.Question);

            if (answer != DialogResult.Yes)
            {
                Log("检测到 ChatGPT 对话地址变化；用户选择暂不切换，已停止本次读取/发送。");
                return false;
            }

            _selectedConversationUrl = currentUrl;
            Log("用户确认切换工作对话：" + currentUrl);
            return true;
        }

        private void DisconnectPage(object sender, EventArgs e)
        {
            CdpPage page = _page; _page = null;
            _selectedConversationUrl = null;
            if (page != null) { try { page.Dispose(); } catch (Exception ex) { Log("释放连接时出现提示：" + ex.Message); } }
            _refreshButton.Enabled = false; _disconnectButton.Enabled = false; _sendTaskButton.Enabled = false;
            _status.Text = "状态：已断开 ChatGPT"; Log("ChatGPT CDP 连接已断开。");
        }

        private void LogPageSummary(string summary)
        {
            if (String.IsNullOrEmpty(summary))
            {
                Log("页面内容为空。");
                return;
            }

            Log("开始从页面摘要中提取最新助手回复，摘要字符数=" + summary.Length + "。");
            string latestReply = ExtractLatestAssistantReply(summary);
            string conversationMarkdown = ExtractConversationForRendering(summary);
            Log("最新助手回复提取完成，正文字符数=" + (latestReply == null ? 0 : latestReply.Length) +
                "，是否为空=" + String.IsNullOrWhiteSpace(latestReply) +
                "，正文预览=" + PreviewText(latestReply, 100) + "。");
            if (!String.IsNullOrWhiteSpace(conversationMarkdown))
            {
                _latestReply.Text = conversationMarkdown;
                Log("多消息渲染：已识别并准备显示 " +
                    Regex.Matches(conversationMarkdown, @"(?m)^### (用户消息|助手回复) #").Count +
                    " 条消息。");
                Log("准备调用 WebView2 Markdown 渲染完整对话。");
                RenderLatestReply(conversationMarkdown);
            }
            else
            {
                _latestReply.Text = latestReply;
                Log("未识别到完整会话消息边界，回退显示最新助手回复。");
                Log("准备调用 WebView2 Markdown 渲染。");
                RenderLatestReply(latestReply);
            }
            Log("页面内容提取完成。");
            Log("提取统计：字符数=" + summary.Length +
                "，行数=" + summary.Split(new[] { "\r\n", "\n" }, StringSplitOptions.None).Length +
                "，UTF-8 字节数=" + Encoding.UTF8.GetByteCount(summary));
            Log("以下为提取正文（若日志窗口达到上限，请以保存的 TXT 文件为准）：");
            Log(summary);

            // 自动保存完整提取内容
            try
            {
                string outputDirectory = Path.Combine(
                    _workspace,
                    "ChatGPT");

                Directory.CreateDirectory(outputDirectory);

                string fileName =
                    "ChatGPT_" +
                    DateTime.Now.ToString("yyyyMMdd_HHmmss_fff") +
                    ".txt";

                string filePath = Path.Combine(
                    outputDirectory,
                    fileName);

                File.WriteAllText(
                    filePath,
                    summary,
                    new System.Text.UTF8Encoding(true));

                Log("完整页面内容已保存：");
                Log(filePath);
            }
            catch (Exception ex)
            {
                Log("保存页面内容失败：" + ex.Message);
            }
        }

        private async void MainForm_Load(object sender, EventArgs e)
        {
            try
            {
                await _replyBrowser.EnsureCoreWebView2Async();
                if (_closing || IsDisposed) return;
                _replyBrowser.CoreWebView2.Settings.AreDefaultContextMenusEnabled = true;
                _replyBrowser.CoreWebView2.Settings.AreDevToolsEnabled = false;
                _replyBrowser.CoreWebView2.Settings.IsStatusBarEnabled = false;
                _replyBrowser.CoreWebView2.NavigationStarting += delegate(object sender2, CoreWebView2NavigationStartingEventArgs args)
                {
                    string uri = args.Uri ?? String.Empty;
                    // NavigateToString 会通过 data:text/html;charset=utf-8;base64,... 加载本地 HTML。
                    // 只放行该本地 HTML 数据页和 about:blank，其余导航仍然拦截。
                    bool isLocalHtml = uri.StartsWith(
                        "data:text/html;charset=utf-8;base64,",
                        StringComparison.OrdinalIgnoreCase);
                    bool isBlank = uri.StartsWith(
                        "about:blank",
                        StringComparison.OrdinalIgnoreCase);
                    bool isHttpLink = false;
                    Uri targetUri;
                    if (Uri.TryCreate(uri, UriKind.Absolute, out targetUri))
                    {
                        isHttpLink = targetUri.Scheme == Uri.UriSchemeHttp ||
                            targetUri.Scheme == Uri.UriSchemeHttps;
                    }
                    bool cancel = !String.IsNullOrEmpty(uri) && !isLocalHtml && !isBlank;
                    Log("回复视图导航开始：URI前缀=" +
                        (uri.Length > 80 ? uri.Substring(0, 80) : uri) +
                        "，LocalHtml=" + isLocalHtml + "，HttpLink=" + isHttpLink +
                        "，UserInitiated=" + args.IsUserInitiated + "，Cancel=" + cancel);
                    if (cancel)
                    {
                        // 链接只在用户明确点击时交给系统默认浏览器；不允许嵌入视图跳转，
                        // 也不放行 file/javascript/data 等其他协议。
                        args.Cancel = true;
                        if (isHttpLink && args.IsUserInitiated)
                        {
                            try
                            {
                                Process.Start(new ProcessStartInfo(targetUri.AbsoluteUri)
                                {
                                    UseShellExecute = true
                                });
                                Log("已将用户点击的网页链接交给默认浏览器：" + targetUri.Host);
                            }
                            catch (Exception ex)
                            {
                                Log("打开网页链接失败：" + ex.Message);
                            }
                        }
                    }
                };
                _replyBrowser.CoreWebView2.WebMessageReceived += ReplyBrowser_WebMessageReceived;
                _replyBrowser.CoreWebView2.NavigationCompleted += async delegate(object sender2, CoreWebView2NavigationCompletedEventArgs args)
                {
                    if (!args.IsSuccess || _closing || IsDisposed) return;
                    try
                    {
                        string domInfo = await _replyBrowser.ExecuteScriptAsync(
                            "JSON.stringify({title:document.title,bodyLength:document.body?document.body.innerHTML.length:0,textLength:document.body?document.body.innerText.length:0,p:document.querySelectorAll('p').length,h:document.querySelectorAll('h1,h2,h3,h4').length,strong:document.querySelectorAll('strong').length,pre:document.querySelectorAll('pre').length,code:document.querySelectorAll('code').length,bodyStart:document.body?document.body.innerText.substring(0,180):''})");
                        string expectedTitle = "LocalHarness-Reply-" + _replyRenderVersion;
                        bool isCurrent = domInfo != null && domInfo.IndexOf(expectedTitle, StringComparison.Ordinal) >= 0;
                        Log("回复视图导航完成：IsSuccess=True，Version=" + _replyRenderVersion +
                            "，IsCurrent=" + isCurrent + "，DOM=" + domInfo);
                        // NavigateToString 的旧导航可能晚于新导航触发完成事件。
                        // 若当前 DOM 不是最新版本，重新提交最近一次 HTML，避免旧回复覆盖新回复。
                        if (!isCurrent && _latestReplyHtml != null &&
                            _replyRecoveryVersion != _replyRenderVersion)
                        {
                            _replyRecoveryVersion = _replyRenderVersion;
                            Log("检测到旧回复页面覆盖最新内容，重新加载当前版本：" + _replyRecoveryVersion);
                            _replyBrowser.NavigateToString(_latestReplyHtml);
                        }
                    }
                    catch (Exception ex)
                    {
                        Log("回复视图 DOM 诊断失败：" + ex.Message);
                    }
                };
                Log("WebView2 CoreWebView2 已创建，开始准备本地回复页面。");
                _replyBrowserReady = true;
                _replyBrowser.Visible = true;
                _latestReply.Visible = false;
                RenderLatestReply(_latestReply.Text);
                Log("网页样式回复视图已就绪（本地 Markdown 渲染，不加载外部脚本）。");
            }
            catch (Exception ex)
            {
                _replyBrowserReady = false;
                _replyBrowser.Visible = false;
                _latestReply.Visible = true;
                Log("WebView2 初始化失败，已切换到文本显示。请安装 Microsoft Edge WebView2 Runtime。详情：" + ex.Message);
            }
        }

        private void RenderLatestReply(string markdown)
        {
            Log("RenderLatestReply 进入：Markdown字符数=" + (markdown == null ? 0 : markdown.Length) +
                "，WebView2Ready=" + _replyBrowserReady +
                "，BrowserNull=" + (_replyBrowser == null) +
                "，CoreNull=" + (_replyBrowser == null || _replyBrowser.CoreWebView2 == null) +
                "，Closing=" + _closing + "，Disposed=" + IsDisposed + "。");
            if (!_replyBrowserReady || _replyBrowser == null ||
                _replyBrowser.CoreWebView2 == null || _closing || IsDisposed)
            {
                Log("RenderLatestReply 已跳过：WebView2 尚未就绪或窗口正在关闭。");
                return;
            }

            MarkdownPipeline pipeline = new MarkdownPipelineBuilder()
                .DisableHtml()
                .UseAdvancedExtensions()
                .Build();
            string displayText = String.IsNullOrWhiteSpace(markdown)
                ? "暂时还没有助手回复。请先连接 ChatGPT，或发送任务并等待回复。提取到的最新回复会显示在这里。"
                : markdown;
            bool plainTextLineBreaks = !ContainsMarkdownBlockSyntax(displayText);
            if (plainTextLineBreaks)
            {
                // 页面提取通常得到的是已渲染 DOM 的纯文本，单换行在 Markdown 中会折叠为空格。
                // 对没有 Markdown 块语法的纯文本启用硬换行，避免多行内容挤成一段。
                displayText = displayText.Replace("\r\n", "\n").Replace("\r", "\n")
                    .Replace("\n", "  \n");
            }
            Log("Markdown 输入模式：" + (plainTextLineBreaks ? "纯文本保留换行" : "Markdown") +
                "，原始字符数=" + (markdown == null ? 0 : markdown.Length) + "。");
            string body = Markdown.ToHtml(displayText, pipeline);
            body = AddCodeBlockActions(body);
            int renderVersion = ++_replyRenderVersion;
            string html =
                "<!doctype html><html><head><meta charset='utf-8' /><title>LocalHarness-Reply-" + renderVersion + "</title>" +
                "<meta http-equiv='Content-Security-Policy' content=\"default-src 'none'; style-src 'unsafe-inline'; script-src 'unsafe-inline'; img-src 'none';\" />" +
                "<style>" +
                "html,body{margin:0;padding:0;background:#f7f8fa;color:#242424;font-family:-apple-system,BlinkMacSystemFont,'Segoe UI','Microsoft YaHei UI',sans-serif;font-size:14px;line-height:1.68;min-height:100%;}" +
                "body{padding:12px;box-sizing:border-box;}" +
                ".message{max-width:900px;min-height:160px;margin:0 auto;overflow-wrap:anywhere;background:#fff;border:1px solid #e1e4e8;border-radius:10px;padding:18px 22px;box-sizing:border-box;box-shadow:0 1px 2px rgba(0,0,0,.04);}" +
                "p{margin:0 0 14px;}h1,h2,h3,h4{line-height:1.35;margin:22px 0 12px;font-weight:650;}" +
                "ul,ol{padding-left:26px;margin:8px 0 16px;}li{padding:2px 0;}" +
                "blockquote{margin:14px 0;padding:2px 16px;border-left:3px solid #c9cdd3;color:#555;}" +
                "pre{white-space:pre;overflow-x:auto;background:#f5f5f5;border:1px solid #e5e5e5;border-radius:9px;padding:14px 16px;font-family:Consolas,Monaco,monospace;font-size:13px;line-height:1.55;}" +
                ".code-actions{display:flex;gap:8px;justify-content:flex-end;margin:12px 0 0;} .code-actions button{border:1px solid #c9ced6;background:#fff;border-radius:6px;padding:6px 12px;cursor:pointer;font-size:12px;} .code-actions button:hover{background:#eef3ff;border-color:#7c9ce8;} .code-block{margin:14px 0 20px;} .code-block pre{margin:0;}" +
                "code{font-family:Consolas,Monaco,monospace;background:#f2f2f2;border-radius:4px;padding:2px 4px;font-size:.92em;}pre code{background:transparent;padding:0;}" +
                "table{border-collapse:collapse;width:100%;margin:14px 0;}th,td{border:1px solid #ddd;padding:7px 10px;text-align:left;}th{background:#f5f5f5;}" +
                "a{color:#2563eb;text-decoration:underline;cursor:pointer;}a:hover{color:#1d4ed8;text-decoration:underline;}hr{border:0;border-top:1px solid #ddd;margin:22px 0;}" +
                "</style></head><body><main class='message'>" + body + "</main></body></html>";
            Log("Markdown 转 HTML 完成：正文HTML字符数=" + body.Length +
                "，完整HTML字符数=" + html.Length +
                "，段落标签数=" + CountOccurrences(body, "<p") +
                "，标题标签数=" + (CountOccurrences(body, "<h1") + CountOccurrences(body, "<h2") + CountOccurrences(body, "<h3") + CountOccurrences(body, "<h4")) +
                "，粗体标签数=" + CountOccurrences(body, "<strong") +
                "，代码块标签数=" + CountOccurrences(body, "<pre") +
                "，行内代码标签数=" + CountOccurrences(body, "<code") +
                "，原文含Markdown标记=" + (markdown != null && (markdown.Contains("**") || markdown.Contains("```") || markdown.Contains("# "))) +
                "。");
            Log("Markdown HTML 预览：" + (body.Length > 240 ? body.Substring(0, 240) : body));
            _latestReplyHtml = html;
            _replyRecoveryVersion = -1;
            Log("提交回复渲染：Version=" + renderVersion +
                "，源文本预览=" + PreviewText(markdown, 100) + "。");
            try
            {
                _replyBrowser.NavigateToString(_latestReplyHtml);
                Log("已调用 WebView2.NavigateToString，本次渲染请求已提交：Version=" + renderVersion + "。");
            }
            catch (Exception ex)
            {
                Log("WebView2.NavigateToString 调用异常：" + ex.GetType().FullName + "：" + ex.Message);
                throw;
            }
        }

        private static string PreviewText(string value, int limit)
        {
            if (String.IsNullOrEmpty(value)) return String.Empty;
            string preview = value.Replace("\\r", " ").Replace("\\n", " ").Replace("\\t", " ");
            return preview.Length <= limit ? preview : preview.Substring(0, limit) + "...";
        }

        private static bool ContainsMarkdownBlockSyntax(string text)
        {
            if (String.IsNullOrEmpty(text)) return false;
            string normalized = text.Replace("\r\n", "\n").Replace("\r", "\n");
            return normalized.IndexOf("```", StringComparison.Ordinal) >= 0 ||
                normalized.IndexOf("~~~", StringComparison.Ordinal) >= 0 ||
                normalized.IndexOf("\n# ", StringComparison.Ordinal) >= 0 ||
                normalized.StartsWith("# ", StringComparison.Ordinal) ||
                normalized.IndexOf("\n- ", StringComparison.Ordinal) >= 0 ||
                normalized.StartsWith("- ", StringComparison.Ordinal) ||
                normalized.IndexOf("\n* ", StringComparison.Ordinal) >= 0 ||
                normalized.StartsWith("* ", StringComparison.Ordinal) ||
                normalized.IndexOf("\n> ", StringComparison.Ordinal) >= 0 ||
                normalized.StartsWith("> ", StringComparison.Ordinal) ||
                normalized.IndexOf("\n1. ", StringComparison.Ordinal) >= 0 ||
                normalized.StartsWith("1. ", StringComparison.Ordinal);
        }

        private static int CountOccurrences(string text, string value)
        {
            if (String.IsNullOrEmpty(text) || String.IsNullOrEmpty(value)) return 0;
            int count = 0;
            int index = 0;
            while ((index = text.IndexOf(value, index, StringComparison.OrdinalIgnoreCase)) >= 0)
            {
                count++;
                index += value.Length;
            }
            return count;
        }

        private static string ExtractConversationForRendering(string content)
        {
            if (String.IsNullOrWhiteSpace(content)) return String.Empty;

            // Transcript headers are emitted by CdpPage in DOM order:
            // [1] 用户（user，123 字符）
            Regex header = new Regex(
                @"(?m)^\[(?<number>\d+)\] (?<role>助手|用户)（(?<kind>assistant|user)，\d+ 字符）\r?\n");
            MatchCollection matches = header.Matches(content);
            if (matches.Count == 0) return String.Empty;

            StringBuilder rendered = new StringBuilder();
            for (int i = 0; i < matches.Count; i++)
            {
                Match current = matches[i];
                int bodyStart = current.Index + current.Length;
                int bodyEnd = i + 1 < matches.Count ? matches[i + 1].Index : content.Length;
                string body = content.Substring(bodyStart, bodyEnd - bodyStart);

                // Remove the transcript separator between adjacent messages, not content inside a message.
                body = Regex.Replace(body, @"\r?\n\r?\n={20,}\r?\n\r?\n\s*$", String.Empty);
                body = body.Trim('\r', '\n', ' ');
                if (String.IsNullOrWhiteSpace(body)) continue;

                if (rendered.Length > 0)
                    rendered.AppendLine().AppendLine("---").AppendLine();

                string role = current.Groups["role"].Value;
                string label = role == "助手" ? "助手回复" : "用户消息";
                rendered.Append("### ").Append(label).Append(" #")
                    .Append(current.Groups["number"].Value).AppendLine().AppendLine();
                rendered.AppendLine(body);
            }

            return rendered.ToString().Trim();
        }

        private static string ExtractLatestAssistantReply(string content)
        {
            if (String.IsNullOrEmpty(content)) return String.Empty;

            const string assistantMarker = "] 助手（assistant，";
            int searchFrom = 0;
            int lastMarker = -1;
            while (searchFrom < content.Length)
            {
                int found = content.IndexOf(assistantMarker, searchFrom, StringComparison.Ordinal);
                if (found < 0) break;
                lastMarker = found;
                searchFrom = found + assistantMarker.Length;
            }

            if (lastMarker >= 0)
            {
                int bodyStart = content.IndexOf('\n', lastMarker);
                if (bodyStart >= 0)
                {
                    bodyStart++;
                    int bodyEnd = content.IndexOf("\n\n" + new String('=', 20), bodyStart, StringComparison.Ordinal);
                    if (bodyEnd < 0) bodyEnd = content.Length;
                    return content.Substring(bodyStart, bodyEnd - bodyStart).TrimEnd();
                }
            }

            const string fallbackMarker = "最新助手回复：";
            int fallbackStart = content.LastIndexOf(fallbackMarker, StringComparison.Ordinal);
            if (fallbackStart >= 0)
                return content.Substring(fallbackStart + fallbackMarker.Length).TrimStart('\r', '\n', ' ');

            // SendAndWaitForReplyAsync 返回的是单条回复正文，不带会话消息头。
            return content;
        }

        private void OpenAutoApprovalSettings(object sender, EventArgs e)
        {
            using (CommandAutoApprovalSettingsForm dialog =
                new CommandAutoApprovalSettingsForm(_autoApproveL0, _autoApproveL1, _autoApproveL2, _autoApproveL3))
            {
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                _autoApproveL0 = dialog.EnableL0;
                _autoApproveL1 = dialog.EnableL1;
                _autoApproveL2 = dialog.EnableL2;
                _autoApproveL3 = dialog.EnableL3;
                Log("已更新本次会话自动审批策略：L0=" + _autoApproveL0 +
                    "，L1=" + _autoApproveL1 + "，L2=" + _autoApproveL2 + "，L3=" + _autoApproveL3 +
                    "。未命中白名单的命令仍逐条审批。");
                _autoApprovalSettingsButton.Text = "自动审批策略（" +
                    (_autoApproveL0 ? "0" : "") + (_autoApproveL1 ? "1" : "") +
                    (_autoApproveL2 ? "2" : "") + (_autoApproveL3 ? "3" : "") + "）";
            }
        }

        private void TaskInput_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode != Keys.Enter || e.Shift) return;
            e.SuppressKeyPress = true;
            e.Handled = true;
            if (_sendTaskButton.Enabled && _taskCts == null)
                SendTask(sender, EventArgs.Empty);
        }

        private IList<CommandRequest> ParseCommandRequests(string reply)
        {
            bool hasCommandMarker = !String.IsNullOrEmpty(reply) &&
                reply.IndexOf("<<<LOCALHARNESS_COMMAND", StringComparison.OrdinalIgnoreCase) >= 0;
            Log("本机命令申请扫描：回复字符数=" + (reply == null ? 0 : reply.Length) +
                "，发现开始标记=" + hasCommandMarker + "。");
            try
            {
                IList<CommandRequest> requests = new CommandRequestParser().Parse(reply);
                Log("本机命令申请解析完成：识别到 " + requests.Count + " 条。");
                for (int requestIndex = 0; requestIndex < requests.Count; requestIndex++)
                {
                    CommandRequest parsedRequest = requests[requestIndex];
                    Log("命令解析诊断：第 " + (requestIndex + 1) + " 条命令，参数数量=" +
                        parsedRequest.Arguments.Count + "。");
                    for (int argumentIndex = 0; argumentIndex < parsedRequest.Arguments.Count; argumentIndex++)
                    {
                        string parsedArgument = parsedRequest.Arguments[argumentIndex] ?? String.Empty;
                        Log("命令解析诊断：参数[" + argumentIndex + "]长度=" +
                            parsedArgument.Length + "。");
                    }
                }
                if (requests.Count > 0)
                    Log("ChatGPT 申请执行本机命令：" + requests.Count + " 条，逐条等待用户审批。");
                return requests;
            }
            catch (Exception parseException)
            {
                Log("本机命令申请解析失败：" + parseException.GetType().Name + "：" + parseException.Message);
                throw;
            }
        }

        private async void SendTask(object sender, EventArgs e)
        {
            CdpPage page = _page;
            string task = _taskInput.Text.Trim();
            if (page == null)
            {
                MessageBox.Show(this, "请先连接或手动选择一个 ChatGPT 对话。", "尚未连接",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            if (String.IsNullOrWhiteSpace(task))
            {
                MessageBox.Show(this, "请先输入任务内容。", "任务为空",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            using (CancellationTokenSource checkCts = new CancellationTokenSource(TimeSpan.FromSeconds(10)))
            {
                try
                {
                    string currentUrl = await page.ReadCurrentUrlAsync(checkCts.Token);
                    if (!ConfirmConversationChange(page, currentUrl)) return;
                }
                catch (Exception ex)
                {
                    Log("发送前无法确认当前对话地址，已停止发送：" + ex.Message);
                    return;
                }
            }
            CancellationTokenSource cts = new CancellationTokenSource(TimeSpan.FromMinutes(30));
            _taskCts = cts;
            _sendTaskButton.Enabled = false;
            _cancelTaskButton.Enabled = true;
            _taskInput.Enabled = false;
            // 任务执行期间锁定会改变 CDP 页面生命周期的按钮，避免连接被提前释放。
            _connectButton.Enabled = false;
            _refreshButton.Enabled = false;
            _disconnectButton.Enabled = false;
            _settingsButton.Enabled = false;
            _status.Text = "状态：正在等待 ChatGPT 回复";
            try
            {
                Log("开始执行单条任务（已自动发送，无发送确认弹窗）。");
                string taskWithWorkspace =
                    "【当前工作区】\r\n" + _workspace + "\r\n" +
                    "工作区使用规则：涉及工作区文件的读取、创建、修改、Diff、目录枚举时，以该目录为根目录；文件协议路径使用相对路径；需要在项目目录执行命令时，working_directory 使用该路径。不要假设历史工作区路径或旧机器路径。若用户明确指定其他目录，以用户指定为准。\r\n\r\n" +
                    "【用户原始任务】\r\n" + task;
                string submittedTask = CommandSystemPrompt.BuildTaskPrompt(taskWithWorkspace);
                string reply = await page.SendAndWaitForReplyAsync(
                    submittedTask, TimeSpan.FromMinutes(5), cts.Token);
                if (_closing || IsDisposed || !Object.ReferenceEquals(page, _page)) return;

                // 仅在确认收到本任务的新回复后清空输入框；失败、取消或超时均保留原文。
                if (String.Equals(_taskInput.Text.Trim(), task, StringComparison.Ordinal))
                    _taskInput.Clear();
                Log("任务回复已完成，任务输入框已清空。");
                try { _selectedConversationUrl = await page.ReadCurrentUrlAsync(cts.Token); } catch { }
                // 等待到本任务的新回复后，重新读取当前对话完整消息列表用于多消息渲染。
                // 文件协议仍只解析本次任务返回的 reply，避免误处理历史消息中的旧指令。
                string conversationSummary = await page.ReadPageSummaryAsync(cts.Token);
                if (_closing || IsDisposed || !Object.ReferenceEquals(page, _page)) return;
                LogPageSummary(conversationSummary);

                Queue<CommandRequest> pendingCommands = new Queue<CommandRequest>();
                HashSet<string> handledCommandIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                IList<CommandRequest> firstRequests = ParseCommandRequests(reply);
                foreach (CommandRequest request in firstRequests) pendingCommands.Enqueue(request);
                const int MaxCommandFeedbackSteps = 20;
                int feedbackSteps = 0;
                bool feedbackLimitReached = false;

                while (pendingCommands.Count > 0)
                {
                    cts.Token.ThrowIfCancellationRequested();
                    if (++feedbackSteps > MaxCommandFeedbackSteps)
                    {
                        Log("命令反馈循环达到安全上限 " + MaxCommandFeedbackSteps + "，已停止继续申请；请检查当前任务状态。");
                        _status.Text = "状态：命令反馈达到上限，已停止";
                        feedbackLimitReached = true;
                        break;
                    }

                    CommandRequest request = pendingCommands.Dequeue();
                    if (!handledCommandIds.Add(request.Id))
                    {
                        Log("忽略重复命令编号，防止重复执行：" + request.Id);
                        continue;
                    }

                    CommandExecutionResult commandResult = null;
                    string approvalStatus;
                    CommandAutoApprovalDecision autoDecision =
                        CommandAutoApprovalPolicy.Evaluate(request, _workspace);
                    bool autoApproved =
                        autoDecision.IsEligible &&
                        ((autoDecision.Level == CommandRiskLevel.L0 && _autoApproveL0) ||
                         (autoDecision.Level == CommandRiskLevel.L1 && _autoApproveL1) ||
                         (autoDecision.Level == CommandRiskLevel.L2 && _autoApproveL2) ||
                         (autoDecision.Level == CommandRiskLevel.L3 && _autoApproveL3));
                    if (autoApproved)
                    {
                        approvalStatus = "自动批准 " + autoDecision.Level + "（" + autoDecision.Reason + "）";
                        Log("命中自动审批规则：" + approvalStatus + "；命令=" +
                            request.Id + " | " + request.Executable);
                    }
                    else
                    {
                        if (autoDecision.IsEligible)
                            Log("命令符合 " + autoDecision.Level + " 候选规则，但该级别未启用；转人工审批。");
                        else
                            Log("命令未命中自动审批白名单，转人工审批：" + autoDecision.Reason);
                        using (CommandApprovalForm approval = new CommandApprovalForm(request))
                        {
                            if (approval.ShowDialog(this) != DialogResult.OK)
                            {
                                approvalStatus = "用户拒绝";
                                Log("用户拒绝命令申请：" + request.Id + " | " + request.Executable);
                            }
                            else
                            {
                                approvalStatus = "用户批准";
                                Log("用户批准命令：" + request.Id + " | " + request.Executable);
                            }
                        }
                    }

                    if (approvalStatus != "用户拒绝")
                    {
                        try
                        {
                            commandResult = await new CommandExecutor().ExecuteAsync(
                                request, cts.Token,
                                delegate(CommandOutputLine line)
                                {
                                    Log((line.IsStandardError ? "[命令 stderr] " : "[命令 stdout] ") + line.Text);
                                });
                            AddCommandHistory(request, approvalStatus, commandResult, null);
                        }
                        catch (Exception commandError)
                        {
                            AddCommandHistory(request, approvalStatus, null, commandError.Message);
                            throw;
                        }

                        Log("命令执行结束：" + request.Id +
                            "，退出代码=" + commandResult.ExitCode +
                            "，耗时=" + commandResult.Duration.TotalSeconds.ToString("0.0") + " 秒" +
                            "，超时=" + commandResult.TimedOut +
                            "，取消=" + commandResult.WasCancelled);
                        if (commandResult.WasCancelled)
                        {
                            _status.Text = "状态：命令已取消";
                            return;
                        }
                        if (commandResult.TimedOut)
                        {
                            MessageBox.Show(this, "命令执行超时，进程已尝试终止。\r\n命令：" +
                                request.Executable + "\r\n退出代码：" + commandResult.ExitCode,
                                "命令超时", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        }
                        else if (commandResult.ExitCode != 0)
                        {
                            MessageBox.Show(this, "命令执行失败。详细 stdout / stderr 已记录在日志窗口。\r\n退出代码：" +
                                commandResult.ExitCode, "命令执行失败",
                                MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        }
                        else
                        {
                            Log("命令执行成功：" + request.Id);
                        }
                    }

                    if (approvalStatus == "用户拒绝")
                        AddCommandHistory(request, approvalStatus, null, null);

                    // 每条命令（包括被拒绝的申请）都单独反馈，GPT 据此决定是否继续。
                    string feedbackMessage = CommandSystemPrompt.BuildCommandFeedback(
                        request, approvalStatus, commandResult);
                    Log("正在将命令处理结果回传 ChatGPT：" + request.Id + "，状态=" + approvalStatus + "。");
                    reply = await page.SendAndWaitForReplyAsync(
                        feedbackMessage, TimeSpan.FromMinutes(5), cts.Token);
                    if (_closing || IsDisposed || !Object.ReferenceEquals(page, _page)) return;

                    string updatedSummary = await page.ReadPageSummaryAsync(cts.Token);
                    if (_closing || IsDisposed || !Object.ReferenceEquals(page, _page)) return;
                    LogPageSummary(updatedSummary);

                    IList<CommandRequest> nextRequests = ParseCommandRequests(reply);
                    foreach (CommandRequest nextRequest in nextRequests)
                        pendingCommands.Enqueue(nextRequest);
                    Log("命令结果反馈完成：GPT 返回 " + nextRequests.Count +
                        " 条后续命令申请；待处理=" + pendingCommands.Count + "。");
                }

                if (feedbackLimitReached)
                    return;
                if (pendingCommands.Count == 0)
                    Log("本轮命令反馈闭环结束。");

                WorkspacePathPolicy policy = new WorkspacePathPolicy(_workspace);
                IList<FileChangeInstruction> changes =
                    new LocalFileProtocolParser().Parse(reply, policy);
                if (changes.Count == 0)
                {
                    int savedBlocks = SaveEmbeddedCodeBlocks(reply);
                    if (savedBlocks == 0) Log("回复中未发现可识别的本地文件变更指令或代码块。");
                    _status.Text = savedBlocks > 0 ? "状态：代码块保存处理完成" : "状态：任务完成";
                    return;
                }

                WorkspaceChangeApplier applier = new WorkspaceChangeApplier(_workspace, policy);
                foreach (FileChangeInstruction change in changes)
                {
                    if (change.Action != "replace") continue;
                    string local = applier.ReadTextForPreview(change.RelativePath);
                    using (DiffMergeForm merge = new DiffMergeForm(change.RelativePath, local, change.Content))
                    {
                        if (merge.ShowDialog(this) != DialogResult.OK)
                        {
                            Log("用户取消文件合并；本批次未写入。");
                            _status.Text = "状态：文件合并已取消";
                            return;
                        }
                        change.Content = merge.MergedContent;
                    }
                }
                StringBuilder previewText = new StringBuilder();
                previewText.AppendLine("检测到 " + changes.Count + " 项文件变更。以下内容仅为预览，尚未写入磁盘。");
                previewText.AppendLine("只有点击“确认应用”后才会创建/替换文件。");
                foreach (FileChangeInstruction change in changes)
                {
                    previewText.AppendLine();
                    previewText.AppendLine("============================================================");
                    previewText.AppendLine(change.Action.ToUpperInvariant() + "  " + change.RelativePath);
                    previewText.AppendLine("============================================================");
                    previewText.AppendLine("--- 当前文件 ---");
                    string oldText = change.Action == "create" ? "(目标文件不存在)" :
                        applier.ReadTextForPreview(change.RelativePath);
                    previewText.AppendLine(TrimPreview(oldText));
                    previewText.AppendLine("--- 生成内容 ---");
                    previewText.AppendLine(TrimPreview(change.Content));
                }

                using (WorkspaceChangePreviewForm dialog =
                    new WorkspaceChangePreviewForm(previewText.ToString()))
                {
                    if (dialog.ShowDialog(this) == DialogResult.Yes)
                    {
                        IList<string> backups = applier.ApplyAll(changes);
                        Log("已按确认应用 " + changes.Count + " 项文件变更。");
                        foreach (string backup in backups) Log("备份：" + backup);
                        _status.Text = "状态：任务完成，文件变更已应用";
                    }
                    else
                    {
                        Log("用户取消文件变更；未写入任何目标文件。");
                        _status.Text = "状态：任务完成，文件变更未应用";
                    }
                }
            }
            catch (OperationCanceledException)
            {
                if (!_closing) { Log("任务已取消。"); _status.Text = "状态：任务已取消"; }
            }
            catch (Exception ex)
            {
                if (!_closing) { Log("任务执行失败：" + ex.Message); _status.Text = "状态：任务执行失败"; }
            }
            finally
            {
                if (Object.ReferenceEquals(_taskCts, cts)) _taskCts = null;
                cts.Dispose();
                if (!_closing && !IsDisposed)
                {
                    _sendTaskButton.Enabled = _page != null;
                    _cancelTaskButton.Enabled = false;
                    _taskInput.Enabled = true;
                    _connectButton.Enabled = true;
                    _refreshButton.Enabled = _page != null;
                    _disconnectButton.Enabled = _page != null;
                    _settingsButton.Enabled = true;
                }
            }
        }


        private string AddCodeBlockActions(string html)
        {
            _renderedCodeBlocks.Clear();
            Regex codeRx = new Regex(@"<pre><code(?: class=""language-([^""]*)"")?>(.*?)</code></pre>",
                RegexOptions.Singleline | RegexOptions.IgnoreCase);
            MatchCollection matches = codeRx.Matches(html ?? String.Empty);
            StringBuilder output = new StringBuilder();
            int last = 0;
            for (int i = 0; i < matches.Count; i++)
            {
                Match match = matches[i];
                output.Append(html.Substring(last, match.Index - last));
                string language = match.Groups[1].Value;
                string content = System.Net.WebUtility.HtmlDecode(match.Groups[2].Value);
                _renderedCodeBlocks.Add(new RenderedCodeBlock { Language = language, Content = content });
                output.Append("<section class='code-block'><div class='code-actions'>");
                output.Append("<button type='button' onclick=\"window.chrome.webview.postMessage('save|" + i + "')\">保存到本地</button>");
                output.Append("<button type='button' onclick=\"window.chrome.webview.postMessage('diff|" + i + "')\">Diff / 合并本地文件</button>");
                output.Append("</div>");
                output.Append(match.Value);
                output.Append("</section>");
                last = match.Index + match.Length;
            }
            if (matches.Count == 0) return html;
            output.Append(html.Substring(last));
            Log("已为 " + matches.Count + " 个代码块添加“保存到本地”和“Diff / 合并”按钮。");
            return output.ToString();
        }

        private void ReplyBrowser_WebMessageReceived(object sender, CoreWebView2WebMessageReceivedEventArgs e)
        {
            string message = e.TryGetWebMessageAsString();
            string[] parts = (message ?? String.Empty).Split('|');
            int index;
            if (parts.Length != 2 || !Int32.TryParse(parts[1], out index) ||
                index < 0 || index >= _renderedCodeBlocks.Count)
            {
                Log("忽略无效的代码块操作消息。");
                return;
            }
            RenderedCodeBlock block = _renderedCodeBlocks[index];
            if (parts[0] == "save") SaveRenderedCodeBlock(block);
            else if (parts[0] == "diff") DiffRenderedCodeBlock(block);
        }

        private void SaveRenderedCodeBlock(RenderedCodeBlock block)
        {
            using (SaveFileDialog dialog = new SaveFileDialog())
            {
                dialog.Title = "保存回复中的代码块";
                dialog.InitialDirectory = _workspace;
                dialog.FileName = "snippet" + GuessExtension(block.Language);
                dialog.Filter = "所有文件 (*.*)|*.*";
                dialog.OverwritePrompt = true;
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                string target = dialog.FileName;
                if (File.Exists(target))
                {
                    if (MessageBox.Show(this, "目标文件已存在。是否打开 Diff / 合并窗口？\r\n\r\n" + target,
                        "文件已存在", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
                    MergeCodeBlockIntoFile(block, target);
                    return;
                }
                File.WriteAllText(target, block.Content, new UTF8Encoding(true));
                Log("代码块已保存：" + target);
            }
        }

        private void DiffRenderedCodeBlock(RenderedCodeBlock block)
        {
            using (OpenFileDialog dialog = new OpenFileDialog())
            {
                dialog.Title = "选择要与回复代码块比较/合并的本地文件";
                dialog.InitialDirectory = _workspace;
                dialog.Filter = "所有文件 (*.*)|*.*";
                dialog.CheckFileExists = true;
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                MergeCodeBlockIntoFile(block, dialog.FileName);
            }
        }

        private void MergeCodeBlockIntoFile(RenderedCodeBlock block, string target)
        {
            try
            {
                string local = File.ReadAllText(target, Encoding.UTF8);
                using (DiffMergeForm merge = new DiffMergeForm(target, local, block.Content))
                {
                    if (merge.ShowDialog(this) != DialogResult.OK)
                    {
                        Log("已取消代码块合并，未修改文件：" + target);
                        return;
                    }
                    string directory = Path.GetDirectoryName(target);
                    string backupDirectory = Path.Combine(directory, ".localharness-backups");
                    Directory.CreateDirectory(backupDirectory);
                    string backup = Path.Combine(backupDirectory,
                        Path.GetFileName(target) + "." + DateTime.Now.ToString("yyyyMMdd_HHmmss_fff") + ".bak");
                    File.Copy(target, backup, false);
                    File.WriteAllText(target, merge.MergedContent, new UTF8Encoding(true));
                    Log("代码块合并已保存：" + target + "；原文件备份：" + backup);
                }
            }
            catch (Exception ex)
            {
                Log("代码块 Diff / 合并失败：" + ex.Message);
                MessageBox.Show(this, "无法完成 Diff / 合并：\r\n" + ex.Message, "操作失败",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private int SaveEmbeddedCodeBlocks(string reply)
        {
            Regex rx = new Regex(@"(?m)^\x60{3}(?<info>[^\r\n]*)\r?\n(?<content>.*?)\r?\n\x60{3}[ \t]*$", RegexOptions.Singleline);
            MatchCollection matches = rx.Matches(reply ?? String.Empty);
            int saved = 0;
            foreach (Match match in matches)
            {
                string info = match.Groups["info"].Value.Trim();
                string content = match.Groups["content"].Value;
                // 命令申请块即使被 Markdown 代码围栏包裹，也不能作为普通代码片段保存。
                if (content.IndexOf("<<<LOCALHARNESS_COMMAND", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    content.IndexOf("<<<END_LOCALHARNESS_COMMAND", StringComparison.OrdinalIgnoreCase) >= 0)
                    continue;
                string relative = null;
                Match pm = Regex.Match(info, @"(?:^|\s)(?:path|file|filename)=(?:""(?<p>[^""]+)""|'(?<p>[^']+)'|(?<p>[^\s]+))", RegexOptions.IgnoreCase);
                if (pm.Success) relative = pm.Groups["p"].Value.Trim();
                string target = null;
                if (!String.IsNullOrWhiteSpace(relative))
                {
                    try { target = new WorkspacePathPolicy(_workspace).Resolve(relative); }
                    catch (Exception ex) { Log("代码块路径无效，请手动选择：" + ex.Message); }
                }
                if (String.IsNullOrWhiteSpace(target))
                {
                    using (SaveFileDialog dlg = new SaveFileDialog())
                    {
                        dlg.Title = "保存网页回复中的代码块";
                        dlg.InitialDirectory = _workspace;
                        dlg.FileName = "snippet" + GuessExtension(info);
                        dlg.Filter = "所有文件 (*.*)|*.*";
                        dlg.OverwritePrompt = false;
                        if (dlg.ShowDialog(this) != DialogResult.OK) continue;
                        target = dlg.FileName;
                    }
                }
                string dir = Path.GetDirectoryName(target);
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                if (File.Exists(target))
                {
                    string local = File.ReadAllText(target, Encoding.UTF8);
                    using (DiffMergeForm merge = new DiffMergeForm(target, local, content))
                    {
                        if (merge.ShowDialog(this) != DialogResult.OK) { Log("已跳过：" + target); continue; }
                        string backupDir = Path.Combine(dir, ".localharness-backups");
                        Directory.CreateDirectory(backupDir);
                        string backup = Path.Combine(backupDir, Path.GetFileName(target) + "." + DateTime.Now.ToString("yyyyMMdd_HHmmss_fff") + ".bak");
                        File.Copy(target, backup, false);
                        File.WriteAllText(target, merge.MergedContent, new UTF8Encoding(true));
                        Log("已合并保存：" + target + "；备份：" + backup);
                    }
                }
                else
                {
                    File.WriteAllText(target, content, new UTF8Encoding(true));
                    Log("已保存新代码文件：" + target);
                }
                saved++;
            }
            return saved;
        }

        private static string GuessExtension(string info)
        {
            string[] tokens = (info ?? String.Empty).Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            string language = tokens.Length == 0 ? String.Empty : tokens[0].ToLowerInvariant();
            switch (language)
            {
                case "cs": case "csharp": case "c#": return ".cs";
                case "js": case "javascript": return ".js";
                case "ts": case "typescript": return ".ts";
                case "py": case "python": return ".py";
                case "html": return ".html";
                case "css": return ".css";
                case "json": return ".json";
                case "xml": return ".xml";
                case "sql": return ".sql";
                case "ps": case "powershell": return ".ps1";
                case "sh": case "bash": return ".sh";
                case "yaml": case "yml": return ".yml";
                default: return ".txt";
            }
        }

        private static string TrimPreview(string value)
        {
            if (String.IsNullOrEmpty(value)) return String.Empty;
            const int limit = 20000;
            return value.Length <= limit ? value :
                value.Substring(0, limit) + Environment.NewLine + "...(预览截断)";
        }

        private void CancelTask(object sender, EventArgs e)
        {
            if (_taskCts != null)
            {
                _taskCts.Cancel();
                Log("已请求取消当前任务。");
            }
        }

        private void AddCommandHistory(CommandRequest request, string approvalStatus,
            CommandExecutionResult result, string failure)
        {
            if (request == null) return;
            string stdout = result == null ? String.Empty : LimitHistoryText(result.StandardOutput);
            string stderr = result == null ? String.Empty : LimitHistoryText(result.StandardError);
            CommandHistoryEntry entry = new CommandHistoryEntry
            {
                Timestamp = result == null ? DateTime.Now : result.StartedAt,
                Id = request.Id,
                Executable = request.Executable,
                WorkingDirectory = request.WorkingDirectory,
                Arguments = new List<string>(request.Arguments ?? new List<string>()),
                ApprovalStatus = approvalStatus,
                ExitCode = result == null ? (int?)null : result.ExitCode,
                DurationSeconds = result == null ? 0 : result.Duration.TotalSeconds,
                TimedOut = result != null && result.TimedOut,
                WasCancelled = result != null && result.WasCancelled,
                StandardOutput = stdout,
                StandardError = stderr,
                Failure = failure
            };
            _commandHistory.Add(entry);
            const int MaxHistoryEntries = 100;
            if (_commandHistory.Count > MaxHistoryEntries)
                _commandHistory.RemoveAt(0);
        }

        private static string LimitHistoryText(string value)
        {
            const int MaxHistoryOutputChars = 60000;
            if (String.IsNullOrEmpty(value) || value.Length <= MaxHistoryOutputChars) return value ?? String.Empty;
            return value.Substring(0, MaxHistoryOutputChars) + Environment.NewLine + "...（历史记录截断）";
        }

        private void OpenCommandHistory(object sender, EventArgs e)
        {
            using (CommandHistoryForm dialog = new CommandHistoryForm(_commandHistory))
                dialog.ShowDialog(this);
        }

        private void OpenTaskTemplates(object sender, EventArgs e)
        {
            string appDataDirectory = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LocalHarness");
            string templateFile = Path.Combine(appDataDirectory, "task-templates.xml");
            using (TaskTemplateForm dialog = new TaskTemplateForm(_taskInput.Text, templateFile))
            {
                if (dialog.ShowDialog(this) == DialogResult.OK &&
                    !String.IsNullOrWhiteSpace(dialog.SelectedTask))
                {
                    _taskInput.Text = dialog.SelectedTask;
                    _taskInput.Focus();
                    _taskInput.SelectionStart = _taskInput.TextLength;
                    Log("已将任务模板载入输入框；尚未发送。");
                }
            }
        }

        private void ToggleLogWindow(object sender, EventArgs e)
        {
            if (_mainSplit.Panel2Collapsed)
            {
                _mainSplit.Panel2Collapsed = false;
                int available = _mainSplit.Height - _mainSplit.SplitterWidth;
                if (available > 220)
                    _mainSplit.SplitterDistance = Math.Max(120, available - 170);
                _toggleLogButton.Text = "隐藏日志";
            }
            else
            {
                _mainSplit.Panel2Collapsed = true;
                _toggleLogButton.Text = "显示日志";
            }
        }

        private void ClearLog(object sender, EventArgs e) { _log.Clear(); }

        private void Log(string message)
        {
            if (_closing || IsDisposed || !_log.IsHandleCreated) return;
            if (_log.InvokeRequired)
            {
                try { _log.BeginInvoke(new Action<string>(Log), message); }
                catch (ObjectDisposedException) { } catch (InvalidOperationException) { }
                return;
            }

            DateTime timestamp = DateTime.Now;
            string line = "[" + timestamp.ToString("yyyy-MM-dd HH:mm:ss") + "] " +
                (message ?? String.Empty) + Environment.NewLine;
            _log.AppendText(line);
            try
            {
                Directory.CreateDirectory(_logDirectory);
                string logFile = Path.Combine(_logDirectory, "LocalHarness-" +
                    timestamp.ToString("yyyyMMdd") + ".log");
                File.AppendAllText(logFile, line, new UTF8Encoding(false));
                _fileLogErrorShown = false;
            }
            catch (Exception ex)
            {
                if (!_fileLogErrorShown)
                {
                    _fileLogErrorShown = true;
                    _status.Text = "状态：日志文件写入失败（详情见内存日志）";
                    _log.AppendText("[日志文件写入失败] " + ex.Message + Environment.NewLine);
                }
            }

            if (_log.TextLength > MaxLogChars)
            {
                int removeCount = _log.TextLength - MaxLogChars;
                int newline = _log.Text.IndexOf(Environment.NewLine, removeCount, StringComparison.Ordinal);
                if (newline >= 0) removeCount = newline + Environment.NewLine.Length;
                _log.Select(0, removeCount); _log.SelectedText = String.Empty;
            }
        }

        private void MainForm_FormClosing(object sender, FormClosingEventArgs e)
        {
            _closing = true;
            if (_connectCts != null) { try { _connectCts.Cancel(); } catch { } }
            if (_taskCts != null) { try { _taskCts.Cancel(); } catch { } }
            CdpPage page = _page; _page = null;
            if (page != null) { try { page.Dispose(); } catch { } }
        }
    }
}