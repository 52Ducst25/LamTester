using System.ComponentModel;
using System.Drawing;
using System.Windows.Forms;

namespace LamTester.UI
{
    /// <summary>Khung cuộn xếp các control theo chiều dọc, mỗi control rộng bằng khung.
    /// Nhãn có Tag = "wrap" sẽ tự xuống dòng theo độ rộng.</summary>
    [DesignerCategory("Code")]
    public class VStackPanel : Panel
    {
        private bool _inLayout;

        public VStackPanel()
        {
            AutoScroll = true;
            Padding = new Padding(16, 12, 16, 16);
            UiUtil.SetDoubleBuffered(this);
        }

        public int Gap { get; set; }

        protected override void OnControlAdded(ControlEventArgs e)
        {
            base.OnControlAdded(e);
            e.Control.SizeChanged += ChildSizeChanged;
            PerformLayout();
        }

        protected override void OnControlRemoved(ControlEventArgs e)
        {
            e.Control.SizeChanged -= ChildSizeChanged;
            base.OnControlRemoved(e);
            PerformLayout();
        }

        private void ChildSizeChanged(object sender, System.EventArgs e)
        {
            if (!_inLayout) PerformLayout();
        }

        protected override void OnLayout(LayoutEventArgs levent)
        {
            base.OnLayout(levent);
            if (_inLayout) return;
            _inLayout = true;
            try
            {
                // Luôn chừa chỗ cho thanh cuộn dọc để không bị nhảy bề rộng
                int w = Width - Padding.Horizontal - SystemInformation.VerticalScrollBarWidth - 4;
                if (w < 150) w = 150;
                int y = Padding.Top;
                foreach (Control c in Controls)
                {
                    if (!c.Visible) continue;
                    if (c is Label && c.AutoSize)
                    {
                        if (c.MaximumSize.Width != w) c.MaximumSize = new Size(w, 0);
                    }
                    else if (c.Width != w)
                    {
                        c.Width = w;
                    }
                    var loc = new Point(Padding.Left + AutoScrollPosition.X, y + AutoScrollPosition.Y);
                    if (c.Location != loc) c.Location = loc;
                    y += c.Height + c.Margin.Bottom + Gap;
                }
                Size min = new Size(0, y + Padding.Bottom);
                if (AutoScrollMinSize != min) AutoScrollMinSize = min;
            }
            finally
            {
                _inLayout = false;
            }
        }
    }
}
