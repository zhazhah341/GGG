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
        private readonly CheckBox _l3;

        public bool EnableL0 { get { return _l0.Checked; } }
        public bool EnableL1 { get { return _l1.Checked; } }
        public bool EnableL2 { get { return _l2.Checked; } }
        public bool EnableL3 { get { return _l3.Checked; } }

        public CommandAutoApprovalSettingsForm(bool l0, bool l1, bool l2, bool l3)
        {
            Text = "自动审批策略";
            Width = 560;
            Height = 470;
            MinimumSize = new Size(540, 430);
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;

            TableLayoutPanel root = new TableLayoutPanel();
            root.Dock = DockStyle.Fill;
            root.Padding = new Padding(14);
            root.ColumnCount = 1;
            root.RowCount = 7;
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 58));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 58));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 58));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 58));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 46));

            Label intro = new Label
            {
                Text = "仅对 Git/.NET 内置命令、受限参数和目标路径自动审批。L0-L2 限于工作区；L3 扩展到当前用户普通目录，敏感目录和系统位置仍需人工审批。",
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
            _l3 = new CheckBox { Text = "L3 · 全局普通操作（当前用户普通目录内 Git 查询/暂存、dotnet build/test）", Checked = l3, Dock = DockStyle.Fill, AutoSize = true };
            root.Controls.Add(_l3, 0, 4);

            Label warning = new Label
            {
                Text = "注意：L1/L3 构建/测试可能执行项目自定义目标；L2 清理/恢复可能删除未提交内容。请仅对可信工作区启用。L3 仅限当前用户配置文件中的普通目录，并排除 AppData、凭据/密钥目录、重解析点及系统位置。安装下载、注册表、提权和安全防护变更不会自动批准。",
                Dock = DockStyle.Fill,
                ForeColor = Color.DarkRed,
                TextAlign = ContentAlignment.MiddleLeft
            };
            root.Controls.Add(warning, 0, 5);

            FlowLayoutPanel buttons = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft };
            Button save = new Button { Text = "应用到本次会话", Width = 130, DialogResult = DialogResult.OK };
            Button cancel = new Button { Text = "取消", Width = 90, DialogResult = DialogResult.Cancel };
            buttons.Controls.Add(save);
            buttons.Controls.Add(cancel);
            root.Controls.Add(buttons, 0, 6);

            Controls.Add(root);
            AcceptButton = save;
            CancelButton = cancel;
        }
    }
}