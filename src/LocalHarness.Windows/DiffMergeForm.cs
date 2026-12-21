using System;
using System.Drawing;
using System.Windows.Forms;

namespace LocalHarness.Windows
{
    public sealed class DiffMergeForm : Form
    {
        private readonly TextBox _merged;
        public string MergedContent { get { return _merged.Text; } }

        public DiffMergeForm(string path, string localContent, string generatedContent)
        {
            Text = "Diff / 合并 - " + path;
            Width = 1200; Height = 820; MinimumSize = new Size(800, 600);
            StartPosition = FormStartPosition.CenterParent;

            Label hint = new Label();
            hint.Text = "左侧本地版本，右侧网页版本，下方编辑合并结果；确认后保存并备份原文件。";
            hint.Dock = DockStyle.Top; hint.Height = 34;
            Controls.Add(hint);

            TableLayoutPanel grid = new TableLayoutPanel();
            grid.Dock = DockStyle.Top; grid.Height = 260; grid.ColumnCount = 2; grid.RowCount = 2;
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            Label left = new Label(); left.Text = "本地文件";
            Label right = new Label(); right.Text = "网页回复";
            grid.Controls.Add(left, 0, 0); grid.Controls.Add(right, 1, 0);
            grid.Controls.Add(CreateView(localContent, true), 0, 1);
            grid.Controls.Add(CreateView(generatedContent, true), 1, 1);
            Controls.Add(grid);

            Label mergedLabel = new Label();
            mergedLabel.Text = "合并结果（可编辑，默认采用网页版本）";
            mergedLabel.Dock = DockStyle.Top; mergedLabel.Height = 26;
            Controls.Add(mergedLabel);
            _merged = CreateView(generatedContent, false);
            _merged.Dock = DockStyle.Fill;
            Controls.Add(_merged);

            FlowLayoutPanel buttons = new FlowLayoutPanel();
            buttons.Dock = DockStyle.Bottom; buttons.Height = 48;
            buttons.FlowDirection = FlowDirection.RightToLeft;
            Button cancel = new Button(); cancel.Text = "取消"; cancel.DialogResult = DialogResult.Cancel;
            Button keep = new Button(); keep.Text = "保留本地"; keep.Click += delegate { _merged.Text = localContent; };
            Button use = new Button(); use.Text = "采用网页版本"; use.Click += delegate { _merged.Text = generatedContent; };
            Button apply = new Button(); apply.Text = "确认合并并保存"; apply.DialogResult = DialogResult.OK;
            buttons.Controls.Add(cancel); buttons.Controls.Add(keep); buttons.Controls.Add(use); buttons.Controls.Add(apply);
            Controls.Add(buttons);
            AcceptButton = apply; CancelButton = cancel;
        }

        private static TextBox CreateView(string value, bool readOnly)
        {
            TextBox box = new TextBox();
            box.Multiline = true; box.ReadOnly = readOnly; box.WordWrap = false;
            box.ScrollBars = ScrollBars.Both; box.Font = new Font("Consolas", 9F);
            box.Text = value ?? String.Empty; box.Dock = DockStyle.Fill;
            return box;
        }
    }
}