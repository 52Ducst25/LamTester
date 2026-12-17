using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;

namespace LamTester.UI
{
    /// <summary>Hàm tiện ích giao diện: tạo nút, nhãn tự xuống dòng, hộp thoại.</summary>
    public static class UiUtil
    {
        public const string WrapTag = "wrap";
        public const string Caption = "LAM Tester";

        public static Button MakeButton(string text, Color back, Color fore, int width, int height, Font font)
        {
            var b = new Button();
            b.Text = text;
            b.BackColor = back;
            b.ForeColor = fore;
            b.Font = font ?? Theme.BaseBold;
            b.FlatStyle = FlatStyle.Flat;
            b.FlatAppearance.BorderSize = 0;
            b.Size = new Size(width, height);
            b.Cursor = Cursors.Hand;
            b.Margin = new Padding(4);
            b.UseVisualStyleBackColor = false;
            return b;
        }

        public static Button PrimaryButton(string text, int width, int height)
        {
            return MakeButton(text, Theme.Primary, Color.White, width, height, Theme.BigBold);
        }

        public static Button DangerButton(string text, int width, int height)
        {
            return MakeButton(text, Theme.Fail, Color.White, width, height, Theme.BigBold);
        }

        public static Button NeutralButton(string text, int width, int height)
        {
            var b = MakeButton(text, Color.White, Theme.Text, width, height, Theme.Base);
            b.FlatAppearance.BorderSize = 1;
            b.FlatAppearance.BorderColor = Theme.Border;
            return b;
        }

        /// <summary>Nhãn tự xuống dòng (độ rộng được đặt lại khi khung chứa đổi kích thước).</summary>
        public static Label WrapLabel(string text, Font font, Color color)
        {
            var l = new Label();
            l.AutoSize = true;
            l.Text = text ?? "";
            l.Font = font;
            l.ForeColor = color;
            l.Tag = WrapTag;
            l.Margin = new Padding(0, 2, 0, 6);
            l.UseMnemonic = false;
            return l;
        }

        public static Label MakeLabel(string text, Font font, Color color)
        {
            var l = new Label();
            l.AutoSize = true;
            l.Text = text ?? "";
            l.Font = font;
            l.ForeColor = color;
            l.UseMnemonic = false;
            l.Margin = new Padding(0, 4, 8, 4);
            return l;
        }

        /// <summary>Chữ hướng dẫn tự xuống dòng: có định dạng (xem RichText) thì dùng RichLabel, chữ thường thì dùng nhãn như trước.</summary>
        public static Control TextBlock(string text, Font font, Color color)
        {
            return RichText.HasMarks(text) ? (Control)new RichLabel(text, font, color) : WrapLabel(text, font, color);
        }

        public static void ApplyWrap(Control root, int width)
        {
            if (width < 120) width = 120;
            foreach (Control c in root.Controls)
            {
                if (c is RichLabel)
                {
                    if (c.Width != width) c.Width = width;
                }
                else if (c is Label && WrapTag.Equals(c.Tag))
                {
                    if (c.MaximumSize.Width != width) c.MaximumSize = new Size(width, 0);
                }
                else if (c.HasChildren)
                {
                    ApplyWrap(c, width);
                }
            }
        }

        /// <summary>Nút lựa chọn (RadioButton dạng nút). Các nút cùng 1 khung chứa loại trừ nhau.</summary>
        public static RadioButton OptionButton(string text)
        {
            var r = new RadioButton();
            r.Appearance = Appearance.Button;
            r.Text = text;
            r.Font = Theme.BigBold;
            r.TextAlign = ContentAlignment.MiddleCenter;
            r.FlatStyle = FlatStyle.Flat;
            r.FlatAppearance.BorderColor = Theme.Border;
            r.FlatAppearance.CheckedBackColor = Theme.Primary;
            r.BackColor = Color.White;
            r.ForeColor = Theme.Text;
            r.AutoSize = false;
            int w = Math.Max(92, TextRenderer.MeasureText(text, Theme.BigBold).Width + 28);
            r.Size = new Size(w, 38);
            r.Margin = new Padding(3);
            r.Cursor = Cursors.Hand;
            r.UseMnemonic = false;
            r.CheckedChanged += (s, e) => { r.ForeColor = r.Checked ? Color.White : Theme.Text; };
            return r;
        }

        public static string[] Lines(string text)
        {
            if (string.IsNullOrEmpty(text)) return new string[0];
            return text.Replace("\r\n", "\n").Split('\n')
                .Select(x => x.Trim())
                .Where(x => x.Length > 0 && !x.StartsWith("#"))
                .ToArray();
        }

        public static string Shorten(string s, int max)
        {
            if (s == null) return "";
            s = s.Replace("\r", " ").Replace("\n", " ").Trim();
            return s.Length <= max ? s : s.Substring(0, max - 1) + "…";
        }

        public static bool TryParseNumber(string text, out double value)
        {
            text = (text ?? "").Trim().Replace(',', '.');
            return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
        }

        public static string Num(double v)
        {
            return v.ToString("0.###", CultureInfo.InvariantCulture);
        }

        /// <summary>Chữ mô tả của 1 giá trị enum (thuộc tính [Description]).</summary>
        public static string EnumText(Enum value)
        {
            FieldInfo f = value.GetType().GetField(value.ToString());
            var d = f == null ? null : (System.ComponentModel.DescriptionAttribute)Attribute.GetCustomAttribute(f, typeof(System.ComponentModel.DescriptionAttribute));
            return d != null ? d.Description : value.ToString();
        }

        private static int _openBoxes;

        /// <summary>Đang hiện hộp thông báo (Info/Error/Confirm). MessageBox vẫn chạy các việc BeginInvoke trong lúc chờ bấm,
        /// nên cửa sổ chính dùng cờ này để hoãn việc đổi trang (áp dụng dữ liệu đồng bộ...) cho tới khi hộp thông báo đóng.</summary>
        public static bool MessageBoxOpen
        {
            get { return _openBoxes > 0; }
        }

        private static DialogResult Show(IWin32Window owner, string msg, MessageBoxButtons buttons, MessageBoxIcon icon, MessageBoxDefaultButton def)
        {
            _openBoxes++;
            try
            {
                return MessageBox.Show(owner, msg, Caption, buttons, icon, def);
            }
            finally
            {
                _openBoxes--;
            }
        }

        public static void Info(IWin32Window owner, string msg)
        {
            Show(owner, msg, MessageBoxButtons.OK, MessageBoxIcon.Information, MessageBoxDefaultButton.Button1);
        }

        public static void Error(IWin32Window owner, string msg)
        {
            Show(owner, msg, MessageBoxButtons.OK, MessageBoxIcon.Error, MessageBoxDefaultButton.Button1);
        }

        public static bool Confirm(IWin32Window owner, string msg)
        {
            return Show(owner, msg, MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes;
        }

        public static void SetDoubleBuffered(Control c)
        {
            PropertyInfo p = typeof(Control).GetProperty("DoubleBuffered", BindingFlags.Instance | BindingFlags.NonPublic);
            if (p != null) p.SetValue(c, true, null);
        }

        public static void StyleGrid(DataGridView g)
        {
            g.ReadOnly = true;
            g.AllowUserToAddRows = false;
            g.AllowUserToDeleteRows = false;
            g.AllowUserToResizeRows = false;
            g.RowHeadersVisible = false;
            g.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
            g.MultiSelect = false;
            g.BackgroundColor = Color.White;
            g.BorderStyle = BorderStyle.None;
            g.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.DisplayedCells;
            g.EnableHeadersVisualStyles = false;
            g.ColumnHeadersDefaultCellStyle.BackColor = Theme.Primary;
            g.ColumnHeadersDefaultCellStyle.ForeColor = Color.White;
            g.ColumnHeadersDefaultCellStyle.Font = Theme.BaseBold;
            g.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.AutoSize;
            g.DefaultCellStyle.Font = Theme.Base;
            g.AlternatingRowsDefaultCellStyle.BackColor = Color.FromArgb(247, 249, 251);
            SetDoubleBuffered(g);
        }

        /// <summary>Tô màu ô theo kết quả PASS/FAIL.</summary>
        public static void ColorResultCell(DataGridViewCellFormattingEventArgs e)
        {
            string v = Convert.ToString(e.Value);
            if (v == "PASS") { e.CellStyle.ForeColor = Theme.Pass; e.CellStyle.Font = Theme.BaseBold; }
            else if (v == "FAIL") { e.CellStyle.ForeColor = Theme.Fail; e.CellStyle.Font = Theme.BaseBold; }
            else if (v == "STOPPED" || v == "INCOMPLETE" || v == "RUNNING") { e.CellStyle.ForeColor = Theme.Warn; e.CellStyle.Font = Theme.BaseBold; }
        }

        public static List<T> FindAll<T>(Control root) where T : Control
        {
            var list = new List<T>();
            foreach (Control c in root.Controls)
            {
                var t = c as T;
                if (t != null) list.Add(t);
                list.AddRange(FindAll<T>(c));
            }
            return list;
        }
    }
}
