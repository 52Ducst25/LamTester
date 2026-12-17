using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Drawing.Design;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace LamTester.UI
{
    /// <summary>Kiểu chữ trong phần hướng dẫn. Mỗi lúc chỉ có 1 màu.</summary>
    [Flags]
    public enum TextMark
    {
        None = 0, Bold = 1, Italic = 2, Underline = 4, Big = 8, Highlight = 16,
        Red = 32, Green = 64, Blue = 128, Orange = 256,
        Colors = Red | Green | Blue | Orange
    }

    public sealed class TextRun
    {
        public TextRun(string text, TextMark mark)
        {
            Text = text;
            Mark = mark;
        }

        public string Text { get; private set; }
        public TextMark Mark { get; private set; }
    }

    /// <summary>
    /// Chữ hướng dẫn có định dạng. Lưu ngay trong chuỗi của module bằng thẻ: [b]đậm[/b] [i] [u] [big] [mark] [red] [green] [blue] [orange].
    /// Chữ không có thẻ (mọi quy trình cũ) hiện y như trước. Log test và danh sách chỉ dùng phần chữ (Plain).
    /// </summary>
    public static class RichText
    {
        private static readonly Dictionary<string, TextMark> Tags = new Dictionary<string, TextMark>(StringComparer.OrdinalIgnoreCase)
        {
            { "b", TextMark.Bold }, { "i", TextMark.Italic }, { "u", TextMark.Underline }, { "big", TextMark.Big }, { "mark", TextMark.Highlight },
            { "red", TextMark.Red }, { "green", TextMark.Green }, { "blue", TextMark.Blue }, { "orange", TextMark.Orange }
        };

        private static readonly Regex TagRx = new Regex(@"\[(/?)(b|i|u|big|mark|red|green|blue|orange)\]", RegexOptions.Compiled);

        public static bool HasMarks(string s)
        {
            return s != null && TagRx.IsMatch(s);
        }

        /// <summary>Chỉ phần chữ, bỏ mọi thẻ.</summary>
        public static string Plain(string s)
        {
            return s == null ? "" : TagRx.Replace(s, "");
        }

        public static List<TextRun> Parse(string s)
        {
            var runs = new List<TextRun>();
            s = s ?? "";
            var mark = TextMark.None;
            int at = 0;
            foreach (Match m in TagRx.Matches(s))
            {
                if (m.Index > at) runs.Add(new TextRun(s.Substring(at, m.Index - at), mark));
                TextMark t = Tags[m.Groups[2].Value];
                if (m.Groups[1].Length > 0) mark &= ~t;
                else mark = ((t & TextMark.Colors) != 0 ? mark & ~TextMark.Colors : mark) | t;
                at = m.Index + m.Length;
            }
            if (at < s.Length) runs.Add(new TextRun(s.Substring(at), mark));
            return runs;
        }

        /// <summary>Ngược với Parse.</summary>
        public static string ToText(IEnumerable<TextRun> runs)
        {
            var sb = new StringBuilder();
            var now = TextMark.None;
            foreach (TextRun r in runs.Concat(new[] { new TextRun("", TextMark.None) }))
            {
                foreach (KeyValuePair<string, TextMark> t in Tags.Reverse())
                {
                    if ((now & t.Value) != 0 && (r.Mark & t.Value) == 0) sb.Append("[/" + t.Key + "]");
                }
                foreach (KeyValuePair<string, TextMark> t in Tags)
                {
                    if ((now & t.Value) == 0 && (r.Mark & t.Value) != 0) sb.Append("[" + t.Key + "]");
                }
                // chữ gõ tay trông giống thẻ ("[b]"): chèn 1 thẻ đóng vô hại sau dấu [ để lúc đọc lại vẫn là chữ
                string idle = (r.Mark & TextMark.Red) != 0 ? "[/green]" : "[/red]";
                sb.Append(TagRx.Replace(r.Text, m => "[" + idle + m.Value.Substring(1)));
                now = r.Mark;
            }
            return sb.ToString();
        }

        public static Color ColorOf(TextMark m, Color normal)
        {
            if ((m & TextMark.Red) != 0) return Theme.Fail;
            if ((m & TextMark.Green) != 0) return Theme.Pass;
            if ((m & TextMark.Blue) != 0) return Theme.Primary;
            return (m & TextMark.Orange) != 0 ? Theme.Warn : normal;
        }

        public static readonly Color HighlightColor = Color.FromArgb(255, 235, 59);

        private static readonly Dictionary<string, Font> Fonts = new Dictionary<string, Font>();

        /// <summary>Font của 1 đoạn chữ. Giữ lại dùng chung, không được Dispose.</summary>
        public static Font FontOf(TextMark m, Font normal)
        {
            FontStyle style = normal.Style;
            if ((m & TextMark.Bold) != 0) style |= FontStyle.Bold;
            if ((m & TextMark.Italic) != 0) style |= FontStyle.Italic;
            if ((m & TextMark.Underline) != 0) style |= FontStyle.Underline;
            float size = (m & TextMark.Big) != 0 ? (float)Math.Round(normal.SizeInPoints * 1.4f) : normal.SizeInPoints;
            string key = normal.Name + "|" + size + "|" + (int)style;
            Font f;
            if (!Fonts.TryGetValue(key, out f)) Fonts[key] = f = new Font(normal.FontFamily, size, style, GraphicsUnit.Point);
            return f;
        }
    }

    /// <summary>Nhãn tự xuống dòng cho chữ có định dạng. Bề rộng do khung chứa đặt, chiều cao tự tính.</summary>
    [DesignerCategory("Code")]
    public class RichLabel : Control
    {
        private const TextFormatFlags Flags = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;

        /// <summary>1 đoạn chữ cùng kiểu trên 1 dòng.</summary>
        private sealed class Piece
        {
            public string Text;
            public TextMark Mark;
            public int X, Y, Width, Height;
        }

        private readonly List<TextRun> _runs;
        private readonly List<Piece> _pieces = new List<Piece>();
        private int _laidOut = -1;

        public RichLabel(string text, Font font, Color color)
        {
            SetStyle(ControlStyles.SupportsTransparentBackColor | ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            SetStyle(ControlStyles.Selectable, false);
            TabStop = false;
            BackColor = Color.Transparent;
            Font = font;
            ForeColor = color;
            Margin = new Padding(0, 2, 0, 6);
            _runs = RichText.Parse((text ?? "").Replace("\r\n", "\n").Replace('\r', '\n').Replace("\t", "    "));
            Text = string.Concat(_runs.Select(r => r.Text));
            Width = 400;
        }

        // phải đo kèm Graphics: không có Graphics thì MeasureText bỏ qua NoPadding, mỗi từ bị cộng thừa vài điểm ảnh
        private static readonly Graphics Meter = Graphics.FromImage(new Bitmap(1, 1));

        private static int Measure(string s, Font f)
        {
            return s.Length == 0 ? 0 : TextRenderer.MeasureText(Meter, s, f, new Size(int.MaxValue, int.MaxValue), Flags).Width;
        }

        private int WidthOf(List<TextRun> word)
        {
            return word.Sum(r => Measure(r.Text, RichText.FontOf(r.Mark, Font)));
        }

        private static int Ascent(Font f)
        {
            return (int)Math.Round(f.Height * (double)f.FontFamily.GetCellAscent(f.Style) / f.FontFamily.GetLineSpacing(f.Style));
        }

        protected override void SetBoundsCore(int x, int y, int width, int height, BoundsSpecified specified)
        {
            if (_runs != null)
            {
                if (width != _laidOut) Arrange(width);
                height = _height;
            }
            base.SetBoundsCore(x, y, width, height, _runs != null ? specified | BoundsSpecified.Height : specified);
        }

        protected override void OnPaddingChanged(EventArgs e)
        {
            base.OnPaddingChanged(e);
            _laidOut = -1;
            SetBoundsCore(Left, Top, Width, Height, BoundsSpecified.Size);
        }

        private int _height;

        /// <summary>Chia chữ thành dòng theo bề rộng, tính chiều cao.</summary>
        private void Arrange(int width)
        {
            _laidOut = width;
            _pieces.Clear();
            int room = Math.Max(40, width - Padding.Horizontal);
            int y = Padding.Top;
            foreach (List<TextRun> paragraph in Paragraphs())
            {
                string plain = string.Concat(paragraph.Select(r => r.Text));
                // dòng có dấu đầu dòng: các hàng sau thụt vào dưới chữ
                int indent = plain.StartsWith("• ") ? Measure("• ", RichText.FontOf(paragraph[0].Mark, Font)) : 0;
                var line = new List<Piece>();
                int x = 0;
                var space = new List<TextRun>(); // khoảng trắng chờ: chỉ vẽ khi từ sau nó nằm cùng dòng
                foreach (List<TextRun> word in Words(paragraph))
                {
                    if (word[0].Text[0] == ' ')
                    {
                        space = word;
                        continue;
                    }
                    if (line.Count > 0 && x > indent && x + WidthOf(space) + WidthOf(word) > room)
                    {
                        y = EndLine(line, y, true);
                        x = indent;
                        space.Clear();
                    }
                    foreach (TextRun r in space.Concat(word)) x = Append(line, r, x, room, indent, ref y);
                    space.Clear();
                }
                y = EndLine(line, y, true);
            }
            _height = Math.Max(Font.Height, y) + Padding.Bottom;
        }

        private int Append(List<Piece> line, TextRun r, int x, int room, int indent, ref int y)
        {
            Font f = RichText.FontOf(r.Mark, Font);
            string text = r.Text;
            while (text.Length > 0)
            {
                int n = text.Length;
                int w = Measure(text, f);
                if (x + w > room && text[0] != ' ')
                {
                    // 1 từ dài hơn cả dòng: cắt theo ký tự
                    while (n > 1 && x + Measure(text.Substring(0, n), f) > room) n--;
                    w = Measure(text.Substring(0, n), f);
                }
                Piece last = line.Count > 0 ? line[line.Count - 1] : null;
                if (last != null && last.Mark == r.Mark)
                {
                    last.Text += text.Substring(0, n);
                    last.Width += w;
                }
                else
                {
                    line.Add(new Piece { Text = text.Substring(0, n), Mark = r.Mark, X = x, Width = w });
                }
                x += w;
                text = text.Substring(n);
                if (text.Length > 0)
                {
                    y = EndLine(line, y, true);
                    x = indent;
                }
            }
            return x;
        }

        /// <summary>Đặt các đoạn của 1 dòng theo cùng 1 chân chữ, trả về y của dòng sau.</summary>
        private int EndLine(List<Piece> line, int y, bool keepEmpty)
        {
            if (line.Count == 0) return keepEmpty ? y + Font.Height : y;
            int ascent = line.Max(p => Ascent(RichText.FontOf(p.Mark, Font)));
            int bottom = y;
            foreach (Piece p in line)
            {
                Font f = RichText.FontOf(p.Mark, Font);
                p.X += Padding.Left;
                p.Y = y + ascent - Ascent(f);
                p.Height = f.Height;
                bottom = Math.Max(bottom, p.Y + p.Height);
                _pieces.Add(p);
            }
            line.Clear();
            return bottom;
        }

        private IEnumerable<List<TextRun>> Paragraphs()
        {
            var p = new List<TextRun>();
            foreach (TextRun r in _runs)
            {
                string[] parts = r.Text.Split('\n');
                for (int i = 0; i < parts.Length; i++)
                {
                    if (i > 0)
                    {
                        yield return p;
                        p = new List<TextRun>();
                    }
                    if (parts[i].Length > 0) p.Add(new TextRun(parts[i], r.Mark));
                }
            }
            yield return p;
        }

        /// <summary>Từ và khoảng trắng của 1 đoạn. 1 từ có thể gồm nhiều kiểu chữ ("[b]DS27[/b],") và không bị tách dòng ở giữa.</summary>
        private static IEnumerable<List<TextRun>> Words(List<TextRun> paragraph)
        {
            var word = new List<TextRun>();
            foreach (TextRun r in paragraph)
            {
                foreach (Match m in Regex.Matches(r.Text, " +|[^ ]+"))
                {
                    bool space = m.Value[0] == ' ';
                    if (word.Count > 0 && (space || word[0].Text[0] == ' '))
                    {
                        yield return word;
                        word = new List<TextRun>();
                    }
                    word.Add(new TextRun(m.Value, r.Mark));
                }
            }
            if (word.Count > 0) yield return word;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            foreach (Piece p in _pieces)
            {
                var r = new Rectangle(p.X, p.Y, p.Width, p.Height);
                if ((p.Mark & TextMark.Highlight) != 0 && Enabled)
                {
                    using (var b = new SolidBrush(RichText.HighlightColor)) e.Graphics.FillRectangle(b, r);
                }
                r.Width += 8; // chữ nghiêng nhô ra ngoài một chút
                TextRenderer.DrawText(e.Graphics, p.Text, RichText.FontOf(p.Mark, Font), r, Enabled ? RichText.ColorOf(p.Mark, ForeColor) : SystemColors.GrayText, Flags);
            }
        }

        protected override void OnEnabledChanged(EventArgs e)
        {
            base.OnEnabledChanged(e);
            Invalidate();
        }
    }

    /// <summary>Nút "..." của các mục chữ hướng dẫn: mở hộp soạn chữ có định dạng.</summary>
    public class RichTextEditor : UITypeEditor
    {
        public override UITypeEditorEditStyle GetEditStyle(ITypeDescriptorContext context)
        {
            return UITypeEditorEditStyle.Modal;
        }

        public override object EditValue(ITypeDescriptorContext context, IServiceProvider provider, object value)
        {
            string title = context != null && context.PropertyDescriptor != null ? context.PropertyDescriptor.DisplayName : "Text";
            return RichTextDialog.Edit(Form.ActiveForm, title, value as string) ?? value;
        }
    }
}
