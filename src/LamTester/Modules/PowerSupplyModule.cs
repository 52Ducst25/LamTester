using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Xml.Serialization;
using LamTester.Data;
using LamTester.Hardware;
using LamTester.Hardware.Instruments;
using LamTester.Model;
using LamTester.UI;

namespace LamTester.Modules
{
    public enum PsuAction
    {
        [Description("Power ON")] OutputOn,
        [Description("Power OFF")] OutputOff,
        [Description("Set voltage/current")] SetLevels,
        [Description("Power cycle")] PowerCycle,
        [Description("Measure V/A only")] Measure
    }

    /// <summary>Mọi nguồn lập trình: OWON SP6101 của trạm (chương trình tự dò cổng, đặt mặc định 24 V / 5 A trong Settings) hoặc nguồn khác trong thư viện.
    /// Quy trình lưu từ các bản trước không có mục Model trong XML: đó là nguồn OWON (giá trị ở hàm khởi tạo).</summary>
    [ModuleInfo("Power supply", "Switches a power supply on or off, power cycle, set V/A, check voltage and current. Select your model: OWON SP6101, Keithley, BK Precision...", Order = 1, Group = ModuleGroups.Equipment)]
    public class PowerSupplyModule : InstrumentModule
    {
        public PowerSupplyModule()
        {
            Instrument = InstrumentLibrary.MainSupply;
            Channel = 1;
            Action = PsuAction.OutputOn;
            Voltage = 0;
            CurrentLimit = 0;
            SettleMs = 800;
            VoltageWaitMs = 10000;
            OffTimeMs = 3000;
            CheckVoltage = false;
            VoltageMin = 0;
            VoltageMax = 1;
            CheckCurrent = false;
            CurrentMinA = 0;
            CurrentMaxA = 3;
            AutoRun = true;
        }

        [XmlIgnore, Browsable(false)]
        public override InstrumentKind? Kind
        {
            get { return InstrumentKind.Supply; }
        }

        [Category("2. What to do"), DisplayName("Action"), RefreshProperties(RefreshProperties.All), TypeConverter(typeof(EnumTextConverter)),
         Description("Power ON, Power OFF, Set voltage/current (without switching on), Power cycle (off, then on again), or only measure.")]
        public PsuAction Action { get; set; }

        [Category("2. What to do"), DisplayName("Channel"), Description("Output of a power supply with more than one channel.")]
        public int Channel { get; set; }

        [Category("2. What to do"), DisplayName("Voltage (V)"), Description("For the OWON SP6101: 0 = the default voltage in Settings (24 V).")]
        public double Voltage { get; set; }

        [Category("2. What to do"), DisplayName("Current limit (A)"), Description("For the OWON SP6101: 0 = the default current limit in Settings (5 A).")]
        public double CurrentLimit { get; set; }

        [Category("2. What to do"), DisplayName("Off time (ms)"), Description("Power cycle: time between OFF and ON.")]
        public int OffTimeMs { get; set; }

        [Category("3. PASS / FAIL"), DisplayName("Check the voltage"), RefreshProperties(RefreshProperties.All), Description("True: PASS when the measured voltage is within Min–Max.")]
        public bool CheckVoltage { get; set; }

        [Category("3. PASS / FAIL"), DisplayName("Voltage min (V)")]
        public double VoltageMin { get; set; }

        [Category("3. PASS / FAIL"), DisplayName("Voltage max (V)")]
        public double VoltageMax { get; set; }

        [Category("3. PASS / FAIL"), DisplayName("Check the current"), RefreshProperties(RefreshProperties.All), Description("True: PASS when the measured current is within Min–Max.")]
        public bool CheckCurrent { get; set; }

        [Category("3. PASS / FAIL"), DisplayName("Current min (A)")]
        public double CurrentMinA { get; set; }

        [Category("3. PASS / FAIL"), DisplayName("Current max (A)")]
        public double CurrentMaxA { get; set; }

        [Category("4. Timing"), DisplayName("Settling time (ms)"), Description("Shortest wait after switching on, before measuring.")]
        public int SettleMs { get; set; }

        /// <summary>Quy trình lưu từ bản trước không có mục này trong XML: dùng giá trị mặc định ở hàm khởi tạo.</summary>
        [Category("4. Timing"), DisplayName("Max wait for voltage (ms)"),
         Description("After switching on, keep measuring until the voltage has reached the set value and is stable, then record it. This is the longest wait. 0 = do not wait, record the first reading.")]
        public int VoltageWaitMs { get; set; }

        [Category("4. Timing"), DisplayName("Run automatically"), Description("True: runs by itself when the modules above are done. False: the operator presses the button.")]
        public bool AutoRun { get; set; }

        /// <summary>Nguồn OWON SP6101 của trạm (HardwareManager.Psu); false = nguồn khai báo trong Settings > Instruments.</summary>
        [XmlIgnore, Browsable(false)]
        public override bool UsesPowerSupply
        {
            get { return InstrumentLibrary.Same(Instrument, InstrumentLibrary.MainSupply); }
        }

        [XmlIgnore, Browsable(false)]
        public override InstrumentNeed Needs
        {
            get { return UsesPowerSupply ? null : base.Needs; }
        }

        private bool HasLevels
        {
            get { return Action != PsuAction.OutputOff && Action != PsuAction.Measure; }
        }

        /// <summary>Chỉ xét điện áp / dòng ở những việc có đo lúc nguồn đang bật.</summary>
        private bool Measures
        {
            get { return Action != PsuAction.OutputOff && Action != PsuAction.SetLevels; }
        }

        internal bool ChecksV
        {
            get { return Measures && CheckVoltage; }
        }

        internal bool ChecksI
        {
            // OWON tắt nguồn mà có kiểm tra dòng: quy trình lưu bằng bản cũ vẫn chấm như trước
            get { return CheckCurrent && (Measures || (UsesPowerSupply && Action == PsuAction.OutputOff)); }
        }

        public override bool Shows(string property)
        {
            switch (property)
            {
                case "Channel":
                    if (UsesPowerSupply) return false;
                    InstrumentDriver d = InstrumentLibrary.DriverOf(Session.Settings, Instrument);
                    return Channel != 1 || d == null || d.Channels > 1; // d = null: tên riêng chưa khai báo ở máy này
                case "Voltage":
                case "CurrentLimit": return HasLevels;
                case "OffTimeMs": return Action == PsuAction.PowerCycle;
                case "CheckVoltage": return Measures;
                case "CheckCurrent": return Measures || ChecksI;
                case "VoltageMin":
                case "VoltageMax": return ChecksV;
                case "CurrentMinA":
                case "CurrentMaxA": return ChecksI;
                case "SettleMs":
                case "VoltageWaitMs": return Measures;
                default: return true;
            }
        }

        public override string Problem()
        {
            string p = base.Problem();
            if (p != null) return p;
            if (!UsesPowerSupply && HasLevels && (Voltage <= 0 || CurrentLimit <= 0)) return "set the voltage and the current limit of " + Title() + ".";
            if (ChecksV && VoltageMin > VoltageMax) return "power supply: voltage min > max.";
            return ChecksI && CurrentMinA > CurrentMaxA ? "power supply: current min > max." : null;
        }

        /// <summary>Tên trong log: nguồn của trạm giữ tên "Power supply" như các bản trước, nguồn khác ghi model (và kênh).</summary>
        internal string Title()
        {
            return UsesPowerSupply ? "Power supply" : NameShown + (Channel > 1 ? " CH" + Channel : "");
        }

        /// <summary>Lấy nguồn lúc bắt đầu chạy.</summary>
        internal IPowerSupply Open(RunContext ctx)
        {
            if (UsesPowerSupply)
            {
                if (ctx.Psu == null) throw new InvalidOperationException("OWON power supply not connected");
                return ctx.Psu;
            }
            if (ctx.Instruments == null) throw new InvalidOperationException(NameShown + " is not connected");
            Instrument x = ctx.Instruments.Get(Needs);
            if (x.Simulator != null)
            {
                if (ChecksI) x.Simulator.Expect("MeasI", (CurrentMinA + CurrentMaxA) / 2);
                if (ChecksV) x.Simulator.Expect("MeasV", (VoltageMin + VoltageMax) / 2);
            }
            return new InstrumentSupply(x, Channel);
        }

        public static string ActionText(PsuAction a)
        {
            switch (a)
            {
                case PsuAction.OutputOn: return "Power ON";
                case PsuAction.OutputOff: return "Power OFF";
                case PsuAction.SetLevels: return "Set voltage / current";
                case PsuAction.PowerCycle: return "Power cycle (OFF, then ON)";
                default: return "Measure voltage / current";
            }
        }

        public override string Summary()
        {
            string s = NameShown + (!UsesPowerSupply && Channel > 1 ? " CH" + Channel : "") + ": " + ActionText(Action);
            if (HasLevels) s += "  " + (Voltage > 0 ? UiUtil.Num(Voltage) : "default") + " V / " + (CurrentLimit > 0 ? UiUtil.Num(CurrentLimit) : "default") + " A";
            var lim = new List<string>();
            if (ChecksV) lim.Add(InstrumentView.Limits(VoltageMin, VoltageMax, "V"));
            if (ChecksI) lim.Add(InstrumentView.Limits(CurrentMinA, CurrentMaxA, "A"));
            return lim.Count > 0 ? s + "  [" + string.Join(",  ", lim) + "]" : s;
        }

        public override ModuleView CreateView(RunContext ctx)
        {
            if (!UsesPowerSupply && HasLevels && (Voltage <= 0 || CurrentLimit <= 0)) throw new InvalidOperationException(Problem());
            return new PowerSupplyView(this, ctx);
        }
    }

    internal class PowerSupplyView : ModuleView
    {
        private readonly PowerSupplyModule _m;
        private readonly RunContext _ctx;
        private readonly Label _state;
        private readonly Label _readout;
        private readonly Label _verdict;
        private readonly Button _runBtn;
        private CancellationTokenSource _cts;
        private bool _running;
        private bool _done;
        private string _error;
        private string _note = "";
        private double? _v;
        private double? _i;
        private double _setV;
        private double _setI;

        public PowerSupplyView(PowerSupplyModule m, RunContext ctx)
        {
            _m = m;
            _ctx = ctx;
            AddWrapLabel("⚡ " + (m.UsesPowerSupply ? "" : m.Title() + ":  ") + PowerSupplyModule.ActionText(m.Action) + Levels(), Theme.BigBold, Theme.Text);
            FlowLayoutPanel row = AddRow();
            _state = UiUtil.MakeLabel(m.AutoRun ? "Waiting for its turn..." : "Press the button to run", Theme.Big, Theme.Muted);
            _state.Margin = new Padding(0, 9, 12, 4);
            row.Controls.Add(_state);
            _readout = UiUtil.MakeLabel("", Theme.StepBold, Theme.Primary);
            _readout.Margin = new Padding(0, 5, 12, 4);
            row.Controls.Add(_readout);
            _verdict = VerdictLabel();
            row.Controls.Add(_verdict);
            _runBtn = UiUtil.NeutralButton(m.AutoRun ? "Run again" : "Run", 120, 38);
            _runBtn.Visible = !m.AutoRun;
            _runBtn.Click += async (s, e) => await RunAutoAsync();
            row.Controls.Add(_runBtn);
            if (m.ChecksV)
                AddHint("Allowed supply voltage: " + InstrumentView.Limits(m.VoltageMin, m.VoltageMax, "V"));
            if (m.ChecksI)
                AddHint("Allowed supply current: " + InstrumentView.Limits(m.CurrentMinA, m.CurrentMaxA, "A"));
        }

        private string Levels()
        {
            if (_m.Action == PsuAction.OutputOff || _m.Action == PsuAction.Measure) return "";
            double v = _m.Voltage > 0 ? _m.Voltage : (_ctx.Settings != null ? _ctx.Settings.PsuVoltage : 24);
            double i = _m.CurrentLimit > 0 ? _m.CurrentLimit : (_ctx.Settings != null ? _ctx.Settings.PsuCurrent : 5);
            _setV = v;
            _setI = i;
            return "  (" + UiUtil.Num(v) + " V, limit " + UiUtil.Num(i) + " A)";
        }

        public override bool IsAuto
        {
            get { return _m.AutoRun; }
        }

        public override bool IsBusy
        {
            get { return _running; }
        }

        public override bool IsComplete
        {
            get { return _done; }
        }

        public override async Task RunAutoAsync()
        {
            if (_running) return;
            Started = true;
            _running = true;
            _done = false;
            _error = null;
            _note = "";
            _v = null;
            _i = null;
            _runBtn.Enabled = false;
            _cts = new CancellationTokenSource();
            SetStatus(ModuleStatus.Running);
            _state.ForeColor = Theme.Running;
            _state.Text = "Running...";
            ShowVerdict(_verdict, null, "", "");
            _readout.Text = "";
            NotifyChanged();
            try
            {
                await Execute(_cts.Token);
            }
            catch (OperationCanceledException)
            {
                _error = "Cancelled";
            }
            catch (Exception ex)
            {
                _error = ex.Message;
            }
            _running = false;
            if (IsDisposed) return;
            _runBtn.Enabled = true;
            _runBtn.Visible = true;
            if (_error != null)
            {
                _done = false;
                SetStatus(ModuleStatus.Fail);
                _state.ForeColor = Theme.Fail;
                _state.Text = "ERROR: " + _error;
                _runBtn.Text = "Try again";
            }
            else
            {
                _done = true;
                _state.ForeColor = _note.Length > 0 ? Theme.Warn : Theme.Pass;
                _state.Text = _note.Length > 0 ? "Done, but " + _note : "Done";
                if (_m.ChecksI || _m.ChecksV)
                {
                    bool ok = (!_m.ChecksI || CurrentOk()) && (!_m.ChecksV || VoltageOk());
                    if (!_m.ChecksV) ShowVerdict(_verdict, ok, "Current OK", "Current out of limits");
                    else ShowVerdict(_verdict, ok, "WITHIN LIMITS", "OUT OF LIMITS");
                    SetStatus(ok ? ModuleStatus.Pass : ModuleStatus.Fail);
                }
                else
                {
                    SetStatus(ModuleStatus.Done);
                }
            }
            NotifyChanged();
        }

        private bool CurrentOk()
        {
            return _i.HasValue && _i.Value >= _m.CurrentMinA && _i.Value <= _m.CurrentMaxA;
        }

        private bool VoltageOk()
        {
            return _v.HasValue && _v.Value >= _m.VoltageMin && _v.Value <= _m.VoltageMax;
        }

        private async Task Execute(CancellationToken ct)
        {
            IPowerSupply p = _m.Open(_ctx);
            Levels();
            switch (_m.Action)
            {
                case PsuAction.OutputOn:
                    await p.SetVoltageAsync(_setV);
                    await p.SetCurrentAsync(_setI);
                    ct.ThrowIfCancellationRequested(); // vừa bấm POWER OFF / Stop: không được bật lên nữa
                    await p.SetOutputAsync(true);
                    await Settle(ct);
                    await MeasureStable(p, _setV, ct);
                    break;
                case PsuAction.OutputOff:
                    await p.SetOutputAsync(false);
                    await Task.Delay(Math.Min(_m.SettleMs, 500), ct);
                    await Measure(p);
                    break;
                case PsuAction.SetLevels:
                    await p.SetVoltageAsync(_setV);
                    await p.SetCurrentAsync(_setI);
                    break;
                case PsuAction.PowerCycle:
                    await p.SetOutputAsync(false);
                    int total = Math.Max(0, _m.OffTimeMs);
                    DateTime start = DateTime.Now;
                    while (true)
                    {
                        int left = total - (int)(DateTime.Now - start).TotalMilliseconds;
                        if (left <= 0) break;
                        _state.Text = "OFF, switching on again in " + Math.Ceiling(left / 1000.0) + " s...";
                        await Task.Delay(Math.Min(250, left), ct);
                    }
                    await p.SetVoltageAsync(_setV);
                    await p.SetCurrentAsync(_setI);
                    ct.ThrowIfCancellationRequested();
                    await p.SetOutputAsync(true);
                    await Settle(ct);
                    await MeasureStable(p, _setV, ct);
                    break;
                default:
                    await MeasureStable(p, null, ct);
                    break;
            }
        }

        private async Task Settle(CancellationToken ct)
        {
            if (_m.SettleMs <= 0) return;
            _state.Text = "Settling...";
            await Task.Delay(_m.SettleMs, ct);
        }

        /// <summary>
        /// Đo sau khi bật nguồn: điện áp cần một lúc mới lên tới mức đặt, đo ngay chỉ được 18–19 V thay vì 24 V.
        /// Đo lặp lại đến khi 2 lần liền nhau gần như bằng nhau và (nếu có target) đã tới mức đặt, rồi mới lấy số để ghi log.
        /// Quá VoltageWaitMs vẫn chưa tới (chập, chạm giới hạn dòng): ghi số đo thật kèm ghi chú, không chờ mãi.
        /// target = null (chỉ đo): không biết mức đặt nên chỉ chờ điện áp đứng yên.
        /// </summary>
        private async Task MeasureStable(IPowerSupply p, double? target, CancellationToken ct)
        {
            double tolerance = target.HasValue ? Math.Max(0.2, target.Value * 0.02) : 0;
            bool ready = _m.VoltageWaitMs <= 0;
            double? last = null;
            Stopwatch sw = Stopwatch.StartNew();
            while (!ready && sw.ElapsedMilliseconds < _m.VoltageWaitMs)
            {
                double? now = null;
                try { now = await p.MeasureVoltageAsync(); }
                catch (TimeoutException) { }  // nguồn đang bận bật output: hỏi lại, lần đo cuối bên dưới vẫn báo lỗi nếu mất kết nối
                catch (FormatException) { }
                ct.ThrowIfCancellationRequested();
                if (target.HasValue && p.LastOutputState == false)
                    throw new InvalidOperationException("The power supply was switched OFF before the voltage was up");
                if (now.HasValue)
                {
                    ready = last.HasValue && Math.Abs(now.Value - last.Value) <= 0.1 &&
                            (!target.HasValue || Math.Abs(now.Value - target.Value) <= tolerance);
                    _state.Text = target.HasValue ? "Waiting for " + UiUtil.Num(target.Value) + " V..." : "Waiting for a stable voltage...";
                    _readout.Text = UiUtil.Num(now.Value) + " V";
                }
                last = now;
                if (!ready) await Task.Delay(250, ct);
            }
            await Measure(p);
            if (ready) return;
            if (!target.HasValue) _note = "voltage not stable";
            else if (Math.Abs(_v.Value - target.Value) > tolerance) _note = UiUtil.Num(target.Value) + " V not reached";
        }

        private async Task Measure(IPowerSupply p)
        {
            _state.Text = "Measuring...";
            _v = await p.MeasureVoltageAsync();
            _i = await p.MeasureCurrentAsync();
            if (!IsDisposed) _readout.Text = UiUtil.Num(_v.Value) + " V   " + UiUtil.Num(_i.Value) + " A";
        }

        public override void Cancel()
        {
            if (_cts != null) _cts.Cancel();
        }

        public override List<ModuleResult> GetResults()
        {
            var list = new List<ModuleResult>();
            string measured = _v.HasValue ? UiUtil.Num(_v.Value) + " V, " + UiUtil.Num(_i ?? 0) + " A" : (_error ?? "");
            if (_v.HasValue && _note.Length > 0) measured += " (" + _note + ")";
            string expected = _m.Action == PsuAction.OutputOff || _m.Action == PsuAction.Measure ? "" : UiUtil.Num(_setV) + " V / " + UiUtil.Num(_setI) + " A";
            list.Add(new ModuleResult(_m.Title() + ": " + PowerSupplyModule.ActionText(_m.Action), expected, measured, "",
                _error != null ? Verdict.Fail : Verdict.Done));
            string name = _m.UsesPowerSupply ? "Supply" : _m.Title();
            if (_m.ChecksV)
            {
                list.Add(new ModuleResult(name + " voltage", InstrumentView.Limits(_m.VoltageMin, _m.VoltageMax, ""),
                    _v.HasValue ? InstrumentView.Num(_v.Value) : "", "V", VoltageOk() ? Verdict.Pass : Verdict.Fail));
            }
            if (_m.ChecksI)
            {
                list.Add(new ModuleResult(name + " current", InstrumentView.Limits(_m.CurrentMinA, _m.CurrentMaxA, ""),
                    _i.HasValue ? InstrumentView.Num(_i.Value) : "", "A", CurrentOk() ? Verdict.Pass : Verdict.Fail));
            }
            return list;
        }
    }
}
