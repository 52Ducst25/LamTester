using System;
using System.Collections.Generic;
using System.Data.SQLite;
using LamTester.Seed;

namespace LamTester.Data
{
    /// <summary>Truy cập SQLite của máy này (test_log.db): tạo/nâng cấp bảng, các hàm tiện ích.
    /// Tham số truyền theo cặp tên/giá trị: Db.Execute("... WHERE id=@id", "@id", 5).
    /// Database chung trên ổ mạng dùng cùng lược đồ (xem EnsureSchema) và được quản lý bởi SyncService.</summary>
    public static class Db
    {
        /// <summary>Phiên bản lược đồ hiện tại. Khi thêm bảng/cột: tăng số này và thêm khối nâng cấp trong EnsureSchema().</summary>
        public const int SchemaVersion = 4;

        private static readonly object LocalGate = new object();
        private static SqliteDb _local;

        /// <summary>Database của máy này. Tạo lại khi đổi thư mục gốc (tham số --base, selftest).</summary>
        public static SqliteDb Local
        {
            get
            {
                string file = AppPaths.DbFile;
                lock (LocalGate)
                {
                    if (_local == null || !string.Equals(_local.File, file, StringComparison.OrdinalIgnoreCase))
                    {
                        _local = new SqliteDb(file, 10, false);
                    }
                    return _local;
                }
            }
        }

        public static SQLiteConnection Open()
        {
            return Local.Open();
        }

        public static string Now()
        {
            return DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
        }

        /// <summary>Mã duy nhất (32 ký tự hex) – dùng để nhận ra cùng 1 lần test trên database máy này và database chung.</summary>
        public static string NewUid()
        {
            return Guid.NewGuid().ToString("N");
        }

        public static void Initialize()
        {
            AppPaths.EnsureDirs();
            using (var c = Open())
            {
                EnsureSchema(c);
                // Lần test bị dở do tắt chương trình/mất điện
                ExecuteOn(c, "UPDATE test_runs SET result='INCOMPLETE', finished_at=COALESCE(finished_at, started_at), synced=0 WHERE result='RUNNING'");
                // Bản chương trình cũ ghi "ABORTED" khi dừng test: đổi sang tên mới, gửi lại để database chung cũng đổi theo
                ExecuteOn(c, "UPDATE test_runs SET result='STOPPED', synced=0 WHERE result='ABORTED'");
            }
            UserRepo.EnsureBuiltInAdmin();
            ProcedureRepo.EnsureBuiltInProcedure();
        }

        /// <summary>Tạo bảng / nâng cấp lược đồ. Dùng cho cả database máy này và database chung trên ổ mạng.
        /// Chạy trong 1 transaction ghi (BEGIN IMMEDIATE) và đọc lại user_version bên trong, nên 2 máy cùng nâng cấp 1 lúc vẫn an toàn.</summary>
        public static void EnsureSchema(SQLiteConnection c)
        {
            long ver = Convert.ToInt64(ScalarOn(c, "PRAGMA user_version"));
            if (ver >= SchemaVersion) return;
            using (var tx = c.BeginTransaction(System.Data.IsolationLevel.Serializable))
            {
                ver = Convert.ToInt64(ScalarOn(c, "PRAGMA user_version"));
                if (ver < 1)
                {
                    foreach (string sql in SchemaV1) ExecuteOn(c, sql);
                    ExecuteOn(c, "PRAGMA user_version = 1");
                }
                if (ver < 2)
                {
                    foreach (string sql in SchemaV2) ExecuteOn(c, sql);
                    ExecuteOn(c, "PRAGMA user_version = 2");
                }
                if (ver < 3)
                {
                    foreach (string sql in SchemaV3) ExecuteOn(c, sql);
                    ExecuteOn(c, "PRAGMA user_version = 3");
                }
                if (ver < 4)
                {
                    foreach (string sql in SchemaV4) ExecuteOn(c, sql);
                    ExecuteOn(c, "PRAGMA user_version = 4");
                }
                // Nâng cấp sau này: if (ver < 5) { ExecuteOn(c, "ALTER TABLE ..."); ExecuteOn(c, "PRAGMA user_version = 5"); }
                tx.Commit();
            }
        }

        private static readonly string[] SchemaV1 =
        {
            @"CREATE TABLE IF NOT EXISTS users(
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                username TEXT NOT NULL UNIQUE COLLATE NOCASE,
                full_name TEXT,
                role TEXT NOT NULL,
                pwd_hash TEXT NOT NULL,
                pwd_salt TEXT NOT NULL,
                active INTEGER NOT NULL DEFAULT 1,
                created_at TEXT NOT NULL,
                last_login TEXT)",
            @"CREATE TABLE IF NOT EXISTS procedures(
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                name TEXT NOT NULL,
                version INTEGER NOT NULL,
                xml TEXT NOT NULL,
                note TEXT,
                created_by TEXT,
                created_at TEXT NOT NULL,
                UNIQUE(name, version))",
            @"CREATE TABLE IF NOT EXISTS test_runs(
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                serial TEXT NOT NULL,
                procedure_name TEXT,
                procedure_version INTEGER,
                operator TEXT,
                station TEXT,
                psu_idn TEXT,
                simulated INTEGER NOT NULL DEFAULT 0,
                started_at TEXT NOT NULL,
                finished_at TEXT,
                result TEXT NOT NULL,
                remark TEXT)",
            "CREATE INDEX IF NOT EXISTS ix_runs_serial ON test_runs(serial)",
            "CREATE INDEX IF NOT EXISTS ix_runs_started ON test_runs(started_at)",
            @"CREATE TABLE IF NOT EXISTS step_results(
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                run_id INTEGER NOT NULL REFERENCES test_runs(id),
                step_index INTEGER NOT NULL,
                section TEXT,
                step_no TEXT,
                step_text TEXT,
                attempt INTEGER NOT NULL,
                module TEXT,
                item TEXT,
                expected TEXT,
                measured TEXT,
                unit TEXT,
                result TEXT,
                at TEXT NOT NULL)",
            "CREATE INDEX IF NOT EXISTS ix_steps_run ON step_results(run_id)",
            "CREATE TABLE IF NOT EXISTS settings(key TEXT PRIMARY KEY, value TEXT)",
            @"CREATE TABLE IF NOT EXISTS audit(
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                at TEXT NOT NULL,
                username TEXT,
                action TEXT NOT NULL,
                detail TEXT)"
        };

        /// <summary>V2 – đồng bộ ổ mạng chung: mã duy nhất + cờ đã gửi cho mỗi lần test, tên trạm trong nhật ký, bảng meta.</summary>
        private static readonly string[] SchemaV2 =
        {
            "ALTER TABLE test_runs ADD COLUMN uid TEXT",
            "ALTER TABLE test_runs ADD COLUMN synced INTEGER NOT NULL DEFAULT 0",
            "UPDATE test_runs SET uid = lower(hex(randomblob(16))) WHERE uid IS NULL",
            "CREATE UNIQUE INDEX IF NOT EXISTS ux_runs_uid ON test_runs(uid)",
            "ALTER TABLE audit ADD COLUMN station TEXT",
            "CREATE TABLE IF NOT EXISTS meta(key TEXT PRIMARY KEY, value TEXT)"
        };

        /// <summary>V3 – mốc lần sửa cuối (rev) của tài khoản và cài đặt trên database chung: biết bản nào mới hơn khi database chung
        /// được khôi phục từ bản sao lưu cũ (xem SyncService.NextRevOn). 0 = chưa có mốc.</summary>
        private static readonly string[] SchemaV3 =
        {
            "ALTER TABLE users ADD COLUMN rev INTEGER NOT NULL DEFAULT 0",
            "ALTER TABLE settings ADD COLUMN rev INTEGER NOT NULL DEFAULT 0"
        };

        /// <summary>V4 – số WO của lần test và file log trong thư mục theo WO (xem Reports\TestLog.cs).
        /// work_order: NULL = lần test của bản chương trình cũ (không có file log), "" = không nhập WO.
        /// log_file: đường dẫn trong thư mục logs (chỉ có ý nghĩa trên database của máy test). log_synced: đã chép file log lên ổ mạng chung.</summary>
        private static readonly string[] SchemaV4 =
        {
            "ALTER TABLE test_runs ADD COLUMN work_order TEXT",
            "ALTER TABLE test_runs ADD COLUMN log_file TEXT",
            "ALTER TABLE test_runs ADD COLUMN log_synced INTEGER NOT NULL DEFAULT 0",
            "CREATE INDEX IF NOT EXISTS ix_runs_wo ON test_runs(work_order)"
        };

        // ---------- Hàm tiện ích ----------

        internal static void AddParams(SQLiteCommand cmd, object[] args)
        {
            if (args == null) return;
            for (int i = 0; i + 1 < args.Length; i += 2)
            {
                cmd.Parameters.AddWithValue((string)args[i], args[i + 1] ?? DBNull.Value);
            }
        }

        public static int ExecuteOn(SQLiteConnection c, string sql, params object[] args)
        {
            using (var cmd = new SQLiteCommand(sql, c))
            {
                AddParams(cmd, args);
                return cmd.ExecuteNonQuery();
            }
        }

        public static object ScalarOn(SQLiteConnection c, string sql, params object[] args)
        {
            using (var cmd = new SQLiteCommand(sql, c))
            {
                AddParams(cmd, args);
                return cmd.ExecuteScalar();
            }
        }

        public static List<T> QueryOn<T>(SQLiteConnection c, string sql, Func<SQLiteDataReader, T> map, params object[] args)
        {
            var list = new List<T>();
            using (var cmd = new SQLiteCommand(sql, c))
            {
                AddParams(cmd, args);
                using (var r = cmd.ExecuteReader())
                {
                    while (r.Read()) list.Add(map(r));
                }
            }
            return list;
        }

        public static int Execute(string sql, params object[] args)
        {
            return Local.Execute(sql, args);
        }

        public static object Scalar(string sql, params object[] args)
        {
            return Local.Scalar(sql, args);
        }

        public static long Insert(string sql, params object[] args)
        {
            return Local.Insert(sql, args);
        }

        public static System.Data.DataTable Query(string sql, params object[] args)
        {
            return Local.Query(sql, args);
        }

        public static List<T> Query<T>(string sql, Func<SQLiteDataReader, T> map, params object[] args)
        {
            return Local.Query(sql, map, args);
        }

        public static string Str(SQLiteDataReader r, string col)
        {
            object v = r[col];
            return v == null || v == DBNull.Value ? null : Convert.ToString(v);
        }

        public static long Long(SQLiteDataReader r, string col)
        {
            object v = r[col];
            return v == null || v == DBNull.Value ? 0 : Convert.ToInt64(v);
        }

        /// <summary>So sánh tên đăng nhập giống hệt COLLATE NOCASE của SQLite: chỉ bỏ qua hoa/thường của chữ A–Z
        /// ('Admin' = 'admin', nhưng 'Đức' ≠ 'đức'). Dùng ở mọi chỗ so tên đăng nhập bằng C# để khớp với database.</summary>
        public static readonly StringComparer UserNameComparer = new AsciiNoCaseComparer();

        private sealed class AsciiNoCaseComparer : StringComparer
        {
            private static char Fold(char ch)
            {
                return ch >= 'a' && ch <= 'z' ? (char)(ch - 32) : ch;
            }

            public override int Compare(string x, string y)
            {
                if (ReferenceEquals(x, y)) return 0;
                if (x == null) return -1;
                if (y == null) return 1;
                int n = Math.Min(x.Length, y.Length);
                for (int i = 0; i < n; i++)
                {
                    int d = Fold(x[i]) - Fold(y[i]);
                    if (d != 0) return d;
                }
                return x.Length - y.Length;
            }

            public override bool Equals(string x, string y)
            {
                return Compare(x, y) == 0;
            }

            public override int GetHashCode(string s)
            {
                if (s == null) return 0;
                int h = 17;
                foreach (char ch in s) h = unchecked(h * 31 + Fold(ch));
                return h;
            }
        }
    }
}
