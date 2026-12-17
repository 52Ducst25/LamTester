using System.ComponentModel;

namespace LamTester.Data
{
    public static class Roles
    {
        public const string Admin = "Admin";
        public const string Operator = "Operator";
    }

    public class User
    {
        public long Id { get; set; }
        public string Username { get; set; }
        public string FullName { get; set; }
        public string Role { get; set; }
        public bool Active { get; set; }
        public string CreatedAt { get; set; }
        public string LastLogin { get; set; }

        /// <summary>Mã băm mật khẩu lúc đọc tài khoản (không hiện ra màn hình). Dùng để biết mật khẩu đã bị đổi ở máy khác
        /// (phiên đăng nhập cũ hết hiệu lực) và để database chung kiểm tra quyền Admin khi ghi.</summary>
        [Browsable(false)]
        public string PwdHash { get; set; }

        public bool IsAdmin
        {
            get { return Role == Roles.Admin; }
        }

        public string DisplayName
        {
            get { return string.IsNullOrEmpty(FullName) ? Username : FullName + " (" + Username + ")"; }
        }
    }
}
