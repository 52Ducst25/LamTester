using System;
using System.Collections.Generic;
using System.Data;
using System.Data.SQLite;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Xml;
using LamTester.Model;
using LamTester.Modules;

namespace LamTester.Data
{
    /// <summary>Lỗi khi không dùng được ổ mạng chung (mất mạng, sai thư mục, file bị khóa lâu, không có quyền...).</summary>
    public class SharedUnavailableException : Exception
    {
        public SharedUnavailableException(string message) : base(message)
        {
        }

        public SharedUnavailableException(string message, Exception inner) : base(message, inner)
        {
        }
    }

    /// <summary>Có dữ liệu chung mới cần nối, nhưng máy này đang test: để sau khi test xong.</summary>
    public class SyncDeferredException : SharedUnavailableException
    {
        public SyncDeferredException(string message) : base(message)
        {
        }
    }

    /// <summary>File LAM007_shared.db có sẵn nhưng chưa có mã nhận diện (file rỗng, file của bản cũ, file chép nhầm...):
    /// chỉ Admin bấm "Đồng bộ ngay" rồi đồng ý thì mới nhận file đó làm dữ liệu chung.</summary>
    public class MasterNoIdentityException : SharedUnavailableException
    {
        public MasterNoIdentityException(string message) : base(message)
        {
        }
    }

    /// <summary>Người đang đăng nhập không (còn) là Admin đang hoạt động trên database chung → không được sửa dữ liệu chung.</summary>
    public class AdminRequiredException : Exception
    {
        public AdminRequiredException(string message) : base(message)
        {
        }
    }

    /// <summary>Lỗi của database máy này (test_log.db) gặp trong lúc đồng bộ – không phải lỗi của ổ mạng chung.</summary>
    public class LocalDatabaseException : Exception
    {
        public LocalDatabaseException(string message, Exception inner) : base(message, inner)
        {
        }
    }

    /// <summary>Kết quả 1 lần đồng bộ.</summary>
    public class SyncResult
    {
        public SyncResult()
        {
            StartedAt = DateTime.Now;
            ProcedureUpdates = new List<string>();
            SettingKeys = new List<string>();
        }

        public bool Ok { get; set; }
        public bool NotConfigured { get; set; }
        /// <summary>Có dữ liệu chung mới nhưng đang test: sẽ đồng bộ khi test xong.</summary>
        public bool Deferred { get; set; }
        /// <summary>Lỗi ở database máy này (test_log.db bận / hỏng / ổ đĩa đầy), không phải mất kết nối ổ mạng.</summary>
        public bool LocalError { get; set; }
        /// <summary>File dữ liệu chung có sẵn nhưng chưa có mã nhận diện: Admin có thể chọn nhận file này (SyncNow(true)).</summary>
        public bool NeedsAdopt { get; set; }
        public string Error { get; set; }
        public string Warning { get; set; }
        public string SharedDir { get; set; }
        public DateTime StartedAt { get; set; }
        public DateTime FinishedAt { get; set; }

        /// <summary>Database chung vừa được tạo mới từ dữ liệu của máy này.</summary>
        public bool Created { get; set; }
        /// <summary>Đã chép quy trình/tài khoản/cài đặt của máy này lên database chung (lúc tạo, hoặc bảng còn trống).</summary>
        public bool Seeded { get; set; }
        /// <summary>Lần đầu máy này nối với database chung này (dữ liệu chung thay cho dữ liệu riêng của máy).</summary>
        public bool Joined { get; set; }
        /// <summary>File sao lưu database máy này trước khi nối (null nếu không cần).</summary>
        public string BackupFile { get; set; }

        public int RunsPushed { get; set; }
        public int RunsPending { get; set; }
        /// <summary>Số lần test đã gửi trước đây nhưng database chung không còn (vừa khôi phục bản sao lưu cũ...) → gửi lại.</summary>
        public int RunsResent { get; set; }
        public int ProceduresChanged { get; set; }
        /// <summary>Số phiên bản quy trình database chung bị thiếu mà máy này còn giữ → đã gửi lại lên.</summary>
        public int ProceduresRestored { get; set; }
        /// <summary>Tên + phiên bản mới nhất của các quy trình vừa nhận, ví dụ "LAM 007 ... v3".</summary>
        public List<string> ProcedureUpdates { get; private set; }
        public int UsersChanged { get; set; }
        /// <summary>Số tài khoản database chung bị thiếu (hoặc còn bản cũ hơn bản máy này đã nhận) → đã gửi lại lên.</summary>
        public int UsersRestored { get; set; }
        /// <summary>Số cài đặt chung mà database chung còn giá trị cũ hơn giá trị máy này đã nhận → đã gửi lại lên.</summary>
        public int SettingsRestored { get; set; }
        /// <summary>Các cài đặt chung vừa nhận giá trị mới.</summary>
        public List<string> SettingKeys { get; private set; }
        /// <summary>Số file log (theo WO) đã chép lên ổ mạng chung.</summary>
        public int LogsPushed { get; set; }
        /// <summary>Số tài khoản Operator chỉ có ở máy này được thêm vào dữ liệu chung lúc nối.</summary>
        public int UsersMerged { get; set; }
        public int ImagesIn { get; set; }
        public int ImagesOut { get; set; }
        /// <summary>Thông báo đổi tên ảnh lúc chép quy trình của máy này lên database chung (lần đồng bộ này); null nếu không có.
        /// Được nhớ lại trong database máy này cho tới lần đồng bộ xong (xem ImageRenames.Report, ReportPendingRenameNote).</summary>
        internal string ImageRenameNote { get; set; }

        public void AddWarning(string w)
        {
            Warning = string.IsNullOrEmpty(Warning) ? w : Warning + "; " + w;
        }

        public string Summary()
        {
            if (NotConfigured) return "No shared folder selected.";
            // lỗi ở bước sau vẫn báo các cảnh báo đã có (ví dụ ảnh đã đổi tên lúc chép dữ liệu lên – việc đó đã xong)
            string w = string.IsNullOrEmpty(Warning) ? "" : ". Warning: " + Warning;
            if (Deferred) return "WAITING: " + Error + w;
            if (!Ok) return "ERROR: " + Error + w;
            var parts = new List<string>();
            if (Created) parts.Add("new shared database created from the data of this PC");
            else if (Seeded) parts.Add("procedures/accounts/settings of this PC copied to the shared database");
            if (Joined && !Created) parts.Add("connected to the shared database (its procedures/accounts/settings are used now)");
            if (BackupFile != null) parts.Add("old database of this PC backed up: " + BackupFile);
            if (ProceduresRestored + UsersRestored + SettingsRestored + RunsResent > 0)
            {
                var resent = new List<string>();
                if (ProceduresRestored > 0) resent.Add(ProceduresRestored + " procedure version(s)");
                if (UsersRestored > 0) resent.Add(UsersRestored + " account(s)");
                if (SettingsRestored > 0) resent.Add(SettingsRestored + " shared setting(s)");
                if (RunsResent > 0) resent.Add(RunsResent + " test(s)");
                parts.Add("data was missing in the shared database (an older backup may have been restored) – sent again: " + string.Join(", ", resent));
            }
            if (UsersMerged > 0) parts.Add("added " + UsersMerged + " account(s) of this PC to the shared data");
            if (LogsPushed > 0) parts.Add("copied " + LogsPushed + " log file(s)");
            if (RunsPushed > 0) parts.Add("sent " + RunsPushed + " test(s) to the shared database");
            if (ProceduresChanged > 0) parts.Add("new procedure received" + (ProcedureUpdates.Count > 0 ? ": " + string.Join(", ", ProcedureUpdates) : ""));
            if (UsersChanged > 0) parts.Add("updated " + UsersChanged + " account(s)");
            if (SettingKeys.Count > 0) parts.Add("updated " + SettingKeys.Count + " shared setting(s)");
            if (ImagesIn + ImagesOut > 0) parts.Add("pictures: received " + ImagesIn + ", sent " + ImagesOut);
            if (RunsPending > 0) parts.Add("still waiting to send: " + RunsPending + " test(s)");
            string s = parts.Count == 0 ? "no changes" : string.Join("; ", parts);
            if (!string.IsNullOrEmpty(Warning)) s += ". Warning: " + Warning;
            return s;
        }
    }

    /// <summary>
    /// Đồng bộ nhiều máy test qua 1 thư mục chung trên ổ mạng.
    ///
    /// Thiết kế:
    ///  • Database chung &lt;thư mục chung&gt;\LAM007_shared.db là bản gốc của: quy trình (mọi phiên bản), tài khoản, cài đặt chung,
    ///    và kết quả test của mọi trạm. Ảnh minh họa nằm ở &lt;thư mục chung&gt;\images.
    ///  • Mỗi máy vẫn dùng database riêng test_log.db như trước (bản sao + hàng đợi kết quả chưa gửi), nên vẫn đăng nhập và
    ///    test được khi mất mạng; kết quả sẽ tự gửi lên khi có mạng lại.
    ///  • Admin sửa quy trình / tài khoản / cài đặt chung: ghi thẳng lên database chung (mất mạng → báo lỗi, không lưu),
    ///    rồi chép về máy này. Máy khác nhận trong lần đồng bộ kế tiếp (mỗi 30 giây, và ngay trước khi bắt đầu test).
    ///  • Database chung chỉ được tạo khi Admin bấm (Cài đặt), và được tạo trọn vẹn trong file tạm rồi mới đổi tên,
    ///    nên máy khác không bao giờ thấy database chung tạo dở.
    ///  • Mỗi database chung có mã nhận diện (meta.master_id). Máy nhớ mã của database chung đã nối ("dòng dữ liệu"):
    ///    còn nhớ → dữ liệu máy này là bản sao của database chung, nên cái gì database chung thiếu (khôi phục bản sao lưu cũ,
    ///    tạo lại từ máy thiếu dữ liệu) thì gửi lại lên. Admin sửa dữ liệu lúc chạy độc lập hoặc đổi thư mục chung → quên mã,
    ///    lần nối sau là "nối mới": sao lưu database máy này rồi lấy dữ liệu chung thay thế.
    ///  • Database chung dùng chế độ journal DELETE (không dùng WAL – WAL không chạy được qua ổ mạng), ghi trong transaction
    ///    BEGIN IMMEDIATE ngắn, mở-đóng kết nối mỗi lần, tự chờ tối đa 30 giây khi máy khác đang ghi.
    ///  • Mỗi lần test có mã uid duy nhất → gửi lại nhiều lần không bị trùng.
    /// </summary>
    public static class SyncService
    {
        public const string MasterFileName = "LAM007_shared.db";
        public const int IntervalSeconds = 30;
        private const int RunsPerSync = 50;
        private const int ResendCheckRuns = 20;
        internal static readonly string[] ImageExtensions = { ".png", ".jpg", ".jpeg", ".bmp", ".gif" }; // ImageFileEditor chỉ cho chọn các kiểu này

        /// <summary>Chỉ 1 việc ghi database chung tại 1 thời điểm trong chương trình này (đồng bộ nền / Admin lưu); chỉ đọc (ReadShared) thì không cần.</summary>
        private static readonly object Gate = new object();
        private static readonly object InflightGate = new object();
        private static readonly object ProbeGate = new object();
        private static Task<SyncResult> _inflight;
        private static Task<bool> _probe;
        private static string _probeDir;
        private static int _writersWaiting;
        private static volatile bool _testRunning;
        private static volatile bool _joining;
        private static SyncResult _last;
        /// <summary>Lần cuối so toàn bộ kết quả test đã gửi với database chung (để gửi lại cái bị thiếu) – mỗi giờ 1 lần.</summary>
        private static DateTime _lastFullRunCheck = DateTime.MinValue;

        /// <summary>Ảnh đã cảnh báo "khác ảnh cùng tên trên ổ mạng chung" (mỗi ảnh chỉ báo 1 lần mỗi lần mở chương trình).</summary>
        private static readonly HashSet<string> ImageMismatchWarned = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private const int FullRunCheckMinutes = 60;

        /// <summary>Báo sau mỗi lần đồng bộ (gọi trên luồng nền – giao diện phải BeginInvoke).</summary>
        public static event Action<SyncResult> Completed;

        public static SyncResult Last
        {
            get { return _last; }
        }

        /// <summary>Đang có lần test chạy trên máy này (RunnerPage đặt). Khi đang test không nối sang database chung mới
        /// (việc nối sao lưu cả database máy này, có thể làm chậm việc ghi kết quả test).</summary>
        public static bool TestRunning
        {
            get { return _testRunning; }
            set { _testRunning = value; }
        }

        /// <summary>Đang nối với 1 database chung mới (sao lưu database máy này, thay quy trình/tài khoản/cài đặt). Không bắt đầu test lúc này.
        /// Quy ước để không bao giờ vừa test vừa nối: bên test đặt TestRunning rồi mới xem Joining; bên nối đặt Joining rồi mới xem TestRunning
        /// (giữa 2 bước có Thread.MemoryBarrier).</summary>
        public static bool Joining
        {
            get { return _joining; }
        }

        /// <summary>Thư mục chung đang cài đặt ("" = máy chạy độc lập).</summary>
        public static string SharedDir
        {
            get
            {
                AppSettings s = Session.Settings;
                return s == null ? "" : NetPath.Clean(s.SharedDir);
            }
        }

        public static bool Enabled
        {
            get { return SharedDir.Length > 0; }
        }

        public static string MasterFile(string dir)
        {
            return Path.Combine(NetPath.Clean(dir), MasterFileName);
        }

        public static string SharedImagesDir(string dir)
        {
            return Path.Combine(NetPath.Clean(dir), "images");
        }

        /// <summary>Thư mục log theo WO trên ổ mạng chung (bản chép của thư mục logs ở từng máy).</summary>
        public static string SharedLogsDir(string dir)
        {
            return Path.Combine(NetPath.Clean(dir), "logs");
        }

        private static string StationName
        {
            get
            {
                AppSettings s = Session.Settings;
                return s == null || string.IsNullOrEmpty(s.StationName) ? Environment.MachineName : s.StationName;
            }
        }

        /// <summary>Máy này không còn là bản sao của database chung đã nối (đổi/bỏ thư mục chung, hoặc Admin sửa dữ liệu lúc chạy độc lập):
        /// lần nối sau sẽ sao lưu database máy này, gửi lại mọi lần test và lấy dữ liệu chung thay cho dữ liệu riêng.</summary>
        public static void ForgetMaster()
        {
            // giữ Gate: lần đồng bộ đang chạy dở (với thư mục cũ) không ghi lại mã database chung cũ sau khi đã quên
            UnderGate(() => Db.Local.Execute("DELETE FROM meta WHERE key IN ('master_id','join_backup_for')"));
        }

        /// <summary>Mã database chung máy này đang nhớ ("" = chưa nối / đã quên).</summary>
        public static string RememberedMaster()
        {
            return MetaValue(Db.Local, "master_id");
        }

        /// <summary>Nhớ lại mã database chung (hoàn tác ForgetMaster khi Admin đổi thư mục không thành công và quay về thư mục cũ).</summary>
        public static void RememberMaster(string masterId)
        {
            if (string.IsNullOrEmpty(masterId)) return;
            UnderGate(() => SetMeta(Db.Local, "master_id", masterId));
        }

        /// <summary>Chạy action khi không có lần đồng bộ / ghi dữ liệu chung nào đang chạy (chờ tối đa 60 giây).
        /// Dùng khi đổi thư mục chung: lưu cài đặt + quên mã database chung cũ cùng lúc, đồng bộ nền không chen vào giữa.</summary>
        public static void UnderGate(Action action)
        {
            bool taken = false;
            try
            {
                Monitor.TryEnter(Gate, 60000, ref taken);
                if (!taken) throw new SharedUnavailableException("Synchronizing with the shared database. Try again in a few seconds.");
                action();
            }
            finally
            {
                if (taken) Monitor.Exit(Gate);
            }
        }

        // ================================================================== Mở database chung

        /// <summary>Kiểm tra thư mục chung có truy cập được không, tối đa timeoutMs (ổ mạng mất kết nối có thể làm Windows treo rất lâu).
        /// Dùng chung 1 lần kiểm tra đang chạy dở, để khi mất mạng không dồn nhiều luồng bị treo.</summary>
        private static void ProbeDir(string dir, int timeoutMs)
        {
            if (string.IsNullOrEmpty(dir)) throw new SharedUnavailableException("No shared folder selected.");
            Task<bool> t;
            lock (ProbeGate)
            {
                if (_probe == null || _probe.IsCompleted || !string.Equals(_probeDir, dir, StringComparison.OrdinalIgnoreCase))
                {
                    _probeDir = dir;
                    _probe = Task.Run(() => Directory.Exists(dir));
                }
                t = _probe;
            }
            bool ok;
            try
            {
                if (!t.Wait(timeoutMs)) throw new SharedUnavailableException("The shared drive does not respond:\n" + dir);
                ok = t.Result;
            }
            catch (AggregateException ex)
            {
                throw new SharedUnavailableException("Cannot access the shared folder:\n" + dir + "\n" + ex.InnerException.Message, ex);
            }
            if (!ok)
                throw new SharedUnavailableException("Cannot access the shared folder:\n" + dir + "\n(Check the network, the network drive and the access rights.)");
        }

        /// <summary>Mở database chung (nâng cấp lược đồ nếu cần).
        /// allowCreate=false (đồng bộ nền, Admin lưu...): chưa có file, hoặc file chưa có mã nhận diện → lỗi; không bao giờ tạo file mới.
        /// allowCreate=true (Admin bấm trong Cài đặt): chưa có file → tạo database chung trọn vẹn từ dữ liệu máy này (created=true);
        /// file có sẵn nhưng chưa có mã nhận diện → nhận file đó làm database chung (Admin đã đồng ý; created vẫn false).</summary>
        private static SqliteDb OpenMaster(string dir, bool allowCreate, out bool created, SyncResult r = null)
        {
            created = false;
            string file = MasterFile(dir);
            try
            {
                if (!File.Exists(file))
                {
                    if (!allowCreate)
                    {
                        throw new SharedUnavailableException("Shared database file not found:\n" + file +
                                                             "\n(Admin: Settings → \"Sync now\" creates a new one from the data of that PC.)");
                    }
                    created = CreateMaster(dir, r);
                }
                var db = new SqliteDb(file, 30, true, true); // failIfMissing: không vô tình tạo database chung thứ 2
                using (SQLiteConnection c = db.Open())
                {
                    // File lạ / chưa có mã nhận diện: báo lỗi TRƯỚC khi tạo bảng vào file đó (trừ khi Admin đã đồng ý nhận file)
                    if (!allowCreate && !HasIdentityOn(c))
                    {
                        throw new MasterNoIdentityException("The shared database file is not ready (it has not been used as a shared database before):\n" + file +
                                                            "\n(Admin: Settings → \"Sync now\" → agree to use this file as the shared database, " +
                                                            "or rename/delete the file to create a new one.)");
                    }
                    Db.EnsureSchema(c);
                    EnsureLegacyRevTrigger(c);
                    // WAL không chạy đúng qua ổ mạng: nếu ai đó đã bật bằng công cụ khác thì trả về DELETE
                    if (string.Equals(Convert.ToString(Db.ScalarOn(c, "PRAGMA journal_mode")), "wal", StringComparison.OrdinalIgnoreCase))
                    {
                        Db.ScalarOn(c, "PRAGMA journal_mode=DELETE");
                    }
                    if (!HasIdentityOn(c)) Adopt(dir, c, r);
                }
                return db;
            }
            catch (SQLiteException ex)
            {
                throw Wrap(ex, file);
            }
            catch (IOException ex)
            {
                throw new SharedUnavailableException("Shared drive access error (" + file + "):\n" + ex.Message, ex);
            }
            catch (UnauthorizedAccessException ex)
            {
                throw new SharedUnavailableException("No access rights on the shared drive (" + file + "):\n" + ex.Message, ex);
            }
        }

        /// <summary>Bản chương trình cũ (trước lược đồ 3) lưu cài đặt chung bằng "INSERT OR REPLACE INTO settings(key, value)" → dòng mới mang
        /// rev 0 (mặc định), các máy bản mới sẽ tưởng database chung còn bản cũ và gửi đè giá trị cũ của mình lên. Trigger này (chỉ trên
        /// database chung) đóng mốc mới cho mọi dòng cài đặt được chèn với rev 0 – giống NextRevOn: max(data_rev + 1, giờ UTC hiện tại
        /// tính bằng ticks của .NET) – để lần sửa của bản cũ là bản mới nhất. Code bản này không bao giờ chèn cài đặt với rev 0 lên database chung.
        /// Lưu ý SQLite: lệnh INSERT trong trigger dùng cách xử lý trùng khóa của lệnh ngoài (INSERT OR REPLACE của bản cũ) → không dùng
        /// "INSERT OR IGNORE" (sẽ thành REPLACE, xóa data_rev), chỉ chèn data_rev khi chưa có.</summary>
        private static void EnsureLegacyRevTrigger(SQLiteConnection c)
        {
            if (Db.ScalarOn(c, "SELECT 1 FROM sqlite_master WHERE type='trigger' AND name='settings_legacy_rev2'") != null) return;
            Db.ExecuteOn(c, "DROP TRIGGER IF EXISTS settings_legacy_rev"); // bản thử nghiệm đầu, lỗi như trên
            Db.ExecuteOn(c,
                "CREATE TRIGGER IF NOT EXISTS settings_legacy_rev2 AFTER INSERT ON settings WHEN NEW.rev = 0 BEGIN " +
                "INSERT INTO meta(key, value) SELECT 'data_rev', '0' WHERE NOT EXISTS (SELECT 1 FROM meta WHERE key = 'data_rev'); " +
                "UPDATE meta SET value = CAST(MAX(CAST(value AS INTEGER) + 1, " +
                "CAST((julianday('now') - 1721425.5) * 864000000000 AS INTEGER)) AS TEXT) WHERE key = 'data_rev'; " +
                "UPDATE settings SET rev = (SELECT CAST(value AS INTEGER) FROM meta WHERE key = 'data_rev') WHERE key = NEW.key; " +
                "END");
        }

        /// <summary>File có bảng meta với mã nhận diện database chung chưa (không tạo bảng nào).</summary>
        private static bool HasIdentityOn(SQLiteConnection c)
        {
            if (Db.ScalarOn(c, "SELECT 1 FROM sqlite_master WHERE type='table' AND name='meta'") == null) return false;
            object v = Db.ScalarOn(c, "SELECT value FROM meta WHERE key='master_id'");
            return v != null && v != DBNull.Value && Convert.ToString(v).Length > 0;
        }

        /// <summary>Mốc "rev" cho 1 lần ghi lên database chung: theo giờ UTC (ticks) và luôn lớn hơn mốc trước đó.
        /// Tài khoản / cài đặt chung lưu mốc của lần sửa cuối; so mốc biết bản nào mới hơn – kể cả khi database chung vừa được khôi phục
        /// từ bản sao lưu cũ (lần sửa sau khi khôi phục mang mốc giờ hiện tại, lớn hơn mọi lần sửa đã mất).</summary>
        private static long NextRevOn(SQLiteConnection c)
        {
            long last = MetaLongOn(c, "data_rev");
            long rev = Math.Max(DateTime.UtcNow.Ticks, last + 1);
            Db.ExecuteOn(c, "INSERT OR REPLACE INTO meta(key, value) VALUES('data_rev', @v)", "@v", rev.ToString(CultureInfo.InvariantCulture));
            return rev;
        }

        /// <summary>Gửi lại bản ghi mang mốc cũ hơn: giữ data_rev không nhỏ hơn mốc lớn nhất đang có.</summary>
        private static void RaiseRevOn(SQLiteConnection c, long rev)
        {
            if (rev <= MetaLongOn(c, "data_rev")) return;
            Db.ExecuteOn(c, "INSERT OR REPLACE INTO meta(key, value) VALUES('data_rev', @v)", "@v", rev.ToString(CultureInfo.InvariantCulture));
        }

        private static long MetaLongOn(SQLiteConnection c, string key)
        {
            object v = Db.ScalarOn(c, "SELECT value FROM meta WHERE key=@k", "@k", key);
            long n;
            return v != null && v != DBNull.Value && long.TryParse(Convert.ToString(v), NumberStyles.Integer, CultureInfo.InvariantCulture, out n) ? n : 0;
        }

        /// <summary>Ghi mã nhận diện mới (master_id), ngày giờ tạo và trạm tạo vào bảng meta. Trả về mã vừa ghi.</summary>
        private static string WriteIdentity(SQLiteConnection c)
        {
            string id = Db.NewUid();
            Db.ExecuteOn(c, "INSERT OR REPLACE INTO meta(key, value) VALUES('master_id', @v)", "@v", id);
            Db.ExecuteOn(c, "INSERT OR REPLACE INTO meta(key, value) VALUES('created_at', @v)", "@v", Db.Now());
            Db.ExecuteOn(c, "INSERT OR REPLACE INTO meta(key, value) VALUES('created_by_station', @v)", "@v", StationName);
            return id;
        }

        /// <summary>Ghi mốc seed_max_proc_id = id quy trình lớn nhất hiện có trong database chung (lúc tạo / nhận file / chép quy trình
        /// vào bảng còn trống). Quy trình có id lớn hơn mốc này = được lưu lên SAU đó (id tự tăng, không phụ thuộc đồng hồ các máy).</summary>
        private static void MarkSeedOn(SQLiteConnection c)
        {
            Db.ExecuteOn(c, "INSERT OR REPLACE INTO meta(key, value) SELECT 'seed_max_proc_id', CAST(IFNULL(MAX(id), 0) AS TEXT) FROM procedures");
        }

        /// <summary>Admin đã đồng ý nhận file có sẵn (file rỗng, bản cũ...) làm database chung: ghi mã nhận diện VÀ chép dữ liệu máy này vào
        /// các bảng còn trống trong CÙNG 1 transaction – lỗi giữa chừng thì file vẫn chưa có mã nhận diện, lần sau Admin nhận lại từ đầu
        /// (không bao giờ có database chung đã có mã nhận diện mà thiếu dữ liệu của lần nhận). created vẫn false.</summary>
        private static void Adopt(string dir, SQLiteConnection c, SyncResult r)
        {
            bool needProcs = CountOn(c, "procedures") == 0;
            SeedData seed = ReadSeed(Db.Local, needProcs, CountOn(c, "users") == 0, CountOn(c, "settings") == 0);
            ImageRenames renames = RenameSeedImages(dir, seed);
            bool committed = false, seeded = false;
            string newId = null;
            try
            {
                using (SQLiteTransaction tx = c.BeginTransaction(IsolationLevel.Serializable))
                {
                    if (!HasIdentityOn(c))
                    {
                        newId = WriteIdentity(c);
                        seeded = WriteSeed(c, seed, NextRevOn(c));
                        MarkSeedOn(c); // quy trình đã có trong file lúc nhận = "có từ lúc tạo"
                        Audit.LogOn(c, "SHARED_ADOPT", "Existing file used as the shared database (station " + StationName + ")");
                    }
                    tx.Commit();
                    committed = true;
                }
            }
            finally
            {
                if (committed && seed.ProceduresWritten) renames.Report(r, newId);
                else renames.Discard();
            }
            if (seeded && r != null) r.Seeded = true;
        }

        /// <summary>Tạo database chung hoàn chỉnh (lược đồ + mã nhận diện + quy trình, tài khoản, cài đặt chung của máy này) trong file tạm
        /// cùng thư mục, rồi đổi tên thành LAM007_shared.db. Trả về false nếu máy khác vừa tạo xong trước (dùng file của máy đó).</summary>
        private static bool CreateMaster(string dir, SyncResult r)
        {
            string file = MasterFile(dir);
            string tmp = Path.Combine(NetPath.Clean(dir), "LAM007_shared.creating." + Guid.NewGuid().ToString("N").Substring(0, 8) + ".tmp");
            ImageRenames renames = ImageRenames.None;
            bool done = false;
            try
            {
                var t = new SqliteDb(tmp, 30, true);
                using (SQLiteConnection c = t.Open())
                {
                    Db.EnsureSchema(c);
                    EnsureLegacyRevTrigger(c);
                }
                SeedData seed = ReadSeed(Db.Local, true, true, true);
                renames = RenameSeedImages(dir, seed);
                string newId = null;
                t.InTransaction(c =>
                {
                    newId = WriteIdentity(c);
                    WriteSeed(c, seed, NextRevOn(c));
                    MarkSeedOn(c); // cả khi máy này chưa có quy trình nào (mốc 0)
                    Audit.LogOn(c, "SHARED_CREATE", "Shared database created from station " + StationName);
                });
                // Journal còn sót của database chung cũ (đã mất / đổi tên): SQLite sẽ coi là "hot journal" của file mới và chép ngược
                // dữ liệu cũ vào → hỏng database mới. Dời sang tên khác (chỉ khi không có database chung nào – journal đang được máy khác
                // dùng thì không dời được: báo lỗi, không xóa).
                string staleJournal = file + "-journal";
                if (!File.Exists(file) && File.Exists(staleJournal))
                {
                    File.Move(staleJournal, staleJournal + ".old_" + DateTime.Now.ToString("yyyyMMdd_HHmmss"));
                }
                for (int attempt = 0; ; attempt++)
                {
                    try
                    {
                        File.Move(tmp, file);
                        done = true;
                        // database chung đã có trên ổ mạng (dù bước sau – mở lại file – có lỗi): Cài đặt dựa vào đây để không trả về thư mục cũ
                        if (r != null) r.Created = true;
                        renames.Report(r, newId);
                        return true;
                    }
                    catch (IOException)
                    {
                        if (File.Exists(file)) return false; // máy khác vừa tạo xong trước
                        if (attempt >= 5) throw;
                        Thread.Sleep(200); // file tạm có thể chưa được nhả hẳn
                    }
                }
            }
            finally
            {
                if (!done) renames.Discard(); // quy trình của máy này không được chép lên: bỏ các bản sao ảnh vừa đặt tên mới
                TryDelete(tmp);
                TryDelete(tmp + "-journal");
            }
        }

        private static void TryDelete(string file)
        {
            try
            {
                if (File.Exists(file)) File.Delete(file);
            }
            catch (Exception)
            {
                // để lại file tạm cũng không sao
            }
        }

        /// <summary>Đổi lỗi SQLite thành lời báo dễ hiểu, nói rõ lỗi của database chung hay database máy này.</summary>
        private static Exception Wrap(SQLiteException ex, string masterFile)
        {
            string file = SqliteDb.FileOf(ex) ?? masterFile;
            bool local = file != null && string.Equals(file, Db.Local.File, StringComparison.OrdinalIgnoreCase);
            int code = (int)ex.ResultCode & 0xFF;
            if (local)
            {
                switch (code)
                {
                    case 5: // SQLITE_BUSY
                    case 6: // SQLITE_LOCKED
                        return new LocalDatabaseException("The database of this PC is busy (" + file + "). Try again in a few seconds.", ex);
                    case 11: // SQLITE_CORRUPT
                    case 26: // SQLITE_NOTADB
                        return new LocalDatabaseException("The database of THIS PC is damaged: " + file + "\n" + ex.Message +
                                                          "\n(The shared database on the network drive is not affected. Back up this file and tell the person in charge.)", ex);
                    default:
                        return new LocalDatabaseException("Database error on this PC (" + file + "): " + ex.Message, ex);
                }
            }
            switch (code)
            {
                case 5: // SQLITE_BUSY
                case 6: // SQLITE_LOCKED
                    return new SharedUnavailableException("The shared database is busy (another PC is writing). Try again in a few seconds.", ex);
                case 3: // SQLITE_PERM
                case 8: // SQLITE_READONLY
                case 10: // SQLITE_IOERR
                case 13: // SQLITE_FULL
                case 14: // SQLITE_CANTOPEN
                    return new SharedUnavailableException("Cannot open/write the shared database:\n" + file + "\n" + ex.Message, ex);
                case 11: // SQLITE_CORRUPT
                case 26: // SQLITE_NOTADB
                    return new SharedUnavailableException("The shared database is damaged or is not an SQLite file:\n" + file + "\n" + ex.Message +
                                                         "\n(See HUONG_DAN.md, how to restore the shared database.)", ex);
                default:
                    return ex;
            }
        }

        private static string Describe(Exception ex)
        {
            var agg = ex as AggregateException;
            if (agg != null && agg.InnerException != null) ex = agg.InnerException;
            var sq = ex as SQLiteException;
            if (sq != null) return Wrap(sq, null).Message;
            return ex.Message;
        }

        /// <summary>Đọc từ database chung (lịch sử mọi trạm, phiên bản quy trình mới nhất...). Ném SharedUnavailableException khi mất mạng.</summary>
        public static T ReadShared<T>(Func<SqliteDb, T> read)
        {
            string dir = SharedDir;
            ProbeDir(dir, 8000);
            bool created;
            SqliteDb m = OpenMaster(dir, false, out created);
            try
            {
                return read(m);
            }
            catch (SQLiteException ex)
            {
                throw Wrap(ex, m.File);
            }
            catch (IOException ex)
            {
                throw new SharedUnavailableException("Shared drive read error: " + ex.Message, ex);
            }
        }

        /// <summary>Ghi lên database chung trong 1 transaction (thao tác của Admin), rồi chạy after (thường là chép về máy này).
        /// Nếu máy này chưa nối với database chung này thì đồng bộ đầy đủ trước (có sao lưu) để không mất dữ liệu.</summary>
        internal static void WriteShared(Action<SQLiteConnection> work, Action<SqliteDb> after)
        {
            WriteShared(null, (c, rev) => work(c), after, true);
        }

        /// <summary>Công nhân tự tạo tài khoản ở màn hình đăng nhập: ghi lên database chung mà KHÔNG cần Admin đang đăng nhập.
        /// Chỉ UserRepo.Register được gọi, và work chỉ được thêm 1 tài khoản Operator mới.</summary>
        internal static void WriteSharedRegister(Action<SQLiteConnection, long> work, Action<SqliteDb> after)
        {
            WriteShared(null, work, after, false);
        }

        /// <summary>Như trên; work nhận thêm mốc rev của lần ghi này (để đóng mốc vào tài khoản / cài đặt vừa sửa).</summary>
        internal static void WriteShared(Action<SQLiteConnection, long> work, Action<SqliteDb> after)
        {
            WriteShared(null, work, after, true);
        }

        /// <param name="before">Chạy sau khi đã chắc chắn truy cập được ổ mạng, trước transaction (ví dụ đẩy ảnh minh họa).</param>
        /// <param name="needAdmin">Người đang đăng nhập phải là Admin trên database chung (false: chỉ dùng cho WriteSharedRegister).</param>
        private static void WriteShared(Action<string> before, Action<SQLiteConnection, long> work, Action<SqliteDb> after, bool needAdmin)
        {
            Interlocked.Increment(ref _writersWaiting); // đồng bộ nền đang gửi kết quả test sẽ nhường
            bool taken = false;
            try
            {
                Monitor.TryEnter(Gate, 60000, ref taken);
                if (!taken) throw new SharedUnavailableException("Not saved: synchronizing with the shared database. Try again in a few seconds.");
                string dir = SharedDir; // đọc trong Gate: Admin đổi thư mục chung (UnderGate) không chen vào giữa
                if (dir.Length == 0) throw new SharedUnavailableException("No shared folder selected.");
                ProbeDir(dir, 10000);
                bool created;
                SqliteDb m = OpenMaster(dir, false, out created);
                string myId = MetaValue(Db.Local, "master_id");
                // Chưa nối với database chung này → đồng bộ đầy đủ trước (có sao lưu). Đã nối mà database chung thiếu dữ liệu máy này còn giữ
                // (vừa khôi phục bản sao lưu cũ) → gửi lại trước, để lần ghi này không lấy trùng số phiên bản / không đè lên dữ liệu bị mất.
                if (MasterId(m) != myId || MasterBehind(m, Db.Local))
                {
                    var first = new SyncResult();
                    first.SharedDir = dir;
                    try
                    {
                        DoSync(dir, false, false, first);
                        first.Ok = true;
                    }
                    catch (Exception ex)
                    {
                        first.Ok = false;
                        first.Deferred = ex is SyncDeferredException;
                        first.LocalError = IsLocalError(ex);
                        first.Error = Describe(ex);
                        throw;
                    }
                    finally
                    {
                        Publish(first);
                    }
                }
                if (before != null) before(dir);
                try
                {
                    m.InTransaction(c =>
                    {
                        if (needAdmin) CheckAdminOn(c);
                        work(c, NextRevOn(c));
                    });
                }
                catch (SQLiteException ex)
                {
                    throw Wrap(ex, m.File);
                }
                catch (IOException ex)
                {
                    throw new SharedUnavailableException("Shared drive write error: " + ex.Message, ex);
                }
                if (after != null)
                {
                    try
                    {
                        after(m);
                    }
                    catch (Exception ex)
                    {
                        // Đã lưu lên database chung (bản gốc); bản sao ở máy này sẽ được cập nhật ở lần đồng bộ kế tiếp.
                        Audit.Log("SYNC_WARN", "Saved in the shared database but not copied to this PC yet: " + Describe(ex));
                        RequestSync();
                    }
                }
            }
            finally
            {
                if (taken) Monitor.Exit(Gate);
                Interlocked.Decrement(ref _writersWaiting);
            }
        }

        /// <summary>Lỗi này là lỗi của database máy này (không phải của ổ mạng chung)?</summary>
        private static bool IsLocalError(Exception ex)
        {
            var agg = ex as AggregateException;
            if (agg != null && agg.InnerException != null) ex = agg.InnerException;
            if (ex is LocalDatabaseException) return true;
            var sq = ex as SQLiteException;
            return sq != null && Wrap(sq, null) is LocalDatabaseException;
        }

        /// <summary>Máy này đã nối với database chung này, nhưng database chung đang thiếu / cũ hơn dữ liệu máy này đã nhận
        /// (thường do vừa khôi phục bản sao lưu cũ): thiếu phiên bản quy trình, thiếu tài khoản, tài khoản / cài đặt chung mang mốc cũ hơn.
        /// Chỉ đọc vài cột của các bảng nhỏ.</summary>
        private static bool MasterBehind(SqliteDb m, SqliteDb local)
        {
            try
            {
                var masterProcs = new HashSet<string>(m.Query("SELECT name, version FROM procedures", x => Db.Str(x, "name") + "\u0001" + Db.Long(x, "version")));
                if (local.Query("SELECT name, version FROM procedures", x => Db.Str(x, "name") + "\u0001" + Db.Long(x, "version"))
                    .Any(k => !masterProcs.Contains(k))) return true;

                var masterUsers = new Dictionary<string, long>(Db.UserNameComparer);
                foreach (KeyValuePair<string, long> u in m.Query("SELECT username, rev FROM users",
                             x => new KeyValuePair<string, long>(Db.Str(x, "username") ?? "", Db.Long(x, "rev"))))
                {
                    masterUsers[u.Key] = u.Value;
                }
                foreach (KeyValuePair<string, long> l in local.Query("SELECT username, rev FROM users",
                             x => new KeyValuePair<string, long>(Db.Str(x, "username") ?? "", Db.Long(x, "rev"))))
                {
                    long mrev;
                    if (!masterUsers.TryGetValue(l.Key, out mrev) || l.Value > mrev) return true;
                }

                var shared = new HashSet<string>(AppSettings.SharedKeys());
                var masterSettings = new Dictionary<string, long>();
                foreach (KeyValuePair<string, long> s in m.Query("SELECT key, rev FROM settings",
                             x => new KeyValuePair<string, long>(Db.Str(x, "key") ?? "", Db.Long(x, "rev"))))
                {
                    masterSettings[s.Key] = s.Value;
                }
                foreach (KeyValuePair<string, long> l in local.Query("SELECT key, rev FROM settings",
                             x => new KeyValuePair<string, long>(Db.Str(x, "key") ?? "", Db.Long(x, "rev"))))
                {
                    long mrev;
                    if (shared.Contains(l.Key) && masterSettings.TryGetValue(l.Key, out mrev) && l.Value > mrev) return true;
                }
                return false;
            }
            catch (SQLiteException ex)
            {
                throw Wrap(ex, m.File);
            }
        }

        /// <summary>Người đang đăng nhập phải là Admin đang hoạt động trên database chung, với mật khẩu như lúc đăng nhập
        /// (bị khóa / bỏ quyền / đổi mật khẩu ở máy khác → phải đăng nhập lại). Database chung chưa có Admin nào → cho phép (tạo Admin đầu tiên).</summary>
        private static void CheckAdminOn(SQLiteConnection c)
        {
            long admins = Convert.ToInt64(Db.ScalarOn(c, "SELECT COUNT(*) FROM users WHERE role=@r AND active=1", "@r", Roles.Admin));
            if (admins == 0) return;
            User me = Session.CurrentUser;
            if (me == null) throw new AdminRequiredException("Sign in with an Admin account to change the shared data.");
            var row = Db.QueryOn(c, "SELECT role, active, pwd_hash FROM users WHERE username=@u",
                x => new { Role = Db.Str(x, "role"), Active = Db.Long(x, "active") != 0, Hash = Db.Str(x, "pwd_hash") }, "@u", me.Username)
                .FirstOrDefault();
            if (row == null || !row.Active || row.Role != Roles.Admin || row.Hash != me.PwdHash)
            {
                throw new AdminRequiredException("Account '" + me.Username + "' is no longer an Admin in the shared database " +
                                                 "(locked, Admin role removed, or password changed on another PC).\nSign out and sign in again.");
            }
        }

        // ================================================================== Thao tác của Admin

        /// <summary>Lưu phiên bản quy trình mới lên database chung (số phiên bản do database chung cấp), rồi chép về máy này.
        /// expectedLatest: xem ProcedureRepo.SaveNewVersion.</summary>
        internal static int SaveProcedure(TestProcedure p, string note, string user, int expectedLatest)
        {
            string xml = ProcedureSerializer.ToXml(p);
            string now = Db.Now();
            int version = 0;
            long localId = 0;
            // ảnh của bước và của module Hướng dẫn
            List<string> images = p.Steps.Select(s => s.Image)
                .Concat(p.Steps.SelectMany(s => s.Modules.OfType<InstructionModule>().Select(x => x.Image))).ToList();
            WriteShared(d => PushImages(d, images), (c, rev) =>
            {
                version = ProcedureRepo.InsertNewVersion(c, p.Name, xml, note, user, now, expectedLatest);
                Audit.LogOn(c, "PROCEDURE_SAVE", p.Name + " v" + version + (string.IsNullOrEmpty(note) ? "" : ": " + note));
            }, m =>
            {
                localId = Db.Local.Insert("INSERT OR REPLACE INTO procedures(name, version, xml, note, created_by, created_at) VALUES(@n,@v,@x,@note,@u,@t)",
                    "@n", p.Name, "@v", version, "@x", xml, "@note", note, "@u", user, "@t", now);
            }, true);
            p.Version = version;
            p.DbId = localId;
            Audit.Log("PROCEDURE_SAVE", p.Name + " v" + version + " (shared database)" + (string.IsNullOrEmpty(note) ? "" : ": " + note));
            return version;
        }

        /// <summary>Ghi các cài đặt chung đã đổi lên database chung. Máy này lưu bằng AppSettings.Save như bình thường.</summary>
        public static void SaveSharedSettings(AppSettings s, IList<string> keys)
        {
            if (keys == null || keys.Count == 0) return;
            var shared = new HashSet<string>(AppSettings.SharedKeys());
            Dictionary<string, string> values = s.ValuesText(keys.Where(k => shared.Contains(k)));
            if (values.Count == 0) return;
            long savedRev = 0;
            WriteShared((c, rev) =>
            {
                savedRev = rev;
                foreach (KeyValuePair<string, string> kv in values)
                    Db.ExecuteOn(c, "INSERT OR REPLACE INTO settings(key, value, rev) VALUES(@k,@v,@rev)", "@k", kv.Key, "@v", kv.Value, "@rev", rev);
                Audit.LogOn(c, "SETTINGS_SAVE", string.Join(", ", values.Keys));
            }, m =>
            {
                // Chép ngay về máy này kèm mốc rev (AppSettings.Save sau đó thấy cùng giá trị nên giữ mốc): database chung có bị khôi phục
                // bản cũ ngay sau đó thì máy này vẫn biết giá trị của mình mới hơn và gửi lại.
                Db.Local.InTransaction(c =>
                {
                    foreach (KeyValuePair<string, string> kv in values)
                        Db.ExecuteOn(c, "INSERT OR REPLACE INTO settings(key, value, rev) VALUES(@k,@v,@rev)", "@k", kv.Key, "@v", kv.Value, "@rev", savedRev);
                });
            });
        }

        /// <summary>Ghi vài giá trị vào bảng meta của database chung (Admin; ví dụ thông tin bản chương trình đã phát hành).</summary>
        internal static void WriteSharedMeta(IDictionary<string, string> values, string auditAction, string auditDetail)
        {
            WriteShared(c =>
            {
                foreach (KeyValuePair<string, string> kv in values)
                    Db.ExecuteOn(c, "INSERT OR REPLACE INTO meta(key, value) VALUES(@k,@v)", "@k", kv.Key, "@v", kv.Value ?? "");
                Audit.LogOn(c, auditAction, auditDetail);
            }, null);
        }

        /// <summary>Kiểm tra trước khi làm việc lớn (ví dụ phát hành chương trình): ghi được lên database chung và người đang đăng nhập vẫn là
        /// Admin trên đó. Không sửa dữ liệu nào (chỉ tăng mốc data_rev). Lỗi → AdminRequiredException / SharedUnavailableException.</summary>
        internal static void CheckAdminShared()
        {
            WriteShared(c => { }, null);
        }

        /// <summary>Đọc vài giá trị trong bảng meta của database chung (key chưa có → "").</summary>
        internal static Dictionary<string, string> ReadSharedMeta(params string[] keys)
        {
            return ReadShared(m =>
            {
                var d = new Dictionary<string, string>();
                foreach (string k in keys) d[k] = MetaValue(m, k);
                return d;
            });
        }

        /// <summary>Sao lưu database chung ra file (ví dụ trên máy này). Chép từng phần nên máy khác vẫn gửi kết quả được trong lúc chép.</summary>
        public static void BackupShared(string destFile)
        {
            ReadShared(m =>
            {
                m.BackupTo(destFile);
                return 0;
            });
        }

        /// <summary>Chép bảng tài khoản từ database chung về máy này (sau khi Admin sửa tài khoản).</summary>
        internal static void MirrorUsers(SqliteDb master)
        {
            SqliteDb local = Db.Local;
            PullUsers(master, local, new SyncResult(), MetaValue(local, "master_id").Length > 0);
        }

        // ================================================================== Đồng bộ

        /// <summary>Đồng bộ đầy đủ ngay trên luồng hiện tại.
        /// allowCreate=true: tạo database chung nếu thư mục chưa có (chỉ khi Admin bấm).</summary>
        public static SyncResult SyncNow(bool allowCreate)
        {
            return Run(allowCreate, false);
        }

        /// <summary>Chỉ nhận về (quy trình, tài khoản, cài đặt, ảnh) – không gửi kết quả test. Nhanh; dùng ngay trước khi bắt đầu test.
        /// Nếu đồng bộ nền đang gửi kết quả test thì nó nhường.</summary>
        public static SyncResult PullNow()
        {
            return Run(false, true);
        }

        public static Task<SyncResult> PullAsync()
        {
            return Task.Run(() => PullNow());
        }

        private static SyncResult Run(bool allowCreate, bool pullOnly)
        {
            var r = new SyncResult();
            r.SharedDir = SharedDir;
            if (r.SharedDir.Length == 0)
            {
                r.NotConfigured = true;
                r.Error = "No shared folder selected.";
                r.FinishedAt = DateTime.Now;
                return r;
            }
            bool taken = false;
            bool waiting = pullOnly;
            if (waiting) Interlocked.Increment(ref _writersWaiting);
            try
            {
                Monitor.TryEnter(Gate, pullOnly ? 20000 : 60000, ref taken);
                if (waiting)
                {
                    Interlocked.Decrement(ref _writersWaiting);
                    waiting = false;
                }
                if (!taken) throw new SharedUnavailableException("Busy writing the shared database, try again later.");
                // Đọc lại thư mục trong Gate: Admin vừa đổi / bỏ thư mục chung (UnderGate) thì dùng giá trị mới
                string dir = SharedDir;
                r.SharedDir = dir;
                if (dir.Length == 0)
                {
                    r.NotConfigured = true;
                    r.Error = "No shared folder selected.";
                    r.FinishedAt = DateTime.Now;
                    return r;
                }
                DoSync(dir, allowCreate, pullOnly, r);
                r.Ok = true;
            }
            catch (Exception ex)
            {
                r.Ok = false;
                r.Deferred = ex is SyncDeferredException;
                r.LocalError = IsLocalError(ex);
                r.NeedsAdopt = ex is MasterNoIdentityException;
                r.Error = Describe(ex);
            }
            finally
            {
                if (taken) Monitor.Exit(Gate);
                if (waiting) Interlocked.Decrement(ref _writersWaiting);
            }
            Publish(r);
            return r;
        }

        /// <summary>Ghi nhận kết quả đồng bộ (Last) và báo cho giao diện (Completed). Kết quả lỗi vẫn báo, kèm những thay đổi đã áp dụng được.</summary>
        private static void Publish(SyncResult r)
        {
            r.FinishedAt = DateTime.Now;
            try { r.RunsPending = RunRepo.PendingUpload(); }
            catch (Exception) { }
            _last = r;
            Action<SyncResult> handler = Completed;
            if (handler != null)
            {
                try { handler(r); }
                catch (Exception) { }
            }
        }

        /// <summary>Đồng bộ trên luồng nền. Nếu đang có lần đồng bộ chạy dở thì dùng chung lần đó.</summary>
        public static Task<SyncResult> SyncAsync()
        {
            lock (InflightGate)
            {
                if (_inflight != null && !_inflight.IsCompleted) return _inflight;
                _inflight = Task.Run(() => SyncNow(false));
                return _inflight;
            }
        }

        /// <summary>Yêu cầu đồng bộ nền (không chờ). Không làm gì nếu chưa cài ổ mạng chung.</summary>
        public static void RequestSync()
        {
            if (Enabled) SyncAsync();
        }

        private static void DoSync(string dir, bool allowCreate, bool pullOnly, SyncResult r)
        {
            ProbeDir(dir, 15000);
            bool created;
            SqliteDb m = OpenMaster(dir, allowCreate, out created, r);
            r.Created = created;
            if (created) r.Seeded = true; // (nhận file có sẵn: Adopt đã đặt Seeded nếu có chép dữ liệu)
            SqliteDb local = Db.Local;
            bool markedJoining = false;

            try
            {
                string masterId = MasterId(m);
                string myId = MetaValue(local, "master_id");
                // Dữ liệu máy này là bản sao của 1 database chung (không có thay đổi riêng từ lúc đó): cái gì database chung thiếu
                // (hoặc còn bản cũ hơn) thì gửi lại.
                bool lineage = myId.Length > 0;
                if (masterId != myId)
                {
                    // Báo "đang nối" TRƯỚC khi xem có đang test không (bên bắt đầu test làm ngược lại) → không bao giờ vừa test vừa nối
                    _joining = true;
                    markedJoining = true;
                    Thread.MemoryBarrier();
                    if (TestRunning) throw new SyncDeferredException("New shared database found – it is connected when the test is finished.");
                    // Lần đầu nối với database chung này: sao lưu database máy này (1 lần), gửi lại mọi lần test của máy.
                    r.Joined = true;
                    if (MetaValue(local, "join_backup_for") != masterId && HasLocalData(local))
                    {
                        string bak = Path.Combine(AppPaths.BackupDir, "test_log_before_join_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".db");
                        Exception backupError = null;
                        try
                        {
                            Directory.CreateDirectory(AppPaths.BackupDir);
                            local.BackupTo(bak);
                        }
                        catch (BackupException ex) { backupError = ex; }
                        catch (IOException ex) { backupError = ex; }
                        catch (UnauthorizedAccessException ex) { backupError = ex; }
                        if (backupError != null)
                        {
                            // lỗi ở máy này (thư mục backup không ghi được, đĩa đầy...), không phải ổ mạng: báo đúng chỗ, bỏ file chép dở
                            try { File.Delete(bak); }
                            catch (Exception) { }
                            throw new LocalDatabaseException("The database of this PC could not be backed up before connecting to the shared database: " + backupError.Message, backupError);
                        }
                        r.BackupFile = bak;
                        SetMeta(local, "join_backup_for", masterId);
                    }
                    local.Execute("UPDATE test_runs SET synced=0, log_synced=0 WHERE synced<>0 OR log_synced<>0");
                }

                if (allowCreate && !created && SeedEmptyTables(dir, m, local, masterId, r)) r.Seeded = true;
                PullProcedures(m, local, r, lineage, masterId == myId);
                r.UsersChanged = PullUsers(m, local, r, lineage);
                PullSettings(m, local, r, lineage);
                if (!r.Joined && !pullOnly) ResendIfMissing(m, local, r); // nhận nhanh trước khi test: để lần đồng bộ nền làm
                // Nối mới (kể cả lần vừa tạo / nhận database chung từ máy này: ảnh trùng tên mà quy trình của máy dùng đã được đổi tên trong
                // dữ liệu chép lên và PullProcedures ở trên vừa nhận lại – xem RenameSeedImages): ảnh cùng tên khác nội dung thì dùng ảnh trên ổ mạng
                SyncImages(dir, r, r.Joined && !lineage);
                if (!pullOnly)
                {
                    PushRuns(m, local, r);
                    PushLogs(dir, local, r);
                }

                if (r.Joined)
                {
                    SetMeta(local, "master_id", masterId);
                    Audit.Log("SYNC_JOIN", dir + (r.BackupFile != null ? " (backup: " + r.BackupFile + ")" : ""));
                }
                ReportPendingRenameNote(local, masterId, r);
                if (r.Created) Audit.Log("SHARED_CREATE", dir);
                else if (r.Seeded) Audit.Log("SHARED_SEED", dir);
            }
            catch (SQLiteException ex)
            {
                throw Wrap(ex, m.File);
            }
            catch (IOException ex)
            {
                throw new SharedUnavailableException("Shared drive read/write error: " + ex.Message, ex);
            }
            finally
            {
                if (markedJoining) _joining = false;
            }
        }

        private static string MasterId(SqliteDb m)
        {
            return MetaValue(m, "master_id");
        }

        private static string MetaValue(SqliteDb db, string key)
        {
            object v = db.Scalar("SELECT value FROM meta WHERE key=@k", "@k", key);
            return v == null || v == DBNull.Value ? "" : Convert.ToString(v);
        }

        private static void SetMeta(SqliteDb db, string key, string value)
        {
            db.Execute("INSERT OR REPLACE INTO meta(key, value) VALUES(@k,@v)", "@k", key, "@v", value);
        }

        /// <summary>Khóa meta (database máy này) nhớ thông báo đổi tên ảnh chưa báo xong: "mã database chung\nthông báo". ImageRenames.Report
        /// ghi ngay khi dữ liệu đã chép lên (cùng lúc với lần ghi đó), ReportPendingRenameNote báo lại ở lần đồng bộ xong rồi xóa.</summary>
        private const string PendingRenameKey = "pending_image_renames";

        /// <summary>Đồng bộ xong: còn thông báo đổi tên ảnh nhớ từ lần trước (lần đó lỗi giữa chừng) cho đúng database chung này → báo lại,
        /// rồi xóa (thông báo cho database chung khác – Admin đã đổi thư mục chung – thì chỉ xóa).</summary>
        private static void ReportPendingRenameNote(SqliteDb local, string masterId, SyncResult r)
        {
            try
            {
                string pending = MetaValue(local, PendingRenameKey);
                if (pending.Length == 0) return;
                string prefix = masterId + "\n";
                if (r.ImageRenameNote == null && pending.StartsWith(prefix, StringComparison.Ordinal))
                {
                    r.AddWarning("previous sync: " + pending.Substring(prefix.Length));
                }
                local.Execute("DELETE FROM meta WHERE key=@k", "@k", PendingRenameKey);
            }
            catch (SQLiteException)
            {
                // chỉ là thông báo: lần sau báo lại
            }
        }

        private static long CountOn(SQLiteConnection c, string table)
        {
            return Convert.ToInt64(Db.ScalarOn(c, "SELECT COUNT(*) FROM " + table));
        }

        private static long Count(SqliteDb db, string table)
        {
            return Convert.ToInt64(db.Scalar("SELECT COUNT(*) FROM " + table));
        }

        private static bool HasLocalData(SqliteDb local)
        {
            return Count(local, "users") > 0 || Count(local, "test_runs") > 0;
        }

        private static string Text(object v)
        {
            return v == null || v == DBNull.Value ? "" : Convert.ToString(v);
        }

        // ------------------------------------------------------------------ Tạo dữ liệu chung

        private sealed class SeedData
        {
            public DataTable Procedures;
            public DataTable Users;
            public Dictionary<string, string> Settings;
            /// <summary>Máy này là bản sao của 1 database chung trước đó (không có thay đổi riêng từ lúc đó): giữ nguyên mốc rev của từng
            /// tài khoản / cài đặt khi chép lên, để máy khác có bản sửa MỚI HƠN (máy này bỏ lỡ) vẫn thắng và gửi lại lên.</summary>
            public bool CarryRevs;
            public Dictionary<string, long> SettingRevs;
            /// <summary>WriteSeed đã chép quy trình (bảng quy trình của database chung đang trống).</summary>
            public bool ProceduresWritten;
        }

        /// <summary>Đọc dữ liệu của máy này để chép lên database chung: mọi phiên bản quy trình, tài khoản, cài đặt chung (giá trị đang dùng).</summary>
        private static SeedData ReadSeed(SqliteDb local, bool procs, bool users, bool settings)
        {
            var s = new SeedData();
            s.CarryRevs = MetaValue(local, "master_id").Length > 0;
            if (procs) s.Procedures = local.Query("SELECT name, version, xml, note, created_by, created_at FROM procedures ORDER BY name, version");
            if (users) s.Users = local.Query("SELECT username, full_name, role, pwd_hash, pwd_salt, active, created_at, rev FROM users ORDER BY id");
            if (settings)
            {
                s.Settings = AppSettings.Load().ValuesText(AppSettings.SharedKeys());
                s.SettingRevs = new Dictionary<string, long>();
                foreach (SettingRow x in local.Query("SELECT key, value, rev FROM settings", MapSettingRow))
                {
                    if (x.Key != null) s.SettingRevs[x.Key] = x.Rev;
                }
            }
            return s;
        }

        /// <summary>Ghi dữ liệu đã đọc vào các bảng còn trống của database chung (trong transaction đang mở). Trả về true nếu có ghi.
        /// rev: mốc của lần ghi này – dùng cho mọi dòng khi máy này đã sửa riêng (không là bản sao của database chung nào);
        /// máy là bản sao thì giữ mốc của từng dòng (xem SeedData.CarryRevs).</summary>
        private static bool WriteSeed(SQLiteConnection c, SeedData s, long rev)
        {
            bool seeded = false;
            long maxRev = 0;
            if (s.Procedures != null && s.Procedures.Rows.Count > 0 && CountOn(c, "procedures") == 0)
            {
                foreach (DataRow x in s.Procedures.Rows)
                {
                    Db.ExecuteOn(c, "INSERT INTO procedures(name, version, xml, note, created_by, created_at) VALUES(@n,@v,@x,@note,@u,@t)",
                        "@n", x["name"], "@v", x["version"], "@x", x["xml"], "@note", x["note"], "@u", x["created_by"], "@t", x["created_at"]);
                }
                MarkSeedOn(c);
                s.ProceduresWritten = true;
                seeded = true;
            }
            if (s.Users != null && s.Users.Rows.Count > 0 && CountOn(c, "users") == 0)
            {
                foreach (DataRow x in s.Users.Rows)
                {
                    long ur = s.CarryRevs ? Convert.ToInt64(x["rev"], CultureInfo.InvariantCulture) : rev;
                    maxRev = Math.Max(maxRev, ur);
                    Db.ExecuteOn(c, "INSERT INTO users(username, full_name, role, pwd_hash, pwd_salt, active, created_at, rev) VALUES(@u,@n,@r,@h,@s,@a,@t,@rev)",
                        "@u", x["username"], "@n", x["full_name"], "@r", x["role"], "@h", x["pwd_hash"], "@s", x["pwd_salt"],
                        "@a", x["active"], "@t", x["created_at"], "@rev", ur);
                }
                seeded = true;
            }
            if (s.Settings != null && s.Settings.Count > 0 && CountOn(c, "settings") == 0)
            {
                foreach (KeyValuePair<string, string> kv in s.Settings)
                {
                    long sr = rev;
                    if (s.CarryRevs)
                    {
                        if (s.SettingRevs == null || !s.SettingRevs.TryGetValue(kv.Key, out sr)) sr = 0;
                        sr = Math.Max(1, sr); // rev 0 dành cho lần ghi của bản chương trình cũ (xem EnsureLegacyRevTrigger)
                    }
                    maxRev = Math.Max(maxRev, sr);
                    Db.ExecuteOn(c, "INSERT INTO settings(key, value, rev) VALUES(@k,@v,@rev)", "@k", kv.Key, "@v", kv.Value, "@rev", sr);
                }
                seeded = true;
            }
            RaiseRevOn(c, maxRev);
            return seeded;
        }

        /// <summary>Database chung có sẵn nhưng bảng nào còn trống thì chép từ máy này lên (chỉ khi được phép tạo dữ liệu chung: SyncNow(true)).</summary>
        private static bool SeedEmptyTables(string dir, SqliteDb m, SqliteDb local, string masterId, SyncResult r)
        {
            bool needProcs = Count(m, "procedures") == 0;
            bool needUsers = Count(m, "users") == 0;
            bool needSettings = Count(m, "settings") == 0;
            if (!needProcs && !needUsers && !needSettings) return false;
            SeedData seed = ReadSeed(local, needProcs, needUsers, needSettings);
            ImageRenames renames = RenameSeedImages(dir, seed);
            bool seeded = false, committed = false;
            try
            {
                m.InTransaction(c =>
                {
                    seeded = WriteSeed(c, seed, NextRevOn(c));
                    if (seeded) Audit.LogOn(c, "SHARED_SEED", "Data of station " + StationName + " copied into the empty tables");
                });
                committed = true;
            }
            finally
            {
                if (committed && seed.ProceduresWritten) renames.Report(r, masterId);
                else renames.Discard();
            }
            return seeded;
        }

        // ------------------------------------------------------------------ Gửi kết quả test

        private static void PushRuns(SqliteDb m, SqliteDb local, SyncResult r)
        {
            List<long> ids = local.Query("SELECT id FROM test_runs WHERE synced=0 AND result<>@run ORDER BY id LIMIT " + RunsPerSync,
                x => Db.Long(x, "id"), "@run", RunResults.Running);
            foreach (long id in ids)
            {
                if (Thread.VolatileRead(ref _writersWaiting) > 0) break; // Admin đang chờ lưu / sắp test: nhường, gửi tiếp lần sau
                if (PushRun(m, local, id)) r.RunsPushed++;
            }
        }

        /// <summary>Gửi 1 lần test (kèm toàn bộ kết quả chi tiết) lên database chung trong 1 transaction.
        /// Đã có (cùng uid) → cập nhật kết quả/ghi chú và thay toàn bộ chi tiết. Gửi lại nhiều lần không bị trùng.</summary>
        private static bool PushRun(SqliteDb m, SqliteDb local, long id)
        {
            DataTable rt = local.Query("SELECT * FROM test_runs WHERE id=@id", "@id", id);
            if (rt.Rows.Count == 0) return false;
            DataRow run = rt.Rows[0];
            string result = Text(run["result"]);
            if (result == RunResults.Running) return false;
            string uid = Text(run["uid"]);
            if (uid.Length == 0)
            {
                uid = Db.NewUid();
                local.Execute("UPDATE test_runs SET uid=@u WHERE id=@id", "@u", uid, "@id", id);
            }
            string remark = Text(run["remark"]);
            string finished = Text(run["finished_at"]);
            DataTable steps = local.Query("SELECT step_index, section, step_no, step_text, attempt, module, item, expected, measured, unit, result, at " +
                                          "FROM step_results WHERE run_id=@id ORDER BY id", "@id", id);

            m.InTransaction(c =>
            {
                object mid = Db.ScalarOn(c, "SELECT id FROM test_runs WHERE uid=@u", "@u", uid);
                long masterRunId;
                if (mid == null || mid == DBNull.Value)
                {
                    Db.ExecuteOn(c, "INSERT INTO test_runs(uid, serial, work_order, procedure_name, procedure_version, operator, station, psu_idn, simulated, " +
                                    "started_at, finished_at, result, remark, synced) VALUES(@uid,@s,@wo,@pn,@pv,@op,@st,@psu,@sim,@t0,@t1,@r,@rm,1)",
                        "@uid", uid, "@s", run["serial"], "@wo", run["work_order"], "@pn", run["procedure_name"], "@pv", run["procedure_version"], "@op", run["operator"],
                        "@st", run["station"], "@psu", run["psu_idn"], "@sim", run["simulated"], "@t0", run["started_at"],
                        "@t1", run["finished_at"], "@r", run["result"], "@rm", run["remark"]);
                    masterRunId = c.LastInsertRowId;
                }
                else
                {
                    masterRunId = Convert.ToInt64(mid);
                    Db.ExecuteOn(c, "UPDATE test_runs SET result=@r, finished_at=@t1, remark=@rm WHERE id=@id",
                        "@r", run["result"], "@t1", run["finished_at"], "@rm", run["remark"], "@id", masterRunId);
                    Db.ExecuteOn(c, "DELETE FROM step_results WHERE run_id=@id", "@id", masterRunId);
                }
                foreach (DataRow s in steps.Rows)
                {
                    Db.ExecuteOn(c, "INSERT INTO step_results(run_id, step_index, section, step_no, step_text, attempt, module, item, expected, measured, unit, result, at) " +
                                    "VALUES(@run,@idx,@sec,@no,@txt,@att,@mod,@item,@exp,@meas,@unit,@res,@at)",
                        "@run", masterRunId, "@idx", s["step_index"], "@sec", s["section"], "@no", s["step_no"], "@txt", s["step_text"],
                        "@att", s["attempt"], "@mod", s["module"], "@item", s["item"], "@exp", s["expected"], "@meas", s["measured"],
                        "@unit", s["unit"], "@res", s["result"], "@at", s["at"]);
                }
            });

            // Chỉ đánh dấu đã gửi nếu lần test không bị sửa (thêm ghi chú...) trong lúc đang gửi; bị sửa thì lần sau gửi lại.
            local.Execute("UPDATE test_runs SET synced=1 WHERE id=@id AND synced=0 AND result=@r AND COALESCE(remark,'')=@rm AND COALESCE(finished_at,'')=@f",
                "@id", id, "@r", result, "@rm", remark, "@f", finished);
            return true;
        }

        /// <summary>Chép file log của các lần test (thư mục logs\&lt;WO&gt; của máy này) lên &lt;thư mục chung&gt;\logs\&lt;WO&gt;. Mất mạng thì để lần sau.
        /// Lỗi chỉ báo cảnh báo: dữ liệu test đã nằm trong database chung, file log chỉ là bản để xem / in.</summary>
        private static void PushLogs(string dir, SqliteDb local, SyncResult r)
        {
            List<KeyValuePair<long, string>> files = local.Query(
                "SELECT id, log_file FROM test_runs WHERE log_synced=0 AND log_file IS NOT NULL AND log_file<>'' ORDER BY id LIMIT " + RunsPerSync,
                x => new KeyValuePair<long, string>(Db.Long(x, "id"), Db.Str(x, "log_file")));
            foreach (KeyValuePair<long, string> f in files)
            {
                if (Thread.VolatileRead(ref _writersWaiting) > 0) return; // Admin đang chờ lưu / sắp test: nhường, chép tiếp lần sau
                try
                {
                    string src = Path.Combine(AppPaths.LogsDir, f.Value);
                    if (File.Exists(src)) // file bị xóa khỏi máy này: không còn gì để chép
                    {
                        string dst = Path.Combine(SharedLogsDir(dir), f.Value);
                        Directory.CreateDirectory(Path.GetDirectoryName(dst));
                        File.Copy(src, dst, true);
                        r.LogsPushed++;
                    }
                    local.Execute("UPDATE test_runs SET log_synced=1 WHERE id=@id AND log_file=@f", "@id", f.Key, "@f", f.Value);
                }
                catch (IOException ex)
                {
                    r.AddWarning("log file not copied to the shared drive yet: " + ex.Message);
                    return;
                }
                catch (UnauthorizedAccessException ex)
                {
                    r.AddWarning("log file not copied to the shared drive yet: " + ex.Message);
                    return;
                }
            }
        }

        /// <summary>Kiểm tra kết quả test đã gửi còn trên database chung không (database chung vừa được khôi phục từ bản sao lưu cũ...).
        /// Mỗi lần: xem vài lần gửi gần nhất. Thấy thiếu, hoặc đã quá 1 giờ từ lần so đầy đủ trước: so toàn bộ, đánh dấu đúng
        /// những lần bị thiếu là chưa gửi để gửi lại (gửi lại không bị trùng nhờ uid).</summary>
        private static void ResendIfMissing(SqliteDb m, SqliteDb local, SyncResult r)
        {
            List<string> recent = local.Query("SELECT uid FROM test_runs WHERE synced=1 AND uid IS NOT NULL ORDER BY id DESC LIMIT " + ResendCheckRuns,
                x => Db.Str(x, "uid"));
            if (recent.Count == 0) return;
            bool sampleMissing = MissingUids(m, recent).Count > 0;
            bool due = (DateTime.Now - _lastFullRunCheck).TotalMinutes >= FullRunCheckMinutes;
            if (!sampleMissing && !due) return;

            List<string> all = local.Query("SELECT uid FROM test_runs WHERE synced=1 AND uid IS NOT NULL ORDER BY id", x => Db.Str(x, "uid"));
            var missing = new List<string>();
            const int batch = 400;
            for (int i = 0; i < all.Count; i += batch)
            {
                if (!sampleMissing && Thread.VolatileRead(ref _writersWaiting) > 0) return; // Admin đang chờ lưu: so tiếp lần sau
                missing.AddRange(MissingUids(m, all.Skip(i).Take(batch).ToList()));
            }
            _lastFullRunCheck = DateTime.Now;
            if (missing.Count == 0) return;
            int n = 0;
            local.InTransaction(c =>
            {
                foreach (string uid in missing) n += Db.ExecuteOn(c, "UPDATE test_runs SET synced=0 WHERE uid=@u AND synced=1", "@u", uid);
            });
            r.RunsResent = n;
            Audit.Log("SYNC_RESEND", "Results sent before are missing in the shared database, sent again: " + n + " test(s)");
        }

        /// <summary>Các uid trong danh sách mà database chung không có.</summary>
        private static List<string> MissingUids(SqliteDb m, List<string> uids)
        {
            if (uids.Count == 0) return new List<string>();
            var args = new List<object>();
            var names = new List<string>();
            for (int i = 0; i < uids.Count; i++)
            {
                names.Add("@u" + i);
                args.Add("@u" + i);
                args.Add(uids[i]);
            }
            var found = new HashSet<string>(m.Query("SELECT uid FROM test_runs WHERE uid IN (" + string.Join(",", names) + ")",
                x => Db.Str(x, "uid"), args.ToArray()));
            return uids.Where(u => !found.Contains(u)).ToList();
        }

        // ------------------------------------------------------------------ Nhận quy trình

        private sealed class ProcKey
        {
            public long Id;
            public string Name;
            public int Version;
            public string CreatedAt;
            public long Length;

            public string Key
            {
                get { return Name + "\u0001" + Version; }
            }
        }

        private const string ProcKeySql = "SELECT id, name, version, created_at, length(xml) AS len FROM procedures";

        private static ProcKey MapProcKey(SQLiteDataReader x)
        {
            var k = new ProcKey();
            k.Id = Db.Long(x, "id");
            k.Name = Db.Str(x, "name");
            k.Version = (int)Db.Long(x, "version");
            k.CreatedAt = Db.Str(x, "created_at");
            k.Length = Db.Long(x, "len");
            return k;
        }

        /// <summary>Bảng quy trình của máy này = bản sao database chung (thêm bản mới; bản nào khác thì lấy theo database chung).
        /// Phiên bản chỉ có ở máy này: pushBack (máy là bản sao của database chung) → gửi lại lên database chung, giữ nguyên số phiên bản
        /// (database chung vừa mất dữ liệu); ngược lại (nối mới) → xóa khỏi máy này (đã có trong file sao lưu lúc nối).
        /// Database chung chưa có quy trình nào thì không xóa gì.</summary>
        private static void PullProcedures(SqliteDb m, SqliteDb local, SyncResult r, bool pushBack, bool sameMaster)
        {
            List<ProcKey> master = m.Query(ProcKeySql, MapProcKey);
            List<ProcKey> mine = local.Query(ProcKeySql, MapProcKey);
            var mineByKey = new Dictionary<string, ProcKey>();
            foreach (ProcKey k in mine) mineByKey[k.Key] = k;
            var masterKeys = new HashSet<string>(master.Select(k => k.Key));
            List<ProcKey> localOnly = mine.Where(k => !masterKeys.Contains(k.Key)).ToList();

            // Cùng tên + số phiên bản nhưng nội dung khác: database chung đã mất phiên bản máy này có (khôi phục bản sao lưu cũ / tạo lại từ
            // máy thiếu dữ liệu) rồi Admin lưu bản mới trùng số. Bản mới của Admin thắng; các phiên bản của máy này cho quy trình đó (bản trùng
            // số + bản chỉ có ở máy này) được lưu ra file trong thư mục backup, không gửi lại lên (gửi lại sẽ đè lên bản Admin vừa lưu).
            // Database chung KHÁC (vừa tạo lại): chỉ tính là trùng khi bản trên database chung được lưu lên SAU lúc tạo database chung đó
            // (id > mốc seed_max_proc_id – xem MarkSeedOn; không so đồng hồ các máy); bản được chép lên lúc tạo (ví dụ bản 1 mặc định của
            // máy mới cài) thì như cũ: database chung thắng số đó, các phiên bản chỉ có ở máy này vẫn được gửi lại lên.
            var diverged = new HashSet<string>(StringComparer.Ordinal);
            if (pushBack)
            {
                long seedMax;
                bool haveSeedMax = long.TryParse(MetaValue(m, "seed_max_proc_id"), NumberStyles.Integer, CultureInfo.InvariantCulture, out seedMax);
                // database chung do bản chương trình trước tạo (chưa có mốc): so ngày giờ lưu với ngày giờ tạo database chung
                string masterCreated = MetaValue(m, "created_at"); // Db.Now(): "yyyy-MM-dd HH:mm:ss", so sánh chuỗi được
                foreach (ProcKey k in master)
                {
                    ProcKey l;
                    if (!mineByKey.TryGetValue(k.Key, out l) || (l.CreatedAt == k.CreatedAt && l.Length == k.Length)) continue;
                    bool savedAfterCreate = haveSeedMax ? k.Id > seedMax : string.CompareOrdinal(k.CreatedAt ?? "", masterCreated) > 0;
                    if (sameMaster || savedAfterCreate) diverged.Add(k.Name);
                }
            }
            if (diverged.Count > 0)
            {
                List<ProcKey> keep = mine.Where(k => diverged.Contains(k.Name) &&
                                                     (!masterKeys.Contains(k.Key) || IsDiverged(k, master))).ToList();
                string folder = ExportProcedures(local, keep);
                r.AddWarning("procedure " + string.Join(", ", diverged) + ": " + keep.Count + " version(s) on this PC have the same number as in the shared database but different content " +
                             "(an older backup of the shared database may have been restored) – the shared version is used; the version of this PC was saved to " + folder);
                Audit.Log("SYNC_DIVERGED", string.Join(", ", diverged) + " → " + folder);
            }

            List<ProcKey> pushable = pushBack ? localOnly.Where(k => !diverged.Contains(k.Name)).ToList() : new List<ProcKey>();
            if (pushable.Count > 0)
            {
                var ids = new HashSet<long>(pushable.Select(k => k.Id));
                DataTable rows = local.Query("SELECT id, name, version, xml, note, created_by, created_at FROM procedures");
                int restored = 0;
                m.InTransaction(c =>
                {
                    foreach (DataRow x in rows.Rows)
                    {
                        if (!ids.Contains(Convert.ToInt64(x["id"]))) continue;
                        // Số phiên bản đã có người dùng trên database chung (vừa lưu chen vào): database chung thắng.
                        if (Db.ScalarOn(c, "SELECT 1 FROM procedures WHERE name=@n AND version=@v", "@n", x["name"], "@v", x["version"]) != null) continue;
                        Db.ExecuteOn(c, "INSERT INTO procedures(name, version, xml, note, created_by, created_at) VALUES(@n,@v,@x,@note,@u,@t)",
                            "@n", x["name"], "@v", x["version"], "@x", x["xml"], "@note", x["note"], "@u", x["created_by"], "@t", x["created_at"]);
                        restored++;
                    }
                    if (restored > 0) Audit.LogOn(c, "SYNC_RESTORE", "Station " + StationName + " sent again " + restored + " procedure version(s) missing in the shared database");
                });
                r.ProceduresRestored = restored;
                if (restored > 0)
                {
                    // đọc lại sau khi gửi
                    master = m.Query(ProcKeySql, MapProcKey);
                    masterKeys = new HashSet<string>(master.Select(k => k.Key));
                    localOnly = mine.Where(k => !masterKeys.Contains(k.Key)).ToList();
                }
            }
            if (master.Count == 0) return;

            var fetch = new List<ProcKey>();
            foreach (ProcKey k in master)
            {
                ProcKey l;
                if (!mineByKey.TryGetValue(k.Key, out l) || l.CreatedAt != k.CreatedAt || l.Length != k.Length) fetch.Add(k);
            }
            // Nối mới: bỏ mọi phiên bản chỉ có ở máy này (đã có trong file sao lưu lúc nối).
            // Bản sao của database chung: chỉ bỏ phiên bản của quy trình bị trùng số (đã lưu ra file ở trên), còn lại đã gửi lại lên.
            List<ProcKey> remove = pushBack ? localOnly.Where(k => diverged.Contains(k.Name)).ToList() : localOnly;
            if (fetch.Count == 0 && remove.Count == 0) return;

            var fetched = new List<object[]>();
            foreach (ProcKey k in fetch)
            {
                DataTable t = m.Query("SELECT name, version, xml, note, created_by, created_at FROM procedures WHERE name=@n AND version=@v",
                    "@n", k.Name, "@v", k.Version);
                if (t.Rows.Count > 0) fetched.Add(t.Rows[0].ItemArray);
            }
            local.InTransaction(c =>
            {
                foreach (ProcKey k in remove) Db.ExecuteOn(c, "DELETE FROM procedures WHERE id=@id", "@id", k.Id);
                foreach (object[] x in fetched)
                {
                    Db.ExecuteOn(c, "INSERT OR REPLACE INTO procedures(name, version, xml, note, created_by, created_at) VALUES(@n,@v,@x,@note,@u,@t)",
                        "@n", x[0], "@v", x[1], "@x", x[2], "@note", x[3], "@u", x[4], "@t", x[5]);
                }
            });
            r.ProceduresChanged = fetched.Count + remove.Count;
            foreach (IGrouping<string, ProcKey> g in fetch.GroupBy(k => k.Name))
            {
                r.ProcedureUpdates.Add(g.Key + " v" + g.Max(k => k.Version));
            }
            if (remove.Count > 0 && !pushBack)
            {
                r.AddWarning(remove.Count + " procedure version(s) that existed only on this PC were replaced by the shared ones" +
                             (r.BackupFile != null ? " (they are still in the backup file)" : ""));
            }
        }

        private static bool IsDiverged(ProcKey l, List<ProcKey> master)
        {
            ProcKey k = master.FirstOrDefault(x => x.Key == l.Key);
            return k != null && (l.CreatedAt != k.CreatedAt || l.Length != k.Length);
        }

        /// <summary>Lưu các phiên bản quy trình của máy này ra file XML (mỗi phiên bản 1 file) trong thư mục backup. Trả về thư mục.</summary>
        private static string ExportProcedures(SqliteDb local, List<ProcKey> keys)
        {
            string folder = Path.Combine(AppPaths.BackupDir, "procedures_conflict_" + DateTime.Now.ToString("yyyyMMdd_HHmmss"));
            Directory.CreateDirectory(folder);
            var invalid = new HashSet<char>(Path.GetInvalidFileNameChars());
            foreach (ProcKey k in keys)
            {
                DataTable t = local.Query("SELECT xml FROM procedures WHERE id=@id", "@id", k.Id);
                if (t.Rows.Count == 0) continue;
                string safe = new string((k.Name ?? "").Select(ch => invalid.Contains(ch) ? '_' : ch).ToArray());
                File.WriteAllText(Path.Combine(folder, safe + "_v" + k.Version + ".xml"), Text(t.Rows[0]["xml"]), new UTF8Encoding(false));
            }
            return folder;
        }

        // ------------------------------------------------------------------ Nhận tài khoản

        private sealed class UserRow
        {
            public long Id;
            public string Username;
            public string FullName;
            public string Role;
            public string Hash;
            public string Salt;
            public long Active;
            public string CreatedAt;
            /// <summary>Mốc lần sửa cuối trên database chung (xem NextRevOn). 0 = dữ liệu cũ chưa có mốc.</summary>
            public long Rev;

            /// <summary>Cùng nội dung (không so mốc).</summary>
            public bool SameAs(UserRow o)
            {
                return Username == o.Username && FullName == o.FullName && Role == o.Role && Hash == o.Hash &&
                       Salt == o.Salt && Active == o.Active && CreatedAt == o.CreatedAt;
            }
        }

        private static UserRow MapUserRow(SQLiteDataReader x)
        {
            var u = new UserRow();
            u.Username = Db.Str(x, "username");
            u.FullName = Db.Str(x, "full_name");
            u.Role = Db.Str(x, "role");
            u.Hash = Db.Str(x, "pwd_hash");
            u.Salt = Db.Str(x, "pwd_salt");
            u.Active = Db.Long(x, "active");
            u.CreatedAt = Db.Str(x, "created_at");
            u.Rev = Db.Long(x, "rev");
            return u;
        }

        /// <summary>Bảng tài khoản của máy này = bản sao database chung (theo tên đăng nhập, so giống hệt SQLite; giữ nguyên id và "đăng nhập cuối" của máy).
        /// pushBack (máy là bản sao của database chung): tài khoản database chung thiếu, hoặc database chung còn bản CŨ HƠN bản máy này đã nhận
        /// (mốc rev nhỏ hơn – database chung vừa khôi phục bản sao lưu cũ) → gửi bản của máy này lên. Ngược lại (nối mới) → database chung thắng,
        /// tài khoản Operator chỉ có ở máy này được gộp vào dữ liệu chung, tài khoản Admin riêng của máy bị xóa khỏi máy này.
        /// Trả về số tài khoản thêm/sửa/xóa ở máy này. Database chung chưa có tài khoản nào thì không xóa gì.</summary>
        private static int PullUsers(SqliteDb m, SqliteDb local, SyncResult r, bool pushBack)
        {
            const string cols = "username, full_name, role, pwd_hash, pwd_salt, active, created_at, rev";
            List<UserRow> master = m.Query("SELECT " + cols + " FROM users", MapUserRow);
            List<UserRow> mine = local.Query("SELECT id, " + cols + " FROM users", x =>
            {
                UserRow u = MapUserRow(x);
                u.Id = Db.Long(x, "id");
                return u;
            });
            var masterByName = new Dictionary<string, UserRow>(Db.UserNameComparer);
            foreach (UserRow u in master) masterByName[u.Username ?? ""] = u;
            List<UserRow> localOnly = mine.Where(l => !masterByName.ContainsKey(l.Username ?? "")).ToList();

            if (pushBack)
            {
                List<UserRow> newer = mine.Where(l =>
                {
                    UserRow u;
                    return masterByName.TryGetValue(l.Username ?? "", out u) && l.Rev > u.Rev && !l.SameAs(u);
                }).ToList();
                if (localOnly.Count + newer.Count > 0)
                {
                    int restored = 0;
                    m.InTransaction(c =>
                    {
                        long maxRev = 0;
                        foreach (UserRow u in localOnly)
                        {
                            if (Db.ScalarOn(c, "SELECT 1 FROM users WHERE username=@u", "@u", u.Username) != null) continue;
                            Db.ExecuteOn(c, "INSERT INTO users(username, full_name, role, pwd_hash, pwd_salt, active, created_at, rev) VALUES(@u,@n,@r,@h,@s,@a,@t,@rev)",
                                "@u", u.Username, "@n", u.FullName, "@r", u.Role, "@h", u.Hash, "@s", u.Salt, "@a", u.Active, "@t", u.CreatedAt, "@rev", u.Rev);
                            maxRev = Math.Max(maxRev, u.Rev);
                            restored++;
                        }
                        foreach (UserRow u in newer)
                        {
                            // chỉ khi database chung vẫn còn bản cũ hơn (không đè lên lần sửa mới hơn vừa ghi chen vào)
                            int n = Db.ExecuteOn(c, "UPDATE users SET full_name=@n, role=@r, pwd_hash=@h, pwd_salt=@s, active=@a, created_at=@t, rev=@rev " +
                                                    "WHERE username=@u AND rev < @rev",
                                "@n", u.FullName, "@r", u.Role, "@h", u.Hash, "@s", u.Salt, "@a", u.Active, "@t", u.CreatedAt, "@rev", u.Rev, "@u", u.Username);
                            if (n > 0)
                            {
                                maxRev = Math.Max(maxRev, u.Rev);
                                restored++;
                            }
                        }
                        if (restored > 0)
                        {
                            RaiseRevOn(c, maxRev);
                            Audit.LogOn(c, "SYNC_RESTORE", "Station " + StationName + " sent again " + restored + " account(s) missing or outdated in the shared database");
                        }
                    });
                    r.UsersRestored += restored;
                    if (restored > 0)
                    {
                        Audit.Log("SYNC_RESTORE", "Sent again " + restored + " account(s) to the shared database (missing / outdated)");
                        master = m.Query("SELECT " + cols + " FROM users", MapUserRow);
                        masterByName = new Dictionary<string, UserRow>(Db.UserNameComparer);
                        foreach (UserRow u in master) masterByName[u.Username ?? ""] = u;
                    }
                }
                localOnly = new List<UserRow>();
            }
            else if (master.Count > 0)
            {
                // Nối mới: gộp tài khoản Operator công nhân đã tự tạo ở máy này vào dữ liệu chung (khỏi phải tạo lại), và bảo đảm dữ liệu chung
                // có tài khoản Admin có sẵn. Tài khoản Admin riêng khác của máy thì không gộp (không tự cấp quyền Admin trên mọi máy).
                List<UserRow> merge = localOnly.Where(l => (l.Role == Roles.Operator && l.Active != 0) ||
                                                           Db.UserNameComparer.Equals(l.Username, UserRepo.BuiltInAdmin)).ToList();
                if (merge.Count > 0)
                {
                    int merged = 0;
                    m.InTransaction(c =>
                    {
                        long rev = NextRevOn(c);
                        foreach (UserRow u in merge)
                        {
                            if (Db.ScalarOn(c, "SELECT 1 FROM users WHERE username=@u", "@u", u.Username) != null) continue;
                            Db.ExecuteOn(c, "INSERT INTO users(username, full_name, role, pwd_hash, pwd_salt, active, created_at, rev) VALUES(@u,@n,@r,@h,@s,@a,@t,@rev)",
                                "@u", u.Username, "@n", u.FullName, "@r", u.Role, "@h", u.Hash, "@s", u.Salt, "@a", u.Active, "@t", u.CreatedAt, "@rev", rev);
                            merged++;
                        }
                        if (merged > 0) Audit.LogOn(c, "SYNC_MERGE_USERS", merged + " account(s) of station " + StationName + " added to the shared data");
                    });
                    r.UsersMerged = merged;
                    master = m.Query("SELECT " + cols + " FROM users", MapUserRow);
                    masterByName = new Dictionary<string, UserRow>(Db.UserNameComparer);
                    foreach (UserRow u in master) masterByName[u.Username ?? ""] = u;
                    localOnly = mine.Where(l => !masterByName.ContainsKey(l.Username ?? "")).ToList();
                }
            }
            if (master.Count == 0) return 0;

            var mineByName = new Dictionary<string, UserRow>(Db.UserNameComparer);
            foreach (UserRow u in mine) mineByName[u.Username ?? ""] = u;
            var inserts = new List<UserRow>();
            var updates = new List<KeyValuePair<long, UserRow>>();
            var revOnly = new List<KeyValuePair<long, long>>();
            foreach (UserRow u in master)
            {
                UserRow l;
                if (!mineByName.TryGetValue(u.Username ?? "", out l)) inserts.Add(u);
                else if (!u.SameAs(l)) updates.Add(new KeyValuePair<long, UserRow>(l.Id, u));
                else if (u.Rev != l.Rev) revOnly.Add(new KeyValuePair<long, long>(l.Id, u.Rev)); // cùng nội dung: chỉ chép mốc
            }
            List<UserRow> deletes = localOnly;
            if (inserts.Count + updates.Count + deletes.Count + revOnly.Count == 0) return 0;

            local.InTransaction(c =>
            {
                foreach (UserRow d in deletes) Db.ExecuteOn(c, "DELETE FROM users WHERE id=@id", "@id", d.Id);
                foreach (KeyValuePair<long, UserRow> kv in updates)
                {
                    UserRow u = kv.Value;
                    Db.ExecuteOn(c, "UPDATE users SET username=@u, full_name=@n, role=@r, pwd_hash=@h, pwd_salt=@s, active=@a, created_at=@t, rev=@rev WHERE id=@id",
                        "@u", u.Username, "@n", u.FullName, "@r", u.Role, "@h", u.Hash, "@s", u.Salt, "@a", u.Active, "@t", u.CreatedAt, "@rev", u.Rev, "@id", kv.Key);
                }
                foreach (UserRow u in inserts)
                {
                    Db.ExecuteOn(c, "INSERT INTO users(username, full_name, role, pwd_hash, pwd_salt, active, created_at, rev) VALUES(@u,@n,@r,@h,@s,@a,@t,@rev)",
                        "@u", u.Username, "@n", u.FullName, "@r", u.Role, "@h", u.Hash, "@s", u.Salt, "@a", u.Active, "@t", u.CreatedAt, "@rev", u.Rev);
                }
                foreach (KeyValuePair<long, long> kv in revOnly) Db.ExecuteOn(c, "UPDATE users SET rev=@rev WHERE id=@id", "@rev", kv.Value, "@id", kv.Key);
            });
            if (deletes.Count > 0)
            {
                r.AddWarning(deletes.Count + " account(s) that existed only on this PC can no longer be used (the shared accounts are used)" +
                             (r.BackupFile != null ? "; they are still in the backup file" : ""));
            }
            return inserts.Count + updates.Count + deletes.Count;
        }

        // ------------------------------------------------------------------ Nhận cài đặt chung

        private sealed class SettingRow
        {
            public string Key;
            public string Value;
            public long Rev;
        }

        private static SettingRow MapSettingRow(SQLiteDataReader x)
        {
            var s = new SettingRow();
            s.Key = Db.Str(x, "key");
            s.Value = Db.Str(x, "value") ?? "";
            s.Rev = Db.Long(x, "rev");
            return s;
        }

        /// <summary>Cài đặt chung của máy này = database chung. pushBack (máy là bản sao của database chung): giá trị nào database chung còn bản
        /// CŨ HƠN bản máy này đã nhận (mốc rev nhỏ hơn – vừa khôi phục bản sao lưu cũ) thì gửi giá trị của máy này lên.</summary>
        private static void PullSettings(SqliteDb m, SqliteDb local, SyncResult r, bool pushBack)
        {
            List<SettingRow> master = m.Query("SELECT key, value, rev FROM settings", MapSettingRow);
            if (master.Count == 0) return;
            var shared = new HashSet<string>(AppSettings.SharedKeys());
            var mine = new Dictionary<string, SettingRow>();
            foreach (SettingRow s in local.Query("SELECT key, value, rev FROM settings", MapSettingRow))
            {
                if (s.Key != null) mine[s.Key] = s;
            }

            if (pushBack)
            {
                List<SettingRow> newer = master.Where(s =>
                {
                    SettingRow l;
                    return s.Key != null && shared.Contains(s.Key) && mine.TryGetValue(s.Key, out l) && l.Rev > s.Rev && l.Value != s.Value;
                }).Select(s => mine[s.Key]).ToList();
                if (newer.Count > 0)
                {
                    int restored = 0;
                    m.InTransaction(c =>
                    {
                        long maxRev = 0;
                        foreach (SettingRow l in newer)
                        {
                            int n = Db.ExecuteOn(c, "UPDATE settings SET value=@v, rev=@rev WHERE key=@k AND rev < @rev", "@v", l.Value, "@rev", l.Rev, "@k", l.Key);
                            if (n > 0)
                            {
                                maxRev = Math.Max(maxRev, l.Rev);
                                restored++;
                            }
                        }
                        if (restored > 0)
                        {
                            RaiseRevOn(c, maxRev);
                            Audit.LogOn(c, "SYNC_RESTORE", "Station " + StationName + " sent again " + restored + " shared setting(s) outdated in the shared database");
                        }
                    });
                    r.SettingsRestored += restored;
                    if (restored > 0)
                    {
                        Audit.Log("SYNC_RESTORE", "Sent again " + restored + " shared setting(s) to the shared database (outdated)");
                        master = m.Query("SELECT key, value, rev FROM settings", MapSettingRow);
                    }
                }
            }

            var changed = new List<SettingRow>();
            var revOnly = new List<SettingRow>();
            foreach (SettingRow s in master)
            {
                if (s.Key == null || !shared.Contains(s.Key)) continue;
                SettingRow l;
                if (!mine.TryGetValue(s.Key, out l) || l.Value != s.Value) changed.Add(s);
                else if (l.Rev != s.Rev) revOnly.Add(s); // cùng giá trị: chỉ chép mốc (không báo là cài đặt mới)
            }
            if (changed.Count + revOnly.Count == 0) return;
            local.InTransaction(c =>
            {
                foreach (SettingRow s in changed)
                    Db.ExecuteOn(c, "INSERT OR REPLACE INTO settings(key, value, rev) VALUES(@k,@v,@rev)", "@k", s.Key, "@v", s.Value, "@rev", s.Rev);
                foreach (SettingRow s in revOnly)
                    Db.ExecuteOn(c, "UPDATE settings SET rev=@rev WHERE key=@k", "@rev", s.Rev, "@k", s.Key);
            });
            r.SettingKeys.AddRange(changed.Select(s => s.Key));
        }

        // ------------------------------------------------------------------ Ảnh minh họa

        private static Dictionary<string, FileInfo> ImageFiles(string dir)
        {
            var d = new Dictionary<string, FileInfo>(StringComparer.OrdinalIgnoreCase);
            if (!Directory.Exists(dir)) return d;
            foreach (FileInfo f in new DirectoryInfo(dir).GetFiles())
            {
                if (ImageExtensions.Contains(f.Extension.ToLowerInvariant())) d[f.Name] = f;
            }
            return d;
        }

        /// <summary>Chép file nếu nơi đến CHƯA có file tên đó (không bao giờ ghi đè). Chép qua file tạm rồi đổi tên, để máy khác không đọc
        /// phải file đang chép dở. Trả về false nếu nơi đến đã có file (kể cả máy khác vừa chép xong trước).</summary>
        private static bool CopyIfAbsent(string src, string dst)
        {
            if (File.Exists(dst)) return false;
            string tmp = dst + "." + Guid.NewGuid().ToString("N").Substring(0, 8) + ".tmp";
            File.Copy(src, tmp, true);
            try
            {
                File.Move(tmp, dst); // nơi đến đã có file → IOException, không đè
                return true;
            }
            catch (IOException)
            {
                if (File.Exists(dst)) return false;
                throw;
            }
            finally
            {
                if (File.Exists(tmp)) File.Delete(tmp);
            }
        }

        /// <summary>Đồng bộ 2 chiều thư mục images của máy này với &lt;thư mục chung&gt;\images: chỉ THÊM file còn thiếu ở mỗi bên,
        /// không ghi đè, không xóa. Ảnh đã dùng trong quy trình không bao giờ bị thay (Sửa quy trình chọn ảnh khác cùng tên → đặt tên mới),
        /// nên mọi phiên bản quy trình cũ vẫn hiện đúng ảnh của nó. Admin đang chờ lưu thì dừng giữa chừng, lần sau làm tiếp.</summary>
        /// <param name="freshJoin">Vừa nối mới (quy trình của máy này vừa được thay bằng của dữ liệu chung): ảnh cùng tên mà khác nội dung
        /// thì dùng ảnh trên ổ mạng chung, ảnh của máy này chuyển vào thư mục backup. Các lần khác: chỉ cảnh báo (1 lần mỗi ảnh).</param>
        private static void SyncImages(string dir, SyncResult r, bool freshJoin)
        {
            var errors = new List<string>();
            try
            {
                string remote = SharedImagesDir(dir);
                Directory.CreateDirectory(remote);
                Directory.CreateDirectory(AppPaths.ImagesDir);
                Dictionary<string, FileInfo> mine = ImageFiles(AppPaths.ImagesDir);
                Dictionary<string, FileInfo> theirs = ImageFiles(remote);
                CheckImageMismatch(mine, theirs, r, freshJoin, errors);
                foreach (KeyValuePair<string, FileInfo> kv in mine)
                {
                    if (Thread.VolatileRead(ref _writersWaiting) > 0) return;
                    if (theirs.ContainsKey(kv.Key)) continue;
                    try
                    {
                        if (CopyIfAbsent(kv.Value.FullName, Path.Combine(remote, kv.Key))) r.ImagesOut++;
                    }
                    catch (Exception ex)
                    {
                        errors.Add(kv.Key + ": " + ex.Message);
                    }
                }
                foreach (KeyValuePair<string, FileInfo> kv in theirs)
                {
                    if (Thread.VolatileRead(ref _writersWaiting) > 0) return;
                    if (mine.ContainsKey(kv.Key)) continue;
                    try
                    {
                        if (CopyIfAbsent(kv.Value.FullName, Path.Combine(AppPaths.ImagesDir, kv.Key))) r.ImagesIn++;
                    }
                    catch (Exception ex)
                    {
                        errors.Add(kv.Key + ": " + ex.Message);
                    }
                }
            }
            catch (Exception ex)
            {
                errors.Add(ex.Message);
            }
            finally
            {
                if (errors.Count > 0) r.AddWarning("pictures: " + string.Join("; ", errors.Take(3)) + (errors.Count > 3 ? "..." : ""));
            }
        }

        /// <summary>Ảnh có ở cả 2 bên cùng tên nhưng khác nội dung (ví dụ Admin chọn ảnh lúc máy chạy độc lập, hoặc bản chương trình cũ đã ghi đè).
        /// Lần đồng bộ thường chỉ so kích thước file (nhanh); lúc nối mới thì so cả nội dung.</summary>
        private static void CheckImageMismatch(Dictionary<string, FileInfo> mine, Dictionary<string, FileInfo> theirs, SyncResult r, bool freshJoin,
                                               List<string> errors)
        {
            var differ = new List<string>();
            foreach (KeyValuePair<string, FileInfo> kv in theirs)
            {
                FileInfo l;
                if (!mine.TryGetValue(kv.Key, out l)) continue;
                bool different = l.Length != kv.Value.Length;
                if (!different && freshJoin)
                {
                    try { different = !NetPath.SameFile(l.FullName, kv.Value.FullName); }
                    catch (Exception) { } // không đọc được: để nguyên
                }
                if (different) differ.Add(kv.Key);
            }
            if (differ.Count == 0) return;

            if (freshJoin)
            {
                string aside = Path.Combine(AppPaths.BackupDir, "images_before_join_" + DateTime.Now.ToString("yyyyMMdd_HHmmss"));
                int moved = 0;
                foreach (string n in differ)
                {
                    try
                    {
                        Directory.CreateDirectory(aside);
                        File.Move(mine[n].FullName, Path.Combine(aside, n));
                        mine.Remove(n); // để vòng nhận ảnh bên dưới chép ảnh của ổ mạng chung về
                        moved++;
                    }
                    catch (Exception ex)
                    {
                        errors.Add(n + ": " + ex.Message);
                    }
                }
                if (moved > 0)
                {
                    r.AddWarning(moved + " picture(s) of this PC differ from the ones with the same name on the shared drive – the shared ones are used; the pictures of this PC were moved to " + aside);
                    Audit.Log("SYNC_IMAGES", moved + " picture(s) different from the shared drive → " + aside);
                }
                return;
            }

            List<string> fresh;
            lock (ImageMismatchWarned)
            {
                fresh = differ.Where(n => ImageMismatchWarned.Add(n)).ToList();
            }
            if (fresh.Count > 0)
            {
                r.AddWarning("picture " + string.Join(", ", fresh.Take(5)) + (fresh.Count > 5 ? "..." : "") +
                             " on this PC differs from the one with the same name on the shared drive – an Admin must select the picture again in Edit procedure (it gets a new name)");
            }
        }

        /// <summary>Kết quả RenameSeedImages: tên cũ → tên mới của các ảnh đã chép sang tên mới, và ảnh không đổi tên được.</summary>
        private sealed class ImageRenames
        {
            public readonly Dictionary<string, string> Map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            public readonly List<string> Failed = new List<string>();

            public static ImageRenames None
            {
                get { return new ImageRenames(); }
            }

            /// <summary>Quy trình đã được chép lên database chung có mã masterId: báo cho Admin, ghi nhật ký, và nhớ thông báo trong database
            /// máy này (PendingRenameKey) – các bước sau của lần đồng bộ này (mở lại database chung, sao lưu lúc nối...) lỗi thì lần đồng bộ
            /// xong sau đó vẫn báo lại (việc đổi tên đã nằm trên database chung, không làm lại). Không bao giờ ném lỗi.</summary>
            public void Report(SyncResult r, string masterId)
            {
                try
                {
                    var notes = new List<string>();
                    if (Failed.Count > 0)
                    {
                        notes.Add("pictures with the same name as on the shared drive could not be renamed (" + string.Join("; ", Failed.Take(3)) +
                                  ") – the procedures of this PC show the pictures of the shared drive; an Admin must select the pictures again in Edit procedure");
                    }
                    string list = null;
                    if (Map.Count > 0)
                    {
                        list = string.Join(", ", Map.Take(5).Select(kv => kv.Key + " → " + kv.Value)) + (Map.Count > 5 ? "..." : "");
                        notes.Add(Map.Count + " picture(s) of this PC had the same name as a DIFFERENT picture on the shared drive – the pictures of this PC were renamed (" + list +
                                  ") when the procedures were copied");
                    }
                    if (notes.Count > 0 && r != null)
                    {
                        string note = string.Join("; ", notes);
                        r.ImageRenameNote = r.ImageRenameNote == null ? note : r.ImageRenameNote + "; " + note;
                        r.AddWarning(note);
                    }
                    if (r != null && r.ImageRenameNote != null && !string.IsNullOrEmpty(masterId))
                    {
                        SetMeta(Db.Local, PendingRenameKey, masterId + "\n" + r.ImageRenameNote);
                    }
                    if (list != null) Audit.Log("SYNC_IMAGES", "Pictures with the same name as on the shared drive renamed when the procedures were copied: " + list);
                }
                catch (Exception)
                {
                    // chỉ là thông báo
                }
            }

            /// <summary>Quy trình KHÔNG được chép lên (máy khác tạo trước, lỗi giữa chừng...): xóa các bản sao ảnh vừa đặt tên mới.</summary>
            public void Discard()
            {
                foreach (string n in Map.Values) TryDelete(Path.Combine(AppPaths.ImagesDir, n));
                Map.Clear();
            }
        }

        /// <summary>Chuẩn bị chép quy trình của máy này lên database chung (tạo mới / nhận file / bảng quy trình còn trống) khi máy này KHÔNG là
        /// bản sao của database chung nào (máy mới cài, đã sửa riêng lúc chạy độc lập): ảnh mà quy trình dùng nhưng trên ổ mạng chung đã có ảnh
        /// KHÁC cùng tên (còn lại từ database chung cũ – các máy khác có thể gửi lại các phiên bản dùng ảnh đó) → chép ảnh của máy sang tên mới
        /// trong thư mục images và sửa tên ảnh trong XML của các dòng sắp chép lên (seed.Procedures, chỉ trong bộ nhớ). Database máy này KHÔNG bị
        /// sửa: chép lên xong thì PullProcedures nhận lại các phiên bản đã đổi tên (khác độ dài); không chép lên được thì bên gọi Discard.
        /// Nhờ vậy cả 2 ảnh cùng có trên ổ mạng, mọi máy hiện đúng ảnh của từng phiên bản; tên cũ thuộc về ảnh của ổ mạng (lúc nối, ảnh tên cũ
        /// của máy chuyển vào backup như máy nối mới).</summary>
        private static ImageRenames RenameSeedImages(string dir, SeedData seed)
        {
            var result = new ImageRenames();
            // bản sao của database chung: ảnh cùng nguồn với ổ mạng
            if (seed.Procedures == null || seed.Procedures.Rows.Count == 0 || seed.CarryRevs) return result;
            string remote = SharedImagesDir(dir);
            if (!Directory.Exists(remote)) return result;
            var docs = new Dictionary<DataRow, XmlDocument>();
            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (DataRow x in seed.Procedures.Rows)
            {
                var doc = new XmlDocument();
                doc.PreserveWhitespace = true; // chỉ đổi đúng tên ảnh, giữ nguyên phần còn lại của XML
                try
                {
                    doc.LoadXml(Text(x["xml"]));
                }
                catch (XmlException)
                {
                    continue;
                }
                docs[x] = doc;
                foreach (XmlElement e in ImageElements(doc)) used.Add(e.InnerText);
            }
            foreach (string name in used)
            {
                // tên lạ (đường dẫn đầy đủ, ký tự không hợp lệ...): không phải ảnh trong thư mục images, không đồng bộ
                if (string.IsNullOrWhiteSpace(name) || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) continue;
                try
                {
                    if (!ImageExtensions.Contains(Path.GetExtension(name).ToLowerInvariant())) continue;
                    string mine = Path.Combine(AppPaths.ImagesDir, name);
                    string theirs = Path.Combine(remote, name);
                    if (!File.Exists(mine) || !File.Exists(theirs)) continue;
                    bool same;
                    try
                    {
                        same = NetPath.SameFile(mine, theirs);
                    }
                    catch (Exception)
                    {
                        same = false; // không đọc được ảnh trên ổ mạng: đổi tên cho chắc (chỉ thêm 1 bản sao)
                    }
                    if (same) continue;
                    string newName = FreeImageName(name, remote);
                    File.Copy(mine, Path.Combine(AppPaths.ImagesDir, newName), false);
                    result.Map[name] = newName;
                }
                catch (Exception ex)
                {
                    result.Failed.Add(name + ": " + ex.Message);
                }
            }
            if (result.Map.Count == 0) return result;
            foreach (KeyValuePair<DataRow, XmlDocument> kv in docs)
            {
                bool any = false;
                foreach (XmlElement e in ImageElements(kv.Value))
                {
                    string to;
                    if (!result.Map.TryGetValue(e.InnerText, out to)) continue;
                    e.InnerText = to;
                    any = true;
                }
                if (any) kv.Key["xml"] = kv.Value.OuterXml; // created_at giữ nguyên
            }
            return result;
        }

        /// <summary>Các phần tử &lt;Image&gt; (ảnh của bước – TestStep.Image – và của module Hướng dẫn) trong XML của 1 quy trình.</summary>
        private static List<XmlElement> ImageElements(XmlDocument doc)
        {
            return doc.GetElementsByTagName("Image").OfType<XmlElement>()
                .Where(e => !e.ChildNodes.OfType<XmlElement>().Any()).ToList();
        }

        /// <summary>Tên mới cho ảnh (tên_yyyyMMdd_HHmmss[_n]), chưa có ở máy này lẫn trên ổ mạng chung (cùng kiểu với Sửa quy trình).</summary>
        private static string FreeImageName(string name, string remote)
        {
            string stem = Path.GetFileNameWithoutExtension(name) + "_" + DateTime.Now.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture);
            string ext = Path.GetExtension(name);
            string file = stem + ext;
            for (int n = 2; File.Exists(Path.Combine(AppPaths.ImagesDir, file)) || File.Exists(Path.Combine(remote, file)); n++)
            {
                file = stem + "_" + n + ext;
            }
            return file;
        }

        /// <summary>Đẩy ngay các ảnh mà quy trình dùng lên thư mục chung (khi Admin lưu quy trình). Lỗi thì bỏ qua – lần đồng bộ sau sẽ đẩy lại.</summary>
        private static void PushImages(string dir, IEnumerable<string> names)
        {
            try
            {
                if (!Directory.Exists(dir)) return; // không bao giờ tự tạo thư mục chung
                string remote = SharedImagesDir(dir);
                foreach (string n in names.Where(x => !string.IsNullOrWhiteSpace(x) && !Path.IsPathRooted(x) &&
                                                      ImageExtensions.Contains(Path.GetExtension(x).ToLowerInvariant())).Distinct(StringComparer.OrdinalIgnoreCase))
                {
                    string src = Path.Combine(AppPaths.ImagesDir, n);
                    if (!File.Exists(src)) continue;
                    Directory.CreateDirectory(remote);
                    CopyIfAbsent(src, Path.Combine(remote, n)); // có rồi thì thôi (không đè ảnh mà quy trình cũ đang dùng)
                }
            }
            catch (Exception)
            {
                // ổ mạng có vấn đề: lần đồng bộ kế tiếp sẽ thử lại
            }
        }
    }
}
