using System;
using System.Drawing;
using System.IO;

namespace LamTester
{
    /// <summary>Đường dẫn cố định của chương trình. Mặc định C:\Spartronics\LAM.
    /// Có thể đổi khi chạy bằng tham số dòng lệnh: LamTester.exe --base "D:\ThuNghiem"</summary>
    public static class AppPaths
    {
        public const string DefaultBaseDir = @"C:\Spartronics\LAM";
        private static string _baseDir = DefaultBaseDir;

        public static string BaseDir
        {
            get { return _baseDir; }
            set { _baseDir = value; }
        }

        public static string DbFile { get { return Path.Combine(_baseDir, "test_log.db"); } }
        public static string ImagesDir { get { return Path.Combine(_baseDir, "images"); } }
        public static string ReportsDir { get { return Path.Combine(_baseDir, "reports"); } }
        /// <summary>File log của từng lần test, mỗi WO 1 thư mục con: logs\WO0029289\... (xem Reports\TestLog.cs).</summary>
        public static string LogsDir { get { return Path.Combine(_baseDir, "logs"); } }
        public static string BackupDir { get { return Path.Combine(_baseDir, "backup"); } }

        public static void EnsureDirs()
        {
            Directory.CreateDirectory(_baseDir);
            Directory.CreateDirectory(ImagesDir);
            Directory.CreateDirectory(ReportsDir);
            Directory.CreateDirectory(LogsDir);
        }

        /// <summary>Trả về đường dẫn đầy đủ của ảnh minh họa (tên file trong thư mục images hoặc đường dẫn tuyệt đối), null nếu không có.</summary>
        public static string ResolveImage(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return null;
            string p = Path.IsPathRooted(name) ? name : Path.Combine(ImagesDir, name);
            return File.Exists(p) ? p : null;
        }

        /// <summary>Đọc ảnh vào bộ nhớ (không khóa file).</summary>
        public static Image LoadImage(string name)
        {
            string p = ResolveImage(name);
            if (p == null) return null;
            try
            {
                using (var fs = File.OpenRead(p))
                using (var img = Image.FromStream(fs))
                {
                    return new Bitmap(img);
                }
            }
            catch (Exception)
            {
                return null;
            }
        }
    }
}
