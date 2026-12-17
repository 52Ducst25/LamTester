using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Windows.Forms;
using LamTester.Data;
using LamTester.Reports;
using LamTester.UI;

namespace LamTester
{
    internal static class Program
    {
        /// <summary>
        /// Tham số dòng lệnh (không bắt buộc):
        ///   --base "D:\ThuMuc"      dùng thư mục khác thay cho C:\Spartronics\LAM (để thử nghiệm/đào tạo)
        ///   --selftest "D:\Out"     chạy tự kiểm tra không cần giao diện, ghi kết quả + ảnh chụp màn hình ra thư mục
        ///   --noupdate              không tự cập nhật chương trình từ ổ mạng chung lần mở này (máy Admin vừa build bản mới, chưa phát hành)
        ///   --updated               (do script tự cập nhật thêm vào khi mở lại chương trình)
        /// </summary>
        [STAThread]
        private static int Main(string[] args)
        {
            string selfTestDir = null;
            bool justUpdated = false;
            bool noUpdate = false;
            for (int i = 0; i < args.Length; i++)
            {
                if (args[i] == "--base" && i + 1 < args.Length) AppPaths.BaseDir = args[++i];
                else if (args[i] == "--selftest" && i + 1 < args.Length) selfTestDir = args[++i];
                else if (args[i] == AppUpdater.UpdatedFlag) justUpdated = true;
                else if (args[i] == "--noupdate") noUpdate = true;
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            if (selfTestDir != null)
            {
                return SelfTest.Run(selfTestDir);
            }

            bool createdNew;
            using (var mutex = new Mutex(true, "LamTester_LAM007_SingleInstance", out createdNew))
            {
                if (!createdNew)
                {
                    MessageBox.Show(UiUtil.Caption + " is already running.", UiUtil.Caption,
                        MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return 1;
                }
                if (!justUpdated && AppUpdater.UpdateInProgress())
                {
                    // script cập nhật đang chép file vào thư mục chương trình: mở lúc này sẽ khóa file, làm hỏng việc cập nhật
                    MessageBox.Show("The program is updating and will start again in a few seconds.\nIf it does not start, wait 1 minute and start it yourself.",
                        UiUtil.Caption, MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return 1;
                }

                Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
                Application.ThreadException += (s, e) => HandleFatal(e.Exception);
                AppDomain.CurrentDomain.UnhandledException += (s, e) => HandleFatal(e.ExceptionObject as Exception);
                Application.ApplicationExit += (s, e) => Session.Hardware.Shutdown();

                string notice;
                try
                {
                    bool hadDb = File.Exists(AppPaths.DbFile);
                    Db.Initialize();
                    // Vừa chép code / thư mục mới lên máy này: lấy lại đường dẫn database chung và cài đặt riêng của máy
                    notice = StationMemory.Restore(hadDb,
                        dir => BusyForm.Run(null, "Looking for the shared database...", () => NetPath.FileExists(SyncService.MasterFile(dir), 5000) == true),
                        (dir, runs) => MessageBox.Show("A shared database was found:\n" + SyncService.MasterFile(dir) + "\n\nUse it on this PC? The " + runs +
                                                       " test(s) saved on this PC are added to it. Nothing in it is deleted.",
                            UiUtil.Caption, MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes);
                    Session.Settings = AppSettings.Load();
                    TestLog.WriteMissing(); // file log của lần test bị dở (mất điện...) hoặc chưa ghi được lần trước
                }
                catch (Exception ex)
                {
                    MessageBox.Show("Cannot open the database:\n" + AppPaths.DbFile + "\n\n" + ex.Message,
                        UiUtil.Caption, MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return 2;
                }

                try
                {
                    if (SyncService.Enabled && SyncService.RememberedMaster().Length == 0) notice = ConnectShared(notice);
                    if (notice != null) MessageBox.Show(notice, UiUtil.Caption, MessageBoxButtons.OK, MessageBoxIcon.Information);
                    // Bản chương trình mới trên ổ mạng chung (Admin đã "Phát hành") → tự cập nhật rồi mở lại
                    if (SyncService.Enabled && !Debugger.IsAttached && !noUpdate && CheckForAppUpdate(justUpdated)) return 0;
                }
                catch (Exception ex)
                {
                    MessageBox.Show("Cannot read the database:\n" + AppPaths.DbFile + "\n\n" + ex.Message,
                        UiUtil.Caption, MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return 2;
                }

                Application.Run(new MainForm());
                GC.KeepAlive(mutex);
            }
            return 0;
        }

        /// <summary>Máy này chưa nối với database chung đã chọn (vừa thay thư mục, máy mới...): nối trước khi hiện màn hình đăng nhập, để dùng
        /// được ngay các tài khoản và quy trình đã có. Không bao giờ tạo database chung mới. Trả về thông báo cho người dùng.</summary>
        private static string ConnectShared(string notice)
        {
            SyncResult r = BusyForm.Run(null, "Connecting to the shared database...", () => SyncService.SyncNow(false));
            Session.Settings = AppSettings.Load();
            if (r.Ok) return notice;
            return (notice == null ? "" : notice + "\n\n") + "The shared database could not be opened yet:\n" + r.Error +
                   "\n\nNo new shared database is created. This PC works with its own copy and tries again every " + SyncService.IntervalSeconds + " seconds.";
        }

        /// <summary>Bản phát hành cập nhật lỗi lần trước: không thử lại trong vòng này (tránh lần mở nào cũng thoát ra cập nhật rồi lỗi).</summary>
        private const int RetryFailedUpdateHours = 24;

        /// <summary>true = đã chạy script cập nhật, chương trình phải thoát. Mọi lỗi: báo rồi chạy tiếp bản hiện tại.</summary>
        private static bool CheckForAppUpdate(bool justUpdated)
        {
            if (!Session.Settings.AutoUpdate) return false;
            string dir = SyncService.SharedDir;
            AppUpdater.Release rel = BusyForm.Run(null, "Checking the program version on the shared drive...",
                () => AppUpdater.FindUpdate(dir, 8000));
            if (rel == null)
            {
                if (justUpdated) Db.Local.Execute("DELETE FROM meta WHERE key='app_update_failed'");
                return false;
            }
            if (justUpdated)
            {
                // Bản vừa cập nhật = bản đã ghi "chưa xong" trước khi chạy script. Bản phát hành trên ổ mạng đã đổi trong lúc cập nhật (Admin
                // phát hành bản khác) → lần cập nhật vừa rồi không phải với bản này: bỏ dấu "chưa xong", xử lý bản mới như bình thường.
                string attempted = "";
                try
                {
                    attempted = Convert.ToString(Db.Local.Scalar("SELECT value FROM meta WHERE key='app_update_failed'")).Split('|')[0];
                }
                catch (Exception)
                {
                }
                if (attempted.Length > 0 && !string.Equals(attempted, rel.Id, StringComparison.OrdinalIgnoreCase))
                {
                    Db.Local.Execute("DELETE FROM meta WHERE key='app_update_failed'");
                    Audit.Log("APP_UPDATE", "The published version on the shared drive changed during the update: " + rel.Info);
                }
                else
                {
                    // vừa cập nhật mà file vẫn khác bản đã phát hành → chép không được (thiếu quyền ghi, file bị khóa...): không lặp lại ngay
                    Db.Local.Execute("INSERT OR REPLACE INTO meta(key, value) VALUES('app_update_failed', @v)",
                        "@v", rel.Id + "|" + DateTime.UtcNow.Ticks.ToString(CultureInfo.InvariantCulture));
                    Audit.Log("APP_UPDATE_FAIL", rel.Changed + " file(s) still differ from the published version (" + rel.Info + ")");
                    MessageBox.Show("The program could not be updated from the shared drive (" + rel.Changed + " file(s) not copied). The current version is still used.\n" +
                                    "It will be tried again in " + RetryFailedUpdateHours + " hour(s) (or when an Admin publishes another version).\nSee the log: " + AppUpdater.LogFile,
                        UiUtil.Caption, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return false;
                }
            }
            if (RecentlyFailed(rel.Id))
            {
                Audit.Log("APP_UPDATE_SKIP", "The previous update did not finish (in the last " + RetryFailedUpdateHours + " hour(s)): " + rel.Info);
                return false;
            }
            if (!AppUpdater.CanInstall(rel))
            {
                // bản chương trình cũ mà thư mục gốc app thiếu file exe: không cài được, không hỏi chuyển một chiều sang bản đó
                Audit.Log("APP_UPDATE_SKIP", "The published version cannot be installed: " + rel.Info);
                return false;
            }
            // Bản phát hành là bản chương trình cũ (không tự cập nhật lại được): luôn hỏi. Bản khác: hỏi khi bản trên máy này build SAU bản đã
            // phát hành và chưa từng được phát hành (Admin vừa build bản mới). Mặc định giữ bản trên máy. Bản mới hơn đã từng phát hành = Admin
            // quay về bản cũ → cập nhật luôn.
            if (AppUpdater.ShouldAskKeepLocal(rel, AppUpdater.LocalBuildTicks))
            {
                DialogResult keep = MessageBox.Show(
                    (rel.Legacy
                        ? "The version on the shared drive is an OLD program (published the old way). If you install it, this PC can NOT update itself " +
                          "back to the current version – the files must be copied by hand. An Admin should press Publish program from the new version.\n"
                        : "The program on this PC is NEWER than the version published on the shared drive:\n") +
                    "  This PC: build " + new DateTime(AppUpdater.LocalBuildTicks, DateTimeKind.Utc).ToLocalTime().ToString("yyyy-MM-dd HH:mm") + "\n" +
                    "  Shared drive: " + rel.Info + "\n\n" +
                    (rel.Legacy
                        ? "Yes: KEEP the version on this PC.\nNo: replace it with the old program on the shared drive (one way)."
                        : "Yes: KEEP the version on this PC (for example a new build that will be published later).\nNo: replace it with the version on the shared drive (older)."),
                    UiUtil.Caption, MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button1);
                if (keep != DialogResult.No)
                {
                    Audit.Log("APP_UPDATE_SKIP", (rel.Legacy ? "Kept the version of this PC (the published version is an old program: " : "Kept the version of this PC (newer than the published version: ") +
                                                 rel.Info + ")");
                    return false;
                }
            }
            string stage;
            try
            {
                stage = BusyForm.Run(null, rel.Legacy ? "Downloading the old program from the shared drive..." : "Downloading the new program from the shared drive...",
                    () => AppUpdater.Stage(dir, rel));
            }
            catch (Exception ex)
            {
                Audit.Log("APP_UPDATE_FAIL", ex.Message);
                MessageBox.Show((rel.Legacy ? "The old program could not be downloaded from the shared drive:\n" : "There is a new program version on the shared drive but it could not be downloaded:\n") +
                                ex.Message + "\n\nThe current version is still used.",
                    UiUtil.Caption, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return false;
            }
            MessageBox.Show((rel.Legacy ? "The program will be replaced with the old version on the shared drive (one way):\n" : "There is a new program version on the shared drive:\n") +
                            rel.Info + "\n\nPress OK: the program updates itself and starts again in a few seconds.",
                UiUtil.Caption, MessageBoxButtons.OK, MessageBoxIcon.Information);
            var restart = new List<string>();
            if (!string.Equals(AppPaths.BaseDir, AppPaths.DefaultBaseDir, StringComparison.OrdinalIgnoreCase))
            {
                restart.Add("--base");
                restart.Add(AppPaths.BaseDir);
            }
            // Ghi trước là "chưa xong": lần mở lại sau khi cập nhật thành công (--updated, file đã khớp) sẽ xóa. Script không chạy được /
            // không mở lại chương trình (bị chặn, máy tắt giữa chừng...) → lần mở sau không thoát ra cập nhật lại ngay (chờ RetryFailedUpdateHours).
            try
            {
                Db.Local.Execute("INSERT OR REPLACE INTO meta(key, value) VALUES('app_update_failed', @v)",
                    "@v", rel.Id + "|" + DateTime.UtcNow.Ticks.ToString(CultureInfo.InvariantCulture));
            }
            catch (Exception)
            {
            }
            if (!AppUpdater.LaunchUpdate(stage, rel.Files.Keys, restart))
            {
                MessageBox.Show("The update could not be started, the current version is still used.\nIt will be tried again in " + RetryFailedUpdateHours +
                                " hour(s) (or when an Admin publishes another version).\nSee the log: " + AppUpdater.LogFile,
                    UiUtil.Caption, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return false;
            }
            Audit.Log("APP_UPDATE", rel.Changed + " file – " + rel.Info);
            return true;
        }

        /// <summary>Bản phát hành này đã cập nhật lỗi trên máy này trong vòng RetryFailedUpdateHours giờ.</summary>
        private static bool RecentlyFailed(string releaseId)
        {
            try
            {
                string v = Convert.ToString(Db.Local.Scalar("SELECT value FROM meta WHERE key='app_update_failed'"));
                string[] parts = (v ?? "").Split('|');
                long ticks;
                if (parts.Length != 2 || parts[0] != releaseId ||
                    !long.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out ticks)) return false;
                return (DateTime.UtcNow - new DateTime(ticks, DateTimeKind.Utc)).TotalHours < RetryFailedUpdateHours;
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static void HandleFatal(Exception ex)
        {
            // An toàn trước: tắt nguồn ngay khi có lỗi không mong muốn
            try { Session.Hardware.EmergencyOff(); }
            catch (Exception) { }
            try { Audit.Log("ERROR", ex == null ? "" : ex.ToString()); }
            catch (Exception) { }
            MessageBox.Show("Unexpected error. The OWON power supply was switched OFF.\n\n" + (ex == null ? "" : ex.Message),
                UiUtil.Caption, MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }
}
