using System;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using LamTester.Data;
using LamTester.Hardware.Instruments;
using LamTester.UI;

namespace LamTester.Modules
{
    /// <summary>Phần chung của các module dùng thiết bị đo (DMM, tải điện tử, lệnh SCPI): nút chạy, trạng thái, số đo, PASS/FAIL, dừng, chạy lại.</summary>
    internal abstract class InstrumentView : ModuleView
    {
        protected readonly RunContext Ctx;
        protected readonly Label State;
        protected readonly Label Readout;
        private readonly InstrumentNeed _need;
        private readonly bool _auto;
        private readonly string _again;
        private readonly Label _verdict;
        private readonly Button _runBtn;
        private readonly Label _errorText;
        private CancellationTokenSource _cts;
        private bool _running;
        private bool _done;

        /// <summary>Lỗi của lần chạy gần nhất (null = không lỗi).</summary>
        protected string Error { get; private set; }

        protected InstrumentView(RunContext ctx, InstrumentNeed need, bool auto, string title, string hint, string run, string again)
        {
            Ctx = ctx;
            _need = need;
            _auto = auto;
            _again = again;
            AddWrapLabel(title, Theme.BigBold, Theme.Text);
            AddHint(hint);
            FlowLayoutPanel row = AddRow();
            _runBtn = auto ? UiUtil.NeutralButton(again, 140, 38) : UiUtil.PrimaryButton(run, 160, 42);
            _runBtn.Visible = !auto;
            _runBtn.Click += async (s, e) => await RunAutoAsync();
            row.Controls.Add(_runBtn);
            State = UiUtil.MakeLabel(auto ? "Waiting for its turn..." : "Press " + run, Theme.Big, Theme.Muted);
            State.Margin = new Padding(4, 10, 12, 4);
            row.Controls.Add(State);
            Readout = UiUtil.MakeLabel("", Theme.StepBold, Theme.Primary);
            Readout.Margin = new Padding(0, 6, 8, 4);
            row.Controls.Add(Readout);
            _verdict = VerdictLabel();
            row.Controls.Add(_verdict);
            _errorText = AddWrapLabel("", Theme.Big, Theme.Fail);
            _errorText.Visible = false;
        }

        public override bool IsAuto
        {
            get { return _auto; }
        }

        public override bool IsBusy
        {
            get { return _running; }
        }

        public override bool IsComplete
        {
            get { return _done; }
        }

        /// <summary>Xóa kết quả cũ trước khi chạy.</summary>
        protected abstract void Reset();

        /// <summary>Việc cần làm. Ném ngoại lệ khi lỗi.</summary>
        protected abstract Task Execute(Instrument x, CancellationToken ct);

        /// <summary>true = PASS, false = FAIL, null = module không có tiêu chí.</summary>
        protected abstract bool? Judge();

        public override async Task RunAutoAsync()
        {
            if (_running) return;
            Started = true;
            _running = true;
            _done = false;
            Error = null;
            Reset();
            _runBtn.Enabled = false;
            _cts = new CancellationTokenSource();
            SetStatus(ModuleStatus.Running);
            State.ForeColor = Theme.Running;
            State.Text = "Running...";
            Readout.Text = "";
            _errorText.Visible = false;
            ShowVerdict(_verdict, null, "", "");
            NotifyChanged();
            try
            {
                if (Ctx.Instruments == null) throw new InvalidOperationException(_need.Alias + " is not connected");
                await Execute(Ctx.Instruments.Get(_need), _cts.Token);
            }
            catch (OperationCanceledException)
            {
                Error = "Cancelled";
            }
            catch (Exception ex)
            {
                Error = ex.Message;
                Audit.Log("INSTRUMENT_ERROR", _need.Alias + ": " + ex.Message);
            }
            _running = false;
            if (IsDisposed) return;
            _runBtn.Enabled = true;
            _runBtn.Visible = true;
            if (Error != null)
            {
                SetStatus(ModuleStatus.Fail);
                State.ForeColor = Theme.Fail;
                State.Text = "ERROR";
                _errorText.Text = Error;
                _errorText.Visible = true;
                _runBtn.Text = "Try again";
            }
            else
            {
                _done = true;
                _runBtn.Text = _again;
                bool? ok = Judge();
                State.Text = ok.HasValue ? "" : "Done";
                State.ForeColor = Theme.Pass;
                if (ok.HasValue) ShowVerdict(_verdict, ok, "WITHIN LIMITS", "OUT OF LIMITS");
                SetStatus(!ok.HasValue ? ModuleStatus.Done : (ok.Value ? ModuleStatus.Pass : ModuleStatus.Fail));
            }
            NotifyChanged();
        }

        public override void Cancel()
        {
            if (_cts != null) _cts.Cancel();
        }

        public override void FillExpected()
        {
            if (!_running && !_done) RunAutoAsync();
        }

        /// <summary>Số đo để hiện và ghi log: tối đa 5 số lẻ, số rất nhỏ thì ghi dạng mũ.</summary>
        public static string Num(double v)
        {
            double a = Math.Abs(v);
            return v.ToString(a > 0 && a < 0.001 ? "G4" : "0.#####", CultureInfo.InvariantCulture);
        }

        public static string Limits(double min, double max, string unit)
        {
            return UiUtil.Num(min) + " – " + UiUtil.Num(max) + (string.IsNullOrEmpty(unit) ? "" : " " + unit);
        }
    }
}
