using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;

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

        private const int MaxPicture = 2000;

        /// <summary>Đọc ảnh vào bộ nhớ (không khóa file). Ảnh chụp bằng điện thoại được xoay đúng chiều và thu nhỏ còn tối đa 2000 px
        /// (ảnh 12 megapixel giữ nguyên thì mỗi lần hiện tốn 48 MB). null = không có file hoặc không phải ảnh.</summary>
        public static Image LoadImage(string name)
        {
            string p = ResolveImage(name);
            if (p == null) return null;
            try
            {
                using (var fs = File.OpenRead(p))
                using (var img = Image.FromStream(fs))
                {
                    TurnUpright(img);
                    double k = Math.Min(1.0, (double)MaxPicture / Math.Max(img.Width, img.Height));
                    if (k >= 1.0) return new Bitmap(img);
                    var small = new Bitmap(Math.Max(1, (int)(img.Width * k)), Math.Max(1, (int)(img.Height * k)));
                    using (Graphics g = Graphics.FromImage(small))
                    {
                        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                        g.DrawImage(img, new Rectangle(0, 0, small.Width, small.Height));
                    }
                    return small;
                }
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>Điện thoại lưu ảnh theo chiều cảm biến và ghi chiều đúng vào thẻ EXIF Orientation; Windows Forms không tự xoay.</summary>
        private static void TurnUpright(Image img)
        {
            const int orientation = 0x0112;
            if (!img.PropertyIdList.Contains(orientation)) return;
            byte[] v = img.GetPropertyItem(orientation).Value;
            switch (v == null || v.Length < 2 ? 1 : BitConverter.ToUInt16(v, 0))
            {
                case 2: img.RotateFlip(RotateFlipType.RotateNoneFlipX); break;
                case 3: img.RotateFlip(RotateFlipType.Rotate180FlipNone); break;
                case 4: img.RotateFlip(RotateFlipType.Rotate180FlipX); break;
                case 5: img.RotateFlip(RotateFlipType.Rotate90FlipX); break;
                case 6: img.RotateFlip(RotateFlipType.Rotate90FlipNone); break;
                case 7: img.RotateFlip(RotateFlipType.Rotate270FlipX); break;
                case 8: img.RotateFlip(RotateFlipType.Rotate270FlipNone); break;
            }
        }
    }
}
