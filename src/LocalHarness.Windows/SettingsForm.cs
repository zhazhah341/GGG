using System;
using System.Drawing;
using System.Windows.Forms;

namespace LocalHarness.Windows
{
    public sealed class SettingsForm : Form
    {
        public SettingsForm(EventHandler workspaceHandler,
            EventHandler edgeProfileHandler, EventHandler logDirectoryHandler)
        {
            Text = "LocalHarness 设置";
            Width = 520;
            Height = 390;
            MinimumSize = new Size(480, 370);
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;

            TableLayoutPanel root = new TableLayoutPanel();
            root.Dock = DockStyle.Fill;
            root.Padding = new Padding(16);
            root.ColumnCount = 1;
            root.RowCount = 5;
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 76));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 76));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 76));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

            Label intro = new Label
            {
                Text = "配置 LocalHarness 使用的目录。更改会按原有设置流程保存。",
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft
            };
            root.Controls.Add(intro, 0, 0);
            root.Controls.Add(CreateSettingRow("工作区目录",
                "文件浏览、文件操作和工作区文件协议使用的根目录。", "选择工作区…",
                workspaceHandler), 0, 1);
            root.Controls.Add(CreateSettingRow("Edge 用户数据目录",
                "用于 LocalHarness 独立 Edge 配置，不修改日常浏览器配置。", "选择浏览器目录…",
                edgeProfileHandler), 0, 2);
            root.Controls.Add(CreateSettingRow("日志保存目录",
                "应用运行日志按日期写入文本文件。", "选择日志目录…",
                logDirectoryHandler), 0, 3);

            FlowLayoutPanel footer = new FlowLayoutPanel();
            footer.Dock = DockStyle.Fill;
            footer.FlowDirection = FlowDirection.RightToLeft;
            Button close = new Button
            {
                Text = "关闭",
                Width = 90,
                Height = 30,
                DialogResult = DialogResult.OK,
                Anchor = AnchorStyles.Right
            };
            footer.Controls.Add(close);
            root.Controls.Add(footer, 0, 4);

            Controls.Add(root);
            AcceptButton = close;
        }

        private static Control CreateSettingRow(string title, string description,
            string buttonText, EventHandler handler)
        {
            TableLayoutPanel row = new TableLayoutPanel();
            row.Dock = DockStyle.Fill;
            row.ColumnCount = 2;
            row.RowCount = 2;
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 150));
            row.RowStyles.Add(new RowStyle(SizeType.Absolute, 24));
            row.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

            Label heading = new Label
            {
                Text = title,
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft,
                Font = new Font(SystemFonts.DefaultFont, FontStyle.Bold)
            };
            Label detail = new Label
            {
                Text = description,
                Dock = DockStyle.Fill,
                ForeColor = SystemColors.GrayText,
                AutoEllipsis = true,
                TextAlign = ContentAlignment.MiddleLeft
            };
            row.Controls.Add(heading, 0, 0);
            row.Controls.Add(detail, 0, 1);

            Button choose = new Button
            {
                Text = buttonText,
                Size = new Size(138, 32),
                Anchor = AnchorStyles.Right | AnchorStyles.Top,
                Margin = new Padding(0)
            };
            if (handler != null) choose.Click += handler;
            row.Controls.Add(choose, 1, 1);
            return row;
        }
    }
}
