using System;
using System.Drawing;
using System.Windows.Forms;

namespace LocalHarness.Windows
{
    internal sealed class FileChangePreviewDialog : Form
    {
        public FileChangePreviewDialog(string preview)
        {
            Text = "LocalHarness 文件变更预览";
            Width = 1100;
            Height = 760;
            MinimumSize = new Size(760, 500);
            StartPosition = FormStartPosition.CenterParent;

            RichTextBox view = new RichTextBox();
            view.Dock = DockStyle.Fill;
            view.ReadOnly = true;
            view.WordWrap = false;
            view.Font = new Font("Consolas", 9F);
            view.Text = preview ?? String.Empty;

            FlowLayoutPanel buttons = new FlowLayoutPanel();
            buttons.Dock = DockStyle.Bottom;
            buttons.Height = 48;
            buttons.FlowDirection = FlowDirection.RightToLeft;
            buttons.Padding = new Padding(8);

            Button apply = new Button();
            apply.Text = "确认应用变更";
            apply.Width = 130;
            apply.DialogResult = DialogResult.OK;

            Button cancel = new Button();
            cancel.Text = "取消";
            cancel.Width = 100;
            cancel.DialogResult = DialogResult.Cancel;

            buttons.Controls.Add(apply);
            buttons.Controls.Add(cancel);
            Controls.Add(view);
            Controls.Add(buttons);
            AcceptButton = apply;
            CancelButton = cancel;
        }
    }
}