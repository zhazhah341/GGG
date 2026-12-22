using System;
using System.Drawing;
using System.Text;
using System.Windows.Forms;
using LocalHarness.Tools;

namespace LocalHarness.Windows
{
    public sealed class CommandApprovalForm : Form
    {
        private readonly CheckBox _enableSessionAutoApprove;

        public bool EnableSessionAutoApprove { get { return _enableSessionAutoApprove.Checked; } }

        public CommandApprovalForm(CommandRequest request)
        {
            if (request == null) throw new ArgumentNullException("request");
            Text = "本地命令执行审批";
            Width = 820;
            Height = 620;
            MinimumSize = new Size(680, 500);
            StartPosition = FormStartPosition.CenterParent;

            TableLayoutPanel layout = new TableLayoutPanel();
            layout.Dock = DockStyle.Fill;
            layout.Padding = new Padding(12);
            layout.ColumnCount = 1;
            layout.RowCount = 6;
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 78));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 58));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 38));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 46));

            Label warning = new Label();
            warning.Text = "请检查完整命令。批准后将以当前 LocalHarness Windows 用户权限执行，不会自动请求管理员权限。";
            warning.Dock = DockStyle.Fill;
            warning.ForeColor = Color.DarkRed;
            warning.TextAlign = ContentAlignment.MiddleLeft;
            layout.Controls.Add(warning, 0, 0);

            Label reason = new Label();
            reason.Text = "申请编号：" + request.Id + Environment.NewLine +
                "申请原因：" + request.Reason + Environment.NewLine +
                "超时限制：" + request.TimeoutSeconds + " 秒";
            reason.Dock = DockStyle.Fill;
            reason.TextAlign = ContentAlignment.MiddleLeft;
            layout.Controls.Add(reason, 0, 1);

            RichTextBox details = new RichTextBox();
            details.Dock = DockStyle.Fill;
            details.ReadOnly = true;
            details.WordWrap = true;
            details.Font = new Font("Consolas", 10F);
            details.BackColor = SystemColors.Window;
            StringBuilder text = new StringBuilder();
            text.AppendLine("程序：");
            text.AppendLine(request.Executable);
            text.AppendLine();
            text.AppendLine("参数（逐项传递；执行器不会自动拼接 shell 命令）：");
            for (int i = 0; i < request.Arguments.Count; i++)
                text.AppendLine("[" + i + "] " + request.Arguments[i]);
            text.AppendLine();
            text.AppendLine("工作目录：");
            text.AppendLine(request.WorkingDirectory);
            text.AppendLine();
            text.AppendLine("执行身份：当前 Windows 用户（不自动提权）");
            string executableName = System.IO.Path.GetFileName(request.Executable).ToLowerInvariant();
            if (executableName == "cmd.exe" || executableName == "powershell.exe" ||
                executableName == "pwsh.exe" || executableName == "bash.exe" ||
                executableName == "wscript.exe" || executableName == "cscript.exe")
            {
                text.AppendLine();
                text.AppendLine("高风险提示：此请求启动命令解释器/脚本宿主，请逐项检查参数和脚本路径。");
            }
            details.Text = text.ToString();
            layout.Controls.Add(details, 0, 2);

            Label note = new Label();
            note.Text = "注意：命令仍可访问当前用户本身有权限访问的其他目录和资源。请勿批准来源不明或无法理解的命令。";
            note.Dock = DockStyle.Fill;
            note.TextAlign = ContentAlignment.MiddleLeft;
            note.ForeColor = Color.DarkOrange;
            layout.Controls.Add(note, 0, 3);

            _enableSessionAutoApprove = new CheckBox();
            _enableSessionAutoApprove.Text = "批准此命令后，启用本次程序会话的标准权限自动审批（包括写入、修改、删除）";
            _enableSessionAutoApprove.Dock = DockStyle.Fill;
            _enableSessionAutoApprove.AutoSize = true;
            _enableSessionAutoApprove.ForeColor = Color.DarkRed;
            layout.Controls.Add(_enableSessionAutoApprove, 0, 4);

            FlowLayoutPanel buttons = new FlowLayoutPanel();
            buttons.Dock = DockStyle.Fill;
            buttons.FlowDirection = FlowDirection.RightToLeft;
            buttons.Padding = new Padding(4);
            Button deny = new Button();
            deny.Text = "拒绝";
            deny.Width = 100;
            deny.DialogResult = DialogResult.Cancel;
            Button approve = new Button();
            approve.Text = "批准并执行";
            approve.Width = 130;
            approve.DialogResult = DialogResult.OK;
            buttons.Controls.Add(deny);
            buttons.Controls.Add(approve);
            layout.Controls.Add(buttons, 0, 5);

            Controls.Add(layout);
            AcceptButton = approve;
            CancelButton = deny;
        }
    }
}
