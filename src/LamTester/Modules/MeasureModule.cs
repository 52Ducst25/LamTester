using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing.Design;
using System.Windows.Forms;
using LamTester.Model;
using LamTester.UI;

namespace LamTester.Modules
{
    [ModuleInfo("Measurement", "The operator measures by hand and types the reading (V, Ω, kΩ...). PASS when it is within Min–Max.", Order = 16, Group = ModuleGroups.Operator)]
    public class MeasureModule : StepModule
    {
        public MeasureModule()
        {
            Label = "Voltage";
            Hint = "";
            Unit = "V";
            Min = 0;
            Max = 1;
        }

        [Category("Content"), DisplayName("Measurement name"), Description("Example: J13 pin 5 to pin 14")]
        public string Label { get; set; }

        [Category("Content"), DisplayName("How to measure"), Description("Example: DC V range, red probe pin 5, black probe pin 14. Press ... for bold, colours and symbols."), Editor(typeof(RichTextEditor), typeof(UITypeEditor))]
        public string Hint { get; set; }

        [Category("Limits"), DisplayName("Unit")]
        public string Unit { get; set; }

        [Category("Limits"), DisplayName("Min")]
        public double Min { get; set; }

        [Category("Limits"), DisplayName("Max")]
        public double Max { get; set; }

        public override string Summary()
        {
            return "Measure: " + UiUtil.Shorten(Label, 50) + "  [" + InstrumentView.Limits(Min, Max, Unit) + "]";
        }

        public override ModuleView CreateView(RunContext ctx)
        {
            return new MeasureView(this);
        }
    }

    internal class MeasureView : ModuleView
    {
        private readonly MeasureModule _m;
        private readonly TextBox _box;
        private readonly Label _verdict;

        public MeasureView(MeasureModule m)
        {
            _m = m;
            AddWrapLabel(m.Label, Theme.BigBold, Theme.Text);
            AddHint(m.Hint);
            FlowLayoutPanel row = AddRow();
            _box = new TextBox();
            _box.Font = Theme.Input;
            _box.Width = 150;
            _box.Margin = new Padding(0, 4, 6, 4);
            _box.TextAlign = HorizontalAlignment.Right;
            row.Controls.Add(_box);
            Label unit = UiUtil.MakeLabel(m.Unit, Theme.StepBold, Theme.Text);
            unit.Margin = new Padding(0, 8, 16, 4);
            row.Controls.Add(unit);
            Label lim = UiUtil.MakeLabel("Limits: " + InstrumentView.Limits(m.Min, m.Max, m.Unit), Theme.Big, Theme.Muted);
            lim.Margin = new Padding(0, 10, 8, 4);
            row.Controls.Add(lim);
            _verdict = VerdictLabel();
            row.Controls.Add(_verdict);
            _box.TextChanged += (s, e) => Changed();
        }

        private bool TryValue(out double v)
        {
            return UiUtil.TryParseNumber(_box.Text, out v);
        }

        private bool InRange(double v)
        {
            return v >= _m.Min && v <= _m.Max;
        }

        private void Changed()
        {
            double v;
            if (!TryValue(out v))
            {
                ShowVerdict(_verdict, null, "", "");
                if (_box.Text.Trim().Length > 0) { _verdict.Text = "Enter a number"; _verdict.ForeColor = Theme.Warn; }
                SetStatus(ModuleStatus.Pending);
            }
            else
            {
                bool ok = InRange(v);
                ShowVerdict(_verdict, ok, "WITHIN LIMITS", "OUT OF LIMITS");
                SetStatus(ok ? ModuleStatus.Pass : ModuleStatus.Fail);
            }
            NotifyChanged();
        }

        public override bool IsComplete
        {
            get
            {
                double v;
                return TryValue(out v);
            }
        }

        public override void FillExpected()
        {
            _box.Text = InstrumentView.Num((_m.Min + _m.Max) / 2);
        }

        public override List<ModuleResult> GetResults()
        {
            double v;
            bool has = TryValue(out v);
            return new List<ModuleResult>
            {
                new ModuleResult(_m.Label, InstrumentView.Limits(_m.Min, _m.Max, ""),
                    has ? InstrumentView.Num(v) : _box.Text, _m.Unit, has && InRange(v) ? Verdict.Pass : Verdict.Fail)
            };
        }
    }
}
