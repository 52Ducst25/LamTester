using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;

namespace LamTester.Data
{
    /// <summary>Tiện ích đường dẫn thư mục chung trên ổ mạng.</summary>
    public static class NetPath
    {
        [DllImport("mpr.dll", CharSet = CharSet.Unicode)]
        private static extern int WNetGetConnection(string localName, StringBuilder remoteName, ref int length);

        /// <summary>Chuẩn hóa: bỏ dấu cách, dấu ngoặc kép và dấu \ cuối. Trả về "" nếu trống.</summary>
        public static string Clean(string dir)
        {
            if (dir == null) return "";
            string d = dir.Trim().Trim('"').Trim();
            if (d.Length == 0) return "";
            if (d.Length > 3) d = d.TrimEnd('\\', '/');
            return d;
        }

        public static bool Same(string a, string b)
        {
            return string.Equals(Clean(a), Clean(b), StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>Directory.Exists có giới hạn thời gian (ổ mạng mất kết nối có thể làm Windows treo hàng chục giây).
        /// null = không trả lời trong timeoutMs.</summary>
        public static bool? DirectoryExists(string dir, int timeoutMs)
        {
            return Within(() => Directory.Exists(dir), timeoutMs);
        }

        /// <summary>File.Exists có giới hạn thời gian. null = không trả lời trong timeoutMs.</summary>
        public static bool? FileExists(string file, int timeoutMs)
        {
            return Within(() => File.Exists(file), timeoutMs);
        }

        /// <summary>Hai file có cùng nội dung (so từng byte, đọc theo khối). Thiếu 1 trong 2 file → false. Lỗi đọc → ném ra cho nơi gọi xử lý.</summary>
        public static bool SameFile(string a, string b)
        {
            if (!File.Exists(a) || !File.Exists(b)) return false;
            using (FileStream fa = File.OpenRead(a))
            using (FileStream fb = File.OpenRead(b))
            {
                if (fa.Length != fb.Length) return false;
                var ba = new byte[65536];
                var bb = new byte[65536];
                while (true)
                {
                    int na = ReadBlock(fa, ba);
                    int nb = ReadBlock(fb, bb);
                    if (na != nb) return false;
                    if (na == 0) return true;
                    for (int i = 0; i < na; i++)
                    {
                        if (ba[i] != bb[i]) return false;
                    }
                }
            }
        }

        private static int ReadBlock(Stream s, byte[] buf)
        {
            int total = 0;
            while (total < buf.Length)
            {
                int n = s.Read(buf, total, buf.Length - total);
                if (n == 0) break;
                total += n;
            }
            return total;
        }

        private static bool? Within(Func<bool> check, int timeoutMs)
        {
            Task<bool> t = Task.Run(check);
            try
            {
                if (!t.Wait(timeoutMs)) return null;
                return t.Result;
            }
            catch (AggregateException)
            {
                return false;
            }
        }

        /// <summary>Đổi ổ mạng đã map (Z:\LAM007) sang dạng UNC (\\SERVER\share\LAM007) để không phụ thuộc ký tự ổ
        /// (ổ map có thể không có khi chạy quyền Administrator hoặc khi Windows chưa kịp kết nối lại).
        /// Không phải ổ mạng → trả về nguyên.</summary>
        public static string ToUnc(string path)
        {
            string p = Clean(path);
            if (p.Length < 2 || p[1] != ':') return p;
            try
            {
                var sb = new StringBuilder(512);
                int len = sb.Capacity;
                if (WNetGetConnection(p.Substring(0, 2), sb, ref len) == 0 && sb.Length > 0)
                {
                    string rest = p.Length > 2 ? p.Substring(2).TrimStart('\\') : "";
                    return rest.Length == 0 ? sb.ToString() : Path.Combine(sb.ToString(), rest);
                }
            }
            catch (Exception)
            {
                // không đổi được: giữ nguyên
            }
            return p;
        }
    }
}
