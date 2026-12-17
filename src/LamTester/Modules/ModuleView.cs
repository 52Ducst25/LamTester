using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Threading.Tasks;
using System.Windows.Forms;
using LamTester.Model;
using LamTester.UI;

namespace LamTester.Modules
{
    public enum ModuleStatus { Pending, Running, Pass, Fail, Done, Info, Warning }

    /// <summary>
    /// Giao diện của 1 module khi chạy test: 1 "thẻ" trắng, sọc màu bên trái báo trạng thái.
    /// Module con thêm control vào Body (xếp dọc), gọi NotifyChanged() khi trạng thái đổi.
    /// </summary>
    [DesignerCategory("Code")]
    public class ModuleView : UserControl
    {
        public const int StripWidth = 6;
        public static readonly Task Completed = Task.FromResult(0);

        private ModuleStatus _status = ModuleStatus.Pending;
        protected readonly FlowLayoutPanel Body;

        public event EventHandler StateChanged;

        public ModuleView()
        {
            DoubleBuffered = true;
            BackColor = Theme.Card;
            Font = Theme.Base;
            Padding = new Padding(StripWidth + 12, 10, 12, 10);
            Margin = new Padding(0, 0, 0, 10);
            Body = new FlowLayoutPanel();
            Body.FlowDirection = FlowDirection.TopDown;
            Body.WrapContents = false;
            Body.AutoSize = true;
            Body.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            Body.Location = new Point(Padding.Left, Padding.Top);
            Body.Margin = Padding.Empty;
            Body.BackColor = Color.Transparent;
            Body.SizeChanged += (s, e) => UpdateHeight();
            Controls.Add(Body);
            Height = 60;
        }

        // ---------- Trạng thái (module con override) ----------

        /// <summary>Module đã xong (cho phép bấm TIẾP).</summary>
        public virtual bool IsComplete
        {
            get { return true; }
        }

        /// <summary>Đang chạy (ví dụ đang gửi lệnh tới nguồn): khóa nút TIẾP.</summary>
        public virtual bool IsBusy
        {
            get { return false; }
        }

        /// <summary>Module tự chạy khi tới lượt (các module phía trên đã xong).</summary>
        public virtual bool IsAuto
        {
            get { return false; }
        }

        public bool Started { get; protected set; }

        /// <summary>Gọi khi tới lượt module tự chạy.</summary>
        public virtual Task RunAutoAsync()
        {
            Started = true;
            return Completed;
        }

        /// <summary>Kết quả để ghi log.</summary>
        public virtual List<ModuleResult> GetResults()
        {
            return new List<ModuleResult>();
        }

        /// <summary>Dừng mọi việc đang chạy (khi rời bước).</summary>
        public virtual void Cancel()
        {
        }

        /// <summary>Tự điền câu trả lời đúng mong đợi. Chỉ dùng cho chế độ tự kiểm tra (--selftest).</summary>
        public virtual void FillExpected()
        {
        }

        public ModuleStatus Status
        {
            get { return _status; }
        }

        protected void SetStatus(ModuleStatus s)
        {
            _status = s;
            Invalidate();
        }

        protected void NotifyChanged()
        {
            EventHandler h = StateChanged;
            if (h != null) h(this, EventArgs.Empty);
        }

        // ---------- Hàm dựng giao diện ----------

        protected Label AddWrapLabel(string text, Font font, Color color)
        {
            Label l = UiUtil.WrapLabel(text, font, color);
            Body.Controls.Add(l);
            return l;
        }

        /// <summary>Chữ hướng dẫn do Admin soạn (có thể in đậm, màu...).</summary>
        protected void AddText(string text, Font font, Color color)
        {
            Body.Controls.Add(UiUtil.TextBlock(text, font, color));
        }

        protected void AddHint(string text)
        {
            if (!string.IsNullOrWhiteSpace(text)) AddText(text, Theme.Base, Theme.Muted);
        }

        protected FlowLayoutPanel AddRow()
        {
            var row = new FlowLayoutPanel();
            row.FlowDirection = FlowDirection.LeftToRight;
            row.WrapContents = false;
            row.AutoSize = true;
            row.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            row.Margin = new Padding(0, 2, 0, 2);
            row.BackColor = Color.Transparent;
            Body.Controls.Add(row);
            return row;
        }

        protected PictureBox AddImage(string name)
        {
            Image img = AppPaths.LoadImage(name);
            if (img == null) return null;
            var pb = new PictureBox();
            pb.Image = img;
            pb.SizeMode = PictureBoxSizeMode.Zoom;
            int h = Math.Min(360, img.Height);
            int w = Math.Max(1, img.Width * h / Math.Max(1, img.Height));
            pb.Size = new Size(Math.Min(w, 900), h);
            pb.Margin = new Padding(0, 4, 0, 6);
            Body.Controls.Add(pb);
            return pb;
        }

        /// <summary>Nhãn ✔/✘ hiển thị kết quả.</summary>
        protected static void ShowVerdict(Label lbl, bool? pass, string passText, string failText)
        {
            if (pass == null) { lbl.Text = ""; return; }
            lbl.Text = pass.Value ? "✔ " + passText : "✘ " + failText;
            lbl.ForeColor = pass.Value ? Theme.Pass : Theme.Fail;
        }

        protected static Label VerdictLabel()
        {
            var l = UiUtil.MakeLabel("", Theme.BigBold, Theme.Pass);
            l.Margin = new Padding(10, 9, 4, 4);
            return l;
        }

        private void UpdateHeight()
        {
            int h = Body.Bottom + Padding.Bottom;
            if (Height != h) Height = h;
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            UiUtil.ApplyWrap(Body, Width - Padding.Horizontal - 4);
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            using (var b = new SolidBrush(StatusColor(_status)))
            {
                e.Graphics.FillRectangle(b, 0, 0, StripWidth, Height);
            }
            using (var p = new Pen(Theme.Border))
            {
                e.Graphics.DrawRectangle(p, 0, 0, Width - 1, Height - 1);
            }
        }

        public static Color StatusColor(ModuleStatus s)
        {
            switch (s)
            {
                case ModuleStatus.Running: return Theme.Running;
                case ModuleStatus.Pass: return Theme.Pass;
                case ModuleStatus.Done: return Theme.Pass;
                case ModuleStatus.Fail: return Theme.Fail;
                case ModuleStatus.Warning: return Theme.Fail;
                case ModuleStatus.Info: return Theme.Primary;
                default: return Theme.Pending;
            }
        }
    }
}
