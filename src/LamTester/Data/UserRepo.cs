using System;
using System.Collections.Generic;
using System.Data.SQLite;
using System.Linq;

namespace LamTester.Data
{
    /// <summary>Tài khoản: tạo, đăng nhập, đổi mật khẩu, khóa/mở.
    /// Đọc và đăng nhập luôn dùng database máy này (vẫn đăng nhập được khi mất mạng).
    /// Khi dùng ổ mạng chung: mọi thay đổi ghi lên database chung trước (theo tên đăng nhập), rồi chép về máy này;
    /// các máy khác nhận qua SyncService. Database chung kiểm tra người sửa vẫn là Admin đang hoạt động (SyncService.WriteShared).</summary>
    public static class UserRepo
    {
        /// <summary>Tài khoản Admin có sẵn trên mọi máy (không cần tạo khi sang máy mới). Không khóa / không bỏ quyền Admin được;
        /// đổi mật khẩu được (màn hình Accounts) và nên đổi, vì mật khẩu mặc định dễ đoán.</summary>
        public const string BuiltInAdmin = "1895";
        private const string BuiltInPassword = "1895";
        /// <summary>Salt cố định cho mật khẩu MẶC ĐỊNH: mọi máy có cùng mã băm, nên khi nối máy mới vào ổ mạng chung không bị coi là
        /// "mật khẩu đã đổi" (bắt đăng nhập lại). Đổi mật khẩu thì dùng salt ngẫu nhiên như tài khoản khác.</summary>
        private const string BuiltInSalt = "TEFNMDA3LVRlc3Rlci0wMQ==";

        private static User Map(SQLiteDataReader r)
        {
            var u = new User();
            u.Id = Db.Long(r, "id");
            u.Username = Db.Str(r, "username");
            u.FullName = Db.Str(r, "full_name");
            u.Role = Db.Str(r, "role");
            u.Active = Db.Long(r, "active") != 0;
            u.CreatedAt = Db.Str(r, "created_at");
            u.LastLogin = Db.Str(r, "last_login");
            u.PwdHash = Db.Str(r, "pwd_hash");
            return u;
        }

        public static int Count()
        {
            return Convert.ToInt32(Db.Scalar("SELECT COUNT(*) FROM users"));
        }

        public static List<User> List()
        {
            return Db.Query("SELECT * FROM users ORDER BY role, username", Map);
        }

        public static User Find(string username)
        {
            return Db.Query("SELECT * FROM users WHERE username=@u", Map, "@u", username).FirstOrDefault();
        }

        private static User FindOn(SQLiteConnection c, string username)
        {
            return Db.QueryOn(c, "SELECT * FROM users WHERE username=@u", Map, "@u", username).FirstOrDefault();
        }

        /// <summary>Tên nhân viên để ghi vào log và phiếu ("" = chưa nhập tên). Tra trong chính database chứa lần test đó
        /// (database chung hoặc máy này).</summary>
        public static string FullNameOf(SqliteDb db, string username)
        {
            User u = db.Query("SELECT * FROM users WHERE username=@u", Map, "@u", username).FirstOrDefault();
            return u == null ? "" : u.FullName ?? "";
        }

        private static string UsernameOf(long id)
        {
            object v = Db.Scalar("SELECT username FROM users WHERE id=@id", "@id", id);
            if (v == null || v == DBNull.Value) throw new InvalidOperationException("Account not found (id=" + id + ").");
            return Convert.ToString(v);
        }

        /// <summary>Gọi mỗi lần mở chương trình (Db.Initialize): bảo đảm database máy này luôn có tài khoản Admin có sẵn.
        /// Lần đầu chạy bản chương trình này trên 1 database chạy độc lập: tài khoản 1895 đã có từ trước cũng được đặt về Admin, hoạt động,
        /// mật khẩu mặc định (chỉ 1 lần – sau đó đổi mật khẩu thì giữ nguyên). Máy đã nối ổ mạng chung: tài khoản theo dữ liệu chung,
        /// chỉ thêm khi thiếu (lần đồng bộ sau gửi lên, xem SyncService.PullUsers).</summary>
        internal static void EnsureBuiltInAdmin()
        {
            const string doneKey = "builtin_admin";
            bool mirror = SyncService.RememberedMaster().Length > 0;
            bool done = Db.Scalar("SELECT value FROM meta WHERE key=@k", "@k", doneKey) != null;
            bool exists = Find(BuiltInAdmin) != null;
            if (exists && (done || mirror)) return;
            string hash = PasswordHasher.HashWithSalt(BuiltInPassword, BuiltInSalt);
            Db.Local.InTransaction(c =>
            {
                if (exists)
                {
                    Db.ExecuteOn(c, "UPDATE users SET role=@r, active=1, pwd_hash=@h, pwd_salt=@s WHERE username=@u",
                        "@r", Roles.Admin, "@h", hash, "@s", BuiltInSalt, "@u", BuiltInAdmin);
                }
                else
                {
                    Db.ExecuteOn(c, "INSERT INTO users(username, full_name, role, pwd_hash, pwd_salt, active, created_at) VALUES(@u,'',@r,@h,@s,1,@t)",
                        "@u", BuiltInAdmin, "@r", Roles.Admin, "@h", hash, "@s", BuiltInSalt, "@t", Db.Now());
                }
                Db.ExecuteOn(c, "INSERT OR REPLACE INTO meta(key, value) VALUES(@k,@v)", "@k", doneKey, "@v", Db.Now());
            });
            Audit.Log("USER_BUILTIN", BuiltInAdmin + (exists ? ": reset to Admin with the default password (first run of this version)" : ": created"));
        }

        private static bool IsBuiltIn(string username)
        {
            return Db.UserNameComparer.Equals(username, BuiltInAdmin);
        }

        /// <summary>Admin tạo tài khoản (màn hình Accounts).</summary>
        public static void Create(string username, string fullName, string role, string password)
        {
            username = (username ?? "").Trim();
            Write(InsertNew(username, fullName, role, password), username, "USER_CREATE", username + " (" + role + ")");
        }

        /// <summary>Công nhân tự tạo tài khoản ở màn hình đăng nhập: luôn là Operator, không cần Admin đăng nhập.
        /// Dùng ổ mạng chung: tài khoản ghi thẳng lên database chung (dùng được ở mọi máy). Đang mất mạng: lưu ở máy này, tự gửi lên khi
        /// có mạng lại (chỉ khi máy đã nối với dữ liệu chung; chưa nối bao giờ thì báo lỗi).
        /// Trả về true nếu tài khoản đã có trên database đang dùng chung (hoặc máy chạy độc lập), false nếu còn chờ gửi lên.</summary>
        /// <param name="username">Operation ID (mã số nhân viên).</param>
        /// <param name="fullName">Tên nhân viên, bắt buộc (để biết mã số đó là của ai).</param>
        public static bool Register(string username, string fullName, string password)
        {
            username = (username ?? "").Trim();
            fullName = CheckName(fullName);
            Action<SQLiteConnection> work = InsertNew(username, fullName, Roles.Operator, password);
            bool sent = true;
            if (SyncService.Enabled)
            {
                try
                {
                    SyncService.WriteSharedRegister((c, rev) =>
                    {
                        work(c);
                        Db.ExecuteOn(c, "UPDATE users SET rev=@rev WHERE username=@u", "@rev", rev, "@u", username);
                        Audit.LogOn(c, "USER_REGISTER", username + " - " + fullName + " (" + Roles.Operator + ")");
                    }, SyncService.MirrorUsers);
                }
                catch (SharedUnavailableException)
                {
                    if (SyncService.RememberedMaster().Length == 0) throw;
                    Db.Local.InTransaction(work);
                    sent = false;
                }
            }
            else
            {
                Db.Local.InTransaction(work); // chạy độc lập; lần nối ổ mạng sau vẫn gửi tài khoản Operator này lên (SyncService.PullUsers)
            }
            Audit.Log("USER_REGISTER", username + " - " + fullName + " (" + Roles.Operator + ")" + (sent ? "" : " - saved on this PC, waiting for the shared drive"));
            return sent;
        }

        /// <summary>Tên nhân viên đã bỏ khoảng trắng 2 đầu; ném lỗi nếu để trống.</summary>
        public static string CheckName(string fullName)
        {
            fullName = (fullName ?? "").Trim();
            if (fullName.Length < 2) throw new ArgumentException("Enter the full name.");
            return fullName;
        }

        /// <summary>Kiểm tra + băm mật khẩu, trả về việc thêm tài khoản (chạy trong transaction).</summary>
        private static Action<SQLiteConnection> InsertNew(string username, string fullName, string role, string password)
        {
            if (username.Length < 2) throw new ArgumentException("The Operation ID must have at least 2 characters.");
            if (string.IsNullOrEmpty(password) || password.Length < 4) throw new ArgumentException("The password must have at least 4 characters.");
            string hash, salt;
            PasswordHasher.Hash(password, out hash, out salt);
            string name = (fullName ?? "").Trim();
            string now = Db.Now();
            return c =>
            {
                // SQLite chỉ coi 'Admin' = 'admin' (chữ A–Z); chặn thêm tên chỉ khác hoa/thường ở chữ có dấu ('Đức' / 'đức') cho khỏi nhầm.
                User same = Db.QueryOn(c, "SELECT * FROM users", Map)
                    .FirstOrDefault(x => string.Equals(x.Username, username, StringComparison.OrdinalIgnoreCase));
                if (same != null) throw new ArgumentException("Operation ID '" + same.Username + "' already has an account" + (string.IsNullOrEmpty(same.FullName) ? "." : ": " + same.FullName + "."));
                Db.ExecuteOn(c, "INSERT INTO users(username, full_name, role, pwd_hash, pwd_salt, active, created_at) VALUES(@u,@n,@r,@h,@s,1,@t)",
                    "@u", username, "@n", name, "@r", role, "@h", hash, "@s", salt, "@t", now);
            };
        }

        /// <summary>Trả về User nếu đúng mật khẩu và tài khoản đang hoạt động, ngược lại null.</summary>
        public static User Authenticate(string username, string password)
        {
            var rows = Db.Query("SELECT * FROM users WHERE username=@u", r =>
            {
                var u = Map(r);
                return new { User = u, Hash = Db.Str(r, "pwd_hash"), Salt = Db.Str(r, "pwd_salt") };
            }, "@u", (username ?? "").Trim());
            var row = rows.FirstOrDefault();
            if (row == null || !row.User.Active) return null;
            if (!PasswordHasher.Verify(password, row.Hash, row.Salt)) return null;
            Db.Execute("UPDATE users SET last_login=@t WHERE id=@id", "@t", Db.Now(), "@id", row.User.Id);
            return row.User;
        }

        public static void SetPassword(long id, string password)
        {
            if (string.IsNullOrEmpty(password) || password.Length < 4) throw new ArgumentException("The password must have at least 4 characters.");
            string hash, salt;
            PasswordHasher.Hash(password, out hash, out salt);
            string username = UsernameOf(id);
            Write(c =>
            {
                int n = Db.ExecuteOn(c, "UPDATE users SET pwd_hash=@h, pwd_salt=@s WHERE username=@u", "@h", hash, "@s", salt, "@u", username);
                if (n == 0) throw new InvalidOperationException("Account '" + username + "' not found in the shared database.");
            }, username, "USER_PASSWORD", username);
            // Tự đổi mật khẩu của mình: phiên đăng nhập hiện tại vẫn hợp lệ
            User me = Session.CurrentUser;
            if (me != null && Db.UserNameComparer.Equals(me.Username, username)) me.PwdHash = hash;
        }

        public static void Update(long id, string fullName, string role)
        {
            string username = UsernameOf(id);
            if (IsBuiltIn(username) && role != Roles.Admin) throw new InvalidOperationException("Account " + BuiltInAdmin + " is the built-in Admin: its role cannot be changed.");
            Write(c =>
            {
                User current = FindOn(c, username);
                if (current == null) throw new InvalidOperationException("Account '" + username + "' not found in the shared database.");
                if (current.IsAdmin && current.Active && role != Roles.Admin && CountActiveAdminsOn(c) <= 1)
                    throw new InvalidOperationException("The last Admin account must stay an Admin.");
                Db.ExecuteOn(c, "UPDATE users SET full_name=@n, role=@r WHERE username=@u", "@n", fullName, "@r", role, "@u", username);
            }, username, "USER_UPDATE", username + " -> " + role);
        }

        public static void SetActive(long id, bool active)
        {
            string username = UsernameOf(id);
            if (IsBuiltIn(username) && !active) throw new InvalidOperationException("Account " + BuiltInAdmin + " is the built-in Admin: it cannot be locked.");
            Write(c =>
            {
                User current = FindOn(c, username);
                if (current == null) throw new InvalidOperationException("Account '" + username + "' not found in the shared database.");
                if (!active && current.IsAdmin && current.Active && CountActiveAdminsOn(c) <= 1)
                    throw new InvalidOperationException("The last Admin account cannot be locked.");
                Db.ExecuteOn(c, "UPDATE users SET active=@a WHERE username=@u", "@a", active ? 1 : 0, "@u", username);
            }, username, active ? "USER_ENABLE" : "USER_DISABLE", username);
        }

        private static int CountActiveAdminsOn(SQLiteConnection c)
        {
            return Convert.ToInt32(Db.ScalarOn(c, "SELECT COUNT(*) FROM users WHERE role=@r AND active=1", "@r", Roles.Admin));
        }

        /// <summary>Ghi thay đổi tài khoản: lên database chung (rồi chép về máy này) nếu dùng ổ mạng, ngược lại vào database máy này.</summary>
        /// <param name="username">Tài khoản bị sửa: trên database chung được đóng mốc lần sửa (rev) – xem SyncService.NextRevOn.</param>
        private static void Write(Action<SQLiteConnection> work, string username, string action, string detail)
        {
            if (SyncService.Enabled)
            {
                SyncService.WriteShared((c, rev) =>
                {
                    work(c);
                    Db.ExecuteOn(c, "UPDATE users SET rev=@rev WHERE username=@u", "@rev", rev, "@u", username);
                    Audit.LogOn(c, action, detail);
                }, SyncService.MirrorUsers);
            }
            else
            {
                Db.Local.InTransaction(work);
                // Dữ liệu máy này đã khác dữ liệu chung (nếu trước đây từng nối): lần nối sau phải sao lưu + làm lại từ đầu
                SyncService.ForgetMaster();
            }
            Audit.Log(action, detail);
        }
    }
}
