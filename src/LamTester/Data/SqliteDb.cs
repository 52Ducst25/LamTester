using System;
using System.Collections.Generic;
using System.Data;
using System.Data.SQLite;
using System.Threading;

namespace LamTester.Data
{
    /// <summary>Lỗi khi sao lưu: không ghi được file sao lưu (đích), hoặc database nguồn bị ghi liên tục nên chưa chép được.
    /// Không phải SQLiteException / IOException để nơi gọi không gán nhầm thành lỗi của database chung / ổ mạng.</summary>
    public sealed class BackupException : Exception
    {
        public BackupException(string message, Exception inner) : base(message, inner)
        {
        }
    }

    /// <summary>
    /// Một file database SQLite: database của máy này (test_log.db) hoặc database chung trên ổ mạng (LAM007_shared.db).
    /// Mỗi lệnh mở kết nối rồi đóng ngay nên không giữ khóa file lâu – điều này quan trọng khi file nằm trên ổ mạng.
    /// Tham số truyền theo cặp tên/giá trị: db.Execute("... WHERE id=@id", "@id", 5)
    /// Lỗi SQLite ném ra từ đây được gắn tên file (xem FileOf) để báo đúng database nào bị lỗi.
    /// </summary>
    public sealed class SqliteDb
    {
        private const string FileKey = "LamTester.DbFile";

        private readonly string _file;
        private readonly string _connectionString;

        /// <param name="file">Đường dẫn file: ổ đĩa thường, ổ mạng đã map (Z:\...) hoặc UNC (\\MAY\thu_muc\...).</param>
        /// <param name="timeoutSeconds">Thời gian chờ tối đa khi file đang bị máy/luồng khác khóa (tự thử lại trong thời gian này).</param>
        /// <param name="durable">true: ghi đồng bộ đầy đủ (Synchronous=Full) – dùng cho database chung trên ổ mạng.</param>
        public SqliteDb(string file, int timeoutSeconds, bool durable) : this(file, timeoutSeconds, durable, false)
        {
        }

        /// <param name="failIfMissing">true: file chưa có thì báo lỗi (SQLITE_CANTOPEN), không tự tạo file mới.</param>
        public SqliteDb(string file, int timeoutSeconds, bool durable, bool failIfMissing)
        {
            _file = file;
            var b = new SQLiteConnectionStringBuilder();
            b.DataSource = ForConnectionString(file);
            b.Version = 3;
            b.ForeignKeys = true;
            b.DefaultTimeout = timeoutSeconds;
            // DefaultTimeout của System.Data.SQLite 1.0.119 KHÔNG làm SQLite chờ khi file đang bị khóa (chỉ thử lại vài lần,
            // bỏ cuộc sau ~0,4–3 giây). BusyTimeout = sqlite3_busy_timeout: chờ thật, kể cả lúc mở/đọc lược đồ, BEGIN và COMMIT.
            b.BusyTimeout = timeoutSeconds * 1000;
            b.Pooling = false;
            b.FailIfMissing = failIfMissing;
            if (durable) b.SyncMode = SynchronizationModes.Full;
            _connectionString = b.ToString();
        }

        public string File
        {
            get { return _file; }
        }

        /// <summary>System.Data.SQLite (bản 1.0.119) báo "unable to open database file" với đường dẫn UNC \\MAY\thu_muc\x.db;
        /// phải nhân đôi dấu \\ ở đầu (\\\\MAY\thu_muc\x.db) thì mới mở được. Đã thử thực tế trên máy phát triển.</summary>
        internal static string ForConnectionString(string file)
        {
            if (file != null && file.StartsWith(@"\\") && !file.StartsWith(@"\\\\") &&
                !file.StartsWith(@"\\?\") && !file.StartsWith(@"\\.\"))
            {
                return @"\\" + file;
            }
            return file;
        }

        /// <summary>File database đã gây ra lỗi SQLite này (null nếu không rõ).</summary>
        public static string FileOf(Exception ex)
        {
            return ex == null ? null : ex.Data[FileKey] as string;
        }

        private void Tag(Exception ex)
        {
            try
            {
                if (ex.Data[FileKey] == null) ex.Data[FileKey] = _file;
            }
            catch (Exception)
            {
                // Data chỉ đọc: bỏ qua
            }
        }

        public SQLiteConnection Open()
        {
            var c = new SQLiteConnection(_connectionString);
            try
            {
                c.Open();
            }
            catch (SQLiteException ex)
            {
                c.Dispose();
                Tag(ex);
                throw;
            }
            return c;
        }

        public int Execute(string sql, params object[] args)
        {
            try
            {
                using (var c = Open())
                {
                    return Db.ExecuteOn(c, sql, args);
                }
            }
            catch (SQLiteException ex)
            {
                Tag(ex);
                throw;
            }
        }

        public object Scalar(string sql, params object[] args)
        {
            try
            {
                using (var c = Open())
                {
                    return Db.ScalarOn(c, sql, args);
                }
            }
            catch (SQLiteException ex)
            {
                Tag(ex);
                throw;
            }
        }

        public long Insert(string sql, params object[] args)
        {
            try
            {
                using (var c = Open())
                {
                    Db.ExecuteOn(c, sql, args);
                    return c.LastInsertRowId;
                }
            }
            catch (SQLiteException ex)
            {
                Tag(ex);
                throw;
            }
        }

        public DataTable Query(string sql, params object[] args)
        {
            try
            {
                using (var c = Open())
                using (var cmd = new SQLiteCommand(sql, c))
                using (var da = new SQLiteDataAdapter(cmd))
                {
                    Db.AddParams(cmd, args);
                    var dt = new DataTable();
                    da.Fill(dt);
                    return dt;
                }
            }
            catch (SQLiteException ex)
            {
                Tag(ex);
                throw;
            }
        }

        public List<T> Query<T>(string sql, Func<SQLiteDataReader, T> map, params object[] args)
        {
            try
            {
                using (var c = Open())
                {
                    return Db.QueryOn(c, sql, map, args);
                }
            }
            catch (SQLiteException ex)
            {
                Tag(ex);
                throw;
            }
        }

        /// <summary>Database nhỏ hơn số trang này (~40 MB với trang 4 KB) mà bị ghi chen liên tục thì chép 1 lần cho xong
        /// (giữ khóa đọc vài giây). Lớn hơn: thử chép từng phần lại vài lần, không giữ khóa lâu làm các trạm khác phải chờ.</summary>
        private const int SingleStepMaxPages = 10000;

        /// <summary>Sao lưu toàn bộ database ra file khác (API backup của SQLite: bản sao nhất quán kể cả khi đang có máy khác ghi).
        /// Chép từng phần (1000 trang mỗi lần, nghỉ ngắn giữa các lần) để không giữ khóa đọc lâu – máy/luồng khác vẫn ghi được trong lúc chép.
        /// Bị ghi chen nhiều lần (SQLite phải chép lại từ đầu): database nhỏ → chép 1 lần cho xong; database lớn → nghỉ rồi thử lại,
        /// vẫn không được thì báo lỗi (BackupException). Lỗi của file đích (ổ đầy, không có quyền, file đích không phải SQLite...) cũng
        /// báo bằng BackupException – không bị hiểu nhầm là database nguồn bị lỗi.</summary>
        public void BackupTo(string destFile)
        {
            var b = new SQLiteConnectionStringBuilder();
            b.DataSource = ForConnectionString(destFile);
            b.Version = 3;
            b.Pooling = false;
            try
            {
                using (var src = Open())
                {
                    Db.ScalarOn(src, "PRAGMA schema_version"); // lỗi của database nguồn hiện ra ở đây (gắn tên file nguồn ở catch dưới)
                    var dst = new SQLiteConnection(b.ToString());
                    try
                    {
                        try
                        {
                            dst.Open();
                            Db.ScalarOn(dst, "PRAGMA schema_version"); // file đích có sẵn nhưng không phải SQLite → báo ngay
                        }
                        catch (SQLiteException ex)
                        {
                            throw new BackupException("Cannot write the backup file " + destFile + ":\n" + ex.Message, ex);
                        }
                        for (int attempt = 1; ; attempt++)
                        {
                            int restarts = 0;
                            int lastRemaining = int.MaxValue;
                            int totalPages = 0;
                            try
                            {
                                src.BackupDatabase(dst, "main", "main", 1000, (source, sourceName, destination, destinationName, pages, remaining, total, retry) =>
                                {
                                    totalPages = total;
                                    if (remaining > lastRemaining) restarts++;
                                    lastRemaining = remaining;
                                    if (restarts > 3) return false;
                                    Thread.Sleep(20);
                                    return true;
                                }, 100);
                                if (restarts <= 3) return;
                                if (totalPages <= SingleStepMaxPages)
                                {
                                    src.BackupDatabase(dst, "main", "main", -1, null, 100);
                                    return;
                                }
                            }
                            catch (SQLiteException ex)
                            {
                                if (IsDestinationError(ex)) throw new BackupException("Cannot write the backup file " + destFile + ":\n" + ex.Message, ex);
                                throw;
                            }
                            if (attempt >= 3)
                            {
                                throw new BackupException("The database is being written all the time and could not be backed up – try again when fewer stations are testing.\n(" + _file + ")", null);
                            }
                            Thread.Sleep(2000 * attempt);
                        }
                    }
                    finally
                    {
                        dst.Dispose();
                    }
                }
            }
            catch (SQLiteException ex)
            {
                Tag(ex);
                throw;
            }
        }

        /// <summary>Mã lỗi chỉ có thể do file đích (ổ đầy, chỉ đọc, không mở được).</summary>
        private static bool IsDestinationError(SQLiteException ex)
        {
            int code = (int)ex.ResultCode & 0xFF;
            return code == 13 /* FULL */ || code == 8 /* READONLY */ || code == 14 /* CANTOPEN */;
        }

        /// <summary>Chạy nhiều lệnh trong 1 transaction (BEGIN IMMEDIATE: giữ quyền ghi ngay từ đầu, tránh 2 máy cùng ghi bị kẹt).
        /// Lỗi ở giữa → không ghi gì cả.</summary>
        public void InTransaction(Action<SQLiteConnection> work)
        {
            try
            {
                using (var c = Open())
                using (var tx = c.BeginTransaction(IsolationLevel.Serializable))
                {
                    work(c);
                    tx.Commit();
                }
            }
            catch (SQLiteException ex)
            {
                Tag(ex);
                throw;
            }
        }
    }
}
