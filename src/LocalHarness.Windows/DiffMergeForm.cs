using System;
using System.Drawing;
using System.Windows.Forms;

namespace LocalHarness.Windows
{
    public sealed class DiffMergeForm : Form
    {
        private readonly RichTextBox _merged;
        public string MergedContent { get { return _merged.Text; } }

        public DiffMergeForm(string path, string localContent, string generatedContent)
        {
            localContent = NormalizeLineEndings(localContent);
            generatedContent = NormalizeLineEndings(generatedContent);

            Text = "Diff / 合并 - " + path;
            Width = 1280;
            Height = 860;
            MinimumSize = new Size(900, 650);
            StartPosition = FormStartPosition.CenterParent;

            TableLayoutPanel layout = new TableLayoutPanel();
            layout.Dock = DockStyle.Fill;
            layout.ColumnCount = 1;
            layout.RowCount = 5;
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 38));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 52));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 48));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));

            Label hint = new Label();
            hint.Text = "上方左右对照本地版本和网页版本（保留真实换行）；下方编辑最终合并结果。";
            hint.Dock = DockStyle.Fill;
            hint.TextAlign = ContentAlignment.MiddleLeft;
            hint.Padding = new Padding(8, 0, 0, 0);
            layout.Controls.Add(hint, 0, 0);

            SplitContainer compare = new SplitContainer();
            compare.Dock = DockStyle.Fill;
            compare.Orientation = Orientation.Vertical;
            // SplitContainer 默认 SplitterDistance 通常为 150。
            // 不要在此时直接把 Panel1MinSize 提高到 250，否则设置最小宽度本身
            // 就可能因当前 SplitterDistance 越界而抛出异常。
            compare.Panel1MinSize = 100;
            compare.Panel2MinSize = 100;
            compare.Panel1.Controls.Add(CreateComparePane("本地文件", localContent, generatedContent, true));
            compare.Panel2.Controls.Add(CreateComparePane("网页回复", localContent, generatedContent, false));
            layout.Controls.Add(compare, 0, 1);

            Label mergedLabel = new Label();
            mergedLabel.Text = "合并结果（可编辑；默认采用网页版本）";
            mergedLabel.Dock = DockStyle.Fill;
            mergedLabel.TextAlign = ContentAlignment.MiddleLeft;
            mergedLabel.Padding = new Padding(8, 0, 0, 0);
            layout.Controls.Add(mergedLabel, 0, 2);

            _merged = CreateTextView(generatedContent, false);
            _merged.Dock = DockStyle.Fill;
            layout.Controls.Add(_merged, 0, 3);

            FlowLayoutPanel buttons = new FlowLayoutPanel();
            buttons.Dock = DockStyle.Fill;
            buttons.FlowDirection = FlowDirection.RightToLeft;
            buttons.Padding = new Padding(6);
            Button cancel = new Button();
            cancel.Text = "取消";
            cancel.DialogResult = DialogResult.Cancel;
            Button keep = new Button();
            keep.Text = "保留本地";
            keep.Click += delegate { _merged.Text = localContent; };
            Button use = new Button();
            use.Text = "采用网页版本";
            use.Click += delegate { _merged.Text = generatedContent; };
            Button apply = new Button();
            apply.Text = "确认合并并保存";
            apply.DialogResult = DialogResult.OK;
            buttons.Controls.Add(cancel);
            buttons.Controls.Add(keep);
            buttons.Controls.Add(use);
            buttons.Controls.Add(apply);
            layout.Controls.Add(buttons, 0, 4);

            Controls.Add(layout);
            Shown += delegate
            {
                // Shown 发生在初始布局之后；用 BeginInvoke 再延后一轮，
                // 确保 SplitContainer 已取得最终客户区宽度。
                try
                {
                    BeginInvoke(new Action(delegate
                    {
                        SetSafeSplitterDistance(compare);
                        if (compare.Width >= 504)
                        {
                            compare.Panel1MinSize = 250;
                            compare.Panel2MinSize = 250;
                            SetSafeSplitterDistance(compare);
                        }
                    }));
                }
                catch (InvalidOperationException)
                {
                    // 窗口正在关闭时无需再调整分栏。
                }
            };
            AcceptButton = apply;
            CancelButton = cancel;
        }

        private static void SetSafeSplitterDistance(SplitContainer splitter)
        {
            if (splitter == null || splitter.IsDisposed || !splitter.IsHandleCreated)
                return;

            int width = splitter.Width;
            int minimum = splitter.Panel1MinSize;
            // WinForms 的合法上限按 Width - Panel2MinSize 计算。
            int maximum = width - splitter.Panel2MinSize;

            // 布局尚未完成或可用宽度不足时，保持当前值，不强行设置。
            if (width <= 0 || maximum < minimum)
                return;

            int desired = width / 2;
            int safeDistance = Math.Max(minimum, Math.Min(desired, maximum));

            if (splitter.SplitterDistance != safeDistance)
            {
                try
                {
                    splitter.SplitterDistance = safeDistance;
                }
                catch (ArgumentOutOfRangeException)
                {
                    // 尺寸正在变化时可能出现短暂的布局竞态；下一次 Shown/布局调整再处理。
                }
            }
        }

        private sealed class DiffRow
        {
            public string Left;
            public string Right;
            public bool IsDelete;
            public bool IsInsert;
            public int LeftNumber;
            public int RightNumber;
        }

        private static Control CreateComparePane(string title, string value, string otherValue, bool isLeft)
        {
            TableLayoutPanel pane = new TableLayoutPanel();
            pane.Dock = DockStyle.Fill;
            pane.ColumnCount = 1;
            pane.RowCount = 2;
            pane.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            pane.RowStyles.Add(new RowStyle(SizeType.Absolute, 28));
            pane.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

            Label label = new Label();
            label.Text = title + "（" + CountLines(value) + " 行）";
            label.Dock = DockStyle.Fill;
            label.TextAlign = ContentAlignment.MiddleLeft;
            label.Padding = new Padding(6, 0, 0, 0);

            RichTextBox view = CreateTextView(String.Empty, true);
            view.Dock = DockStyle.Fill;
            AppendDiffRows(view, BuildDiffRows(isLeft ? value : otherValue, isLeft ? otherValue : value), isLeft);
            pane.Controls.Add(label, 0, 0);
            pane.Controls.Add(view, 0, 1);
            return pane;
        }

        private static System.Collections.Generic.List<DiffRow> BuildDiffRows(string leftText, string rightText)
        {
            string[] left = SplitLines(leftText);
            string[] right = SplitLines(rightText);
            int n = left.Length;
            int m = right.Length;

            // 避免超大文件导致 LCS 矩阵占用过多内存；超限时退化为逐行标记。
            if ((long)n * m > 2000000L)
            {
                System.Collections.Generic.List<DiffRow> fallback = new System.Collections.Generic.List<DiffRow>();
                int count = Math.Max(n, m);
                for (int i = 0; i < count; i++)
                {
                    bool hasLeft = i < n;
                    bool hasRight = i < m;
                    fallback.Add(new DiffRow
                    {
                        Left = hasLeft ? left[i] : String.Empty,
                        Right = hasRight ? right[i] : String.Empty,
                        IsDelete = hasLeft,
                        IsInsert = hasRight,
                        LeftNumber = hasLeft ? i + 1 : 0,
                        RightNumber = hasRight ? i + 1 : 0
                    });
                }
                return fallback;
            }

            int[,] lcs = new int[n + 1, m + 1];
            for (int i = n - 1; i >= 0; i--)
                for (int j = m - 1; j >= 0; j--)
                    lcs[i, j] = String.Equals(left[i], right[j], StringComparison.Ordinal)
                        ? lcs[i + 1, j + 1] + 1
                        : Math.Max(lcs[i + 1, j], lcs[i, j + 1]);

            System.Collections.Generic.List<DiffRow> rows = new System.Collections.Generic.List<DiffRow>();
            int x = 0, y = 0;
            while (x < n || y < m)
            {
                if (x < n && y < m && String.Equals(left[x], right[y], StringComparison.Ordinal))
                {
                    rows.Add(new DiffRow { Left = left[x], Right = right[y], LeftNumber = x + 1, RightNumber = y + 1 });
                    x++; y++;
                }
                else if (x < n && (y >= m || lcs[x + 1, y] >= lcs[x, y + 1]))
                {
                    rows.Add(new DiffRow { Left = left[x], Right = String.Empty, IsDelete = true, LeftNumber = x + 1 });
                    x++;
                }
                else
                {
                    rows.Add(new DiffRow { Left = String.Empty, Right = right[y], IsInsert = true, RightNumber = y + 1 });
                    y++;
                }
            }
            return rows;
        }

        private static string[] SplitLines(string value)
        {
            return (value ?? String.Empty).Replace("\r\n", "\n").Replace("\r", "\n").Split(new[] { "\n" }, StringSplitOptions.None);
        }

        private static void AppendDiffRows(RichTextBox box, System.Collections.Generic.List<DiffRow> rows, bool isLeft)
        {
            box.SuspendLayout();
            try
            {
                box.Clear();
                foreach (DiffRow row in rows)
                {
                    string line = isLeft ? row.Left : row.Right;
                    int lineNumber = isLeft ? row.LeftNumber : row.RightNumber;
                    bool changed = isLeft ? row.IsDelete : row.IsInsert;
                    string prefix = lineNumber > 0 ? lineNumber.ToString().PadLeft(5) + " | " : "      | ";
                    int start = box.TextLength + prefix.Length;
                    box.AppendText(prefix + line + Environment.NewLine);
                    if (changed)
                    {
                        box.Select(start, Math.Max(1, line.Length));
                        box.SelectionBackColor = isLeft ? Color.FromArgb(255, 220, 220) : Color.FromArgb(218, 242, 220);
                        box.SelectionColor = Color.FromArgb(80, 30, 30);
                    }
                }
                box.Select(0, 0);
                box.SelectionBackColor = box.BackColor;
                box.SelectionColor = box.ForeColor;
            }
            finally
            {
                box.ResumeLayout();
            }
        }

        private static RichTextBox CreateTextView(string value, bool readOnly)
        {
            RichTextBox box = new RichTextBox();
            box.Multiline = true;
            box.ReadOnly = readOnly;
            box.WordWrap = false;
            box.AcceptsTab = true;
            box.DetectUrls = false;
            box.ScrollBars = RichTextBoxScrollBars.Both;
            box.Font = new Font("Consolas", 10F);
            box.BackColor = readOnly ? SystemColors.Window : Color.White;
            box.HideSelection = false;
            box.Text = NormalizeLineEndings(value);
            return box;
        }

        private static string NormalizeLineEndings(string value)
        {
            return (value ?? String.Empty).Replace("\r\n", "\n").Replace("\r", "\n").Replace("\n", "\r\n");
        }

        private static int CountLines(string value)
        {
            if (String.IsNullOrEmpty(value)) return 1;
            return NormalizeLineEndings(value).Split(new[] { "\r\n" }, StringSplitOptions.None).Length;
        }
    }
}
