using System;
using System.ComponentModel;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using LamTester.Data;
using LamTester.Model;
using LamTester.Modules;
using LamTester.UI.Pages;

namespace LamTester.UI
{
    /// <summary>
    /// Cửa sổ chính. Luồng: Đăng nhập → Kiểm tra thiết bị (nguồn OWON, cổng UUT) → Quét serial → Chạy từng bước → Kết quả.
    /// Khi dùng ổ mạng chung: đồng bộ nền mỗi 30 giây; thay đổi nhận về (quy trình, tài khoản, cài đặt) được áp dụng
    /// khi không có test đang chạy, không đang bắt đầu test và không có cửa sổ con / hộp thông báo đang mở.
    /// </summary>
    [DesignerCategory("Code")]
    public class MainForm : Form
    {
        [DllImport("user32.dll")]
        private static extern bool IsWindowEnabled(IntPtr hWnd);

        private readonly Panel _top;
        private readonly Label _user;
        private readonly Label _sync;
        private readonly ToolTip _tip = new ToolTip();
        private readonly Timer _syncTimer;
        private readonly Label _sim;
        private bool _pendingSettings;
        private bool _pendingHardware;
        private bool _pendingUsers;
        private bool _pendingProcedures;
        private readonly Button _btnHistory;
        private readonly Button _btnEditor;
        private readonly Button _btnUsers;
        private readonly Button _btnSettings;
        private readonly Button _btnLogout;
        private readonly Panel _host;
        private Control _page;

        public MainForm()
        {
            Text = UiUtil.Caption;
            Font = Theme.Base;
            BackColor = Theme.Back;
            StartPosition = FormStartPosition.CenterScreen;
            MinimumSize = new Size(1100, 700);
            Size = new Size(1366, 860);
            WindowState = FormWindowState.Maximized;
            KeyPreview = true;

            _host = new Panel();
            _host.Dock = DockStyle.Fill;
            _host.BackColor = Theme.Back;
            Controls.Add(_host);

            _top = new Panel();
            _top.Dock = DockStyle.Top;
            _top.Height = 52;
            _top.BackColor = Theme.Primary;
            Controls.Add(_top);

            var title = UiUtil.MakeLabel(UiUtil.Caption, Theme.Title, Color.White);
            title.Location = new Point(14, 11);
            _top.Controls.Add(title);

            _sim = UiUtil.MakeLabel("  SIMULATION MODE  ", Theme.BigBold, Color.Black);
            _sim.BackColor = Theme.SimBanner;
            _sim.Location = new Point(220, 14);
            _sim.Visible = false;
            _top.Controls.Add(_sim);

            var menu = new FlowLayoutPanel();
            menu.Dock = DockStyle.Right;
            menu.AutoSize = true;
            menu.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            menu.WrapContents = false;
            menu.Padding = new Padding(0, 7, 8, 0);
            menu.BackColor = Color.Transparent;
            _top.Controls.Add(menu);

            _sync = UiUtil.MakeLabel("", Theme.Small, Color.White);
            _sync.Margin = new Padding(0, 9, 14, 0);
            _sync.Padding = new Padding(6, 3, 6, 3);
            _sync.Cursor = Cursors.Hand;
            _sync.Visible = false;
            _sync.Click += (s, e) => ShowSyncDetails();
            menu.Controls.Add(_sync);

            _user = UiUtil.MakeLabel("", Theme.BaseBold, Color.White);
            _user.Margin = new Padding(0, 10, 14, 0);
            menu.Controls.Add(_user);

            _btnHistory = TopButton("Test history", menu);
            _btnHistory.Click += (s, e) => { using (var f = new LogViewerForm()) f.ShowDialog(this); ApplyPendingLater(); };
            _btnEditor = TopButton("Edit procedure", menu);
            _btnEditor.Click += (s, e) => OpenEditor();
            _btnUsers = TopButton("Accounts", menu);
            _btnUsers.Click += (s, e) => { using (var f = new UserManagerForm()) f.ShowDialog(this); ApplyPendingLater(); };
            _btnSettings = TopButton("Settings", menu);
            _btnSettings.Click += (s, e) => OpenSettings();
            _btnLogout = TopButton("Sign out", menu);
            _btnLogout.Click += (s, e) => Logout();

            // Đồng bộ ổ mạng chung: ngay khi mở + mỗi 30 giây (chạy nền, không làm đứng giao diện)
            SyncService.Completed += OnSyncCompletedAnyThread;
            _syncTimer = new Timer();
            _syncTimer.Interval = SyncService.IntervalSeconds * 1000;
            _syncTimer.Tick += (s, e) => SyncService.RequestSync();
            _syncTimer.Start();
            Shown += (s, e) => SyncService.RequestSync();

            GoLogin();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                SyncService.Completed -= OnSyncCompletedAnyThread;
                _syncTimer.Dispose();
                _tip.Dispose();
            }
            base.Dispose(disposing);
        }

        // ---------------------------------------------------------------- Đồng bộ ổ mạng chung

        private void OnSyncCompletedAnyThread(SyncResult r)
        {
            if (IsDisposed || !IsHandleCreated) return;
            try
            {
                BeginInvoke(new Action(() => OnSyncCompleted(r)));
            }
            catch (Exception)
            {
                // cửa sổ đang đóng
            }
        }

        private void OnSyncCompleted(SyncResult r)
        {
            if (IsDisposed) return;
            UpdateSyncLabel();
            // Kể cả khi lần đồng bộ lỗi giữa chừng: những thay đổi đã nhận về máy này vẫn phải được áp dụng
            if (r.SettingKeys.Count > 0)
            {
                _pendingSettings = true;
                if (r.SettingKeys.Any(k => k.StartsWith("Psu") || k.StartsWith("Uut") || k.StartsWith("Instrument"))) _pendingHardware = true;
            }
            if (r.UsersChanged > 0) _pendingUsers = true;
            if (r.ProceduresChanged > 0) _pendingProcedures = true;
            ApplyPending();
        }

        private void UpdateSyncLabel()
        {
            bool on = SyncService.Enabled;
            _sync.Visible = on;
            if (!on) return;
            SyncResult r = SyncService.Last;
            if (r == null)
            {
                _sync.Text = "Shared drive: connecting...";
                _sync.BackColor = Theme.PrimaryDark;
                _tip.SetToolTip(_sync, SyncService.SharedDir);
                return;
            }
            if (r.Ok)
            {
                _sync.Text = "Shared drive: OK " + r.FinishedAt.ToString("HH:mm") + (r.RunsPending > 0 ? "  (waiting to send: " + r.RunsPending + ")" : "");
                _sync.BackColor = Theme.PrimaryDark;
            }
            else if (r.Deferred)
            {
                _sync.Text = "Shared drive: update after this test";
                _sync.BackColor = Theme.PrimaryDark;
            }
            else if (r.NeedsAdopt)
            {
                // file dữ liệu chung có nhưng chưa có mã nhận diện: Admin vào Cài đặt → Đồng bộ ngay để xử lý
                _sync.Text = "Shared drive: database not ready";
                _sync.BackColor = Theme.Warn;
            }
            else if (r.LocalError)
            {
                // lỗi ở test_log.db của máy này (bận / hỏng / đầy ổ đĩa), không phải mất mạng
                _sync.Text = "Database error on this PC";
                _sync.BackColor = Theme.Warn;
            }
            else
            {
                _sync.Text = "Shared drive: OFFLINE" + (r.RunsPending > 0 ? "  (waiting to send: " + r.RunsPending + ")" : "");
                _sync.BackColor = Theme.Warn;
            }
            _tip.SetToolTip(_sync, SyncService.SharedDir + "\n" + r.FinishedAt.ToString("HH:mm:ss") + " – " + r.Summary() + "\n(Click for details / to synchronize now)");
        }

        private void ShowSyncDetails()
        {
            if (ScanStarting) return; // đang bắt đầu test: không mở hộp thoại chen vào
            SyncResult r = SyncService.Last;
            string msg = "Shared folder: " + SyncService.SharedDir + "\n\n" +
                         (r == null ? "Not synchronized yet." : "Last sync: " + r.FinishedAt.ToString("HH:mm:ss") + "\n" + r.Summary()) +
                         "\n\nSynchronized automatically every " + SyncService.IntervalSeconds + " seconds. Synchronize now?";
            if (UiUtil.Confirm(this, msg))
            {
                _sync.Text = "Shared drive: synchronizing...";
                SyncService.RequestSync();
            }
        }

        private bool HasPending
        {
            get { return _pendingSettings || _pendingUsers || _pendingProcedures || _pendingHardware; }
        }

        private bool ScanStarting
        {
            get
            {
                var scan = _page as ScanPage;
                return scan != null && scan.IsStarting;
            }
        }

        /// <summary>Có thể đổi trang / nạp lại dữ liệu ngay không: không đang test, không đang bắt đầu test,
        /// không có cửa sổ con (Sửa quy trình, Tài khoản...) hay hộp thông báo đang mở.</summary>
        private bool CanApplyNow
        {
            get
            {
                if (IsDisposed || RunInProgress || ScanStarting || OwnedForms.Length > 0 || UiUtil.MessageBoxOpen) return false;
                return !IsHandleCreated || IsWindowEnabled(Handle); // cửa sổ bị khóa = đang có hộp thoại modal
            }
        }

        /// <summary>Áp dụng thay đổi nhận từ ổ mạng chung (hoãn lại khi chưa phù hợp – xem CanApplyNow).</summary>
        private void ApplyPending()
        {
            if (!HasPending || !CanApplyNow) return;

            if (_pendingSettings)
            {
                _pendingSettings = false;
                try { Session.Settings = AppSettings.Load(); }
                catch (Exception) { }
                UpdateTopBar();
            }

            if (_pendingHardware)
            {
                // cài đặt nguồn/cổng UUT chung thay đổi → kiểm tra lại thiết bị (trang kết quả: để tới lúc về trang quét – xem GoScan)
                if (Session.CurrentUser == null || _page is LoginPage)
                {
                    _pendingHardware = false; // đăng nhập xong sẽ kiểm tra thiết bị
                }
                else if (_page is ScanPage || _page is EquipmentPage)
                {
                    _pendingHardware = false;
                    GoEquipment();
                    return;
                }
            }

            if (_pendingUsers && !ApplyUsers()) return;

            if (_pendingProcedures)
            {
                _pendingProcedures = false;
                var scan = _page as ScanPage;
                if (scan != null) scan.RefreshProcedures(true);
                var board = _page as BoardPage;
                if (board != null) board.Reload();
            }
        }

        /// <summary>Tài khoản thay đổi: người đang đăng nhập bị khóa / bỏ / đổi mật khẩu ở máy khác → đăng xuất (đang ở trang kết quả thì
        /// để người test xem xong, đăng xuất khi chuyển trang); đổi quyền / họ tên → cập nhật. Trả về false nếu đã chuyển sang trang đăng nhập.</summary>
        private bool ApplyUsers()
        {
            User me = Session.CurrentUser;
            if (me != null)
            {
                User u;
                try
                {
                    u = UserRepo.Find(me.Username);
                }
                catch (Exception)
                {
                    return true; // đọc lỗi: để lần sau
                }
                if (u == null || !u.Active || u.PwdHash != me.PwdHash)
                {
                    if (_page is ResultPage) return true;
                    _pendingUsers = false;
                    Audit.Log("LOGOUT", "Account " + me.Username + " locked / password changed / no longer in the shared database");
                    GoLogin();
                    UiUtil.Info(this, "Account '" + me.Username + "' was locked by an Admin, its password was changed, or it is no longer in the shared database.\nPlease sign in again.");
                    return false;
                }
                Session.CurrentUser = u; // cập nhật quyền / họ tên mới
                UpdateTopBar();
            }
            _pendingUsers = false;
            var login = _page as LoginPage;
            if (login != null) login.RefreshUsers();
            return true;
        }

        /// <summary>Áp dụng thay đổi đang chờ sau khi đổi trang / đóng cửa sổ con / bắt đầu test xong (chạy sau, tránh gọi lồng).</summary>
        public void ApplyPendingLater()
        {
            if (!HasPending || IsDisposed || !IsHandleCreated) return;
            BeginInvoke(new Action(ApplyPending));
        }

        private static Button TopButton(string text, Control parent)
        {
            Button b = UiUtil.MakeButton(text, Theme.PrimaryDark, Color.White, 0, 36, Theme.BaseBold);
            b.AutoSize = true;
            b.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            b.Padding = new Padding(8, 0, 8, 0);
            b.Margin = new Padding(3, 1, 3, 0);
            parent.Controls.Add(b);
            return b;
        }

        public bool RunInProgress
        {
            get
            {
                var r = _page as RunnerPage;
                return r != null && r.IsRunning;
            }
        }

        public void UpdateTopBar()
        {
            bool logged = Session.CurrentUser != null;
            bool admin = Session.IsAdmin;
            bool running = RunInProgress || ScanStarting;
            _user.Text = logged ? Session.CurrentUser.DisplayName + (admin ? "  (Admin)" : "") : "";
            _sim.Visible = Session.Settings != null && Session.Settings.Simulation;
            _btnHistory.Visible = logged;
            _btnEditor.Visible = admin;
            _btnUsers.Visible = admin;
            _btnSettings.Visible = admin;
            _btnLogout.Visible = logged;
            _btnHistory.Enabled = !ScanStarting;
            _btnEditor.Enabled = !running;
            _btnSettings.Enabled = !running;
            _btnUsers.Enabled = !running;
            _btnLogout.Enabled = !running;
            UpdateSyncLabel();
        }

        public void ShowPage(Control page)
        {
            Control old = _page;
            _page = page;
            page.Dock = DockStyle.Fill;
            _host.SuspendLayout();
            _host.Controls.Add(page);
            if (old != null)
            {
                _host.Controls.Remove(old);
                old.Dispose();
            }
            _host.ResumeLayout();
            UpdateTopBar();
            page.Focus();
            ApplyPendingLater();
        }

        public void GoLogin()
        {
            Session.CurrentUser = null;
            Session.LastWorkOrder = null;
            Session.LastProcedure = null;
            ShowPage(new LoginPage(this));
        }

        public void OnLoggedIn()
        {
            Audit.Log("LOGIN", "");
            if (MustSelectBoard()) GoBoard();
            else GoEquipment();
        }

        /// <summary>Công nhân phải chọn mã board trước: có nhiều quy trình mà chưa chọn, hoặc quy trình đang chọn vừa bị ẩn.</summary>
        private static bool MustSelectBoard()
        {
            try
            {
                var active = ProcedureRepo.LatestActive();
                return ProcedureRepo.Selected(active) == null && (active.Count > 0 || Session.LastProcedure != null);
            }
            catch (Exception)
            {
                return false; // lỗi đọc database: trang quét S/N sẽ báo
            }
        }

        public void GoBoard()
        {
            Session.LastProcedure = null;
            ShowPage(new BoardPage(this));
        }

        /// <summary>Đã chọn board: kiểm tra thiết bị mà quy trình đó cần, rồi tới trang quét S/N.</summary>
        public void SelectBoard(string procedureName)
        {
            Session.LastProcedure = procedureName;
            GoEquipment();
        }

        public void GoEquipment()
        {
            // cài đặt mới đã nhận nhưng chưa nạp: nạp trước, để lần kiểm tra thiết bị dùng đúng cài đặt mới
            ReloadPendingSettings();
            _pendingHardware = false; // đang kiểm tra lại thiết bị ngay đây
            ShowPage(new EquipmentPage(this));
        }

        private void ReloadPendingSettings()
        {
            if (!_pendingSettings) return;
            _pendingSettings = false;
            try { Session.Settings = AppSettings.Load(); }
            catch (Exception) { }
            UpdateTopBar();
        }

        /// <summary>Gọi ngay trước khi bắt đầu test: nạp cài đặt đã nhận nhưng còn chờ, đọc lại tài khoản đang đăng nhập.
        /// false = chưa được test: cài đặt thiết bị vừa đổi (reason = lý do; ApplyPendingLater sẽ chuyển sang kiểm tra thiết bị)
        /// hoặc tài khoản đã bị khóa / đổi mật khẩu / bỏ (reason = null; ApplyPendingLater sẽ đăng xuất và báo).</summary>
        public bool PrepareForRun(out string reason)
        {
            reason = null;
            ReloadPendingSettings();
            if (_pendingHardware)
            {
                reason = "An Admin just changed the equipment settings – the equipment must be checked again before the test.";
                return false;
            }
            User me = Session.CurrentUser;
            if (me == null) return false;
            User u;
            try
            {
                u = UserRepo.Find(me.Username);
            }
            catch (Exception)
            {
                return true; // đọc lỗi: giữ tài khoản đang đăng nhập
            }
            if (u == null || !u.Active || u.PwdHash != me.PwdHash)
            {
                _pendingUsers = true;
                return false;
            }
            Session.CurrentUser = u; // quyền / họ tên mới nhất (ví dụ Admin vừa bị bỏ quyền ở máy khác)
            UpdateTopBar();
            return true;
        }

        public void GoScan()
        {
            if (Session.CurrentUser == null)
            {
                GoLogin();
                return;
            }
            if (_pendingHardware)
            {
                // cài đặt nguồn/cổng UUT chung đã đổi trong lúc test: kiểm tra lại thiết bị trước khi test board tiếp
                _pendingHardware = false;
                GoEquipment();
                return;
            }
            if (MustSelectBoard())
            {
                GoBoard();
                return;
            }
            ShowPage(new ScanPage(this));
        }

        /// <param name="serial">Serial number; trống = không nhập (Admin tắt trong Cài đặt).</param>
        /// <param name="workOrder">Số WO (tên thư mục log); trống = không nhập.</param>
        /// <param name="notice">Cảnh báo hiện trên trang chạy test và ghi vào ghi chú (ví dụ chưa kiểm tra được serial ở trạm khác). null = không có.</param>
        public void StartRun(TestProcedure p, string serial, string workOrder, string notice)
        {
            if (Session.CurrentUser == null)
            {
                GoLogin();
                return;
            }
            var ctx = new RunContext();
            ctx.Psu = Session.Hardware.Psu;
            ctx.Uut = Session.Hardware.Uut;
            ctx.Instruments = Session.Hardware.Instruments;
            ctx.Settings = Session.Settings;
            ctx.Simulated = Session.Settings.Simulation;
            ctx.Notice = notice;
            ShowPage(new RunnerPage(this, p, serial, workOrder, ctx));
        }

        public void ShowResult(long runId)
        {
            ShowPage(new ResultPage(this, runId));
        }

        private void Logout()
        {
            if (RunInProgress) return;
            Audit.Log("LOGOUT", "");
            GoLogin();
        }

        private void OpenEditor()
        {
            if (!Session.IsAdmin || RunInProgress) return;
            using (var f = new ProcedureEditorForm())
            {
                f.ShowDialog(this);
                if (f.HardwareTouched) _pendingHardware = true;
            }
            _pendingProcedures = false; // trang quét được tạo lại ngay dưới đây
            var board = _page as BoardPage;
            if (board != null) board.Reload();
            if (_page is ScanPage) GoScan();
            else ApplyPendingLater();
        }

        private void OpenSettings()
        {
            if (!Session.IsAdmin || RunInProgress) return;
            bool changed, hardware;
            using (var f = new SettingsForm())
            {
                f.ShowDialog(this);
                changed = f.Saved;
                hardware = f.HardwareTouched;
            }
            // Đã lưu, hoặc trong lúc cửa sổ Cài đặt mở có cài đặt mới nhận về (kể cả sau lần nạp cuối của SettingsForm): nạp lại
            if (changed) _pendingSettings = true;
            ReloadPendingSettings();
            UpdateTopBar();
            // Đã lưu cài đặt, hoặc đã quét nguồn bằng cài đặt chưa lưu → kiểm tra lại thiết bị (ngay, hoặc khi về trang quét)
            if (changed || hardware) _pendingHardware = true;
            ApplyPendingLater();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            var runner = _page as RunnerPage;
            if (runner != null && runner.IsRunning)
            {
                if (!UiUtil.Confirm(this, "A test is running. Closing the program STOPS the test (recorded as STOPPED) and switches the power supply OFF.\n\nClose the program?"))
                {
                    e.Cancel = true;
                    return;
                }
                runner.Abort("Program closed");
            }
            base.OnFormClosing(e);
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            Session.Hardware.Shutdown();
            base.OnFormClosed(e);
        }
    }
}
