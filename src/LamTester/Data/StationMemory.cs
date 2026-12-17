using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32;

namespace LamTester.Data
{
    /// <summary>
    /// Nhớ cài đặt riêng của máy này (đường dẫn database chung, cổng COM, tên trạm...) ở NGOÀI thư mục C:\Spartronics\LAM:
    /// C:\ProgramData\LamTester\station.txt.
    ///
    /// Sửa code ở nhà rồi chép cả thư mục LAM lên máy công ty thì test_log.db của máy công ty bị thay bằng bản ở nhà (hoặc không còn).
    /// Nhờ file này, lần mở chương trình kế tiếp tự nối lại ĐÚNG database chung đang có trên ổ mạng:
    ///  • không bao giờ tạo database chung mới (chỉ Admin bấm trong Settings mới tạo được – xem SyncService.SyncNow);
    ///  • database mang từ máy khác tới được cất vào thư mục backup, dữ liệu test thử ở nhà không bị gửi lên database công ty.
    ///
    /// Máy chưa từng chọn thư mục chung: dùng đường dẫn ghi trong file shared_folder.txt cạnh LamTester.exe, nhưng chỉ khi đọc được
    /// LAM007_shared.db ở đó. Ở nhà không vào được ổ mạng nên chương trình vẫn chạy độc lập.
    /// </summary>
    public static class StationMemory
    {
        public const string HintFileName = "shared_folder.txt";
        private const string OffKey = "SharedDirOff"; // Admin đã chủ động bỏ thư mục chung: không tự nối theo shared_folder.txt nữa
        private const string PcKey = "station_pc";    // meta trong test_log.db: database này thuộc máy nào
        private const string SharedKey = "SharedDir";

        /// <summary>Chỉ dùng trong bài tự kiểm tra: file nhớ khác ("" = không dùng), file gợi ý khác, giả làm máy khác ("mã|TÊN").</summary>
        internal static string FileOverride, HintOverride, PcOverride;
        private static string _thisPc;

        /// <summary>null = không dùng (chạy với --base để thử nghiệm / đào tạo: không đụng tới database công ty).</summary>
        private static string FilePath
        {
            get
            {
                if (FileOverride != null) return FileOverride.Length == 0 ? null : FileOverride;
                if (!string.Equals(Path.GetFullPath(AppPaths.BaseDir).TrimEnd('\\'), AppPaths.DefaultBaseDir, StringComparison.OrdinalIgnoreCase)) return null;
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "LamTester", "station.txt");
            }
        }

        // ------------------------------------------------------------------ Ghi nhớ

        /// <summary>Ghi lại cài đặt riêng của máy này. Gọi sau mỗi lần lưu cài đặt; lỗi thì bỏ qua (chỉ mất phần tự khôi phục).</summary>
        public static void Remember(AppSettings s)
        {
            Remember(s, false);
        }

        private static void Remember(AppSettings s, bool declined)
        {
            string path = FilePath;
            if (path == null) return;
            try
            {
                Dictionary<string, string> old = Read();
                Dictionary<string, string> now = s.ValuesText(AppSettings.StationLocalKeys());
                bool none = NetPath.Clean(s.SharedDir).Length == 0;
                now[OffKey] = none && (declined || Value(old, OffKey) == "1" || NetPath.Clean(Value(old, SharedKey)).Length > 0) ? "1" : "0";
                string text = "# LAM 007 Tester - settings of this PC. Written by the program.\r\n" +
                              string.Concat(now.OrderBy(x => x.Key, StringComparer.Ordinal).Select(x => x.Key + "=" + OneLine(x.Value) + "\r\n"));
                if (File.Exists(path) && File.ReadAllText(path, Encoding.UTF8) == text) return;
                EnsureFolder(Path.GetDirectoryName(path));
                File.WriteAllText(path, text, new UTF8Encoding(false));
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        private static string OneLine(string s)
        {
            return (s ?? "").Replace("\r", " ").Replace("\n", " ");
        }

        /// <summary>Tạo thư mục mà mọi tài khoản Windows trên máy đều ghi được (mặc định chỉ người tạo file mới sửa được file).</summary>
        private static void EnsureFolder(string dir)
        {
            if (Directory.Exists(dir)) return;
            Directory.CreateDirectory(dir);
            try
            {
                DirectorySecurity acl = Directory.GetAccessControl(dir);
                acl.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null), FileSystemRights.Modify,
                    InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
                Directory.SetAccessControl(dir, acl);
            }
            catch (Exception)
            {
                // không đặt được quyền: tài khoản Windows đang dùng vẫn ghi được
            }
        }

        /// <summary>null = máy này chưa có file nhớ.</summary>
        private static Dictionary<string, string> Read()
        {
            string path = FilePath;
            if (path == null || !File.Exists(path)) return null;
            var d = new Dictionary<string, string>();
            foreach (string line in File.ReadAllLines(path, Encoding.UTF8))
            {
                int i = line.IndexOf('=');
                if (i > 0 && line[0] != '#') d[line.Substring(0, i).Trim()] = line.Substring(i + 1);
            }
            return d.ContainsKey(SharedKey) ? d : null; // ghi dở: coi như chưa có
        }

        private static string Value(Dictionary<string, string> d, string key)
        {
            string v;
            return d != null && d.TryGetValue(key, out v) ? v : "";
        }

        /// <summary>Đường dẫn trong shared_folder.txt cạnh file exe ("" = chưa điền): dòng đầu tiên không trống và không bắt đầu bằng '#'.</summary>
        public static string Hint()
        {
            try
            {
                string f = HintOverride ?? Path.Combine(AppDomain.CurrentDomain.BaseDirectory, HintFileName);
                if (!File.Exists(f)) return "";
                return NetPath.ToUnc(File.ReadAllLines(f, Encoding.UTF8).Select(x => x.Trim()).FirstOrDefault(x => x.Length > 0 && x[0] != '#'));
            }
            catch (IOException) { return ""; }
            catch (UnauthorizedAccessException) { return ""; }
        }

        // ------------------------------------------------------------------ Khôi phục lúc mở chương trình

        /// <summary>Gọi ngay sau Db.Initialize, trước khi nạp Session.Settings. Trả về thông báo cho người dùng (null = không có gì thay đổi).</summary>
        /// <param name="hadDb">test_log.db đã có trước khi mở chương trình.</param>
        /// <param name="hasMaster">Thư mục này đọc được và có LAM007_shared.db không (có giới hạn thời gian).</param>
        /// <param name="ask">Hỏi người dùng có nối database chung vừa tìm thấy không (máy này đã có log test riêng): thư mục, số lần test.</param>
        public static string Restore(bool hadDb, Func<string, bool> hasMaster, Func<string, long, bool> ask)
        {
            if (FilePath == null) return null;
            Dictionary<string, string> mem;
            try { mem = Read(); }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }

            var tested = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
            Func<string, bool> usable = d =>
            {
                bool ok;
                if (d.Length == 0) return false;
                if (!tested.TryGetValue(d, out ok)) tested[d] = ok = hasMaster(d);
                return ok;
            };
            bool off = Value(mem, OffKey) == "1";
            string tag = Convert.ToString(Db.Local.Scalar("SELECT value FROM meta WHERE key=@k", "@k", PcKey)) ?? "";
            // Database không ghi tên máy: của bản chương trình cũ. Máy này đã từng chạy bản mới thì database của nó phải có tên rồi → là bản mang tới
            bool own = !hadDb || (tag.Length == 0 ? mem == null : IsThisPc(tag));
            bool fresh = !hadDb;
            string notice = null, dir = "";
            AppSettings cur = AppSettings.Load();

            if (!own)
            {
                // Đường dẫn máy này đã nhớ thì dùng luôn, kể cả khi đang mất mạng. Đường dẫn khác thì phải đọc được database ở đó.
                if (NetPath.Clean(Value(mem, SharedKey)).Length > 0) dir = NetPath.Clean(Value(mem, SharedKey));
                else if (!off) dir = new[] { mem == null ? NetPath.Clean(cur.SharedDir) : "", Hint() }.FirstOrDefault(usable) ?? "";
                if (dir.Length > 0)
                {
                    string bak = SetAside(tag);
                    Db.Initialize();
                    cur = AppSettings.Load();
                    fresh = true;
                    notice = "The database in " + AppPaths.BaseDir + " came from another PC" + (PcName(tag).Length > 0 ? " (" + PcName(tag) + ")" : "") +
                             ". It is not used and was moved to:\n" + bak + "\n\n";
                }
            }

            AppSettings before = cur.Clone();
            if (mem != null && (fresh || !own)) cur.ApplyText(mem, AppSettings.StationLocalKeys()); // cổng COM, tên trạm... của máy này
            if (dir.Length > 0) cur.SharedDir = dir;
            bool declined = false;
            if (NetPath.Clean(cur.SharedDir).Length == 0 && !off)
            {
                string hint = Hint();
                if (usable(hint))
                {
                    long runs = Convert.ToInt64(Db.Local.Scalar("SELECT COUNT(*) FROM test_runs"));
                    if (runs == 0 || ask(hint, runs)) cur.SharedDir = hint;
                    else declined = true;
                }
            }
            if (!NetPath.Same(before.SharedDir, cur.SharedDir))
            {
                SyncService.ForgetMaster(); // nối mới: lấy dữ liệu chung, không coi dữ liệu đang có là bản sao của database chung
                if (NetPath.Clean(cur.SharedDir).Length > 0)
                    notice = (notice ?? "") + "This PC uses the existing shared database again:\n" + SyncService.MasterFile(cur.SharedDir);
            }
            if (cur.ChangedKeys(before).Count > 0) cur.Save();
            if (tag.Length == 0 || fresh || !own)
                Db.Local.Execute("INSERT OR REPLACE INTO meta(key, value) VALUES(@k,@v)", "@k", PcKey, "@v", ThisPc);
            Remember(cur, declined);
            if (notice != null) Audit.Log("STATION_RESTORE", OneLine(notice));
            return notice;
        }

        /// <summary>Cất database của máy khác vào thư mục backup (không xóa gì).</summary>
        private static string SetAside(string tag)
        {
            string name = new string(PcName(tag).Where(c => char.IsLetterOrDigit(c) || c == '-' || c == '_').ToArray());
            string bak = Path.Combine(AppPaths.BackupDir, "test_log_from_" + (name.Length > 0 ? name : "another_pc") + "_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".db");
            try
            {
                Directory.CreateDirectory(AppPaths.BackupDir);
                File.Move(AppPaths.DbFile, bak);
                if (File.Exists(AppPaths.DbFile + "-journal")) File.Move(AppPaths.DbFile + "-journal", bak + "-journal");
                return bak;
            }
            catch (Exception ex)
            {
                // Không cất được thì dừng lại: dùng tiếp sẽ gửi dữ liệu của máy khác lên database công ty
                throw new IOException("This database came from another PC and could not be moved to " + AppPaths.BackupDir +
                                      ".\nClose every program that uses it, then start again.\n" + ex.Message, ex);
            }
        }

        // ------------------------------------------------------------------ Nhận biết máy

        /// <summary>"mã|TÊN MÁY". Mã lấy từ MachineGuid của Windows (băm, không lưu nguyên), nên đổi tên máy vẫn nhận ra.</summary>
        private static string ThisPc
        {
            get
            {
                if (PcOverride != null) return PcOverride;
                if (_thisPc != null) return _thisPc;
                string id = "";
                try
                {
                    using (RegistryKey root = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, Environment.Is64BitOperatingSystem ? RegistryView.Registry64 : RegistryView.Registry32))
                    using (RegistryKey k = root.OpenSubKey(@"SOFTWARE\Microsoft\Cryptography"))
                    {
                        string guid = k == null ? null : k.GetValue("MachineGuid") as string;
                        if (!string.IsNullOrEmpty(guid))
                        {
                            using (SHA256 sha = SHA256.Create())
                                id = BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes("LamTester|" + guid)), 0, 8).Replace("-", "");
                        }
                    }
                }
                catch (Exception)
                {
                    // không đọc được: chỉ dùng tên máy
                }
                return _thisPc = id + "|" + Environment.MachineName;
            }
        }

        private static string PcName(string tag)
        {
            int i = tag.IndexOf('|');
            return i < 0 ? "" : tag.Substring(i + 1);
        }

        private static bool IsThisPc(string tag)
        {
            string me = ThisPc;
            string a = tag.Split('|')[0], b = me.Split('|')[0];
            return (a.Length > 0 && a == b) || string.Equals(PcName(tag), PcName(me), StringComparison.OrdinalIgnoreCase);
        }
    }
}
