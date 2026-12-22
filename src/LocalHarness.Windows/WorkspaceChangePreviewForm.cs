using System;
using System.Drawing;
using System.Windows.Forms;

namespace LocalHarness.Windows
{
    public sealed class WorkspaceChangePreviewForm : Form
    {
        public WorkspaceChangePreviewForm(string preview)
        {
            Text = "本地文件变更预览";
            Width = 1000;
            Height = 760;
            MinimumSize = new Size(700, 500);
            StartPosition = FormStartPosition.CenterParent;

            Label warning = new Label();
            warning.Dock = DockStyle.Top;
            warning.Height = 42;
            warning.Padding = new Padding(10, 10, 10, 4);
            warning.Text = "请检查每个文件的当前内容与生成内容。此窗口不会执行代码。";
            Controls.Add(warning);

            TextBox content = new TextBox();
            content.Dock = DockStyle.Fill;
            content.Multiline = true;
            content.ReadOnly = true;
            content.WordWrap = false;
            content.ScrollBars = ScrollBars.Both;
            content.Font = new Font("Consolas", 9F);
            content.Text = preview ?? String.Empty;
            Controls.Add(content);

            FlowLayoutPanel buttons = new FlowLayoutPanel();
            buttons.Dock = DockStyle.Bottom;
            buttons.Height = 48;
            buttons.FlowDirection = FlowDirection.RightToLeft;
            buttons.Padding = new Padding(8);
            Button cancel = new Button();
            cancel.Text = "取消，不写入";
            cancel.Width = 130;
            cancel.DialogResult = DialogResult.No;
            Button apply = new Button();
            apply.Text = "确认应用变更";
            apply.Width = 140;
            apply.DialogResult = DialogResult.Yes;
            buttons.Controls.Add(cancel);
            buttons.Controls.Add(apply);
            Controls.Add(buttons);

            AcceptButton = apply;
            CancelButton = cancel;
        }
    }
}
