using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Serialization;
using LamTester.Hardware.Instruments;
using LamTester.Model;
using LamTester.UI;

namespace LamTester.Modules
{
    public enum LoadAction
    {
        [Description("Load ON, measure")] LoadOn,
        [Description("Load OFF")] LoadOff,
        [Description("Measure V/A only")] Measure
    }

    [ModuleInfo("Electronic load", "Loads the output of the board (CC, CV, CR, CP), measures voltage and current and compares them with the limits.", Order = 21)]
    public class LoadModule : StepModule
    {
        public LoadModule()
        {
            Instrument = "LOAD1";
            Action = LoadAction.LoadOn;
            Mode = LoadMode.ConstantCurrent;
            Level = 1;
            SettleMs = 1000;
            TurnOff = true;
            CheckVoltage = true;
            VoltageMin = 0;
            VoltageMax = 1;
            CheckCurrent = false;
            CurrentMinA = 0;
            CurrentMaxA = 1;
            AutoRun = true;
        }

        [Category("1. Load"), DisplayName("Instrument"), Description("Name of the electronic load in Settings > Instruments."), TypeConverter(typeof(InstrumentAliasConverter))]
        public string Instrument { get; set; }

        [Category("1. Load"), DisplayName("Action"), Description("LoadOn = set the load, switch it on, measure. LoadOff = switch it off. Measure = only measure.")]
        public LoadAction Action { get; set; }

        [Category("1. Load"), DisplayName("Mode"), Description("ConstantCurrent (CC) is the usual mode.")]
        public LoadMode Mode { get; set; }

        [Category("1. Load"), DisplayName("Level"), Description("CC: A, CV: V, CR: Ω, CP: W.")]
        public double Level { get; set; }

        [Category("1. Load"), DisplayName("Switch OFF after measuring"), Description("True: the load is on only during the measurement. False: it stays on until a later module (or the end of the test) switches it off.")]
        public bool TurnOff { get; set; }

        [Category("2. Timing"), DisplayName("Settling time (ms)"), Description("Wait after switching on, before measuring.")]
        public int SettleMs { get; set; }

        [Category("3. Voltage check"), DisplayName("Check the voltage"), Description("True: compare the voltage measured by the load with Min–Max.")]
        public bool CheckVoltage { get; set; }

        [Category("3. Voltage check"), DisplayName("Min voltage (V)")]
        public double VoltageMin { get; set; }

        [Category("3. Voltage check"), DisplayName("Max voltage (V)")]
        public double VoltageMax { get; set; }

        [Category("4. Current check"), DisplayName("Check the current"), Description("True: compare the current measured by the load with Min–Max.")]
        public bool CheckCurrent { get; set; }

        [Category("4. Current check"), DisplayName("Min current (A)")]
        public double CurrentMinA { get; set; }

        [Category("4. Current check"), DisplayName("Max current (A)")]
        public double CurrentMaxA { get; set; }

        [Category("5. Run"), DisplayName("Run automatically"), Description("True: runs by itself when the modules above are done. False: the operator presses the button.")]
        public bool AutoRun { get; set; }

        [XmlIgnore, Browsable(false)]
        public override InstrumentNeed Needs
        {
            get { return new InstrumentNeed(Instrument, InstrumentKind.Load); }
        }

        internal string ActionText()
        {
            if (Action == LoadAction.LoadOff) return "Load OFF";
            if (Action == LoadAction.Measure) return "Measure voltage / current";
            string unit = Mode == LoadMode.ConstantCurrent ? "A" : Mode == LoadMode.ConstantVoltage ? "V" : Mode == LoadMode.ConstantResistance ? "Ω" : "W";
            return "Load ON, " + UiUtil.EnumText(Mode) + " " + UiUtil.Num(Level) + " " + unit;
        }

        internal string LimitText()
        {
            if (Action == LoadAction.LoadOff) return "";
            var l = new List<string>();
            if (CheckVoltage) l.Add(InstrumentView.Limits(VoltageMin, VoltageMax, "V"));
            if (CheckCurrent) l.Add(InstrumentView.Limits(CurrentMinA, CurrentMaxA, "A"));
            return string.Join(",  ", l);
        }

        public override string Summary()
        {
            string lim = LimitText();
            return Instrument + ": " + ActionText() + (lim.Length > 0 ? "  [" + lim + "]" : "");
        }

        public override ModuleView CreateView(RunContext ctx)
        {
            return new LoadView(this, ctx);
        }
    }

    internal class LoadView : InstrumentView
    {
        private readonly LoadModule _m;
        private double? _v;
        private double? _i;

        public LoadView(LoadModule m, RunContext ctx)
            : base(ctx, m.Needs, m.AutoRun, "⏚ " + m.Instrument + ":  " + m.ActionText(), m.LimitText().Length > 0 ? "Limits: " + m.LimitText() : "", "START", "Run again")
        {
            _m = m;
        }

        private bool ChecksV
        {
            get { return _m.Action != LoadAction.LoadOff && _m.CheckVoltage; }
        }

        private bool ChecksI
        {
            get { return _m.Action != LoadAction.LoadOff && _m.CheckCurrent; }
        }

        private bool OkV
        {
            get { return _v.HasValue && _v.Value >= _m.VoltageMin && _v.Value <= _m.VoltageMax; }
        }

        private bool OkI
        {
            get { return _i.HasValue && _i.Value >= _m.CurrentMinA && _i.Value <= _m.CurrentMaxA; }
        }

        protected override void Reset()
        {
            _v = null;
            _i = null;
        }

        protected override bool? Judge()
        {
            if (!ChecksV && !ChecksI) return null;
            return (!ChecksV || OkV) && (!ChecksI || OkI);
        }

        protected override async Task Execute(Instrument x, CancellationToken ct)
        {
            if (_m.Action == LoadAction.LoadOff)
            {
                await x.SetInputAsync(false, ct);
                return;
            }
            if (x.Simulator != null)
            {
                if (ChecksV) x.Simulator.Expect("MeasV", (_m.VoltageMin + _m.VoltageMax) / 2);
                if (ChecksI) x.Simulator.Expect("MeasI", (_m.CurrentMinA + _m.CurrentMaxA) / 2);
            }
            bool on = _m.Action == LoadAction.LoadOn;
            if (on && _m.Level <= 0) throw new InvalidOperationException("the level of the load is 0");
            Exception failure = null;
            try
            {
                if (on)
                {
                    await x.SetLoadAsync(_m.Mode, _m.Level, ct);
                    await x.SetInputAsync(true, ct);
                    State.Text = "Load ON...";
                    if (_m.SettleMs > 0) await Task.Delay(_m.SettleMs, ct);
                }
                _v = await x.MeasureAsync("MeasV", 1, ct);
                _i = await x.MeasureAsync("MeasI", 1, ct);
                // bấm POWER OFF trong lúc đo: số đo không còn giá trị
                if (on && !x.IsOn(1)) throw new InvalidOperationException("The load was switched OFF during the measurement");
            }
            catch (Exception ex)
            {
                failure = ex;
            }
            if (failure != null)
            {
                // lỗi hoặc dừng giữa chừng: không để tải BẬT
                if (on) await Task.Run(() => x.SafeOff());
                ExceptionDispatchInfo.Capture(failure).Throw();
            }
            if (on && _m.TurnOff) await x.SetInputAsync(false, CancellationToken.None);
            Readout.Text = Num(_v.Value) + " V   " + Num(_i.Value) + " A";
        }

        public override List<ModuleResult> GetResults()
        {
            var list = new List<ModuleResult>();
            string measured = Error != null ? "ERROR: " + Error : (_v.HasValue ? Num(_v.Value) + " V, " + Num(_i ?? 0) + " A" : "");
            list.Add(new ModuleResult(_m.Instrument + ": " + _m.ActionText(), "", measured, "", Error != null ? Verdict.Fail : Verdict.Done));
            if (ChecksV) list.Add(new ModuleResult(_m.Instrument + " voltage", Limits(_m.VoltageMin, _m.VoltageMax, ""), _v.HasValue ? Num(_v.Value) : "", "V", Error == null && OkV ? Verdict.Pass : Verdict.Fail));
            if (ChecksI) list.Add(new ModuleResult(_m.Instrument + " current", Limits(_m.CurrentMinA, _m.CurrentMaxA, ""), _i.HasValue ? Num(_i.Value) : "", "A", Error == null && OkI ? Verdict.Pass : Verdict.Fail));
            return list;
        }
    }
}
