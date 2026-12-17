using System.ComponentModel;
using System.Drawing;
using System.Windows.Forms;
using LamTester.Hardware;
using LamTester.Hardware.Instruments;
using LamTester.Model;
using LamTester.Modules;

namespace LamTester.UI
{
    /// <summary>Xem thử 1 bước giống như công nhân sẽ thấy. Luôn dùng nguồn GIẢ LẬP, không đụng tới thiết bị thật.</summary>
    [DesignerCategory("Code")]
    public class StepPreviewForm : Form
    {
        private readonly StepView _view;
        private readonly SimulatedPowerSupply _psu = new SimulatedPowerSupply();
        private readonly InstrumentHub _instruments = new InstrumentHub(true);

        public StepPreviewForm(TestStep step, int index, int total)
        {
            Text = "Preview of step " + step.Number + " (simulation – no real equipment is controlled)";
            Font = Theme.Base;
            StartPosition = FormStartPosition.CenterParent;
            Size = new Size(1100, 800);
            ShowInTaskbar = false;
            BackColor = Theme.Back;

            var ctx = new RunContext();
            ctx.Psu = _psu;
            ctx.Uut = null;
            ctx.Instruments = _instruments;
            ctx.Settings = Session.Settings;
            ctx.Simulated = true;
            ctx.Preview = true;

            _view = new StepView(step, ctx, index, total);
            _view.Dock = DockStyle.Fill;
            Controls.Add(_view);

            var bar = new Panel();
            bar.Dock = DockStyle.Bottom;
            bar.Height = 64;
            bar.BackColor = Color.White;
            Controls.Add(bar);
            var hint = UiUtil.MakeLabel("", Theme.BigBold, Theme.Muted);
            hint.Location = new Point(14, 20);
            bar.Controls.Add(hint);
            Button close = UiUtil.PrimaryButton("Close", 140, 46);
            close.Anchor = AnchorStyles.Right | AnchorStyles.Top;
            close.Location = new Point(bar.Width - 154, 9);
            close.Click += (s, e) => Close();
            bar.Controls.Add(close);
            bar.Resize += (s, e) => close.Left = bar.Width - 154;

            _view.StateChanged += (s, e) =>
            {
                hint.Text = _view.IsBusy ? "Running..." : (_view.IsComplete ? "✔ Step complete (in a real test the NEXT button is now enabled)" : "Not complete");
                hint.ForeColor = _view.IsComplete ? Theme.Pass : Theme.Muted;
            };
            Shown += (s, e) => _view.Start();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            _view.CancelAll();
            base.OnFormClosing(e);
        }
    }
}
