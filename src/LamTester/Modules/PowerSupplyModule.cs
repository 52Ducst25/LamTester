using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Xml.Serialization;
using LamTester.Hardware;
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

    [ModuleInfo("OWON power supply", "The program controls the power supply: on, off, power cycle, set V/A, measure current. Runs by itself when it is its turn.", Order = 7)]
    public class PowerSupplyModule : StepModule
    {
        public PowerSupplyModule()
        {
            Action = PsuAction.OutputOn;
            Voltage = 0;
            CurrentLimit = 0;
            SettleMs = 800;
            VoltageWaitMs = 10000;
            OffTimeMs = 3000;
            CheckCurrent = false;
            CurrentMinA = 0;
            CurrentMaxA = 3;
            AutoRun = true;
        }

        [Category("Power supply"), DisplayName("Action"),
         Description("OutputOn = on, OutputOff = off, PowerCycle = off then on again, SetLevels = only set V/A, Measure = only measure.")]
        public PsuAction Action { get; set; }

        [Category("Power supply"), DisplayName("Voltage (V)"), Description("0 = use the value in Settings (24 V).")]
        public double Voltage { get; set; }

        [Category("Power supply"), DisplayName("Current limit (A)"), Description("0 = use the value in Settings (5 A).")]
        public double CurrentLimit { get; set; }

        [Category("Timing"), DisplayName("Settling time (ms)"), Description("Shortest wait after switching on, before measuring.")]
        public int SettleMs { get; set; }

        /// <summary>Quy trình lưu từ bản trước không có mục này trong XML: dùng giá trị mặc định ở hàm khởi tạo.</summary>
        [Category("Timing"), DisplayName("Max wait for voltage (ms)"),
         Description("After switching on, keep measuring until the voltage has reached the set value and is stable, then record it. This is the longest wait. 0 = do not wait, record the first reading.")]
        public int VoltageWaitMs { get; set; }

        [Category("Timing"), DisplayName("Off time in a power cycle (ms)")]
        public int OffTimeMs { get; set; }

        [Category("Current check"), DisplayName("Check the supply current"), Description("True: compare the measured current with Min–Max.")]
        public bool CheckCurrent { get; set; }

        [Category("Current check"), DisplayName("Min current (A)")]
        public double CurrentMinA { get; set; }

        [Category("Current check"), DisplayName("Max current (A)")]
        public double CurrentMaxA { get; set; }

        [Category("Run"), DisplayName("Run automatically"), Description("True: runs by itself when the modules above are done. False: the operator presses the button.")]
        public bool AutoRun { get; set; }

        [XmlIgnore, Browsable(false)]
        public override bool UsesPowerSupply
        {
            get { return true; }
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
            string s = "Power supply: " + ActionText(Action);
            if (Action == PsuAction.OutputOn || Action == PsuAction.SetLevels || Action == PsuAction.PowerCycle)
            {
                s += "  " + (Voltage > 0 ? UiUtil.Num(Voltage) : "default") + " V / " + (CurrentLimit > 0 ? UiUtil.Num(CurrentLimit) : "default") + " A";
            }
            if (CheckCurrent) s += "  [I " + UiUtil.Num(CurrentMinA) + "–" + UiUtil.Num(CurrentMaxA) + " A]";
            return s;
        }

        public override ModuleView CreateView(RunContext ctx)
        {
            return new PowerSupplyView(this, ctx);
        }
    }

    internal class PowerSupplyView : ModuleView
    {
        private readonly PowerSupplyModule _m;
        private readonly RunContext _ctx;
        private readonly string _name;
        private readonly Func<IPowerSupply> _connect;
        private readonly double[] _vLimits;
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
            : this(m, ctx, null, null, null)
        {
        }

        /// <summary>Dùng cho nguồn khác trong Settings > Instruments (xem SupplyModule).</summary>
        /// <param name="name">Tên nguồn (PSU1...); null = nguồn OWON của chương trình.</param>
        /// <param name="connect">Lấy nguồn lúc bắt đầu chạy; null = nguồn OWON của chương trình.</param>
        /// <param name="vLimits">Min, Max của điện áp; null = không kiểm tra điện áp.</param>
        internal PowerSupplyView(PowerSupplyModule m, RunContext ctx, string name, Func<IPowerSupply> connect, double[] vLimits)
        {
            _m = m;
            _ctx = ctx;
            _name = name;
            _connect = connect;
            _vLimits = vLimits;
            AddWrapLabel("⚡ " + (name == null ? "" : name + ":  ") + PowerSupplyModule.ActionText(m.Action) + Levels(), Theme.BigBold, Theme.Text);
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
            if (vLimits != null)
                AddHint("Allowed supply voltage: " + UiUtil.Num(vLimits[0]) + " – " + UiUtil.Num(vLimits[1]) + " V");
            if (m.CheckCurrent)
                AddHint("Allowed supply current: " + UiUtil.Num(m.CurrentMinA) + " – " + UiUtil.Num(m.CurrentMaxA) + " A");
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
                if ((_m.CheckCurrent && _i.HasValue) || _vLimits != null)
                {
                    bool ok = (!_m.CheckCurrent || CurrentOk()) && VoltageOk();
                    if (_vLimits == null) ShowVerdict(_verdict, ok, "Current OK", "Current out of limits");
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
            return _vLimits == null || (_v.HasValue && _v.Value >= _vLimits[0] && _v.Value <= _vLimits[1]);
        }

        private IPowerSupply Psu()
        {
            if (_connect != null) return _connect();
            if (_ctx.Psu == null) throw new InvalidOperationException("OWON power supply not connected");
            return _ctx.Psu;
        }

        private async Task Execute(CancellationToken ct)
        {
            IPowerSupply p = Psu();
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
            list.Add(new ModuleResult((_name ?? "Power supply") + ": " + PowerSupplyModule.ActionText(_m.Action), expected, measured, "",
                _error != null ? Verdict.Fail : Verdict.Done));
            if (_vLimits != null)
            {
                list.Add(new ModuleResult(_name + " voltage", UiUtil.Num(_vLimits[0]) + " – " + UiUtil.Num(_vLimits[1]),
                    _v.HasValue ? UiUtil.Num(_v.Value) : "", "V", VoltageOk() ? Verdict.Pass : Verdict.Fail));
            }
            if (_m.CheckCurrent)
            {
                list.Add(new ModuleResult(_name == null ? "Supply current" : _name + " current", UiUtil.Num(_m.CurrentMinA) + " – " + UiUtil.Num(_m.CurrentMaxA),
                    _i.HasValue ? UiUtil.Num(_i.Value) : "", "A", CurrentOk() ? Verdict.Pass : Verdict.Fail));
            }
            return list;
        }
    }
}
