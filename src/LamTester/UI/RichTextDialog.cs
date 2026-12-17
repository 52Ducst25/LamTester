using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace LamTester.UI
{
    /// <summary>Hộp soạn chữ hướng dẫn: in đậm, nghiêng, gạch chân, chữ to, màu, tô nền, dấu đầu dòng, ký hiệu. Chữ hiện ra giống như công nhân sẽ thấy.</summary>
    [DesignerCategory("Code")]
    public class RichTextDialog : Form
    {
        [DllImport("user32.dll")]
        private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

        private const int WM_SETREDRAW = 0x000B;
        private static readonly Font Normal = Theme.Big;

        private readonly EditBox _box;
        private readonly Dictionary<TextMark, ToolStripButton> _buttons = new Dictionary<TextMark, ToolStripButton>();

        public RichTextDialog(string title, string text)
        {
            Text = title;
            Font = Theme.Base;
            StartPosition = FormStartPosition.CenterParent;
            Size = new Size(860, 480);
            MinimumSize = new Size(640, 320);
            MinimizeBox = false;
            ShowInTaskbar = false;
            BackColor = Color.White;

            var frame = new Panel();
            frame.Dock = DockStyle.Fill;
            frame.Padding = new Padding(10, 8, 6, 4);
            Controls.Add(frame);
            _box = new EditBox();
            _box.Dock = DockStyle.Fill;
            _box.BorderStyle = BorderStyle.None;
            _box.Font = Normal;
            _box.ForeColor = Theme.Text;
            _box.HideSelection = false;
            _box.DetectUrls = false;
            _box.ScrollBars = RichTextBoxScrollBars.Vertical;
            _box.Mark = Toggle;
            _box.SelectionChanged += (s, e) => ShowState();
            frame.Controls.Add(_box);

            var bar = new ToolStrip();
            bar.GripStyle = ToolStripGripStyle.Hidden;
            bar.Padding = new Padding(8, 4, 8, 4);
            bar.BackColor = Theme.Back;
            bar.Font = Theme.Big;
            Controls.Add(bar);
            AddButton(bar, TextMark.Bold, "B", "Bold (Ctrl+B)", FontStyle.Bold, Theme.Text);
            AddButton(bar, TextMark.Italic, "I", "Italic (Ctrl+I)", FontStyle.Italic, Theme.Text);
            AddButton(bar, TextMark.Underline, "U", "Underline (Ctrl+U)", FontStyle.Underline, Theme.Text);
            AddButton(bar, TextMark.Big, "Big", "Bigger text", FontStyle.Regular, Theme.Text);
            bar.Items.Add(new ToolStripSeparator());
            AddButton(bar, TextMark.Red, "Red", "Red text", FontStyle.Bold, RichText.ColorOf(TextMark.Red, Theme.Text));
            AddButton(bar, TextMark.Green, "Green", "Green text", FontStyle.Bold, RichText.ColorOf(TextMark.Green, Theme.Text));
            AddButton(bar, TextMark.Blue, "Blue", "Blue text", FontStyle.Bold, RichText.ColorOf(TextMark.Blue, Theme.Text));
            AddButton(bar, TextMark.Orange, "Orange", "Orange text", FontStyle.Bold, RichText.ColorOf(TextMark.Orange, Theme.Text));
            AddButton(bar, TextMark.Highlight, "Highlight", "Yellow background", FontStyle.Regular, Theme.Text);
            bar.Items.Add(new ToolStripSeparator());
            var list = new ToolStripButton("• List");
            list.ToolTipText = "Bullet in front of each selected line";
            list.Click += (s, e) => ToggleBullets();
            bar.Items.Add(list);
            var symbols = new ToolStripDropDownButton("Symbol");
            foreach (string c in new[] { "Ω", "µ", "°", "±", "≤", "≥", "→", "✔", "✘", "⚠" })
            {
                string symbol = c;
                symbols.DropDownItems.Add(symbol, null, (s, e) => { _box.SelectedText = symbol; _box.Focus(); });
            }
            bar.Items.Add(symbols);
            var clear = new ToolStripButton("Clear format");
            clear.ToolTipText = "Normal text again";
            clear.Click += (s, e) => { Apply(_ => TextMark.None); _box.Focus(); };
            bar.Items.Add(clear);

            var bottom = new FlowLayoutPanel();
            bottom.Dock = DockStyle.Bottom;
            bottom.Height = 58;
            bottom.FlowDirection = FlowDirection.RightToLeft;
            bottom.Padding = new Padding(8, 8, 8, 0);
            Controls.Add(bottom);
            Button cancel = UiUtil.NeutralButton("Cancel", 110, 40);
            cancel.DialogResult = DialogResult.Cancel;
            bottom.Controls.Add(cancel);
            Button ok = UiUtil.PrimaryButton("OK", 130, 40);
            ok.DialogResult = DialogResult.OK;
            bottom.Controls.Add(ok);
            Label tip = UiUtil.MakeLabel("Select some text, then press a button above.", Theme.Base, Theme.Muted);
            tip.Margin = new Padding(8, 12, 16, 0);
            bottom.Controls.Add(tip);
            CancelButton = cancel;

            // RichTextBox mất định dạng khi cửa sổ điều khiển được tạo lại: chỉ nạp chữ sau khi đã có handle
            IntPtr h = _box.Handle;
            Fill(text);
        }

        /// <summary>Mở hộp soạn chữ. null = người dùng bấm Cancel.</summary>
        public static string Edit(IWin32Window owner, string title, string text)
        {
            using (var f = new RichTextDialog(title, text))
            {
                // phải đọc lúc cửa sổ còn mở: đóng rồi thì RichTextBox đổi dấu gạch dài "–" thành "-"
                string value = null;
                f.FormClosing += (s, e) => { if (f.DialogResult == DialogResult.OK) value = f.Value; };
                return f.ShowDialog(owner) == DialogResult.OK ? value : null;
            }
        }

        private void AddButton(ToolStrip bar, TextMark mark, string text, string tip, FontStyle style, Color color)
        {
            var b = new ToolStripButton(text);
            b.Font = new Font(Theme.Big, style);
            b.ForeColor = color;
            b.ToolTipText = tip;
            b.Click += (s, e) => { Toggle(mark); _box.Focus(); };
            bar.Items.Add(b);
            _buttons[mark] = b;
        }

        /// <summary>Như bấm nút OK (bài tự kiểm tra).</summary>
        internal void AcceptOk()
        {
            DialogResult = DialogResult.OK;
        }

        internal EditBox Box
        {
            get { return _box; }
        }

        // ------------------------------------------------------------------ Chuỗi có thẻ ↔ RichTextBox

        private void Fill(string text)
        {
            _box.Clear();
            foreach (TextRun r in RichText.Parse((text ?? "").Replace("\r\n", "\n").Replace('\r', '\n')))
            {
                int at = _box.TextLength;
                _box.AppendText(r.Text);
                _box.Select(at, _box.TextLength - at);
                SetMark(r.Mark);
            }
            _box.Select(0, 0);
            _box.ClearUndo();
            ShowState();
        }

        /// <summary>Nội dung hiện tại, dạng chuỗi có thẻ.</summary>
        public string Value
        {
            get
            {
                var runs = new List<TextRun>();
                int start = _box.SelectionStart, length = _box.SelectionLength;
                Quiet(() =>
                {
                    string text = _box.Text;
                    var marks = new TextMark[text.Length];
                    for (int i = 0; i < text.Length; i++)
                    {
                        _box.Select(i, 1);
                        marks[i] = MarkHere();
                    }
                    // dấu xuống dòng không mang kiểu chữ riêng: chỉ giữ kiểu mà chữ 2 bên cùng có, để thẻ đóng ngay cuối dòng
                    for (int i = 0; i < text.Length; i++)
                    {
                        if (text[i] == '\n') marks[i] = i > 0 && i + 1 < text.Length ? marks[i - 1] & marks[i + 1] : TextMark.None;
                    }
                    var sb = new StringBuilder();
                    var mark = TextMark.None;
                    for (int i = 0; i < text.Length; i++)
                    {
                        TextMark m = marks[i];
                        if (m != mark && sb.Length > 0)
                        {
                            runs.Add(new TextRun(sb.ToString(), mark));
                            sb.Clear();
                        }
                        mark = m;
                        sb.Append(text[i] == '\n' ? "\r\n" : text[i].ToString());
                    }
                    if (sb.Length > 0) runs.Add(new TextRun(sb.ToString(), mark));
                    _box.Select(start, length);
                });
                return RichText.ToText(runs);
            }
        }

        private bool _quiet;

        /// <summary>Đổi vùng chọn nhiều lần mà không nháy màn hình.</summary>
        private void Quiet(Action work)
        {
            _quiet = true;
            SendMessage(_box.Handle, WM_SETREDRAW, IntPtr.Zero, IntPtr.Zero);
            try
            {
                work();
            }
            finally
            {
                SendMessage(_box.Handle, WM_SETREDRAW, new IntPtr(1), IntPtr.Zero);
                _quiet = false;
                _box.Invalidate();
            }
        }

        private TextMark MarkHere()
        {
            var m = TextMark.None;
            Font f = _box.SelectionFont;
            if (f != null)
            {
                if (f.Bold) m |= TextMark.Bold;
                if (f.Italic) m |= TextMark.Italic;
                if (f.Underline) m |= TextMark.Underline;
                if (f.SizeInPoints > Normal.SizeInPoints + 1) m |= TextMark.Big;
            }
            if (_box.SelectionBackColor.ToArgb() == RichText.HighlightColor.ToArgb()) m |= TextMark.Highlight;
            int color = _box.SelectionColor.ToArgb();
            foreach (TextMark c in new[] { TextMark.Red, TextMark.Green, TextMark.Blue, TextMark.Orange })
            {
                if (RichText.ColorOf(c, Theme.Text).ToArgb() == color) m |= c;
            }
            return m;
        }

        private void SetMark(TextMark m)
        {
            _box.SelectionFont = RichText.FontOf(m, Normal);
            _box.SelectionColor = RichText.ColorOf(m, Theme.Text);
            _box.SelectionBackColor = (m & TextMark.Highlight) != 0 ? RichText.HighlightColor : _box.BackColor;
        }

        // ------------------------------------------------------------------ Nút

        /// <summary>Kiểu chữ của ký tự đầu vùng chọn (không chọn gì: kiểu của chữ sắp gõ).</summary>
        private TextMark Current()
        {
            if (_box.SelectionLength <= 1) return MarkHere();
            int start = _box.SelectionStart, length = _box.SelectionLength;
            var m = TextMark.None;
            Quiet(() =>
            {
                _box.Select(start, 1);
                m = MarkHere();
                _box.Select(start, length);
            });
            return m;
        }

        internal void Toggle(TextMark mark)
        {
            bool on = (Current() & mark) == 0;
            Apply(m => !on ? m & ~mark : ((mark & TextMark.Colors) != 0 ? m & ~TextMark.Colors : m) | mark);
        }

        /// <summary>Đổi kiểu chữ của vùng chọn. Làm từng đoạn để giữ các kiểu khác đang có (chữ đậm nằm giữa vùng tô đỏ...).</summary>
        private void Apply(Func<TextMark, TextMark> change)
        {
            if (_box.SelectionLength == 0)
            {
                SetMark(change(MarkHere()));
            }
            else
            {
                int start = _box.SelectionStart, length = _box.SelectionLength;
                Quiet(() =>
                {
                    int from = start;
                    _box.Select(from, 1);
                    TextMark mark = MarkHere();
                    for (int i = start + 1; i <= start + length; i++)
                    {
                        var m = TextMark.None;
                        if (i < start + length)
                        {
                            _box.Select(i, 1);
                            m = MarkHere();
                            if (m == mark) continue;
                        }
                        _box.Select(from, i - from);
                        SetMark(change(mark));
                        from = i;
                        mark = m;
                    }
                    _box.Select(start, length);
                });
            }
            ShowState();
        }

        internal void ToggleBullets()
        {
            string text = _box.Text;
            int start = _box.SelectionStart, end = start + _box.SelectionLength;
            var lines = new List<int>();
            int at = start == 0 ? 0 : text.LastIndexOf('\n', start - 1) + 1;
            while (true)
            {
                lines.Add(at);
                int next = at >= text.Length ? -1 : text.IndexOf('\n', at);
                if (next < 0 || next + 1 >= Math.Max(end, start + 1)) break;
                at = next + 1;
            }
            bool remove = lines.All(i => string.CompareOrdinal(text, i, "• ", 0, 2) == 0);
            Quiet(() =>
            {
                foreach (int i in Enumerable.Reverse(lines))
                {
                    bool has = string.CompareOrdinal(text, i, "• ", 0, 2) == 0;
                    if (has != remove) continue;
                    _box.Select(i, remove ? 2 : 0);
                    _box.SelectedText = remove ? "" : "• ";
                    if (remove) continue;
                    _box.Select(i, 2);
                    SetMark(TextMark.None);
                }
            });
            // trả lại vùng chọn / con trỏ: để dấu đầu dòng đang được chọn thì gõ tiếp sẽ xóa mất nó
            int stop = Math.Max(lines[0], end + _box.TextLength - text.Length);
            if (end > start) _box.Select(lines[0], stop - lines[0]);
            else _box.Select(stop, 0);
            _box.Focus();
        }

        private void ShowState()
        {
            if (_quiet || _buttons.Count == 0) return;
            TextMark m = Current();
            foreach (KeyValuePair<TextMark, ToolStripButton> b in _buttons) b.Value.Checked = (m & b.Key) != 0;
        }

        /// <summary>Ô soạn thảo: Ctrl+B / I / U, dán chỉ lấy chữ, bỏ các phím tắt định dạng khác của Windows (canh lề, giãn dòng...) vì không lưu được.</summary>
        internal sealed class EditBox : RichTextBox
        {
            public Action<TextMark> Mark;

            protected override bool ProcessCmdKey(ref Message m, Keys keyData)
            {
                Keys key = keyData & Keys.KeyCode;
                if (keyData == (Keys.Shift | Keys.Insert) || keyData == (Keys.Control | Keys.V))
                {
                    PastePlain();
                    return true;
                }
                if ((keyData & Keys.Control) != 0 && (keyData & Keys.Alt) == 0)
                {
                    switch (key)
                    {
                        case Keys.B: Mark(TextMark.Bold); return true;
                        case Keys.I: Mark(TextMark.Italic); return true;
                        case Keys.U: Mark(TextMark.Underline); return true;
                        case Keys.A:
                        case Keys.C:
                        case Keys.X:
                        case Keys.Y:
                        case Keys.Z:
                        case Keys.Home:
                        case Keys.End:
                        case Keys.Left:
                        case Keys.Right:
                        case Keys.Up:
                        case Keys.Down:
                        case Keys.Back:
                        case Keys.Delete:
                        case Keys.Insert:
                        case Keys.ControlKey:
                        case Keys.ShiftKey: break;
                        default: return true;
                    }
                }
                return base.ProcessCmdKey(ref m, keyData);
            }

            internal static string Clean(string s)
            {
                s = s.Replace('\v', '\n').Replace('\f', '\n').Replace('\x1E', '-').Replace("\t", " ");
                return new string(s.Where(c => System.Xml.XmlConvert.IsXmlChar(c) || char.IsSurrogate(c)).ToArray());
            }

            private void PastePlain()
            {
                try
                {
                    // ký tự điều khiển (ngắt trang, ngắt dòng của Word / PDF) không lưu được vào XML
                    if (Clipboard.ContainsText()) SelectedText = Clean(Clipboard.GetText());
                }
                catch (ExternalException)
                {
                    // chương trình khác đang giữ clipboard: bấm dán lại
                }
            }
        }
    }
}
