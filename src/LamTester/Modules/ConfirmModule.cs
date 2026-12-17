using System.Collections.Generic;
using System.ComponentModel;
using System.Windows.Forms;
using LamTester.Model;
using LamTester.UI;

namespace LamTester.Modules
{
    // ===== MẪU MODULE ĐƠN GIẢN NHẤT: copy file này để tạo module mới =====

    [ModuleInfo("Yes/No confirmation", "Yes/No question. PASS when the operator selects the correct answer.", Order = 14, Group = ModuleGroups.Operator)]
    public class ConfirmModule : StepModule
    {
        public ConfirmModule()
        {
            Question = "Question?";
            ExpectYes = true;
            YesText = "YES";
            NoText = "NO";
        }

        [Category("Content"), DisplayName("Question")]
        public string Question { get; set; }

        [Category("Content"), DisplayName("Correct answer is YES"), Description("True: YES is PASS. False: NO is PASS.")]
        public bool ExpectYes { get; set; }

        [Category("Content"), DisplayName("Text of the YES button")]
        public string YesText { get; set; }

        [Category("Content"), DisplayName("Text of the NO button")]
        public string NoText { get; set; }

        public override string Summary()
        {
            return "Confirm: " + UiUtil.Shorten(Question, 70);
        }

        public override ModuleView CreateView(RunContext ctx)
        {
            return new ConfirmView(this);
        }
    }

    internal class ConfirmView : ModuleView
    {
        private readonly ConfirmModule _m;
        private readonly RadioButton _yes;
        private readonly RadioButton _no;

        public ConfirmView(ConfirmModule m)
        {
            _m = m;
            AddWrapLabel(m.Question, Theme.BigBold, Theme.Text);
            FlowLayoutPanel row = AddRow();
            _yes = UiUtil.OptionButton(m.YesText);
            _no = UiUtil.OptionButton(m.NoText);
            row.Controls.Add(_yes);
            row.Controls.Add(_no);
            _yes.CheckedChanged += (s, e) => Changed();
            _no.CheckedChanged += (s, e) => Changed();
        }

        private bool? Passed()
        {
            if (!_yes.Checked && !_no.Checked) return null;
            return _yes.Checked == _m.ExpectYes;
        }

        private void Changed()
        {
            // không báo đúng/sai ngay: công nhân tự quan sát rồi chọn, PASS/FAIL được xét khi bấm NEXT
            SetStatus(IsComplete ? ModuleStatus.Done : ModuleStatus.Pending);
            NotifyChanged();
        }

        public override bool IsComplete
        {
            get { return _yes.Checked || _no.Checked; }
        }

        public override void FillExpected()
        {
            (_m.ExpectYes ? _yes : _no).Checked = true;
        }

        public override List<ModuleResult> GetResults()
        {
            bool? p = Passed();
            return new List<ModuleResult>
            {
                new ModuleResult(_m.Question, _m.ExpectYes ? _m.YesText : _m.NoText,
                    _yes.Checked ? _m.YesText : (_no.Checked ? _m.NoText : ""), "",
                    p == true ? Verdict.Pass : Verdict.Fail) { HideExpected = true }
            };
        }
    }
}
