using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.ComponentModel.Design;
using System.Drawing.Design;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Serialization;
using LamTester.Hardware.Instruments;
using LamTester.Model;
using LamTester.UI;

namespace LamTester.Modules
{
    public enum ReplyCheck
    {
        [Description("None: only record the reply")] None,
        [Description("Number within Min–Max")] Number,
        [Description("Text matches the pattern")] Text
    }

    [ModuleInfo("SCPI command", "For experts: sends your own SCPI commands to an instrument, as in NI-VISA. Write, or write + read and compare the reply.", Order = 23, Group = ModuleGroups.Commands)]
    public class InstrumentCommandModule : InstrumentModule
    {
        public InstrumentCommandModule()
        {
            Commands = "*IDN?";
            Label = "";
            TimeoutMs = 3000;
            Check = ReplyCheck.None;
            Min = 0;
            Max = 1;
            Unit = "";
            Pattern = "";
            SimulatedReply = "";
            AutoRun = true;
        }

        [XmlIgnore, Browsable(false)]
        public override InstrumentKind? Kind
        {
            get { return null; }
        }

        [Category("2. Command"), DisplayName("Commands"),
         Description("One command per line, sent from top to bottom. A command with ? is a query: the program waits for the reply. The reply of the last query is recorded and checked."),
         Editor(typeof(MultilineStringEditor), typeof(UITypeEditor))]
        public string Commands { get; set; }

        [Category("2. Command"), DisplayName("Name in the log"), Description("Example: Read the frequency. Empty = the commands.")]
        public string Label { get; set; }

        [Category("2. Command"), DisplayName("Timeout (ms)"), Description("Longest wait for each reply.")]
        public int TimeoutMs { get; set; }

        [Category("3. PASS / FAIL"), DisplayName("Check the reply"), RefreshProperties(RefreshProperties.All), TypeConverter(typeof(EnumTextConverter)),
         Description("Only record it, compare the first number in the reply with Min–Max, or compare the text with a pattern.")]
        public ReplyCheck Check { get; set; }

        [Category("3. PASS / FAIL"), DisplayName("Min")]
        public double Min { get; set; }

        [Category("3. PASS / FAIL"), DisplayName("Max")]
        public double Max { get; set; }

        [Category("3. PASS / FAIL"), DisplayName("Unit"), Description("Only written in the log. The number is not converted.")]
        public string Unit { get; set; }

        [Category("3. PASS / FAIL"), DisplayName("Pattern (regex)"), Description("Upper/lower case ignored. Example: ^1$ or PASS")]
        public string Pattern { get; set; }

        [Category("4. Run"), DisplayName("Simulated reply"), Description("Used in SIMULATION mode.")]
        public string SimulatedReply { get; set; }

        [Category("4. Run"), DisplayName("Run automatically"), Description("True: sent by itself when the modules above are done. False: the operator presses the button.")]
        public bool AutoRun { get; set; }

        public override bool Shows(string property)
        {
            switch (property)
            {
                case "Min":
                case "Max":
                case "Unit": return Check == ReplyCheck.Number;
                case "Pattern": return Check == ReplyCheck.Text;
                default: return true;
            }
        }

        public override string Problem()
        {
            string p = base.Problem();
            if (p != null) return p;
            if (Lines().Length == 0) return "SCPI command without commands.";
            return Check == ReplyCheck.Number && Min > Max ? "SCPI command: min > max." : null;
        }

        internal string[] Lines()
        {
            return UiUtil.Lines(Commands);
        }

        internal string Title()
        {
            return string.IsNullOrWhiteSpace(Label) ? string.Join("  |  ", Lines()) : Label.Trim();
        }

        internal string Expected()
        {
            return Check == ReplyCheck.Number ? InstrumentView.Limits(Min, Max, "") : (Check == ReplyCheck.Text ? Pattern ?? "" : "");
        }

        public override string Summary()
        {
            string e = Expected();
            return NameShown + ": " + UiUtil.Shorten(Title(), 60) + (e.Length > 0 ? "  [" + e + (Check == ReplyCheck.Number && !string.IsNullOrEmpty(Unit) ? " " + Unit : "") + "]" : "");
        }

        public override ModuleView CreateView(RunContext ctx)
        {
            return new InstrumentCommandView(this, ctx);
        }
    }

    internal class InstrumentCommandView : InstrumentView
    {
        private readonly InstrumentCommandModule _m;
        private string _reply = "";
        private double? _value;

        public InstrumentCommandView(InstrumentCommandModule m, RunContext ctx)
            : base(ctx, m.Needs, m.AutoRun, "⇄ " + m.Instrument + ":  " + m.Title(), m.Check == ReplyCheck.Number ? "Limits: " + InstrumentView.Limits(m.Min, m.Max, m.Unit) : "", "SEND", "Send again")
        {
            _m = m;
        }

        protected override void Reset()
        {
            _reply = "";
            _value = null;
        }

        protected override bool? Judge()
        {
            if (_m.Check == ReplyCheck.None) return null;
            if (_m.Check == ReplyCheck.Number) return _value.HasValue && _value.Value >= _m.Min && _value.Value <= _m.Max;
            return Regex.IsMatch(_reply, _m.Pattern ?? "", RegexOptions.IgnoreCase);
        }

        protected override async Task Execute(Instrument x, CancellationToken ct)
        {
            string[] lines = _m.Lines();
            if (lines.Length == 0) throw new InvalidOperationException("no command in the module");
            if (_m.Check != ReplyCheck.None && !lines.Any(Instrument.IsQuery)) throw new InvalidOperationException("there is no query (?) in the commands, so there is no reply to check");
            if (_m.Check == ReplyCheck.Text && string.IsNullOrEmpty(_m.Pattern)) throw new InvalidOperationException("the pattern to check is empty");
            if (_m.Check == ReplyCheck.Text) new Regex(_m.Pattern); // mẫu viết sai: báo lỗi ngay
            if (x.Simulator != null)
            {
                await Task.Delay(200, ct);
                _reply = (_m.SimulatedReply ?? "").Trim();
                if (_reply.Length == 0 && _m.Check == ReplyCheck.Number) _reply = Num((_m.Min + _m.Max) / 2);
            }
            else
            {
                _reply = await x.SendRawAsync(lines, Math.Max(200, _m.TimeoutMs), ct);
            }
            if (_m.Check == ReplyCheck.Number)
            {
                double v = Instrument.ParseReading(_reply);
                _value = double.IsInfinity(v) ? (double?)null : v;
                Readout.Text = _value.HasValue ? Num(v) + " " + _m.Unit : "OL";
            }
            else
            {
                Readout.Text = UiUtil.Shorten(_reply, 60);
            }
        }

        public override List<ModuleResult> GetResults()
        {
            bool? ok = Error != null ? false : (_reply.Length == 0 && _m.Check != ReplyCheck.None ? false : Judge());
            string measured = Error != null ? "ERROR: " + Error : (_m.Check == ReplyCheck.Number && _value.HasValue ? Num(_value.Value) : UiUtil.Shorten(_reply, 250));
            return new List<ModuleResult>
            {
                new ModuleResult(_m.Instrument + ": " + _m.Title(), _m.Expected(), measured, _m.Check == ReplyCheck.Number ? _m.Unit ?? "" : "",
                    ok == null ? (_reply.Length > 0 ? Verdict.Info : Verdict.Done) : (ok.Value ? Verdict.Pass : Verdict.Fail))
            };
        }
    }
}
