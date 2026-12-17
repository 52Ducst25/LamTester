using System;
using System.Data.SQLite;

namespace LamTester.Data
{
    /// <summary>Nhật ký thao tác: đăng nhập, lưu quy trình, tạo/khóa tài khoản, đồng bộ, lỗi.
    /// Ghi vào database máy này; thao tác của Admin khi dùng ổ mạng chung còn được ghi thêm vào database chung (LogOn).</summary>
    public static class Audit
    {
        private const string Sql = "INSERT INTO audit(at, username, action, detail, station) VALUES(@t,@u,@a,@d,@s)";

        private static string Station
        {
            get
            {
                AppSettings s = Session.Settings;
                return s == null || string.IsNullOrEmpty(s.StationName) ? Environment.MachineName : s.StationName;
            }
        }

        public static void Log(string action, string detail)
        {
            try
            {
                Db.Execute(Sql, "@t", Db.Now(), "@u", Session.UserName, "@a", action, "@d", detail, "@s", Station);
            }
            catch (Exception)
            {
                // Không để lỗi ghi nhật ký làm dừng chương trình
            }
        }

        /// <summary>Ghi nhật ký trong transaction đang mở (dùng cho database chung). Lỗi sẽ hủy cả transaction.</summary>
        internal static void LogOn(SQLiteConnection c, string action, string detail)
        {
            Db.ExecuteOn(c, Sql, "@t", Db.Now(), "@u", Session.UserName, "@a", action, "@d", detail, "@s", Station);
        }
    }
}
