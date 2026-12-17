using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing.Design;
using System.Windows.Forms;
using LamTester.Model;
using LamTester.UI;

namespace LamTester.Modules
{
    [ModuleInfo("Text input", "The operator enters a text (checksum, code, remark...). With an expected value it is compared (PASS/FAIL), otherwise only recorded.", Order = 17, Group = ModuleGroups.Operator)]
    public class TextInputModule : StepModule
    {
        public TextInputModule()
        {
            Label = "Value";
            Hint = "";
            Expected = "";
            IgnoreCase = true;
        }

        [Category("Content"), DisplayName("Name")]
        public string Label { get; set; }

        [Category("Content"), DisplayName("Hint"), Description("Help for the operator. Press ... for bold, colours and symbols."), Editor(typeof(RichTextEditor), typeof(UITypeEditor))]
        public string Hint { get; set; }

        [Category("Check"), DisplayName("Expected value"), Description("Empty = only record, no comparison.")]
        public string Expected { get; set; }

        [Category("Check"), DisplayName("Ignore upper/lower case")]
        public bool IgnoreCase { get; set; }

        public override string Summary()
        {
            return "Enter: " + UiUtil.Shorten(Label, 50) + (string.IsNullOrEmpty(Expected) ? "" : "  = " + Expected);
        }

        public override ModuleView CreateView(RunContext ctx)
        {
            return new TextInputView(this);
        }
    }

    internal class TextInputView : ModuleView
    {
        private readonly TextInputModule _m;
        private readonly TextBox _box;

        public TextInputView(TextInputModule m)
        {
            _m = m;
            AddWrapLabel(m.Label, Theme.BigBold, Theme.Text);
            AddHint(m.Hint);
            FlowLayoutPanel row = AddRow();
            _box = new TextBox();
            _box.Font = Theme.Input;
            _box.Width = 320;
            _box.Margin = new Padding(0, 4, 12, 4);
            row.Controls.Add(_box);
            _box.TextChanged += (s, e) => Changed();
        }

        private bool HasExpected
        {
            get { return !string.IsNullOrEmpty(_m.Expected); }
        }

        private bool Matches()
        {
            return string.Equals(_box.Text.Trim(), (_m.Expected ?? "").Trim(),
                _m.IgnoreCase ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
        }

        private void Changed()
        {
            // không hiện giá trị mong đợi và không báo khớp/không khớp ngay: so sánh khi bấm NEXT
            SetStatus(IsComplete ? ModuleStatus.Done : ModuleStatus.Pending);
            NotifyChanged();
        }

        public override bool IsComplete
        {
            get { return _box.Text.Trim().Length > 0; }
        }

        public override void FillExpected()
        {
            _box.Text = HasExpected ? _m.Expected : "TEST";
        }

        public override List<ModuleResult> GetResults()
        {
            string result = HasExpected ? (Matches() ? Verdict.Pass : Verdict.Fail) : Verdict.Info;
            return new List<ModuleResult> { new ModuleResult(_m.Label, _m.Expected ?? "", _box.Text.Trim(), "", result) { HideExpected = true } };
        }
    }
}
