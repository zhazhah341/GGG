using System;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Collections.Generic;
using System.Text;
using System.Windows.Forms;
using LocalHarness.Tools;
using LocalHarness.Browser;

namespace LocalHarness.Windows
{
    public sealed class MainForm : Form
    {
        private readonly TextBox _log;
        private readonly RichTextBox _latestReply;
        private readonly Label _status;
        private readonly string _workspace;
        private readonly Button _edgeButton;
        private readonly Button _connectButton;
        private readonly Button _refreshButton;
        private readonly Button _disconnectButton;
        private CdpPage _page;
        private CancellationTokenSource _connectCts;
        private bool _closing;
        private const int MaxLogChars = 1000000;
        private const int PreviewChars = 1000000;
        private readonly TextBox _taskInput;
        private readonly Button _sendTaskButton;
        private readonly Button _cancelTaskButton;
        private CancellationTokenSource _taskCts;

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
            bar.Height = 150;
            bar.Padding = new Padding(8, 7, 8, 4);
            bar.WrapContents = true;
            bar.Controls.Add(MakeButton("检查工作区", CheckWorkspace));
            bar.Controls.Add(MakeButton("打开工作区", OpenWorkspace));
            _edgeButton = MakeButton("检查 Edge 连接", CheckEdge);
            bar.Controls.Add(_edgeButton);
            bar.Controls.Add(MakeButton("清空日志", ClearLog));
            Label taskLabel = new Label();
            taskLabel.Text = "任务内容（点击发送后才会提交）：";
            taskLabel.AutoSize = true;
            taskLabel.Margin = new Padding(5, 10, 5, 3);
            bar.Controls.Add(taskLabel);
            _taskInput = new TextBox();
            _taskInput.Multiline = true;
            _taskInput.ScrollBars = ScrollBars.Vertical;
            _taskInput.Width = 620;
            _taskInput.Height = 58;
            _taskInput.MaxLength = 50000;
            _taskInput.Margin = new Padding(3, 3, 8, 3);
            bar.Controls.Add(_taskInput);
            _sendTaskButton = MakeButton("发送任务并等待回复", SendTask);
            _sendTaskButton.Width = 175;
            _sendTaskButton.Enabled = false;
            bar.Controls.Add(_sendTaskButton);
            _cancelTaskButton = MakeButton("取消当前任务", CancelTask);
            _cancelTaskButton.Enabled = false;
            bar.Controls.Add(_cancelTaskButton);
            _connectButton = MakeButton("连接 ChatGPT", ConnectChatGpt);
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
            note.Text = "ChatGPT 使用本机 Edge CDP：读取页面；任务发送由用户点击触发。文件变更仅在预览并确认后写入；不读取 Cookie/密码，不执行生成脚本。";
            bottom.Controls.Add(note);

            GroupBox latestGroup = new GroupBox();
            latestGroup.Text = "最新一条助手回复";
            latestGroup.Dock = DockStyle.Top;
            latestGroup.Height = 230;
            latestGroup.Padding = new Padding(8);

            _latestReply = new RichTextBox();
            _latestReply.Dock = DockStyle.Fill;
            _latestReply.ReadOnly = true;
            _latestReply.WordWrap = true;
            _latestReply.ScrollBars = RichTextBoxScrollBars.Vertical;
            _latestReply.DetectUrls = true;
            _latestReply.Font = new System.Drawing.Font("Microsoft YaHei UI", 9F);
            _latestReply.BackColor = System.Drawing.SystemColors.Window;
            latestGroup.Controls.Add(_latestReply);

            Controls.Add(_log);
            Controls.Add(latestGroup);
            Controls.Add(bottom);
            Controls.Add(_status);
            Controls.Add(bar);
            FormClosing += MainForm_FormClosing;

            Log("Local Harness 已启动。");
            Log("Workspace: " + _workspace);
            Log("当前功能：连接 Edge ChatGPT、手动确认发送任务、等待回复、保存结果、预览并确认本地文件变更。");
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

        private void LogPageSummary(string summary)
        {
            if (String.IsNullOrEmpty(summary))
            {
                Log("页面内容为空。");
                return;
            }

            string latestReply = ExtractLatestAssistantReply(summary);
            _latestReply.Text = latestReply;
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

        private async void SendTask(object sender, EventArgs e)
        {
            CdpPage page = _page;
            string task = _taskInput.Text.Trim();
            if (page == null)
            {
                MessageBox.Show(this, "请先连接已登录的 ChatGPT 页面。", "尚未连接",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            if (String.IsNullOrWhiteSpace(task))
            {
                MessageBox.Show(this, "请先输入任务内容。", "任务为空",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            if (MessageBox.Show(this, "即将把以下任务发送到当前 ChatGPT 对话：\r\n\r\n" +
                (task.Length > 1200 ? task.Substring(0, 1200) + "\r\n...(预览截断)" : task),
                "确认发送", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                return;

            CancellationTokenSource cts = new CancellationTokenSource(TimeSpan.FromMinutes(6));
            _taskCts = cts;
            _sendTaskButton.Enabled = false;
            _cancelTaskButton.Enabled = true;
            _taskInput.Enabled = false;
            _status.Text = "状态：正在等待 ChatGPT 回复";
            try
            {
                Log("开始执行单条任务（用户已确认发送）。");
                string reply = await page.SendAndWaitForReplyAsync(
                    task, TimeSpan.FromMinutes(5), cts.Token);
                if (_closing || IsDisposed || !Object.ReferenceEquals(page, _page)) return;

                Log("任务回复已完成。");
                LogPageSummary(reply);

                WorkspacePathPolicy policy = new WorkspacePathPolicy(_workspace);
                IList<FileChangeInstruction> changes =
                    new LocalFileProtocolParser().Parse(reply, policy);
                if (changes.Count == 0)
                {
                    Log("回复中未发现可识别的本地文件变更指令。");
                    _status.Text = "状态：任务完成";
                    return;
                }

                WorkspaceChangeApplier applier = new WorkspaceChangeApplier(_workspace, policy);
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
                    _sendTaskButton.Enabled = true;
                    _cancelTaskButton.Enabled = false;
                    _taskInput.Enabled = true;
                }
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
            if (_taskCts != null) { try { _taskCts.Cancel(); } catch { } }
            CdpPage page = _page; _page = null;
            if (page != null) { try { page.Dispose(); } catch { } }
        }
    }
}