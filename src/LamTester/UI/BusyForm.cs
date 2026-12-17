using System;
using System.ComponentModel;
using System.Drawing;
using System.Runtime.ExceptionServices;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace LamTester.UI
{
    /// <summary>
    /// Hộp "Đang ... vui lòng chờ": chạy việc có thể lâu (ổ mạng chung, sao lưu database...) trên luồng nền,
    /// để cửa sổ không bị treo ("Not Responding") và người dùng không bấm gì khác trong lúc chờ.
    /// Dùng: int v = BusyForm.Run(this, "Đang lưu...", () => ProcedureRepo.SaveNewVersion(...));
    /// Lỗi trong việc nền được ném lại nguyên vẹn ở chỗ gọi. Việc nền KHÔNG được đụng tới control giao diện.
    /// </summary>
    [DesignerCategory("Code")]
    public class BusyForm : Form
    {
        private readonly Func<object> _work;
        private object _result;
        private Exception _error;
        private bool _done;

        private BusyForm(string text, Func<object> work)
        {
            _work = work;
            Text = UiUtil.Caption;
            Font = Theme.Base;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            ControlBox = false;
            MinimizeBox = false;
            MaximizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(440, 110);
            BackColor = Color.White;

            var label = UiUtil.MakeLabel(text, Theme.BaseBold, Theme.Text);
            label.Location = new Point(20, 18);
            label.MaximumSize = new Size(400, 0);
            Controls.Add(label);

            var bar = new ProgressBar();
            bar.Style = ProgressBarStyle.Marquee;
            bar.MarqueeAnimationSpeed = 30;
            bar.SetBounds(20, 66, 400, 20);
            Controls.Add(bar);
        }

        protected override async void OnShown(EventArgs e)
        {
            base.OnShown(e);
            try
            {
                _result = await Task.Run(_work);
            }
            catch (Exception ex)
            {
                _error = ex;
            }
            _done = true;
            Close();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (!_done) e.Cancel = true; // không cho đóng (Alt+F4) khi việc nền chưa xong
            base.OnFormClosing(e);
        }

        /// <summary>Chạy work trên luồng nền, hiện hộp chờ (modal) cho tới khi xong. owner = null: hộp chờ giữa màn hình (lúc khởi động).</summary>
        public static T Run<T>(IWin32Window owner, string text, Func<T> work)
        {
            using (var f = new BusyForm(text, () => work()))
            {
                if (owner == null)
                {
                    f.StartPosition = FormStartPosition.CenterScreen;
                    f.ShowInTaskbar = true;
                    f.ShowDialog();
                }
                else
                {
                    f.ShowDialog(owner);
                }
                if (f._error != null) ExceptionDispatchInfo.Capture(f._error).Throw();
                return (T)f._result;
            }
        }

        public static void Run(IWin32Window owner, string text, Action work)
        {
            Run<object>(owner, text, () =>
            {
                work();
                return null;
            });
        }
    }
}
