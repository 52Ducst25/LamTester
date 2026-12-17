using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using LamTester.Data;
using LamTester.Hardware;
using LamTester.Hardware.Instruments;
using LamTester.Model;
using LamTester.Modules;
using LamTester.Reports;

namespace LamTester.UI.Pages
{
    /// <summary>
    /// Màn hình chạy test: mỗi lần 1 bước. Bấm TIẾP khi mọi module của bước đã xong.
    /// Kết quả mỗi bước được ghi vào database ngay khi bấm TIẾP (mất điện giữa chừng vẫn còn log).
    /// </summary>
    [DesignerCategory("Code")]
    public class RunnerPage : UserControl
    {
        private enum StepState { Pending, Pass, Fail, Done }

        private readonly MainForm _main;
        private readonly TestProcedure _proc;
        private readonly string _serial;
        private readonly RunContext _ctx;
        private readonly long _runId;
        private readonly DateTime _startTime = DateTime.Now;
        private readonly StepState[] _states;
        private readonly int[] _attempts;

        private readonly ListBox _list;
        private readonly Panel _stepHost;
        private readonly Label _psuLabel;
        private readonly Label _timeLabel;
        private readonly Label _hint;
        private readonly Button _btnNext;
        private readonly Button _btnBack;
        private readonly Button _btnRetry;
        private readonly Button _btnStop;
        private readonly Timer _timer;

        private StepView _view;
        private int _index = -1;
        private bool _finished;
        private bool _polling;
        private int _tick;
        private readonly string _psuName;

        public RunnerPage(MainForm main, TestProcedure proc, string serial, string workOrder, RunContext ctx)
        {
            _main = main;
            _proc = proc;
            _serial = string.IsNullOrEmpty(serial) ? RunRepo.NoSerial : serial;
            _ctx = ctx;
            _states = new StepState[proc.Steps.Count];
            _attempts = new int[proc.Steps.Count];
            BackColor = Theme.Back;

            // ----- Giữa: bước hiện tại -----
            _stepHost = new Panel();
            _stepHost.Dock = DockStyle.Fill;
            _stepHost.BackColor = Theme.Back;
            Controls.Add(_stepHost);

            // ----- Trái: danh sách bước -----
            _list = new ListBox();
            _list.Dock = DockStyle.Left;
            _list.Width = 330;
            _list.DrawMode = DrawMode.OwnerDrawFixed;
            _list.ItemHeight = 30;
            _list.IntegralHeight = false;
            _list.BorderStyle = BorderStyle.None;
            _list.BackColor = Color.White;
            _list.Font = Theme.Base;
            for (int i = 0; i < proc.Steps.Count; i++) _list.Items.Add(i);
            _list.DrawItem += DrawStepItem;
            _list.DoubleClick += (s, e) => AdminJump();
            _list.SelectedIndexChanged += (s, e) => { if (_list.SelectedIndex != _index && _index >= 0) _list.SelectedIndex = _index; };
            Controls.Add(_list);

            // ----- Trên: thông tin -----
            var top = new Panel();
            top.Dock = DockStyle.Top;
            top.Height = 64;
            top.BackColor = Color.White;
            top.Paint += (s, e) => { using (var p = new Pen(Theme.Border)) e.Graphics.DrawLine(p, 0, top.Height - 1, top.Width, top.Height - 1); };
            Controls.Add(top);

            bool hasSerial = !string.IsNullOrEmpty(serial), hasWo = !string.IsNullOrEmpty(workOrder);
            var sn = UiUtil.MakeLabel(hasSerial ? "SN: " + serial : (hasWo ? "WO: " + workOrder : "No S/N"), new Font("Segoe UI", 20f, FontStyle.Bold), Theme.Text);
            sn.Location = new Point(14, 12);
            top.Controls.Add(sn);
            var info = UiUtil.MakeLabel((hasSerial && hasWo ? "WO: " + workOrder + "   ·   " : "") + proc.Name + " v" + proc.Version + (string.IsNullOrWhiteSpace(proc.PartNumber) ? "" : "  (" + proc.PartNumber.Trim() + ")") + "   ·   " + Session.UserName +
                                        (ctx.Simulated ? "   ·   SIMULATION" : ""), Theme.Base, Theme.Muted);
            info.Location = new Point(Math.Max(320, sn.PreferredWidth + 30), 8);
            top.Controls.Add(info);
            _timeLabel = UiUtil.MakeLabel("00:00", Theme.BaseBold, Theme.Muted);
            _timeLabel.Location = new Point(info.Left, 34);
            top.Controls.Add(_timeLabel);
            Label notice = null;
            if (!string.IsNullOrEmpty(ctx.Notice))
            {
                // Cảnh báo (ví dụ mất mạng lúc bắt đầu): 1 dòng, cắt "..." nếu màn hình hẹp; nội dung đầy đủ có trong ghi chú lần test
                notice = UiUtil.MakeLabel("⚠ " + ctx.Notice, Theme.Small, Theme.Warn);
                notice.AutoSize = false;
                notice.AutoEllipsis = true;
                notice.SetBounds(info.Left + 70, 36, 400, 20);
                top.Controls.Add(notice);
            }

            var right = new FlowLayoutPanel();
            right.Dock = DockStyle.Right;
            right.AutoSize = true;
            right.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            right.WrapContents = false;
            right.Padding = new Padding(0, 10, 10, 0);
            top.Controls.Add(right);
            if (notice != null)
            {
                EventHandler fit = (s, e) => notice.Width = Math.Max(120, right.Left - notice.Left - 12);
                top.Resize += fit;
                right.Resize += fit;
            }
            // nhãn này chỉ biết nguồn OWON SP6101: quy trình không dùng thì ẩn, dùng thêm nguồn khác thì ghi rõ tên
            _psuName = proc.Instruments().Any(n => n.Kind == InstrumentKind.Supply) ? "OWON: " : "Supply: ";
            _psuLabel = UiUtil.MakeLabel(_psuName + "—", Theme.BigBold, Theme.Muted);
            _psuLabel.Visible = proc.UsesPowerSupply();
            _psuLabel.Margin = new Padding(0, 10, 14, 0);
            right.Controls.Add(_psuLabel);
            Button estop = UiUtil.DangerButton("POWER OFF", 150, 42);
            estop.Click += (s, e) => EmergencyOff();
            right.Controls.Add(estop);

            // ----- Dưới: nút điều khiển -----
            var bottom = new Panel();
            bottom.Dock = DockStyle.Bottom;
            bottom.Height = 78;
            bottom.BackColor = Color.White;
            bottom.Paint += (s, e) => { using (var p = new Pen(Theme.Border)) e.Graphics.DrawLine(p, 0, 0, bottom.Width, 0); };
            Controls.Add(bottom);

            _btnStop = UiUtil.NeutralButton("■ Stop test", 140, 54);
            _btnStop.Font = Theme.BigBold;
            _btnStop.ForeColor = Theme.Fail;
            _btnStop.Location = new Point(12, 12);
            _btnStop.Click += (s, e) => StopByUser();
            bottom.Controls.Add(_btnStop);

            _hint = UiUtil.MakeLabel("", Theme.BigBold, Theme.Muted);
            _hint.Location = new Point(170, 26);
            bottom.Controls.Add(_hint);

            var btns = new FlowLayoutPanel();
            btns.Dock = DockStyle.Right;
            btns.AutoSize = true;
            btns.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            btns.WrapContents = false;
            btns.Padding = new Padding(0, 8, 10, 0);
            bottom.Controls.Add(btns);
            _btnBack = UiUtil.NeutralButton("◀ Back", 140, 58);
            _btnBack.Font = Theme.BigBold;
            _btnBack.Click += (s, e) => GoBack();
            btns.Controls.Add(_btnBack);
            _btnRetry = UiUtil.NeutralButton("↻ Repeat step", 160, 58);
            _btnRetry.Font = Theme.BigBold;
            _btnRetry.Click += (s, e) => RetryStep();
            btns.Controls.Add(_btnRetry);
            _btnNext = UiUtil.PrimaryButton("NEXT  ▶", 240, 58);
            _btnNext.Font = new Font("Segoe UI", 18f, FontStyle.Bold);
            _btnNext.Click += (s, e) => Next();
            btns.Controls.Add(_btnNext);

            _timer = new Timer();
            _timer.Interval = 1000;
            _timer.Tick += async (s, e) => await OnTimer();

            string psuIdn = EquipmentText(proc, ctx);
            _runId = RunRepo.StartRun(serial, workOrder, proc, Session.UserName, Session.Settings.StationName, psuIdn, ctx.Simulated);
            SyncService.TestRunning = true; // đồng bộ nền không nối sang database chung mới trong lúc test
            Audit.Log("RUN_START", _serial + (hasWo ? " " + workOrder : "") + " run#" + _runId);
            if (!string.IsNullOrEmpty(ctx.Notice))
            {
                try { RunRepo.AppendRemark(_runId, ctx.Notice); }
                catch (Exception) { }
            }
        }

        /// <summary>Thiết bị dùng để test, ghi vào log: nguồn OWON, kèm DMM / tải / nguồn khác mà quy trình dùng.</summary>
        private static string EquipmentText(TestProcedure proc, RunContext ctx)
        {
            var list = new List<string>();
            List<InstrumentNeed> needs = proc.Instruments();
            if (ctx.Psu != null && (needs.Count == 0 || proc.UsesPowerSupply())) list.Add(ctx.Psu.Idn);
            foreach (InstrumentNeed n in needs)
            {
                try { if (ctx.Instruments != null) list.Add(n.Alias + ": " + ctx.Instruments.Get(n).Idn); }
                catch (InvalidOperationException) { } // chưa nối: module sẽ báo lỗi khi chạy
            }
            return string.Join("; ", list);
        }

        public bool IsRunning
        {
            get { return !_finished; }
        }

        public long RunId
        {
            get { return _runId; }
        }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            _timer.Start();
            ShowStep(0);
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            // Phím tắt: F5 / Ctrl+Enter = TIẾP (Enter thường để dành cho ô nhập)
            if (keyData == Keys.F5 || keyData == (Keys.Control | Keys.Enter))
            {
                if (_btnNext.Enabled) Next();
                return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        // ---------------------------------------------------------------- Hiển thị bước

        private void ShowStep(int index)
        {
            if (_view != null)
            {
                _view.CancelAll();
                _stepHost.Controls.Remove(_view);
                _view.Dispose();
                _view = null;
            }
            _index = index;
            TestStep step = _proc.Steps[index];
            _view = new StepView(step, _ctx, index, _proc.Steps.Count);
            _view.Dock = DockStyle.Fill;
            _view.StateChanged += (s, e) => UpdateButtons();
            _stepHost.Controls.Add(_view);
            _list.SelectedIndex = index;
            _list.Invalidate();
            UpdateButtons();
            PrepareTermite(step);
            _view.Start();
            _view.Focus();
        }

        /// <summary>Bước có lệnh gửi UUT: Termite sẽ hiện ở góc dưới bên phải vùng bước (không che nút TIẾP). Bước khác: đóng Termite.</summary>
        private void PrepareTermite(TestStep step)
        {
            TermiteLink t = _ctx.Simulated ? null : _ctx.Uut;
            if (t == null) return;
            if (step.Modules.Any(m => m.UsesUutPort)) t.Place(_stepHost.RectangleToScreen(_stepHost.ClientRectangle), _main.Handle);
            else t.Release();
        }

        private void UpdateButtons()
        {
            if (_view == null || _finished) return;
            bool busy = _view.IsBusy;
            bool complete = _view.IsComplete;
            _btnNext.Enabled = complete && !busy;
            _btnNext.Text = _index == _proc.Steps.Count - 1 ? "FINISH  ✔" : "NEXT  ▶";
            _btnBack.Enabled = !busy && _index > 0;
            _btnRetry.Enabled = !busy;
            _btnStop.Enabled = !busy;
            if (busy) { _hint.Text = "Running..."; _hint.ForeColor = Theme.Running; }
            else if (!complete) { _hint.Text = "Complete all items of this step, then press NEXT"; _hint.ForeColor = Theme.Muted; }
            else if (_view.Views.Any(v => v.Status == ModuleStatus.Fail)) { _hint.Text = "FAIL item in this step"; _hint.ForeColor = Theme.Fail; }
            else { _hint.Text = "✔ Step complete – press NEXT"; _hint.ForeColor = Theme.Pass; }
        }

        private void DrawStepItem(object sender, DrawItemEventArgs e)
        {
            if (e.Index < 0) return;
            TestStep s = _proc.Steps[e.Index];
            bool current = e.Index == _index;
            Color back = current ? Theme.NoteBack : Color.White;
            using (var b = new SolidBrush(back)) e.Graphics.FillRectangle(b, e.Bounds);
            string icon;
            Color c;
            switch (_states[e.Index])
            {
                case StepState.Pass: icon = "✔"; c = Theme.Pass; break;
                case StepState.Done: icon = "✔"; c = Theme.Pass; break;
                case StepState.Fail: icon = "✘"; c = Theme.Fail; break;
                default: icon = current ? "▶" : "○"; c = current ? Theme.Primary : Theme.Pending; break;
            }
            var r = e.Bounds;
            TextRenderer.DrawText(e.Graphics, icon, Theme.BaseBold, new Rectangle(r.X + 6, r.Y, 22, r.Height), c,
                TextFormatFlags.VerticalCenter | TextFormatFlags.Left);
            string text = (s.Section ?? "") + "  " + (s.Number ?? "") + "   " + RichText.Plain(s.Text).Replace("\r", " ").Replace("\n", " ");
            TextRenderer.DrawText(e.Graphics, text, current ? Theme.BaseBold : Theme.Base, new Rectangle(r.X + 30, r.Y, r.Width - 34, r.Height),
                current ? Theme.Primary : Theme.Text, TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }

        // ---------------------------------------------------------------- Điều hướng

        private bool SaveCurrent(List<StepResultRow> rows)
        {
            _attempts[_index]++;
            try
            {
                RunRepo.SaveStepResults(_runId, _index, _proc.Steps[_index], _attempts[_index], rows);
                return true;
            }
            catch (Exception ex)
            {
                UiUtil.Error(this, "Cannot save the result in the database:\n" + ex.Message + "\n\nPress NEXT again to retry.");
                _attempts[_index]--;
                return false;
            }
        }

        private void Next()
        {
            if (_view == null || _finished || !_view.IsComplete || _view.IsBusy) return;
            List<StepResultRow> rows = _view.CollectResults();
            List<StepResultRow> fails = rows.Where(r => r.Result.IsFail).ToList();
            TestStep step = _proc.Steps[_index];

            if (fails.Count > 0)
            {
                FailChoice choice;
                if (_ctx.Uut != null) _ctx.Uut.Lower(); // không che hộp thoại FAIL
                using (var d = new FailDialog(step.Title(), fails, step.StopOnFail))
                {
                    d.ShowDialog(this);
                    choice = d.Choice;
                }
                if (!SaveCurrent(rows)) return;
                _states[_index] = StepState.Fail;
                _list.Invalidate();
                if (choice == FailChoice.Retry)
                {
                    ShowStep(_index);
                    return;
                }
                if (choice == FailChoice.Stop)
                {
                    // kết quả bước đã lưu xong: lỗi ghi ghi chú không được chặn việc kết thúc test
                    try { RunRepo.AppendRemark(_runId, "Stopped at step " + step.Section + " " + step.Number + " (FAIL)"); }
                    catch (Exception) { }
                    Finish(RunResults.Fail);
                    return;
                }
                try { RunRepo.AppendRemark(_runId, "Step " + step.Section + " " + step.Number + " FAIL, continued"); }
                catch (Exception) { }
            }
            else
            {
                if (!SaveCurrent(rows)) return;
                _states[_index] = rows.Any(r => r.Result.Result == Verdict.Pass) ? StepState.Pass : StepState.Done;
            }

            if (_index >= _proc.Steps.Count - 1)
            {
                FinishNormally();
                return;
            }
            ShowStep(_index + 1);
        }

        private void GoBack()
        {
            if (_index <= 0 || (_view != null && _view.IsBusy)) return;
            ShowStep(_index - 1);
        }

        private void RetryStep()
        {
            if (_view != null && _view.IsBusy) return;
            ShowStep(_index);
        }

        private void AdminJump()
        {
            int target = _list.IndexFromPoint(_list.PointToClient(Cursor.Position));
            if (target < 0 || target == _index || _finished) return;
            if (!Session.IsAdmin)
            {
                return;
            }
            if (_view != null && _view.IsBusy) return;
            TestStep s = _proc.Steps[target];
            if (!UiUtil.Confirm(this, "Admin: jump to step " + s.Section + " " + s.Number + "?\n(Skipped steps make the final result INCOMPLETE.)")) return;
            try { RunRepo.AppendRemark(_runId, "Admin jumped from step " + _proc.Steps[_index].Number + " to " + s.Number); }
            catch (Exception) { } // ghi chú phụ: lỗi database máy này không được chặn việc nhảy bước
            ShowStep(target);
        }

        private void StopByUser()
        {
            if (_finished) return;
            if (!UiUtil.Confirm(this, "Stop the test of board " + _serial + "?\nThe result is recorded as STOPPED and the power supply is switched OFF.")) return;
            string reason = InputBox.Show(this, "Stop test", "Reason (optional):", "");
            Abort(string.IsNullOrWhiteSpace(reason) ? "Stopped by the operator" : "Stopped by the operator: " + reason.Trim());
            _main.ShowResult(_runId);
        }

        /// <summary>Dừng test (STOPPED), tắt nguồn. Dùng khi bấm Dừng hoặc thoát chương trình.</summary>
        public void Abort(string reason)
        {
            if (_finished) return;
            try { RunRepo.AppendRemark(_runId, reason); }
            catch (Exception) { }
            Finish(RunResults.Stopped, false);
        }

        private void FinishNormally()
        {
            string result;
            if (_states.Any(s => s == StepState.Fail)) result = RunResults.Fail;
            else if (_states.Any(s => s == StepState.Pending)) result = RunResults.Incomplete;
            else result = RunResults.Pass;
            Finish(result);
        }

        private void Finish(string result)
        {
            Finish(result, true);
        }

        private void Finish(string result, bool showResult)
        {
            if (_finished) return;
            _finished = true;
            _timer.Stop();
            if (_view != null) _view.CancelAll();
            Session.Hardware.EmergencyOff(); // luôn tắt nguồn khi kết thúc
            string on = Session.Hardware.StillOn();
            if (_ctx.Uut != null) _ctx.Uut.Release();
            while (true)
            {
                try
                {
                    RunRepo.Finish(_runId, result);
                    Audit.Log("RUN_END", _serial + " run#" + _runId + " " + result);
                    break;
                }
                catch (Exception ex)
                {
                    // không ghi được (database đang bận...): cho thử lại, để không mất kết quả PASS/FAIL
                    if (!UiUtil.Confirm(this, "Cannot save the final result (" + result + "):\n" + ex.Message + "\n\nTry again?")) break;
                }
            }
            TestLog.TryWrite(_runId); // file log logs\<WO>\...; lỗi ghi file không ảnh hưởng kết quả đã lưu trong database
            SyncService.TestRunning = false;
            SyncService.RequestSync(); // gửi kết quả lên ổ mạng chung ngay (nếu có), chạy nền
            if (on.Length > 0) UiUtil.Error(this, HardwareManager.NotOffText(on)); // sau khi đã lưu xong kết quả
            if (showResult) _main.ShowResult(_runId);
        }

        // ---------------------------------------------------------------- Nguồn

        private void EmergencyOff()
        {
            if (_view != null) _view.CancelAll(); // module đang chạy (hoặc module kế tiếp) không được bật nguồn lên lại
            Session.Hardware.EmergencyOff();
            if (_ctx.Psu != null && _ctx.Psu.IsSimulated) _ctx.Psu.EmergencyOff();
            try { RunRepo.AppendRemark(_runId, "POWER OFF pressed at step " + _proc.Steps[Math.Max(0, _index)].Number); }
            catch (Exception) { }
            string on = Session.Hardware.StillOn();
            if (on.Length > 0)
            {
                UiUtil.Error(this, HardwareManager.NotOffText(on));
                return;
            }
            _psuLabel.Text = _psuName + "OFF";
            _psuLabel.ForeColor = Theme.Fail;
            UiUtil.Info(this, (_proc.Instruments().Any(n => n.Kind != InstrumentKind.DMM) ? "All power supplies and electronic loads are OFF." : "The power supply is OFF.") + "\nWhen ready, press \"Repeat step\" (a step that switches the supply on will switch it on again) or \"Stop test\".");
        }

        private async Task OnTimer()
        {
            if (_finished || IsDisposed) return;
            _tick++;
            TimeSpan t = DateTime.Now - _startTime;
            _timeLabel.Text = ((int)t.TotalMinutes).ToString("00") + ":" + t.Seconds.ToString("00");

            IPowerSupply psu = _ctx.Psu;
            if (psu == null || _polling) return;
            if (psu.LastOutputState != true)
            {
                _psuLabel.Text = _psuName + "OFF";
                _psuLabel.ForeColor = Theme.Muted;
                return;
            }
            if (!_psuLabel.Text.StartsWith(_psuName + "ON"))
            {
                _psuLabel.Text = _psuName + "ON";
                _psuLabel.ForeColor = Theme.Pass;
            }
            if (_view != null && _view.IsBusy && _tick % 3 != 0) return; // bớt đọc khi module đang dùng nguồn
            _polling = true;
            try
            {
                double v = await psu.MeasureVoltageAsync();
                double a = await psu.MeasureCurrentAsync();
                if (IsDisposed || _finished) return;
                _psuLabel.Text = _psuName + "ON  " + UiUtil.Num(v) + " V  " + UiUtil.Num(a) + " A";
                _psuLabel.ForeColor = Theme.Pass;
                double trip = Session.Settings.OverCurrentTripA;
                if (trip > 0 && a > trip)
                {
                    if (_view != null) _view.CancelAll();
                    Session.Hardware.EmergencyOff();
                    // lỗi ghi ghi chú không được làm mất cảnh báo QUÁ DÒNG bên dưới
                    try { RunRepo.AppendRemark(_runId, "Overcurrent " + UiUtil.Num(a) + " A > " + UiUtil.Num(trip) + " A at step " + _proc.Steps[_index].Number + ": supply switched off automatically"); }
                    catch (Exception) { }
                    string on = Session.Hardware.StillOn();
                    _psuLabel.Text = _psuName + (on.Length == 0 ? "OFF (overcurrent)" : "overcurrent");
                    _psuLabel.ForeColor = Theme.Fail;
                    UiUtil.Error(this, "OVERCURRENT: " + UiUtil.Num(a) + " A (trip level " + UiUtil.Num(trip) + " A).\n" +
                                        (on.Length == 0 ? "The power supply was switched OFF. Check the board / the wiring before you continue." : HardwareManager.NotOffText(on)));
                }
            }
            catch (Exception ex)
            {
                if (!IsDisposed)
                {
                    _psuLabel.Text = _psuName + "connection lost?";
                    _psuLabel.ForeColor = Theme.Fail;
                    Audit.Log("PSU_POLL_ERROR", ex.Message);
                }
            }
            finally
            {
                _polling = false;
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                SyncService.TestRunning = false; // trang test đóng (kể cả lỗi giữa chừng) → cho phép đồng bộ nối lại
                _timer.Stop();
                _timer.Dispose();
                if (_view != null) _view.CancelAll();
            }
            base.Dispose(disposing);
        }
    }
}
