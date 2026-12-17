using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Forms;
using LamTester.Data;
using LamTester.Model;

namespace LamTester.UI.Pages
{
    /// <summary>Nhập số WO và quét serial number của UUT (máy quét mã vạch gõ chữ + Enter) rồi bắt đầu test.
    /// Mã board (quy trình) đã chọn ở BoardPage hiện ở trên cùng; nút "Change board" để chọn lại.
    /// Ô nào bị Admin tắt trong Cài đặt (WorkOrderInput / SerialInput = Disabled) thì ẩn và không phải nhập.
    /// Khi dùng ổ mạng chung: trước khi bắt đầu, đồng bộ để chắc chắn dùng phiên bản quy trình mới nhất,
    /// và kiểm tra serial đã PASS ở trạm nào chưa.</summary>
    [DesignerCategory("Code")]
    public class ScanPage : UserControl
    {
        private const string Checking = "Checking for updates on the shared drive...";

        private readonly MainForm _main;
        private readonly Panel _card;
        private readonly Label _board;
        private readonly Button _change;
        private readonly TextBox _wo;   // null = ô WO đang tắt
        private readonly TextBox _sn;   // null = ô S/N đang tắt
        private readonly Button _start;
        private readonly Label _msg;
        private readonly Label _info;
        private readonly DataGridView _recent;
        private TestProcedure _selected; // quy trình đang chọn; null = không có / vừa bị ẩn
        private bool _starting;

        public ScanPage(MainForm main)
        {
            _main = main;
            BackColor = Theme.Back;
            bool askWo = Session.Settings.WorkOrderInput == InputMode.Enabled;
            bool askSn = Session.Settings.SerialInput == InputMode.Enabled;

            _card = new Panel();
            _card.Size = new Size(820, 596);
            _card.BackColor = Color.White;
            Controls.Add(_card);

            var title = UiUtil.MakeLabel(askSn ? "Scan the UUT serial number" : "Start a test", Theme.Title, Theme.Primary);
            title.Location = new Point(28, 22);
            _card.Controls.Add(title);

            var equip = UiUtil.MakeLabel((Session.Hardware.Psu != null ? "✔ Power supply: " + Session.Hardware.Psu.Idn : "") +
                                         (Session.Hardware.Uut != null ? "    ✔ UUT: " + Session.Hardware.Uut.PortName : "") +
                                         string.Concat(Session.Hardware.Instruments.Names().Select(n => "    ✔ " + n)),
                Theme.Small, Theme.Pass);
            equip.Location = new Point(30, 60);
            equip.MaximumSize = new Size(760, 0);
            _card.Controls.Add(equip);

            AddCaption("Board to test", 86);
            _board = UiUtil.MakeLabel("", Theme.BigBold, Theme.Primary);
            _board.UseMnemonic = false;
            _board.AutoSize = false;
            _board.AutoEllipsis = true;
            _board.SetBounds(28, 108, 524, 28);
            _card.Controls.Add(_board);
            _change = UiUtil.NeutralButton("Change board", 230, 40);
            _change.Location = new Point(562, 92);
            _change.Click += (s, e) => { if (!_starting) _main.GoBoard(); };
            _card.Controls.Add(_change);

            _info = UiUtil.MakeLabel("", Theme.Small, Theme.Primary);
            _info.Location = new Point(28, 138);
            _info.MaximumSize = new Size(760, 0);
            _card.Controls.Add(_info);

            int y = 160;
            int startTop = y + 4; // cả 2 ô đều tắt: nút bắt đầu nằm ngay dưới tên board
            int startLeft = 28;
            if (askWo)
            {
                AddCaption("Work order (WO): type the number only, for example 0029289", y);
                _wo = new TextBox();
                _wo.Font = new Font("Segoe UI", 18f, FontStyle.Bold);
                _wo.CharacterCasing = CharacterCasing.Upper;
                _wo.SetBounds(28, y + 24, 520, 40);
                _wo.Text = Regex.Replace(Session.LastWorkOrder ?? "", "^WO(?=[0-9]+$)", ""); // cả lô board dùng chung 1 WO: không phải nhập lại mỗi board
                _wo.KeyDown += (s, e) =>
                {
                    if (e.KeyCode != Keys.Enter) return;
                    e.SuppressKeyPress = true;
                    if (_sn != null) _sn.Focus(); else Start();
                };
                _wo.TextChanged += (s, e) => _msg.Text = "";
                _card.Controls.Add(_wo);
                startTop = y + 20;
                startLeft = 562;
                y += 74;
            }
            if (askSn)
            {
                AddCaption("Serial number (scan the barcode, or type it and press Enter)", y);
                _sn = new TextBox();
                _sn.Font = new Font("Segoe UI", 24f, FontStyle.Bold);
                _sn.SetBounds(28, y + 24, 520, 50);
                _sn.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; Start(); } };
                _sn.TextChanged += (s, e) => _msg.Text = "";
                _card.Controls.Add(_sn);
                startTop = y + 24;
                startLeft = 562;
                y += 80;
            }
            if (!askWo && !askSn) y += 62;

            _start = UiUtil.PrimaryButton("START TEST  ▶", 230, 50);
            _start.Location = new Point(startLeft, startTop);
            _start.Click += (s, e) => Start();
            _card.Controls.Add(_start);

            _msg = UiUtil.MakeLabel("", Theme.BigBold, Theme.Fail);
            _msg.Location = new Point(28, y + 2);
            _msg.MaximumSize = new Size(760, 0);
            _card.Controls.Add(_msg);
            y += 48;

            Label lr = AddCaption("Recent tests", y);
            lr.ForeColor = Theme.Muted;
            _recent = new DataGridView();
            UiUtil.StyleGrid(_recent);
            _recent.SetBounds(28, y + 24, 764, 532 - (y + 24));
            _recent.CellFormatting += (s, e) => UiUtil.ColorResultCell(e);
            _card.Controls.Add(_recent);

            Button rescan = UiUtil.NeutralButton("↻ Check equipment again", 220, 40);
            rescan.Location = new Point(28, 544);
            rescan.Click += (s, e) => _main.GoEquipment();
            _card.Controls.Add(rescan);

            LoadData();
        }

        private Label AddCaption(string text, int y)
        {
            Label l = UiUtil.MakeLabel(text, Theme.BaseBold, Theme.Text);
            l.Location = new Point(28, y);
            _card.Controls.Add(l);
            return l;
        }

        private void LoadData()
        {
            try
            {
                LoadProcedure(Session.LastProcedure);
                _recent.DataSource = RunRepo.Recent(15);
            }
            catch (Exception ex)
            {
                _msg.Text = "Database error: " + ex.Message;
            }
        }

        /// <summary>Nạp bản mới nhất của quy trình name (null: chỉ khi có đúng 1 quy trình). Không bao giờ tự đổi sang mã board khác.</summary>
        private void LoadProcedure(string name)
        {
            List<TestProcedure> active = ProcedureRepo.LatestActive();
            _selected = name != null ? active.FirstOrDefault(p => p.Name == name) : (active.Count == 1 ? active[0] : null);
            _change.Visible = active.Count > 1 || (_selected == null && active.Count > 0);
            _board.Text = _selected == null ? "(none)" : _selected.Name + "   ·   " + BoardPage.Details(_selected);
        }

        private const string NotSelected = "Select the board first: press \"Change board\".";

        /// <summary>Nạp lại quy trình sau khi đồng bộ (Admin máy khác vừa lưu). notify: hiện dòng thông báo.</summary>
        public void RefreshProcedures(bool notify)
        {
            TestProcedure old = _selected;
            try
            {
                LoadProcedure(old != null ? old.Name : Session.LastProcedure);
            }
            catch (Exception ex)
            {
                _msg.Text = "Database error: " + ex.Message;
                return;
            }
            if (notify && old != null && _selected == null)
            {
                _msg.Text = "Procedure \"" + old.Name + "\" is no longer available. " + NotSelected;
            }
            else if (notify && _selected != null && (old == null || _selected.Version != old.Version))
            {
                _info.Text = "The procedure was just updated by an Admin to version " + _selected.Version + " (" + DateTime.Now.ToString("HH:mm") + ").";
            }
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            _card.Location = new Point(Math.Max(0, (Width - _card.Width) / 2), Math.Max(0, (Height - _card.Height) / 2 - 20));
        }

        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            if (Visible) BeginInvoke(new Action(FocusFirst));
        }

        /// <summary>Đưa con trỏ tới ô cần nhập tiếp theo: WO nếu còn trống, rồi tới S/N, không có ô nào thì nút bắt đầu.</summary>
        private void FocusFirst()
        {
            if (_wo != null && (_wo.TextLength == 0 || _sn == null)) _wo.Focus();
            else if (_sn != null) _sn.Focus();
            else _start.Focus();
        }

        /// <summary>Đang chuẩn bị bắt đầu test (đồng bộ / hỏi xác nhận). MainForm hoãn áp dụng thay đổi từ ổ mạng và khóa các nút trên cùng.</summary>
        public bool IsStarting
        {
            get { return _starting; }
        }

        /// <summary>Trong lúc chờ (đồng bộ, hộp thông báo) trang đã bị đóng / người dùng bị đăng xuất / có cửa sổ khác mở → bỏ việc bắt đầu test.</summary>
        private bool Gone()
        {
            return IsDisposed || _main.IsDisposed || Session.CurrentUser == null || _main.OwnedForms.Length > 0 || UiUtil.MessageBoxOpen;
        }

        /// <summary>Đánh dấu đã xem lỗi của task chạy nền không chờ (tránh lỗi "unobserved task exception").</summary>
        private static void Observe(Task t)
        {
            t.ContinueWith(x => { var ignored = x.Exception; }, TaskContinuationOptions.OnlyOnFaulted);
        }

        /// <summary>Chữ có khớp regex trong Cài đặt không. Regex trống hoặc viết sai: null (bỏ qua kiểm tra).</summary>
        private static bool? Matches(string text, string pattern, RegexOptions options)
        {
            if (string.IsNullOrEmpty(pattern)) return null;
            try
            {
                return Regex.IsMatch(text, pattern, options);
            }
            catch (ArgumentException)
            {
                return null;
            }
        }

        /// <summary>Công nhân chỉ gõ số: tự thêm chữ WO ở đầu (0029289 → WO0029289). Gõ / quét đủ cả chữ WO thì giữ nguyên.</summary>
        internal static string FullWorkOrder(string text)
        {
            string wo = (text ?? "").Trim().ToUpperInvariant();
            return Regex.IsMatch(wo, "^[0-9]+$") ? "WO" + wo : wo;
        }

        private void Reject(TextBox box, string message)
        {
            _msg.Text = message;
            box.SelectAll();
            box.Focus();
        }

        private async void Start()
        {
            if (_starting) return;
            if (_selected == null) { _msg.Text = _change.Visible ? NotSelected : "No procedure available."; return; }
            string name = _selected.Name;
            int shownVersion = _selected.Version;

            string woPattern = Session.Settings.WorkOrderRegex;
            string wo = _wo == null ? "" : FullWorkOrder(_wo.Text);
            if (_wo != null)
            {
                if (wo.Length == 0) { Reject(_wo, "Enter the work order (WO)."); return; }
                if (Matches(wo, woPattern, RegexOptions.IgnoreCase) == false) { Reject(_wo, "Wrong WO format. Type the number only, for example 0029289."); return; }
            }
            // S/N có thể có khoảng trắng ở giữa: gộp nhiều khoảng trắng liền nhau thành 1, để cùng 1 board luôn ra cùng 1 serial
            string sn = _sn == null ? "" : Regex.Replace(_sn.Text.Trim(), @"\s+", " ");
            if (_sn != null)
            {
                if (sn.Length == 0) { Reject(_sn, "Scan the serial number."); return; }
                if (_wo != null && (FullWorkOrder(sn) == wo || Matches(sn, woPattern, RegexOptions.IgnoreCase) == true)) { Reject(_sn, "This is a WO number. Scan the serial number of the board."); return; }
                if (Matches(sn, Session.Settings.SerialRegex, RegexOptions.None) == false)
                {
                    Reject(_sn, "Wrong serial number format (" + Session.Settings.SerialRegex + "). Scan again.");
                    return;
                }
            }

            _starting = true;
            _start.Enabled = false;
            _main.UpdateTopBar();
            bool marked = false; // đã đặt SyncService.TestRunning = true
            try
            {
                // 1. Admin máy khác có thể vừa sửa quy trình: nhận cập nhật (chỉ nhận, tối đa 8 giây; mất mạng thì dùng bản trên máy này).
                //    Song song: đọc lịch sử serial này trên database chung (mọi trạm) – không nhập serial thì không có gì để kiểm tra.
                bool fresh = !SyncService.Enabled;
                List<RunInfo> remote = null;
                if (SyncService.Enabled)
                {
                    SyncResult last = SyncService.Last;
                    // lỗi database máy này (LocalError) không phải mất mạng: vẫn thử nhận cập nhật
                    bool recentFail = last != null && !last.Ok && !last.Deferred && !last.NotConfigured && !last.LocalError &&
                                      (DateTime.Now - last.FinishedAt).TotalSeconds < SyncService.IntervalSeconds;
                    if (!recentFail) // vừa mất kết nối dưới 30 giây trước: không bắt công nhân chờ mỗi board
                    {
                        _info.Text = Checking;
                        Task<SyncResult> pull = SyncService.PullAsync();
                        Task<List<RunInfo>> lookup = sn.Length == 0
                            ? Task.FromResult(new List<RunInfo>())
                            : Task.Run(() => SyncService.ReadShared(m => RunRepo.HistoryForSerial(m, sn)));
                        Observe(pull);
                        Observe(lookup);
                        await Task.WhenAny(Task.WhenAll(pull, lookup), Task.Delay(8000));
                        if (Gone()) return;
                        _info.Text = "";
                        if (pull.Status != TaskStatus.RanToCompletion && SyncService.Joining)
                        {
                            // đang nối với dữ liệu chung mới (sao lưu + thay dữ liệu máy này): không test chen vào giữa
                            _msg.Text = "Connecting to the shared database – wait a moment, then press START TEST again.";
                            return;
                        }
                        if (pull.Status == TaskStatus.RanToCompletion)
                        {
                            SyncResult r = pull.Result;
                            fresh = r.Ok;
                            if (r.SettingKeys.Any(k => k.StartsWith("Psu") || k.StartsWith("Uut")))
                            {
                                // MainForm áp dụng cài đặt mới và chuyển sang trang kiểm tra thiết bị ngay khi hàm này kết thúc
                                _msg.Text = "An Admin just changed the equipment settings – the equipment must be checked again before the test.";
                                return;
                            }
                            if (r.SettingKeys.Count > 0) Session.Settings = AppSettings.Load();
                        }
                        if (lookup.Status == TaskStatus.RanToCompletion) remote = lookup.Result;
                    }
                }
                var notices = new List<string>();
                if (!fresh) notices.Add("Shared drive offline – using the procedure stored on this PC");
                if (SyncService.Enabled && sn.Length > 0 && remote == null) notices.Add("Serial number not checked at the other stations");
                string notice = notices.Count > 0 ? string.Join("; ", notices) : null;

                // Luôn đọc lại bản mới nhất trên máy này (sau khi nhận cập nhật), không dùng đối tượng nạp sẵn trong danh sách
                TestProcedure p = ProcedureRepo.GetLatest(name);
                if (p == null || !p.Active)
                {
                    RefreshProcedures(false);
                    _msg.Text = "Procedure \"" + name + "\" is no longer available. " + NotSelected;
                    return;
                }
                if (p.Version != shownVersion)
                {
                    RefreshProcedures(false);
                    UiUtil.Info(this, "Procedure \"" + p.Name + "\" was just updated by an Admin to version " + p.Version +
                                      ".\nThis test uses the new version.");
                    if (Gone()) return;
                }

                if (p.Steps.Count == 0) { _msg.Text = "The procedure has no steps."; return; }
                if (p.UsesPowerSupply() && Session.Hardware.Psu == null) { _main.GoEquipment(); return; }
                if (p.UsesUutPort() && Session.Hardware.Uut == null && !Session.Settings.Simulation) { _main.GoEquipment(); return; }
                if (!Session.Hardware.Instruments.Has(p.Instruments())) { _main.GoEquipment(); return; }

                // 2. Serial đã PASS chưa (ở máy này và mọi trạm khác nếu đọc được database chung)
                RunInfo lastPass = sn.Length == 0 ? null
                    : RunRepo.MergeHistory(RunRepo.HistoryForSerial(sn), remote)
                        .FirstOrDefault(h => h.Result == RunResults.Pass && !h.Simulated && h.ProcedureName == p.Name); // mã board khác có thể trùng S/N
                if (lastPass != null)
                {
                    bool again = UiUtil.Confirm(this, "Serial number " + sn + " already PASSED at " + lastPass.StartedAt + " (operator: " + lastPass.Operator +
                                                      (string.IsNullOrEmpty(lastPass.Station) ? "" : ", station: " + lastPass.Station) + ").\n\nTest this board again?");
                    if (Gone()) return;
                    if (!again)
                    {
                        _sn.SelectAll();
                        return;
                    }
                }

                // 3. Thay đổi đã nhận trong lúc chờ (cài đặt, tài khoản bị khóa / đổi mật khẩu) phải được áp dụng trước khi test
                string reason;
                if (!_main.PrepareForRun(out reason))
                {
                    // finally → ApplyPendingLater: chuyển sang kiểm tra thiết bị / đăng nhập lại
                    if (reason != null) _msg.Text = reason;
                    return;
                }
                // Đồng bộ nền có thể đã nhận phiên bản mới trong lúc hộp hỏi "Test lại?" đang mở
                TestProcedure latest = ProcedureRepo.GetLatest(name);
                if (latest == null || latest.Version != p.Version)
                {
                    RefreshProcedures(false);
                    _msg.Text = latest == null || !latest.Active
                        ? "Procedure \"" + name + "\" is no longer available. " + NotSelected
                        : "The procedure was just updated by an Admin to version " + latest.Version + " – press START TEST again.";
                    return;
                }

                // 4. Đánh dấu đang test TRƯỚC khi xem có đang nối dữ liệu chung không (đồng bộ nền làm ngược lại:
                //    đánh dấu đang nối rồi mới xem có test không) → không bao giờ cả hai cùng chạy.
                //    Không vào được trang chạy test (kể cả StartRun báo lỗi) → finally bỏ đánh dấu.
                SyncService.TestRunning = true;
                marked = true;
                System.Threading.Thread.MemoryBarrier();
                if (SyncService.Joining)
                {
                    _msg.Text = "Connecting to the shared database – wait a moment, then press START TEST again.";
                    return;
                }
                if (_wo != null) Session.LastWorkOrder = wo;
                Session.LastProcedure = p.Name;
                _main.StartRun(p, sn, wo, notice);
            }
            catch (Exception ex)
            {
                if (!IsDisposed) _msg.Text = "Error: " + ex.Message;
            }
            finally
            {
                // RunInProgress chỉ xem trang đang hiện: true = trang chạy test đã nhận cờ (Finish / Dispose của nó sẽ bỏ)
                if (marked && !_main.RunInProgress) SyncService.TestRunning = false;
                _starting = false;
                if (!IsDisposed)
                {
                    _start.Enabled = true;
                    if (_info.Text == Checking) _info.Text = "";
                }
                if (!_main.IsDisposed)
                {
                    _main.UpdateTopBar();
                    _main.ApplyPendingLater(); // thay đổi từ ổ mạng đã hoãn trong lúc bắt đầu test
                }
            }
        }
    }
}
