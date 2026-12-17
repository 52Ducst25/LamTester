using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using LamTester.Data;

namespace LamTester.UI
{
    public enum FailChoice { Retry, Continue, Stop }

    /// <summary>Hiện khi bước có FAIL: Làm lại bước / Ghi FAIL và đi tiếp / Dừng test.</summary>
    [DesignerCategory("Code")]
    public class FailDialog : Form
    {
        public FailChoice Choice { get; private set; }

        public FailDialog(string stepTitle, IList<StepResultRow> fails, bool stopOnFail)
        {
            Text = "Step FAIL";
            Font = Theme.Base;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(640, 420);
            BackColor = Color.White;
            Choice = FailChoice.Retry;

            var head = new Label();
            head.Text = "✘  THIS STEP FAILED";
            head.Font = Theme.Title;
            head.ForeColor = Color.White;
            head.BackColor = Theme.Fail;
            head.TextAlign = ContentAlignment.MiddleLeft;
            head.Padding = new Padding(16, 0, 0, 0);
            head.SetBounds(0, 0, 640, 56);
            Controls.Add(head);

            var step = UiUtil.MakeLabel(UiUtil.Shorten(stepTitle, 110), Theme.BaseBold, Theme.Text);
            step.Location = new Point(16, 68);
            step.MaximumSize = new Size(608, 0);
            Controls.Add(step);

            var list = new ListBox();
            list.Font = Theme.Base;
            list.IntegralHeight = false;
            list.SetBounds(16, 100, 608, 190);
            foreach (StepResultRow r in fails)
            {
                list.Items.Add(r.Result.Label + (r.Result.HideExpected ? "" : "   expected: " + r.Result.Expected) +
                               "   observed: " + r.Result.Measured + " " + r.Result.Unit);
            }
            Controls.Add(list);

            var hint = UiUtil.MakeLabel(stopOnFail
                ? "This step is set to \"Stop the test on FAIL\": you can only repeat it or stop the test."
                : "Check your work / the probes again, then choose:", Theme.Base, stopOnFail ? Theme.Fail : Theme.Muted);
            hint.Location = new Point(16, 298);
            Controls.Add(hint);

            Button retry = UiUtil.PrimaryButton("↻  Repeat step", 200, 54);
            retry.Location = new Point(16, 340);
            retry.Click += (s, e) => Choose(FailChoice.Retry);
            Controls.Add(retry);

            Button cont = UiUtil.MakeButton("Record FAIL and continue", Theme.Warn, Color.White, 200, 54, Theme.BigBold);
            cont.Location = new Point(222, 340);
            cont.Enabled = !stopOnFail;
            cont.Click += (s, e) => Choose(FailChoice.Continue);
            Controls.Add(cont);

            Button stop = UiUtil.DangerButton("■  Stop test", 196, 54);
            stop.Location = new Point(428, 340);
            stop.Click += (s, e) => Choose(FailChoice.Stop);
            Controls.Add(stop);

            AcceptButton = retry;
        }

        private void Choose(FailChoice c)
        {
            Choice = c;
            DialogResult = DialogResult.OK;
        }
    }
}
