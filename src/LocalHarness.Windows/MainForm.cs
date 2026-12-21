using System;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using LocalHarness.Tools;
using LocalHarness.Browser;

namespace LocalHarness.Windows
{
    public sealed class MainForm : Form
    {
        private readonly TextBox _log;
        private readonly Label _status;
        private readonly string _workspace;
        private readonly Button _edgeButton;
        private readonly Button _connectButton;
        private readonly Button _refreshButton;
        private readonly Button _disconnectButton;
        private readonly TextBox _taskInput;
        private readonly Button _sendTaskButton;
        private CdpPage _page;
        private CancellationTokenSource _connectCts;
        private bool _closing;
        private const int MaxLogChars = 1000000;
        private const int PreviewChars = 1000000;

        public MainForm()
        {
            Text = "Local Harness";
            Width = 1100;
            Height = 760;
            MinimumSize = new System.Drawing.Size(820, 560);
            StartPosition = FormStartPosition.CenterScreen;
            _workspace = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LocalHarness", "Workspace");
            Directory.CreateDirectory(_workspace);

            FlowLayoutPanel bar = new FlowLayoutPanel();
            bar.Dock = DockStyle.Top;
            bar.Height = 84;
            bar.Padding = new Padding(8, 7, 8, 4);
            bar.WrapContents = true;
            bar.Controls.Add(MakeButton("检查工作区", CheckWorkspace));
            bar.Controls.Add(MakeButton("打开工作区", OpenWorkspace));
            _edgeButton = MakeButton("检查 Edge 连接", CheckEdge);
            bar.Controls.Add(_edgeButton);
            bar.Controls.Add(MakeButton("清空日志", ClearLog));
            _connectButton = MakeButton("连接 ChatGPT（只读）", ConnectChatGpt);
            bar.Controls.Add(_connectButton);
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

            Panel taskPanel = new Panel();
            taskPanel.Dock = DockStyle.Top;
            taskPanel.Height = 92;
            taskPanel.Padding = new Padding(8, 4, 8, 4);
            FlowLayoutPanel taskRow = new FlowLayoutPanel();
            taskRow.Dock = DockStyle.Fill;
            taskRow.WrapContents = false;
            taskRow.AutoScroll = true;
            _taskInput = new TextBox();
            _taskInput.Multiline = true;
            _taskInput.AcceptsReturn = true;
            _taskInput.ScrollBars = ScrollBars.Vertical;
            _taskInput.Width = 760;
            _taskInput.Height = 68;
            _taskInput.Font = new System.Drawing.Font("Microsoft YaHei UI", 9F);
            _taskInput.PlaceholderText = "输入要发送给 ChatGPT 的任务（连接后点击发送）";
            taskRow.Controls.Add(_taskInput);
            _sendTaskButton = MakeButton("发送任务并等待回复", SendTask);
            _sendTaskButton.Width = 190;
            _sendTaskButton.Height = 64;
            _sendTaskButton.Enabled = false;
            taskRow.Controls.Add(_sendTaskButton);
            taskPanel.Controls.Add(taskRow);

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
            bottom.Height = 55;
            bottom.Padding = new Padding(10);
            Label note = new Label();
            note.Dock = DockStyle.Fill;
            note.Text = "任务发送由用户点击触发；只操作当前已登录页面，不读取 Cookie/密码，不绕过登录、验证码或页面安全确认。";
            bottom.Controls.Add(note);

            Controls.Add(_log);
            Controls.Add(bottom);
            Controls.Add(_status);
            Controls.Add(taskPanel);
            Controls.Add(bar);
            FormClosing += MainForm_FormClosing;

            Log("Local Harness 已启动。");
            Log("Workspace: " + _workspace);
            Log("当前功能：工作区检查、打开工作区、Edge CDP 端口探测、日志清空、ChatGPT 对话只读提取（优先读取最新助手回复）。");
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
                string summary = await page.ReadPageSummaryAsync(cts.Token);
                if (_closing || IsDisposed) return;
                Log("ChatGPT 只读连接成功。");
                LogPageSummary(summary);
                _status.Text = "状态：已连接 ChatGPT（只读）";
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
                    if (_page == null) { _refreshButton.Enabled = false; _disconnectButton.Enabled = false; }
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
                    string summary = await page.ReadPageSummaryAsync(cts.Token);
                    if (_closing || IsDisposed || !Object.ReferenceEquals(page, _page)) return;
                    Log("页面信息已刷新。"); LogPageSummary(summary);
                    _status.Text = "状态：ChatGPT 已连接（只读）";
                }
                catch (Exception ex) { if (!_closing) { Log("刷新页面失败：" + ex.Message); _status.Text = "状态：页面刷新失败"; } }
                finally { if (!_closing && !IsDisposed && Object.ReferenceEquals(page, _page)) _refreshButton.Enabled = true; }
            }
        }

        private void DisconnectPage(object sender, EventArgs e)
        {
            CdpPage page = _page; _page = null;
            if (page != null) { try { page.Dispose(); } catch (Exception ex) { Log("释放连接时出现提示：" + ex.Message); } }
            _refreshButton.Enabled = false; _disconnectButton.Enabled = false; _sendTaskButton.Enabled = false;
            _status.Text = "状态：已断开 ChatGPT"; Log("ChatGPT CDP 连接已断开。");
        }

        private async void SendTask(object sender, EventArgs e)
        {
            CdpPage page = _page;
            string prompt = _taskInput.Text;
            if (page == null)
            {
                MessageBox.Show(this, "请先连接已登录 ChatGPT 的 Edge 页面。", "尚未连接", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            if (String.IsNullOrWhiteSpace(prompt))
            {
                MessageBox.Show(this, "请先输入任务内容。", "任务为空", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            _sendTaskButton.Enabled = false;
            _connectButton.Enabled = false;
            _status.Text = "状态：任务已发送，正在等待 ChatGPT 回复……";
            Log("开始执行任务；消息将通过当前页面的可见输入框发送。");
            try
            {
                using (CancellationTokenSource cts = new CancellationTokenSource(TimeSpan.FromMinutes(5)))
                {
                    string reply = await page.SendAndWaitAsync(prompt, TimeSpan.FromMinutes(5), cts.Token);
                    if (_closing || IsDisposed || !Object.ReferenceEquals(page, _page)) return;
                    Log("ChatGPT 已返回稳定回复：");
                    Log(reply);
                    string outputDirectory = Path.Combine(_workspace, "ChatGPT");
                    Directory.CreateDirectory(outputDirectory);
                    string filePath = Path.Combine(outputDirectory, "Task_" + DateTime.Now.ToString("yyyyMMdd_HHmmss_fff") + ".txt");
                    File.WriteAllText(filePath, reply, new System.Text.UTF8Encoding(true));
                    Log("任务回复已保存：" + filePath);
                    _status.Text = "状态：任务完成，回复已保存";
                }
            }
            catch (OperationCanceledException)
            {
                if (!_closing) { Log("任务等待已取消。"); _status.Text = "状态：任务已取消"; }
            }
            catch (Exception ex)
            {
                if (!_closing) { Log("任务执行失败：" + ex.Message); _status.Text = "状态：任务执行失败"; }
            }
            finally
            {
                if (!_closing && !IsDisposed)
                {
                    _sendTaskButton.Enabled = _page != null;
                    _connectButton.Enabled = true;
                }
            }
        }

        private void LogPageSummary(string summary)
        {
            if (String.IsNullOrEmpty(summary))
            {
                Log("页面内容为空。");
                return;
            }

            Log("页面摘要（完整内容）：");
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
            _log.AppendText("[" + DateTime.Now.ToString("HH:mm:ss") + "] " + message + Environment.NewLine);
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
            CdpPage page = _page; _page = null;
            if (page != null) { try { page.Dispose(); } catch { } }
        }
    }
}