using System.Collections.Generic;
using System.ComponentModel;
using System.ComponentModel.Design;
using System.Drawing.Design;
using System.Windows.Forms;
using LamTester.Model;
using LamTester.UI;

namespace LamTester.Modules
{
    public enum InstructionStyle { Normal, Note, Warning }

    [ModuleInfo("Instruction", "Text (and picture) for the operator. The Warning style shows a red safety box.", Order = 1)]
    public class InstructionModule : StepModule
    {
        public InstructionModule()
        {
            Text = "Instruction text";
            Style = InstructionStyle.Normal;
        }

        [Category("Content"), DisplayName("Content"), Editor(typeof(MultilineStringEditor), typeof(UITypeEditor))]
        public string Text { get; set; }

        [Category("Content"), DisplayName("Style"), Description("Normal: plain text. Note: blue box. Warning: red warning box.")]
        public InstructionStyle Style { get; set; }

        [Category("Content"), DisplayName("Picture"), Description("Press ... to select a picture. It is copied to the images folder."),
         Editor(typeof(ImageFileEditor), typeof(UITypeEditor))]
        public string Image { get; set; }

        [Category("Content"), DisplayName("Must be confirmed as read"), Description("The operator must tick 'Read and understood' to continue.")]
        public bool RequireAck { get; set; }

        public override string Summary()
        {
            return (Style == InstructionStyle.Warning ? "⚠ Warning: " : "Instruction: ") + UiUtil.Shorten(Text, 80);
        }

        public override ModuleView CreateView(RunContext ctx)
        {
            return new InstructionView(this);
        }
    }

    internal class InstructionView : ModuleView
    {
        private readonly CheckBox _ack;

        public InstructionView(InstructionModule m)
        {
            bool warn = m.Style == InstructionStyle.Warning;
            if (warn) BackColor = Theme.WarnBack;
            else if (m.Style == InstructionStyle.Note) BackColor = Theme.NoteBack;
            SetStatus(warn ? ModuleStatus.Warning : ModuleStatus.Info);

            AddWrapLabel((warn ? "⚠ " : "") + m.Text, warn ? Theme.BigBold : Theme.Big, warn ? Theme.Fail : Theme.Text);
            AddImage(m.Image);
            if (m.RequireAck)
            {
                _ack = new CheckBox();
                _ack.Text = "Read and understood";
                _ack.AutoSize = true;
                _ack.Font = Theme.BigBold;
                _ack.Margin = new Padding(0, 6, 0, 2);
                _ack.CheckedChanged += (s, e) => NotifyChanged();
                Body.Controls.Add(_ack);
            }
        }

        public override bool IsComplete
        {
            get { return _ack == null || _ack.Checked; }
        }

        public override void FillExpected()
        {
            if (_ack != null) _ack.Checked = true;
        }

        public override List<ModuleResult> GetResults()
        {
            var list = new List<ModuleResult>();
            if (_ack != null) list.Add(new ModuleResult("Instruction/warning read", "", "Read", "", Verdict.Done));
            return list;
        }
    }
}
