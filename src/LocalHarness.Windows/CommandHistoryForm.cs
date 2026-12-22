using System;
using System.Collections.Generic;
using System.Drawing;
using System.Text;
using System.Windows.Forms;

namespace LocalHarness.Windows
{
    public sealed class CommandHistoryEntry
    {
        public DateTime Timestamp { get; set; }
        public string Id { get; set; }
        public string Executable { get; set; }
        public string WorkingDirectory { get; set; }
        public IList<string> Arguments { get; set; }
        public string ApprovalStatus { get; set; }
        public int? ExitCode { get; set; }
        public double DurationSeconds { get; set; }
        public bool TimedOut { get; set; }
        public bool WasCancelled { get; set; }
        public string StandardOutput { get; set; }
        public string StandardError { get; set; }
        public string Failure { get; set; }

        public string BuildCommandText()
        {
            StringBuilder text = new StringBuilder();
            text.AppendLine("申请编号：" + (Id ?? String.Empty));
            text.AppendLine("程序：" + (Executable ?? String.Empty));
            text.AppendLine("参数（逐项，不是 shell 命令行）：");
            if (Arguments != null)
                for (int i = 0; i < Arguments.Count; i++)
                    text.AppendLine("[" + i + "] " + Arguments[i]);
            text.AppendLine("工作目录：" + (WorkingDirectory ?? String.Empty));
            return text.ToString();
        }
    }

    public sealed class CommandHistoryForm : Form
    {
        private readonly List<CommandHistoryEntry> _entries;
        private readonly ListView _list;
        private readonly RichTextBox _details;
        private readonly TextBox _filter;

        public CommandHistoryForm(IList<CommandHistoryEntry> entries)
        {
            _entries = new List<CommandHistoryEntry>(entries ?? new List<CommandHistoryEntry>());
            Text = "命令历史";
            Width = 1050;
            Height = 700;
            MinimumSize = new Size(780, 520);
            StartPosition = FormStartPosition.CenterParent;

            TableLayoutPanel root = new TableLayoutPanel();
            root.Dock = DockStyle.Fill;
            root.Padding = new Padding(8);
            root.ColumnCount = 1;
            root.RowCount = 4;
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 38));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 56));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 44));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));

            FlowLayoutPanel search = new FlowLayoutPanel();
            search.Dock = DockStyle.Fill;
            search.WrapContents = false;
            search.Controls.Add(new Label { Text = "筛选：", AutoSize = true, Margin = new Padding(3, 8, 3, 3) });
            _filter = new TextBox { Width = 360, Margin = new Padding(3, 4, 3, 3) };
            _filter.TextChanged += delegate { RefreshRows(); };
            search.Controls.Add(_filter);
            search.Controls.Add(new Label { Text = "仅显示本次程序会话记录；关闭程序后清空。", AutoSize = true, ForeColor = SystemColors.GrayText, Margin = new Padding(10, 8, 3, 3) });
            root.Controls.Add(search, 0, 0);

            _list = new ListView();
            _list.Dock = DockStyle.Fill;
            _list.View = View.Details;
            _list.FullRowSelect = true;
            _list.HideSelection = false;
            _list.MultiSelect = false;
            _list.Columns.Add("时间", 145);
            _list.Columns.Add("编号", 100);
            _list.Columns.Add("程序", 220);
            _list.Columns.Add("审批状态", 150);
            _list.Columns.Add("退出码", 75);
            _list.Columns.Add("耗时(s)", 80);
            _list.SelectedIndexChanged += delegate { ShowSelectedDetails(); };
            root.Controls.Add(_list, 0, 1);

            _details = new RichTextBox();
            _details.Dock = DockStyle.Fill;
            _details.ReadOnly = true;
            _details.WordWrap = false;
            _details.Font = new Font("Consolas", 9F);
            _details.BackColor = SystemColors.Window;
            root.Controls.Add(_details, 0, 2);

            FlowLayoutPanel actions = new FlowLayoutPanel();
            actions.Dock = DockStyle.Fill;
            actions.FlowDirection = FlowDirection.RightToLeft;
            Button close = new Button { Text = "关闭", Width = 90, DialogResult = DialogResult.OK };
            Button copyDetails = new Button { Text = "复制完整记录", Width = 120 };
            Button copyCommand = new Button { Text = "复制命令申请", Width = 120 };
            copyDetails.Click += delegate { CopySelected(true); };
            copyCommand.Click += delegate { CopySelected(false); };
            actions.Controls.Add(close);
            actions.Controls.Add(copyDetails);
            actions.Controls.Add(copyCommand);
            root.Controls.Add(actions, 0, 3);

            Controls.Add(root);
            AcceptButton = close;
            RefreshRows();
        }

        private void RefreshRows()
        {
            string query = (_filter.Text ?? String.Empty).Trim();
            _list.BeginUpdate();
            _list.Items.Clear();
            for (int i = _entries.Count - 1; i >= 0; i--)
            {
                CommandHistoryEntry entry = _entries[i];
                string searchable = String.Join(" ", new[] {
                    entry.Id, entry.Executable, entry.WorkingDirectory,
                    entry.ApprovalStatus, entry.Failure,
                    entry.StandardOutput, entry.StandardError
                }) + " " + String.Join(" ", entry.Arguments ?? new List<string>());
                if (query.Length > 0 && searchable.IndexOf(query, StringComparison.OrdinalIgnoreCase) < 0)
                    continue;
                ListViewItem row = new ListViewItem(entry.Timestamp.ToString("yyyy-MM-dd HH:mm:ss"));
                row.SubItems.Add(entry.Id ?? String.Empty);
                row.SubItems.Add(entry.Executable ?? String.Empty);
                row.SubItems.Add(entry.ApprovalStatus ?? String.Empty);
                row.SubItems.Add(entry.ExitCode.HasValue ? entry.ExitCode.Value.ToString() : "-");
                row.SubItems.Add(entry.DurationSeconds.ToString("0.0"));
                row.Tag = entry;
                _list.Items.Add(row);
            }
            _list.EndUpdate();
            if (_list.Items.Count > 0) _list.Items[0].Selected = true;
            else _details.Clear();
        }

        private CommandHistoryEntry SelectedEntry()
        {
            return _list.SelectedItems.Count == 0 ? null : _list.SelectedItems[0].Tag as CommandHistoryEntry;
        }

        private void ShowSelectedDetails()
        {
            CommandHistoryEntry entry = SelectedEntry();
            if (entry == null) { _details.Clear(); return; }
            StringBuilder text = new StringBuilder();
            text.AppendLine(entry.BuildCommandText());
            text.AppendLine("时间：" + entry.Timestamp.ToString("yyyy-MM-dd HH:mm:ss"));
            text.AppendLine("审批：" + entry.ApprovalStatus);
            text.AppendLine("退出代码：" + (entry.ExitCode.HasValue ? entry.ExitCode.Value.ToString() : "无"));
            text.AppendLine("耗时：" + entry.DurationSeconds.ToString("0.0") + " 秒");
            text.AppendLine("超时：" + entry.TimedOut + "；取消：" + entry.WasCancelled);
            if (!String.IsNullOrWhiteSpace(entry.Failure)) text.AppendLine("异常：" + entry.Failure);
            text.AppendLine();
            text.AppendLine("========== stdout ==========");
            text.AppendLine(entry.StandardOutput ?? String.Empty);
            text.AppendLine("========== stderr ==========");
            text.AppendLine(entry.StandardError ?? String.Empty);
            _details.Text = text.ToString();
        }

        private void CopySelected(bool includeOutput)
        {
            CommandHistoryEntry entry = SelectedEntry();
            if (entry == null) return;
            try
            {
                string value = includeOutput ? _details.Text : entry.BuildCommandText();
                Clipboard.SetText(value);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "复制失败：" + ex.Message, "剪贴板错误",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }
    }
}
