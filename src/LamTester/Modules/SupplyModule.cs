using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Serialization;
using LamTester.Hardware;
using LamTester.Hardware.Instruments;
using LamTester.UI;

namespace LamTester.Modules
{
    /// <summary>Nguồn lập trình bất kỳ trong Settings > Instruments. Giao diện và cách chờ điện áp dùng chung với module nguồn OWON (PowerSupplyView).</summary>
    [ModuleInfo("Programmable power supply", "Controls any power supply of the command library (Keithley, BK Precision, OWON...): on, off, power cycle, set V/A, check voltage and current.", Order = 22)]
    public class SupplyModule : StepModule
    {
        public SupplyModule()
        {
            Instrument = "PSU1";
            Channel = 1;
            Action = PsuAction.OutputOn;
            Voltage = 5;
            CurrentLimit = 1;
            SettleMs = 800;
            VoltageWaitMs = 10000;
            OffTimeMs = 3000;
            CheckVoltage = false;
            VoltageMin = 0;
            VoltageMax = 1;
            CheckCurrent = false;
            CurrentMinA = 0;
            CurrentMaxA = 1;
            AutoRun = true;
        }

        [Category("1. Power supply"), DisplayName("Instrument"), Description("Name of the power supply in Settings > Instruments."), TypeConverter(typeof(InstrumentAliasConverter))]
        public string Instrument { get; set; }

        [Category("1. Power supply"), DisplayName("Channel"), Description("1 for a power supply with one output.")]
        public int Channel { get; set; }

        [Category("1. Power supply"), DisplayName("Action"),
         Description("OutputOn = on, OutputOff = off, PowerCycle = off then on again, SetLevels = only set V/A, Measure = only measure.")]
        public PsuAction Action { get; set; }

        [Category("1. Power supply"), DisplayName("Voltage (V)")]
        public double Voltage { get; set; }

        [Category("1. Power supply"), DisplayName("Current limit (A)")]
        public double CurrentLimit { get; set; }

        [Category("2. Timing"), DisplayName("Settling time (ms)"), Description("Shortest wait after switching on, before measuring.")]
        public int SettleMs { get; set; }

        [Category("2. Timing"), DisplayName("Max wait for voltage (ms)"),
         Description("After switching on, keep measuring until the voltage has reached the set value and is stable, then record it. This is the longest wait. 0 = do not wait, record the first reading.")]
        public int VoltageWaitMs { get; set; }

        [Category("2. Timing"), DisplayName("Off time in a power cycle (ms)")]
        public int OffTimeMs { get; set; }

        [Category("3. Voltage check"), DisplayName("Check the voltage"), Description("True: compare the measured voltage with Min–Max.")]
        public bool CheckVoltage { get; set; }

        [Category("3. Voltage check"), DisplayName("Min voltage (V)")]
        public double VoltageMin { get; set; }

        [Category("3. Voltage check"), DisplayName("Max voltage (V)")]
        public double VoltageMax { get; set; }

        [Category("4. Current check"), DisplayName("Check the current"), Description("True: compare the measured current with Min–Max.")]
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
            get { return new InstrumentNeed(Instrument, InstrumentKind.Supply); }
        }

        private bool HasLevels
        {
            get { return Action != PsuAction.OutputOff && Action != PsuAction.Measure; }
        }

        /// <summary>Chỉ kiểm tra điện áp / dòng ở những thao tác có đo lúc nguồn đang bật.</summary>
        private bool Measures
        {
            get { return Action != PsuAction.OutputOff && Action != PsuAction.SetLevels; }
        }

        private string Title()
        {
            return Instrument + (Channel > 1 ? " CH" + Channel : "");
        }

        public override string Summary()
        {
            var lim = new List<string>();
            if (Measures && CheckVoltage) lim.Add(InstrumentView.Limits(VoltageMin, VoltageMax, "V"));
            if (Measures && CheckCurrent) lim.Add(InstrumentView.Limits(CurrentMinA, CurrentMaxA, "A"));
            return Title() + ": " + PowerSupplyModule.ActionText(Action) + (HasLevels ? "  " + UiUtil.Num(Voltage) + " V / " + UiUtil.Num(CurrentLimit) + " A" : "") +
                   (lim.Count > 0 ? "  [" + string.Join(",  ", lim) + "]" : "");
        }

        public override ModuleView CreateView(RunContext ctx)
        {
            if (HasLevels && (Voltage <= 0 || CurrentLimit <= 0)) throw new InvalidOperationException("set the voltage and the current limit of " + Title());
            var m = new PowerSupplyModule();
            m.Action = Action;
            m.Voltage = Voltage;
            m.CurrentLimit = CurrentLimit;
            m.SettleMs = SettleMs;
            m.VoltageWaitMs = VoltageWaitMs;
            m.OffTimeMs = OffTimeMs;
            m.CheckCurrent = Measures && CheckCurrent;
            m.CurrentMinA = CurrentMinA;
            m.CurrentMaxA = CurrentMaxA;
            m.AutoRun = AutoRun;
            return new PowerSupplyView(m, ctx, Title(), () => Connect(ctx), Measures && CheckVoltage ? new[] { VoltageMin, VoltageMax } : null);
        }

        private IPowerSupply Connect(RunContext ctx)
        {
            if (ctx.Instruments == null) throw new InvalidOperationException(Instrument + " is not connected");
            Instrument x = ctx.Instruments.Get(Needs);
            if (x.Simulator != null)
            {
                if (Measures && CheckCurrent) x.Simulator.Expect("MeasI", (CurrentMinA + CurrentMaxA) / 2);
                if (Measures && CheckVoltage) x.Simulator.Expect("MeasV", (VoltageMin + VoltageMax) / 2);
            }
            return new InstrumentSupply(x, Channel);
        }
    }

    /// <summary>1 đầu ra của nguồn trong Settings > Instruments, dùng như nguồn OWON của chương trình.</summary>
    internal sealed class InstrumentSupply : IPowerSupply
    {
        private readonly Instrument _x;
        private readonly int _ch;

        public InstrumentSupply(Instrument x, int channel)
        {
            _x = x;
            _ch = channel;
        }

        public string Idn
        {
            get { return _x.Idn; }
        }

        public string PortName
        {
            get { return _x.Config.Address; }
        }

        public bool IsSimulated
        {
            get { return _x.Simulator != null; }
        }

        public bool? LastOutputState
        {
            get { return _x.IsOn(_ch); }
        }

        public Task SetVoltageAsync(double volts)
        {
            return _x.SetLevelAsync("SetV", _ch, volts, CancellationToken.None);
        }

        public Task SetCurrentAsync(double amps)
        {
            return _x.SetLevelAsync("SetI", _ch, amps, CancellationToken.None);
        }

        public Task SetOutputAsync(bool on)
        {
            return _x.SetOutputAsync(_ch, on, CancellationToken.None);
        }

        public Task<double> MeasureVoltageAsync()
        {
            return _x.MeasureAsync("MeasV", _ch, CancellationToken.None);
        }

        public Task<double> MeasureCurrentAsync()
        {
            return _x.MeasureAsync("MeasI", _ch, CancellationToken.None);
        }

        public async Task WriteRawAsync(string command)
        {
            await _x.SendRawAsync(new[] { command }, 3000, CancellationToken.None);
        }

        public Task<string> QueryRawAsync(string command)
        {
            return _x.SendRawAsync(new[] { command }, 3000, CancellationToken.None);
        }

        public void EmergencyOff()
        {
            _x.SafeOff();
        }

        public void Dispose()
        {
            // kết nối do InstrumentHub giữ
        }
    }
}
