using System;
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
    /// <summary>
    /// Kiểm tra trạng thái quan sát được. Mỗi dòng trong "Các mục":
    ///   DS27=YELLOW                                   (1 mục)
    ///   DS3=ON, DS4=ON                                (nhiều mục trên 1 dòng)
    ///   SA OFF · SB P3 · S1 ON >> OUT1=OFF, OUT2=OFF  (điều kiện >> các mục cần quan sát)
    /// </summary>
    [ModuleInfo("State check", "The operator selects the observed state (LED ON/OFF/colour, OPEN/SHORT, OUT1/OUT2...). PASS when it is the expected state.", Order = 15, Group = ModuleGroups.Operator)]
    public class StateCheckModule : StepModule
    {
        public StateCheckModule()
        {
            Title = "";
            Options = "ON,OFF";
            Items = "DS1=ON";
        }

        [Category("Content"), DisplayName("Title"), Description("Can be empty.")]
        public string Title { get; set; }

        [Category("Content"), DisplayName("Choices"), Description("Separated by commas. Example: ON,OFF  or  OFF,YELLOW,GREEN  or  OPEN,SHORT")]
        public string Options { get; set; }

        [Category("Content"), DisplayName("Items"),
         Description("Each line: Name=Expected (several items separated by commas). With a condition: 'condition >> Name=Expected, Name2=Expected'."),
         Editor(typeof(MultilineStringEditor), typeof(UITypeEditor))]
        public string Items { get; set; }

        public string[] OptionList()
        {
            return (Options ?? "").Split(',').Select(x => x.Trim()).Where(x => x.Length > 0).ToArray();
        }

        public List<StateRow> ParseRows()
        {
            var rows = new List<StateRow>();
            foreach (string line in UiUtil.Lines(Items))
            {
                var row = new StateRow();
                string rest = line;
                int k = line.IndexOf(">>", StringComparison.Ordinal);
                if (k >= 0)
                {
                    row.Condition = line.Substring(0, k).Trim();
                    rest = line.Substring(k + 2);
                }
                foreach (string part in rest.Split(','))
                {
                    string p = part.Trim();
                    if (p.Length == 0) continue;
                    int e = p.LastIndexOf('=');
                    var item = new StateItem();
                    item.Name = e < 0 ? p : p.Substring(0, e).Trim();
                    item.Expected = e < 0 ? "" : p.Substring(e + 1).Trim();
                    row.Items.Add(item);
                }
                if (row.Items.Count > 0) rows.Add(row);
            }
            return rows;
        }

        public override string Summary()
        {
            List<StateRow> rows = ParseRows();
            int n = rows.Sum(r => r.Items.Count);
            if (n == 0) return "State check (empty)";
            StateRow first = rows[0];
            string s = (first.Condition.Length > 0 ? first.Condition + " >> " : "") + first.Items[0].Name + "=" + first.Items[0].Expected;
            return "State check: " + UiUtil.Shorten(s, 60) + (n > 1 ? "  (" + n + " items)" : "");
        }

        public override ModuleView CreateView(RunContext ctx)
        {
            return new StateCheckView(this);
        }
    }

    public class StateRow
    {
        public StateRow()
        {
            Condition = "";
            Items = new List<StateItem>();
        }

        public string Condition { get; set; }
        public List<StateItem> Items { get; set; }
    }

    public class StateItem
    {
        public string Name { get; set; }
        public string Expected { get; set; }
    }

    internal class StateCheckView : ModuleView
    {
        private class Entry
        {
            public string Condition;
            public StateItem Item;
            public string Selected;
            public readonly List<RadioButton> Buttons = new List<RadioButton>();
        }

        private readonly List<Entry> _entries = new List<Entry>();

        public StateCheckView(StateCheckModule m)
        {
            if (!string.IsNullOrWhiteSpace(m.Title)) AddWrapLabel(m.Title, Theme.BigBold, Theme.Text);
            string[] options = m.OptionList();
            foreach (StateRow row in m.ParseRows())
            {
                if (row.Condition.Length > 0)
                {
                    Label c = AddWrapLabel("▸ " + row.Condition, Theme.BigBold, Theme.Primary);
                    c.Margin = new Padding(0, 8, 0, 2);
                }
                foreach (StateItem item in row.Items)
                {
                    AddItem(row.Condition, item, options);
                }
            }
            if (_entries.Count == 0) SetStatus(ModuleStatus.Done);
        }

        private void AddItem(string condition, StateItem item, string[] options)
        {
            var entry = new Entry();
            entry.Condition = condition;
            entry.Item = item;
            _entries.Add(entry);

            FlowLayoutPanel row = AddRow();
            Label name = UiUtil.MakeLabel(item.Name, Theme.BigBold, Theme.Text);
            name.AutoSize = false;
            name.Size = new System.Drawing.Size(condition.Length > 0 ? 160 : 300, 38);
            name.TextAlign = System.Drawing.ContentAlignment.MiddleLeft;
            if (condition.Length > 0) name.Margin = new Padding(24, 3, 4, 3);
            row.Controls.Add(name);

            // Nhóm nút riêng cho mục này (để các mục không loại trừ nhau)
            var group = new FlowLayoutPanel();
            group.AutoSize = true;
            group.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            group.WrapContents = false;
            group.Margin = Padding.Empty;
            var opts = options.ToList();
            if (item.Expected.Length > 0 && !opts.Any(o => string.Equals(o, item.Expected, StringComparison.OrdinalIgnoreCase)))
                opts.Add(item.Expected);
            foreach (string o in opts)
            {
                RadioButton rb = UiUtil.OptionButton(o);
                string value = o;
                rb.CheckedChanged += (s, e) =>
                {
                    if (!rb.Checked) return;
                    entry.Selected = value;
                    OnSelected();
                };
                group.Controls.Add(rb);
                entry.Buttons.Add(rb);
            }
            row.Controls.Add(group);
        }

        private static bool Matches(Entry e)
        {
            return e.Item.Expected.Length == 0 || string.Equals(e.Selected, e.Item.Expected, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>Không hiện giá trị mong đợi, cũng không báo đúng/sai ngay khi chọn: công nhân tự quan sát rồi chọn.
        /// PASS/FAIL được xét khi bấm NEXT (RunnerPage).</summary>
        private void OnSelected()
        {
            SetStatus(IsComplete ? ModuleStatus.Done : ModuleStatus.Pending);
            NotifyChanged();
        }

        public override bool IsComplete
        {
            get { return _entries.All(e => e.Selected != null); }
        }

        public override void FillExpected()
        {
            foreach (Entry e in _entries)
            {
                RadioButton rb = e.Buttons.FirstOrDefault(b => string.Equals(b.Text, e.Item.Expected, StringComparison.OrdinalIgnoreCase))
                                 ?? e.Buttons.FirstOrDefault();
                if (rb != null) rb.Checked = true;
            }
        }

        public override List<ModuleResult> GetResults()
        {
            return _entries.Select(e => new ModuleResult(
                (e.Condition.Length > 0 ? e.Condition + " → " : "") + e.Item.Name,
                e.Item.Expected, e.Selected ?? "", "",
                e.Selected == null ? Verdict.Fail : (e.Item.Expected.Length == 0 ? Verdict.Info : (Matches(e) ? Verdict.Pass : Verdict.Fail)))
                { HideExpected = true }).ToList();
        }
    }
}
