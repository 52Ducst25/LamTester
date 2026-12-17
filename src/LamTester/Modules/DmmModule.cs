using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Serialization;
using LamTester.Hardware.Instruments;
using LamTester.Model;
using LamTester.UI;

namespace LamTester.Modules
{
    [ModuleInfo("DMM measurement", "The program reads the value from a DMM (Keithley, OWON, BK Precision...). PASS when it is within Min–Max.", Order = 20)]
    public class DmmModule : StepModule
    {
        public DmmModule()
        {
            Instrument = "DMM1";
            Function = DmmFunction.VoltageDC;
            Range = "";
            Label = "Voltage";
            Hint = "";
            Unit = "";
            Min = 0;
            Max = 1;
            SettleMs = 300;
            WaitMs = 0;
            OpenIsPass = false;
            AutoRun = false;
        }

        [Category("1. DMM"), DisplayName("Instrument"), Description("Name of the DMM in Settings > Instruments."), TypeConverter(typeof(InstrumentAliasConverter))]
        public string Instrument { get; set; }

        [Category("1. DMM"), DisplayName("Function"), Description("What the DMM measures.")]
        public DmmFunction Function { get; set; }

        [Category("1. DMM"), DisplayName("Range"), Description("Empty = auto range (normal). Or a fixed range in V / A / Ω, for example 10.")]
        public string Range { get; set; }

        [Category("2. Content"), DisplayName("Measurement name"), Description("Example: J13 pin 5 to pin 14")]
        public string Label { get; set; }

        [Category("2. Content"), DisplayName("How to measure"), Description("Example: red probe pin 5, black probe pin 14")]
        public string Hint { get; set; }

        [Category("3. Limits"), DisplayName("Unit"), Description("Unit of Min, Max and the result: mV, V, kΩ, µA... Empty = V, A, Ω, Hz, s, F or °C."), TypeConverter(typeof(DmmUnitConverter))]
        public string Unit { get; set; }

        [Category("3. Limits"), DisplayName("Min")]
        public double Min { get; set; }

        [Category("3. Limits"), DisplayName("Max")]
        public double Max { get; set; }

        [Category("3. Limits"), DisplayName("Open circuit (OL) is PASS"), Description("True: PASS when the DMM shows overload, for example when two points must NOT be connected.")]
        public bool OpenIsPass { get; set; }

        [Category("4. Timing"), DisplayName("Settling time (ms)"), Description("Wait before the first reading.")]
        public int SettleMs { get; set; }

        [Category("4. Timing"), DisplayName("Max wait for the limits (ms)"),
         Description("0 = one reading. Example 5000 = keep measuring for up to 5 s until the value is within the limits (a voltage that rises slowly).")]
        public int WaitMs { get; set; }

        [Category("5. Run"), DisplayName("Run automatically"),
         Description("False: the operator holds the probes and presses MEASURE. True: measures by itself when the modules above are done (probes fixed in a test jig).")]
        public bool AutoRun { get; set; }

        [XmlIgnore, Browsable(false)]
        public override InstrumentNeed Needs
        {
            get { return new InstrumentNeed(Instrument, InstrumentKind.DMM); }
        }

        /// <summary>Đơn vị ghi trong giới hạn và kết quả.</summary>
        [XmlIgnore, Browsable(false)]
        public string ShownUnit
        {
            get { return string.IsNullOrWhiteSpace(Unit) ? Hardware.Instruments.Instrument.BaseUnit(Function) : Unit.Trim(); }
        }

        /// <summary>1 đơn vị hiển thị = bao nhiêu đơn vị gốc của DMM (mV → 0.001). false = đơn vị không hợp với chức năng đo.</summary>
        public static bool TryScale(string unit, string baseUnit, out double scale)
        {
            scale = 1;
            unit = (unit ?? "").Trim();
            if (baseUnit == "Ω")
            {
                foreach (string ohm in new[] { "ohms", "ohm", "Ω" }) // Ω = ký hiệu Ohm kiểu cũ
                {
                    if (unit.EndsWith(ohm, StringComparison.OrdinalIgnoreCase)) { unit = unit.Substring(0, unit.Length - ohm.Length) + "Ω"; break; }
                }
            }
            if (baseUnit == "°C" && (unit == "C" || unit == "℃")) unit = "°C";
            if (!unit.EndsWith(baseUnit, StringComparison.Ordinal)) return false;
            switch (unit.Substring(0, unit.Length - baseUnit.Length))
            {
                case "": return true;
                case "p": scale = 1e-12; break;
                case "n": scale = 1e-9; break;
                case "u":
                case "µ":
                case "μ": scale = 1e-6; break;
                case "m": scale = 1e-3; break;
                case "k":
                case "K": scale = 1e3; break;
                case "M": scale = 1e6; break;
                default: return false;
            }
            return baseUnit != "°C";
        }

        public override string Summary()
        {
            return Instrument + ": " + UiUtil.Shorten(Label, 40) + "  (" + UiUtil.EnumText(Function) + ")  [" + (OpenIsPass ? "OL, or " : "") + InstrumentView.Limits(Min, Max, ShownUnit) + "]";
        }

        public override ModuleView CreateView(RunContext ctx)
        {
            return new DmmView(this, ctx);
        }
    }

    internal class DmmView : InstrumentView
    {
        private readonly DmmModule _m;
        private double? _value; // theo đơn vị hiển thị
        private bool _open;

        public DmmView(DmmModule m, RunContext ctx)
            : base(ctx, m.Needs, m.AutoRun, m.Label, m.Hint, "MEASURE", "Measure again")
        {
            _m = m;
            AddHint(m.Instrument + ": " + UiUtil.EnumText(m.Function) + "      Limits: " + (m.OpenIsPass ? "open circuit (OL), or " : "") + Limits(m.Min, m.Max, m.ShownUnit));
        }

        protected override void Reset()
        {
            _value = null;
            _open = false;
        }

        private bool Ok
        {
            get { return _open ? _m.OpenIsPass : _value.HasValue && _value.Value >= _m.Min && _value.Value <= _m.Max; }
        }

        protected override bool? Judge()
        {
            return Ok;
        }

        private string Reading()
        {
            return _open ? "OL" : (_value.HasValue ? Num(_value.Value) : "");
        }

        protected override async Task Execute(Instrument x, CancellationToken ct)
        {
            double scale;
            if (!DmmModule.TryScale(_m.ShownUnit, Instrument.BaseUnit(_m.Function), out scale))
                throw new InvalidOperationException("the unit '" + _m.Unit + "' cannot be used for " + UiUtil.EnumText(_m.Function));
            if (x.Simulator != null) x.Simulator.Expect("Read", (_m.Min + _m.Max) / 2 * scale);
            State.Text = "Measuring...";
            await x.SetFunctionAsync(_m.Function, _m.Range, ct);
            if (_m.SettleMs > 0) await Task.Delay(_m.SettleMs, ct);
            Stopwatch sw = Stopwatch.StartNew();
            while (true)
            {
                double v = await x.ReadAsync(ct);
                ct.ThrowIfCancellationRequested();
                _open = double.IsInfinity(v);
                _value = _open ? (double?)null : v / scale;
                Readout.Text = Reading() + (_open ? "" : " " + _m.ShownUnit);
                if (Ok || sw.ElapsedMilliseconds >= _m.WaitMs) return;
                State.Text = "Waiting for the limits...";
                await Task.Delay(200, ct);
            }
        }

        public override List<ModuleResult> GetResults()
        {
            return new List<ModuleResult>
            {
                new ModuleResult(_m.Label, (_m.OpenIsPass ? "OL, or " : "") + Limits(_m.Min, _m.Max, ""), Error != null ? "ERROR: " + Error : Reading(), _m.ShownUnit,
                    Error == null && Ok ? Verdict.Pass : Verdict.Fail)
            };
        }
    }
}
