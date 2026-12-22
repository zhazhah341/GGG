using System;
using System.Drawing;
using System.Windows.Forms;

namespace LocalHarness.Windows
{
    internal sealed class CommandAutoApprovalSettingsForm : Form
    {
        private readonly CheckBox _l0;
        private readonly CheckBox _l1;
        private readonly CheckBox _l2;

        public bool EnableL0 { get { return _l0.Checked; } }
        public bool EnableL1 { get { return _l1.Checked; } }
        public bool EnableL2 { get { return _l2.Checked; } }

        public CommandAutoApprovalSettingsForm(bool l0, bool l1, bool l2)
        {
            Text = "自动审批策略";
            Width = 560;
            Height = 390;
            MinimumSize = new Size(520, 350);
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;

            TableLayoutPanel root = new TableLayoutPanel();
            root.Dock = DockStyle.Fill;
            root.Padding = new Padding(14);
            root.ColumnCount = 1;
            root.RowCount = 6;
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 58));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 58));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 58));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 46));

            Label intro = new Label
            {
                Text = "仅对受信任安装目录中的 Git/dotnet 绝对路径、匹配参数和真实工作区目录自动审批。未命中规则、脚本宿主及工作区外命令始终逐条确认。",
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft
            };
            root.Controls.Add(intro, 0, 0);

            _l0 = new CheckBox { Text = "L0 · 安全只读（Git 查询、.NET 环境信息）", Checked = l0, Dock = DockStyle.Fill, AutoSize = true };
            _l1 = new CheckBox { Text = "L1 · 普通操作（工作区内 Git 暂存、dotnet build/test）", Checked = l1, Dock = DockStyle.Fill, AutoSize = true };
            _l2 = new CheckBox { Text = "L2 · 高风险操作（工作区内 Git clean/restore、dotnet clean）", Checked = l2, Dock = DockStyle.Fill, AutoSize = true };
            root.Controls.Add(_l0, 0, 1);
            root.Controls.Add(_l1, 0, 2);
            root.Controls.Add(_l2, 0, 3);

            Label warning = new Label
            {
                Text = "注意：L1 构建/测试可能执行项目自定义目标；L2 清理/恢复可能删除未提交内容。请仅对可信工作区启用。L3 系统级操作、安装下载、提权和安全防护变更不会自动批准。",
                Dock = DockStyle.Fill,
                ForeColor = Color.DarkRed,
                TextAlign = ContentAlignment.MiddleLeft
            };
            root.Controls.Add(warning, 0, 4);

            FlowLayoutPanel buttons = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft };
            Button save = new Button { Text = "应用到本次会话", Width = 130, DialogResult = DialogResult.OK };
            Button cancel = new Button { Text = "取消", Width = 90, DialogResult = DialogResult.Cancel };
            buttons.Controls.Add(save);
            buttons.Controls.Add(cancel);
            root.Controls.Add(buttons, 0, 5);

            Controls.Add(root);
            AcceptButton = save;
            CancelButton = cancel;
        }
    }
}