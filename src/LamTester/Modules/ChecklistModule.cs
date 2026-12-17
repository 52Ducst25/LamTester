using System.Collections.Generic;
using System.ComponentModel;
using System.ComponentModel.Design;
using System.Drawing.Design;
using System.Linq;
using System.Windows.Forms;
using LamTester.Model;
using LamTester.UI;

namespace LamTester.Modules
{
    [ModuleInfo("Checklist", "List of things to do (set switches, jumpers, plugs...). All items must be ticked to continue.", Order = 13, Group = ModuleGroups.Operator)]
    public class ChecklistModule : StepModule
    {
        public ChecklistModule()
        {
            Title = "";
            Items = "Task 1\r\nTask 2";
        }

        [Category("Content"), DisplayName("Title"), Description("Can be empty.")]
        public string Title { get; set; }

        [Category("Content"), DisplayName("Items"), Description("One item per line. Lines starting with # are ignored."),
         Editor(typeof(MultilineStringEditor), typeof(UITypeEditor))]
        public string Items { get; set; }

        public override string Summary()
        {
            string[] items = UiUtil.Lines(Items);
            if (items.Length == 0) return "Checklist (empty)";
            return "Checklist: " + UiUtil.Shorten(items[0], 60) + (items.Length > 1 ? "  (+" + (items.Length - 1) + " items)" : "");
        }

        public override ModuleView CreateView(RunContext ctx)
        {
            return new ChecklistView(this);
        }
    }

    internal class ChecklistView : ModuleView
    {
        private readonly List<CheckBox> _boxes = new List<CheckBox>();

        public ChecklistView(ChecklistModule m)
        {
            if (!string.IsNullOrWhiteSpace(m.Title)) AddWrapLabel(m.Title, Theme.BigBold, Theme.Text);
            foreach (string item in UiUtil.Lines(m.Items))
            {
                var cb = new CheckBox();
                cb.Text = item;
                cb.AutoSize = true;
                cb.Font = Theme.Big;
                cb.UseMnemonic = false;
                cb.Margin = new Padding(0, 4, 0, 4);
                cb.CheckedChanged += (s, e) =>
                {
                    cb.ForeColor = cb.Checked ? Theme.Pass : Theme.Text;
                    SetStatus(IsComplete ? ModuleStatus.Done : ModuleStatus.Pending);
                    NotifyChanged();
                };
                _boxes.Add(cb);
                Body.Controls.Add(cb);
            }
            if (_boxes.Count == 0) SetStatus(ModuleStatus.Done);
        }

        public override bool IsComplete
        {
            get { return _boxes.All(b => b.Checked); }
        }

        public override void FillExpected()
        {
            foreach (CheckBox b in _boxes) b.Checked = true;
        }

        public override List<ModuleResult> GetResults()
        {
            return _boxes.Select(b => new ModuleResult(b.Text, "Done", b.Checked ? "Done" : "Not done", "", Verdict.Done)).ToList();
        }
    }
}
