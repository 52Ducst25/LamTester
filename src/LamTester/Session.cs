using LamTester.Data;
using LamTester.Hardware;

namespace LamTester
{
    /// <summary>Trạng thái dùng chung khi chương trình đang chạy: người đăng nhập, cài đặt, thiết bị.</summary>
    public static class Session
    {
        public static readonly HardwareManager Hardware = new HardwareManager();

        public static User CurrentUser { get; set; }
        public static AppSettings Settings { get; set; }

        /// <summary>Số WO vừa nhập: điền sẵn cho board tiếp theo cùng lô. Đăng xuất thì xóa.</summary>
        public static string LastWorkOrder { get; set; }

        /// <summary>Quy trình (mã board) đang chọn, dùng cho mọi board tới khi bấm "Change board". null = chưa chọn. Đăng xuất thì xóa.</summary>
        public static string LastProcedure { get; set; }

        public static bool IsAdmin
        {
            get { return CurrentUser != null && CurrentUser.IsAdmin; }
        }

        public static string UserName
        {
            get { return CurrentUser == null ? "" : CurrentUser.Username; }
        }
    }
}
