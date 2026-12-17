using System;
using System.Collections.Generic;
using System.Data;
using System.Data.SQLite;
using System.Linq;
using LamTester.Model;

namespace LamTester.Data
{
    /// <summary>Thông tin 1 phiên bản quy trình (không kèm nội dung XML).</summary>
    public class ProcedureVersionInfo
    {
        public int Version { get; set; }
        public string CreatedBy { get; set; }
        public string CreatedAt { get; set; }
        public string Note { get; set; }
    }

    /// <summary>Lưu phiên bản mới bị từ chối vì trong lúc Admin sửa đã có người lưu phiên bản mới hơn (thường là Admin ở máy khác).</summary>
    public class ProcedureConflictException : Exception
    {
        public ProcedureConflictException(ProcedureVersionInfo latest)
            : base("A newer version " + latest.Version + " already exists (saved by " + latest.CreatedBy + " at " + latest.CreatedAt + ").")
        {
            Latest = latest;
        }

        public ProcedureVersionInfo Latest { get; private set; }
    }

    /// <summary>Quy trình test lưu dạng XML, mỗi lần lưu là 1 phiên bản mới (không ghi đè bản cũ).
    /// Đọc luôn từ database máy này. Khi dùng ổ mạng chung: lưu phiên bản mới ghi lên database chung trước
    /// (số phiên bản do database chung cấp) rồi chép về máy này; các máy khác nhận qua SyncService.</summary>
    public static class ProcedureRepo
    {
        public static int Count()
        {
            return Convert.ToInt32(Db.Scalar("SELECT COUNT(*) FROM procedures"));
        }

        public static List<string> Names()
        {
            return Db.Query("SELECT DISTINCT name FROM procedures ORDER BY name", r => Db.Str(r, "name"));
        }

        public static TestProcedure GetLatest(string name)
        {
            var rows = Db.Query("SELECT id, version, xml FROM procedures WHERE name=@n ORDER BY version DESC LIMIT 1",
                r => new { Id = Db.Long(r, "id"), Version = (int)Db.Long(r, "version"), Xml = Db.Str(r, "xml") }, "@n", name);
            var row = rows.FirstOrDefault();
            if (row == null) return null;
            TestProcedure p = ProcedureSerializer.FromXml(row.Xml);
            p.Name = name;
            p.Version = row.Version;
            p.DbId = row.Id;
            return p;
        }

        public static TestProcedure GetVersion(string name, int version)
        {
            var rows = Db.Query("SELECT id, xml FROM procedures WHERE name=@n AND version=@v",
                r => new { Id = Db.Long(r, "id"), Xml = Db.Str(r, "xml") }, "@n", name, "@v", version);
            var row = rows.FirstOrDefault();
            if (row == null) return null;
            TestProcedure p = ProcedureSerializer.FromXml(row.Xml);
            p.Name = name;
            p.Version = version;
            p.DbId = row.Id;
            return p;
        }

        /// <summary>Bản mới nhất của các quy trình đang dùng (bỏ quy trình Admin đã đặt "Available for testing" = False).</summary>
        public static List<TestProcedure> LatestActive()
        {
            var list = new List<TestProcedure>();
            foreach (string n in Names())
            {
                TestProcedure p = GetLatest(n);
                if (p != null && p.Active) list.Add(p);
            }
            return list;
        }

        /// <summary>Quy trình đang chọn để test (Session.LastProcedure); chưa chọn mà chỉ có 1 quy trình thì là quy trình đó.
        /// null = công nhân phải chọn board (hoặc không có quy trình nào).</summary>
        public static TestProcedure Selected(List<TestProcedure> active)
        {
            if (Session.LastProcedure != null) return active.FirstOrDefault(p => p.Name == Session.LastProcedure);
            return active.Count == 1 ? active[0] : null;
        }

        /// <summary>Lưu thành phiên bản mới, trả về số phiên bản.
        /// Khi dùng ổ mạng chung mà không kết nối được → ném SharedUnavailableException, không lưu gì.</summary>
        public static int SaveNewVersion(TestProcedure p, string note, string user)
        {
            return SaveNewVersion(p, note, user, -1);
        }

        /// <param name="expectedLatest">Phiên bản mới nhất mà Admin đã biết khi bấm lưu (0 = chưa có quy trình tên này; -1 = không kiểm tra).
        /// Nếu lúc ghi phiên bản mới nhất khác số này (ai đó vừa lưu chen vào) → ProcedureConflictException, không lưu gì.</param>
        public static int SaveNewVersion(TestProcedure p, string note, string user, int expectedLatest)
        {
            if (p == null || string.IsNullOrWhiteSpace(p.Name)) throw new ArgumentException("The procedure must have a name.");
            if (SyncService.Enabled) return SyncService.SaveProcedure(p, note, user, expectedLatest);
            int v = SaveLocalOnly(p, note, user, expectedLatest);
            // Dữ liệu máy này đã khác dữ liệu chung (nếu trước đây từng nối): lần nối sau phải sao lưu + làm lại từ đầu
            SyncService.ForgetMaster();
            return v;
        }

        /// <summary>Người lưu của các phiên bản do chương trình tự tạo.</summary>
        internal const string SystemUser = "system";

        /// <summary>Gọi mỗi lần mở chương trình (Db.Initialize): database trống → tạo quy trình mặc định LAM007.
        /// Bản mới nhất của LAM007 vẫn là bản do chương trình tự tạo (Admin chưa sửa lần nào) mà khác quy trình mặc định của bản chương trình này
        /// → lưu thêm 1 phiên bản mới (bản cũ vẫn giữ). Admin đã sửa, hoặc máy đã nối ổ mạng chung: không đụng tới.</summary>
        internal static void EnsureBuiltInProcedure()
        {
            string name = Seed.Lam007Procedure.Name;
            if (Count() == 0)
            {
                SaveLocalOnly(Seed.Lam007Procedure.Build(), "Built-in procedure: TPI 510-231016-007 rev B, steps 34-148", SystemUser);
                return;
            }
            if (SyncService.RememberedMaster().Length > 0) return;
            ProcedureVersionInfo latest = Db.Query(LatestSql, MapInfo, "@n", name).FirstOrDefault();
            if (latest == null || latest.CreatedBy != SystemUser) return;
            TestProcedure built = Seed.Lam007Procedure.Build();
            if (ProcedureSerializer.ToXml(built) == ProcedureSerializer.ToXml(GetLatest(name))) return;
            SaveLocalOnly(built, "Built-in procedure updated by the program: English, TPI steps 34-148", SystemUser);
        }

        /// <summary>Lưu phiên bản mới chỉ vào database máy này (máy chạy độc lập, hoặc quy trình mặc định lúc tạo database).</summary>
        internal static int SaveLocalOnly(TestProcedure p, string note, string user)
        {
            return SaveLocalOnly(p, note, user, -1);
        }

        private static int SaveLocalOnly(TestProcedure p, string note, string user, int expectedLatest)
        {
            if (p == null || string.IsNullOrWhiteSpace(p.Name)) throw new ArgumentException("The procedure must have a name.");
            string xml = ProcedureSerializer.ToXml(p);
            string now = Db.Now();
            int next = 0;
            long id = 0;
            Db.Local.InTransaction(c =>
            {
                next = InsertNewVersion(c, p.Name, xml, note, user, now, expectedLatest);
                id = c.LastInsertRowId;
            });
            p.Version = next;
            p.DbId = id;
            Audit.Log("PROCEDURE_SAVE", p.Name + " v" + next + (string.IsNullOrEmpty(note) ? "" : ": " + note));
            return next;
        }

        /// <summary>Ghi 1 phiên bản mới (số = lớn nhất + 1) trong transaction đang mở. Trả về số phiên bản.
        /// expectedLatest &gt;= 0 mà phiên bản lớn nhất hiện có khác số đó → ProcedureConflictException (không ghi).</summary>
        internal static int InsertNewVersion(SQLiteConnection c, string name, string xml, string note, string user, string createdAt, int expectedLatest)
        {
            int max = Convert.ToInt32(Db.ScalarOn(c, "SELECT COALESCE(MAX(version),0) FROM procedures WHERE name=@n", "@n", name));
            if (expectedLatest >= 0 && max != expectedLatest)
            {
                ProcedureVersionInfo latest = Db.QueryOn(c, LatestSql, MapInfo, "@n", name).FirstOrDefault();
                if (latest != null) throw new ProcedureConflictException(latest);
            }
            int next = max + 1;
            Db.ExecuteOn(c, "INSERT INTO procedures(name, version, xml, note, created_by, created_at) VALUES(@n,@v,@x,@note,@u,@t)",
                "@n", name, "@v", next, "@x", xml, "@note", note, "@u", user, "@t", createdAt);
            return next;
        }

        private const string LatestSql = "SELECT version, created_by, created_at, note FROM procedures WHERE name=@n ORDER BY version DESC LIMIT 1";

        private static ProcedureVersionInfo MapInfo(SQLiteDataReader r)
        {
            var v = new ProcedureVersionInfo();
            v.Version = (int)Db.Long(r, "version");
            v.CreatedBy = Db.Str(r, "created_by");
            v.CreatedAt = Db.Str(r, "created_at");
            v.Note = Db.Str(r, "note");
            return v;
        }

        /// <summary>Phiên bản mới nhất của quy trình – đọc từ database chung nếu đang dùng ổ mạng (để phát hiện Admin máy khác vừa lưu).
        /// null nếu chưa có quy trình tên này. Ném SharedUnavailableException khi mất kết nối ổ mạng.</summary>
        public static ProcedureVersionInfo LatestInfo(string name)
        {
            if (SyncService.Enabled)
            {
                return SyncService.ReadShared(m => m.Query(LatestSql, MapInfo, "@n", name).FirstOrDefault());
            }
            return Db.Query(LatestSql, MapInfo, "@n", name).FirstOrDefault();
        }

        /// <summary>Số phiên bản lớn nhất của quy trình trong database máy này (0 nếu chưa có).</summary>
        public static int LocalLatestVersion(string name)
        {
            return Convert.ToInt32(Db.Scalar("SELECT COALESCE(MAX(version),0) FROM procedures WHERE name=@n", "@n", name ?? ""));
        }

        public static DataTable Versions(string name)
        {
            return Db.Query("SELECT version AS [Version], created_at AS [Time], created_by AS [Saved by], note AS [Note] " +
                            "FROM procedures WHERE name=@n ORDER BY version DESC", "@n", name);
        }
    }
}
