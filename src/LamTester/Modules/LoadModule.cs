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

    [ModuleInfo("Electronic load", "Loads the output of the board (CC, CV, CR, CP) and checks voltage and current. Select your model: Keithley, BK Precision, OWON, Siglent...", Order = 3, Group = ModuleGroups.Equipment)]
    public class LoadModule : InstrumentModule
    {
        public LoadModule()
        {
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

        [XmlIgnore, Browsable(false)]
        public override InstrumentKind? Kind
        {
            get { return InstrumentKind.Load; }
        }

        [Category("2. What to do"), DisplayName("Action"), RefreshProperties(RefreshProperties.All), TypeConverter(typeof(EnumTextConverter)),
         Description("Load ON, measure = set the load, switch it on, measure. Load OFF = switch it off. Or only measure.")]
        public LoadAction Action { get; set; }

        [Category("2. What to do"), DisplayName("Mode"), TypeConverter(typeof(EnumTextConverter)), Description("CC = constant current (the usual mode), CV = constant voltage, CR = constant resistance, CP = constant power.")]
        public LoadMode Mode { get; set; }

        [Category("2. What to do"), DisplayName("Level"), Description("CC: A, CV: V, CR: Ω, CP: W.")]
        public double Level { get; set; }

        [Category("2. What to do"), DisplayName("Switch OFF after measuring"), Description("True: the load is on only during the measurement. False: it stays on until a later module (or the end of the test) switches it off.")]
        public bool TurnOff { get; set; }

        [Category("3. PASS / FAIL"), DisplayName("Check the voltage"), RefreshProperties(RefreshProperties.All), Description("True: compare the voltage measured by the load with Min–Max.")]
        public bool CheckVoltage { get; set; }

        [Category("3. PASS / FAIL"), DisplayName("Voltage min (V)")]
        public double VoltageMin { get; set; }

        [Category("3. PASS / FAIL"), DisplayName("Voltage max (V)")]
        public double VoltageMax { get; set; }

        [Category("3. PASS / FAIL"), DisplayName("Check the current"), RefreshProperties(RefreshProperties.All), Description("True: compare the current measured by the load with Min–Max.")]
        public bool CheckCurrent { get; set; }

        [Category("3. PASS / FAIL"), DisplayName("Current min (A)")]
        public double CurrentMinA { get; set; }

        [Category("3. PASS / FAIL"), DisplayName("Current max (A)")]
        public double CurrentMaxA { get; set; }

        [Category("4. Timing"), DisplayName("Settling time (ms)"), Description("Wait after switching on, before measuring.")]
        public int SettleMs { get; set; }

        [Category("4. Timing"), DisplayName("Run automatically"), Description("True: runs by itself when the modules above are done. False: the operator presses the button.")]
        public bool AutoRun { get; set; }

        public override bool Shows(string property)
        {
            bool off = Action == LoadAction.LoadOff;
            switch (property)
            {
                case "Mode":
                case "Level":
                case "TurnOff":
                case "SettleMs": return Action == LoadAction.LoadOn;
                case "CheckVoltage":
                case "CheckCurrent": return !off;
                case "VoltageMin":
                case "VoltageMax": return !off && CheckVoltage;
                case "CurrentMinA":
                case "CurrentMaxA": return !off && CheckCurrent;
                default: return true;
            }
        }

        public override string Problem()
        {
            string p = base.Problem();
            if (p != null || Action == LoadAction.LoadOff) return p;
            if (Action == LoadAction.LoadOn && Level <= 0) return "set the level of the electronic load.";
            if (CheckVoltage && VoltageMin > VoltageMax) return "electronic load: voltage min > max.";
            return CheckCurrent && CurrentMinA > CurrentMaxA ? "electronic load: current min > max." : null;
        }

        internal string ActionText()
        {
            if (Action == LoadAction.LoadOff) return "Load OFF";
            if (Action == LoadAction.Measure) return "Measure voltage / current";
            string unit = Mode == LoadMode.ConstantCurrent ? "A" : Mode == LoadMode.ConstantVoltage ? "V" : Mode == LoadMode.ConstantResistance ? "Ω" : "W";
            return "Load ON, " + UiUtil.EnumText(Mode) + " " + InstrumentView.Num(Level) + " " + unit;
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
            return NameShown + ": " + ActionText() + (lim.Length > 0 ? "  [" + lim + "]" : "");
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
