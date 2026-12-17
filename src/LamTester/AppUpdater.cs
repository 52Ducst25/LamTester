using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using LamTester.Data;

namespace LamTester
{
    /// <summary>
    /// Tự cập nhật CHƯƠNG TRÌNH (file exe/dll) từ &lt;thư mục chung&gt;\app – không bắt buộc dùng.
    /// Admin chạy bản chương trình mới ở 1 máy → Cài đặt → "Phát hành chương trình": chép các file lên &lt;thư mục chung&gt;\app\&lt;mã bản&gt;
    /// (mỗi bản 1 thư mục riêng – bản đang dùng không bị ghi đè dở dang) rồi ghi danh sách file + mã SHA-256 của từng file + tên thư mục
    /// vào database chung. Máy khác khi mở chương trình (nếu bật "Tự cập nhật chương trình") so file của mình với danh sách: khác → chép về
    /// thư mục tạm, kiểm tra mã từng file, rồi script sao lưu bản đang dùng, chép bản mới vào thư mục chương trình (lỗi → chép lại bản cũ)
    /// và mở lại. Bản trên máy MỚI HƠN bản đã phát hành và chưa từng được phát hành (Admin vừa build) → hỏi trước, mặc định giữ.
    /// Quay về bản cũ: phát hành lại bản cũ (máy đang chạy bản mới hơn đã từng phát hành thì tự chuyển, không hỏi).
    /// (Quy trình test, tài khoản, cài đặt thì đồng bộ qua database chung – xem SyncService – không cần phát hành.)
    /// Lưu ý an toàn: ai ghi được vào thư mục chung đều có thể sửa database chung và thư mục app – xem HUONG_DAN mục 3.4 về phân quyền.
    /// </summary>
    internal static class AppUpdater
    {
        public const string UpdatedFlag = "--updated";
        private const string MetaManifest = "app_manifest";
        private const string MetaInfo = "app_info";
        private const string MetaDir = "app_dir";
        private const string MetaBuild = "app_build";
        /// <summary>Mã SHA-256 của file exe mọi bản đã từng phát hành (mỗi dòng 1 mã): phân biệt bản Admin vừa build (chưa phát hành)
        /// với bản mới hơn đã phát hành trước đây (Admin đang quay về bản cũ).</summary>
        private const string MetaHistory = "app_history";
        private const int KeepHistory = 50;
        /// <summary>Số bản phát hành giữ lại trên ổ mạng (bản mới nhất + các bản trước, để máy đang tải dở vẫn tải xong).</summary>
        private const int KeepReleases = 3;

        /// <summary>1 bản chương trình đã phát hành.</summary>
        public sealed class Release
        {
            /// <summary>Đường dẫn tương đối → SHA-256 (hex).</summary>
            public Dictionary<string, string> Files;
            /// <summary>Mô tả: phiên bản, ngày build, người/trạm phát hành.</summary>
            public string Info;
            /// <summary>Mã ngắn của bản phát hành (tên thư mục trên ổ mạng, thư mục tạm).</summary>
            public string Id;
            /// <summary>Thư mục chứa các file của bản này trên ổ mạng.</summary>
            public string Dir;
            /// <summary>Ngày giờ build (UTC ticks, = ngày giờ sửa file exe) của bản phát hành. Bản phát hành ở thư mục gốc app (bản chương
            /// trình cũ phát hành): ngày giờ file exe ở đó (hiện trong Info), 0 = thiếu file exe ở đó (không cài được, xem CanInstall).
            /// 0 = không rõ.</summary>
            public long BuildTicks;
            /// <summary>Số file khác với máy này.</summary>
            public int Changed;
            /// <summary>File exe đang chạy trên máy này là của 1 bản đã từng phát hành (không phải bản Admin vừa build).</summary>
            public bool LocalExePublished;
            /// <summary>Bản phát hành ở thư mục gốc app (do bản chương trình cũ phát hành): bản đó không đọc được cách phát hành mới,
            /// nên máy chuyển sang bản đó sẽ không tự cập nhật lại được.</summary>
            public bool Legacy;
        }

        /// <summary>Hỏi "giữ bản trên máy?" trước khi cập nhật:
        /// - bản phát hành là bản chương trình cũ (Legacy): LUÔN hỏi, bất kể ngày build (bản cũ có thể build / chép lại sau bản này) và kể cả khi
        ///   bản trên máy đã từng phát hành – chuyển sang đó là một chiều, không tự cập nhật lại được;
        /// - bản khác: chỉ hỏi khi bản trên máy build SAU bản đã phát hành (hơn 1 phút) và chưa từng được phát hành (Admin vừa build bản mới).
        ///   Bản mới hơn đã từng phát hành = Admin đang quay về bản cũ → không hỏi. Không rõ ngày build (BuildTicks = 0) → không hỏi.</summary>
        internal static bool ShouldAskKeepLocal(Release r, long localBuildTicks)
        {
            if (r == null) return false;
            if (r.Legacy) return true;
            return r.BuildTicks > 0 && !r.LocalExePublished && localBuildTicks > r.BuildTicks + TimeSpan.TicksPerMinute;
        }

        /// <summary>Bản phát hành cài được: bản chương trình cũ (Legacy) mà thư mục gốc app thiếu file exe thì không (Stage chắc chắn lỗi) –
        /// không hỏi, không thử.</summary>
        internal static bool CanInstall(Release r)
        {
            return r != null && !(r.Legacy && r.BuildTicks == 0);
        }

        public static string AppDir(string sharedDir)
        {
            return Path.Combine(NetPath.Clean(sharedDir), "app");
        }

        public static string LogFile
        {
            get { return Path.Combine(Path.GetTempPath(), "LamTester_update.log"); }
        }

        /// <summary>File đánh dấu đang cập nhật (ghi mã tiến trình cmd.exe đang chạy script; script xóa trước khi mở lại chương trình).
        /// Còn file, script còn chạy và file dưới 10 phút → không mở chương trình lần nữa, tránh khóa file trong lúc script đang chép.</summary>
        public static string LockFile
        {
            get { return Path.Combine(Path.GetTempPath(), "LamTester_updating.lock"); }
        }

        /// <summary>Đang có script cập nhật chạy. File đánh dấu sót lại (script bị chặn / không chạy được, máy khởi động lại giữa chừng,
        /// quá 10 phút) thì xóa đi.</summary>
        public static bool UpdateInProgress()
        {
            try
            {
                if (!File.Exists(LockFile)) return false;
                if ((DateTime.UtcNow - File.GetLastWriteTimeUtc(LockFile)).TotalMinutes < 10)
                {
                    int pid;
                    string text = File.ReadAllText(LockFile).Trim();
                    if (!int.TryParse(text, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out pid) ||
                        pid <= 0 || ScriptAlive(pid)) return true;
                }
                File.Delete(LockFile);
            }
            catch (Exception)
            {
            }
            return false;
        }

        /// <summary>Tiến trình pid còn chạy và là cmd.exe (script cập nhật).</summary>
        private static bool ScriptAlive(int pid)
        {
            try
            {
                using (Process p = Process.GetProcessById(pid))
                {
                    return !p.HasExited && string.Equals(p.ProcessName, "cmd", StringComparison.OrdinalIgnoreCase);
                }
            }
            catch (ArgumentException)
            {
                return false; // không còn tiến trình này
            }
            catch (Exception)
            {
                return true; // không đọc được (quyền...): coi như còn chạy, chờ hết 10 phút
            }
        }

        /// <summary>Ngày giờ build của chương trình đang chạy (UTC ticks của file exe).</summary>
        public static long LocalBuildTicks
        {
            get { return File.GetLastWriteTimeUtc(LocalExe).Ticks; }
        }

        private static string LocalExe
        {
            get { return Application.ExecutablePath; }
        }

        private static string LocalDir
        {
            get { return Path.GetDirectoryName(LocalExe); }
        }

        public static string Sha256(string file)
        {
            using (var sha = SHA256.Create())
            using (FileStream fs = File.OpenRead(file))
            {
                return BitConverter.ToString(sha.ComputeHash(fs)).Replace("-", "").ToLowerInvariant();
            }
        }

        private static string Sha256Text(string text)
        {
            using (var sha = SHA256.Create())
            {
                return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(text))).Replace("-", "").ToLowerInvariant();
            }
        }

        /// <summary>Mã bản phát hành (12 ký tự hex) tính từ danh sách file + mã SHA-256 – cũng là tên thư mục của bản đó trên ổ mạng.</summary>
        internal static string ReleaseId(string manifest)
        {
            return Sha256Text(manifest ?? "").Substring(0, 12);
        }

        private static Dictionary<string, string> ParseManifest(string text)
        {
            var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (string line in (text ?? "").Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                int tab = line.IndexOf('\t');
                if (tab > 0) d[line.Substring(0, tab)] = line.Substring(tab + 1).Trim();
            }
            return d;
        }

        private static bool SafeRelative(string rel)
        {
            return !string.IsNullOrEmpty(rel) && !Path.IsPathRooted(rel) && !rel.Split('\\', '/').Contains("..");
        }

        /// <summary>Chương trình đang chạy thẳng từ thư mục app trên ổ mạng (thư mục gốc hoặc thư mục của 1 bản phát hành bất kỳ).
        /// Không bao giờ tự cập nhật trong đó (script sẽ chép bản khác đè lên bản phát hành đang giữ trên ổ mạng).</summary>
        public static bool RunningFromShare(string sharedDir)
        {
            return IsWithinAppDir(LocalDir, sharedDir);
        }

        /// <summary>dir là thư mục app trên ổ mạng chung hoặc nằm trong đó.</summary>
        internal static bool IsWithinAppDir(string dir, string sharedDir)
        {
            string root = NetPath.Clean(NetPath.ToUnc(AppDir(sharedDir)));
            string me = NetPath.Clean(NetPath.ToUnc(dir));
            return NetPath.Same(me, root) || (me + "\\").StartsWith(root + "\\", StringComparison.OrdinalIgnoreCase);
        }

        private static HashSet<string> ParseHistory(string text)
        {
            return new HashSet<string>((text ?? "").Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).Select(s => s.Trim()),
                StringComparer.OrdinalIgnoreCase);
        }

        /// <summary>Bản chương trình Admin đã phát hành, nếu có file khác với chương trình đang chạy.
        /// null nếu: chưa phát hành bản nào, giống hệt, đang chạy thẳng từ thư mục app trên ổ mạng, hoặc ổ mạng không trả lời trong timeoutMs.</summary>
        public static Release FindUpdate(string sharedDir, int timeoutMs)
        {
            if (string.IsNullOrEmpty(NetPath.Clean(sharedDir))) return null;
            if (RunningFromShare(sharedDir)) return null;
            Task<Release> t = Task.Run(() =>
            {
                Dictionary<string, string> meta = SyncService.ReadSharedMeta(MetaManifest, MetaInfo, MetaDir, MetaBuild, MetaHistory);
                Dictionary<string, string> files = ParseManifest(meta[MetaManifest]);
                if (files.Count == 0 || files.Keys.Any(k => !SafeRelative(k))) return null;
                if (!files.ContainsKey(Path.GetFileName(LocalExe))) return null;
                string id = ReleaseId(meta[MetaManifest]);
                string sub = meta[MetaDir];
                if (sub.Length > 0 && (!SafeRelative(sub) || sub.IndexOfAny(new[] { '\\', '/' }) >= 0)) return null;
                // app_dir của bản phát hành KHÁC (bản chương trình cũ phát hành sau đó: chỉ ghi danh sách file, chép vào thư mục gốc app)
                if (sub.Length > 0 && !string.Equals(sub, id, StringComparison.OrdinalIgnoreCase)) sub = "";
                string dir = sub.Length > 0 ? Path.Combine(AppDir(sharedDir), sub) : AppDir(sharedDir);
                long build = 0;
                if (sub.Length > 0)
                {
                    // app_build đi cùng app_dir (bản cũ không ghi)
                    if (!long.TryParse(meta[MetaBuild], System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out build)) build = 0;
                }
                else
                {
                    // bản phát hành ở thư mục gốc app (bản chương trình cũ phát hành): ngày giờ của file exe ở đó (File.Copy giữ nguyên
                    // ngày giờ của bản đã build). Phải kiểm tra File.Exists: file không có thì GetLastWriteTimeUtc trả về năm 1601, khác 0.
                    string rootExe = Path.Combine(dir, Path.GetFileName(LocalExe));
                    build = File.Exists(rootExe) ? File.GetLastWriteTimeUtc(rootExe).Ticks : 0;
                }
                int changed = 0;
                foreach (KeyValuePair<string, string> f in files)
                {
                    string local = Path.Combine(LocalDir, f.Key);
                    if (!File.Exists(local) || !string.Equals(Sha256(local), f.Value, StringComparison.OrdinalIgnoreCase)) changed++;
                }
                if (changed == 0) return null;
                string info = meta[MetaInfo] ?? "";
                if (sub.Length == 0)
                {
                    // bản chương trình cũ: app_info trên database chung có thể là của bản phát hành khác → ghi rõ, kèm ngày giờ file exe
                    info = "old program in the app root folder" +
                           (build > 0 ? ", exe file dated " + new DateTime(build, DateTimeKind.Utc).ToLocalTime().ToString("yyyy-MM-dd HH:mm") : ", exe file missing") +
                           (info.Length > 0 ? " (publish information in the shared database: " + info + ")" : "");
                }
                var r = new Release();
                r.Files = files;
                r.Info = info;
                r.Id = id;
                r.Dir = dir;
                r.BuildTicks = build;
                r.Legacy = sub.Length == 0;
                r.Changed = changed;
                r.LocalExePublished = ParseHistory(meta[MetaHistory]).Contains(Sha256(LocalExe));
                return r;
            });
            try
            {
                if (!t.Wait(timeoutMs)) return null;
                return t.Result;
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>Chép các file của bản phát hành từ ổ mạng về thư mục tạm trên máy này và kiểm tra mã SHA-256 từng file.
        /// Trả về thư mục tạm. Ném lỗi nếu thiếu file hoặc file khác lúc phát hành (đang phát hành dở, bị thay...).</summary>
        public static string Stage(string sharedDir, Release r)
        {
            string stage = Path.Combine(Path.GetTempPath(), "LamTester_update_" + r.Id);
            if (Directory.Exists(stage)) Directory.Delete(stage, true);
            string remote = r.Dir ?? AppDir(sharedDir);
            foreach (KeyValuePair<string, string> f in r.Files)
            {
                if (!SafeRelative(f.Key)) throw new InvalidOperationException("Invalid file name in the published version: " + f.Key);
                string dst = Path.Combine(stage, f.Key);
                Directory.CreateDirectory(Path.GetDirectoryName(dst));
                File.Copy(Path.Combine(remote, f.Key), dst, true);
                if (!string.Equals(Sha256(dst), f.Value, StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidOperationException("File " + f.Key + " on the shared drive is not the published file (publishing not finished, or the file was replaced). Not updated.");
                }
            }
            return stage;
        }

        /// <summary>Đặt 1 tham số dòng lệnh trong dấu "..." theo quy tắc của Windows (dấu \ ở cuối phải nhân đôi).</summary>
        internal static string QuoteArg(string a)
        {
            a = a ?? "";
            int n = 0;
            for (int i = a.Length - 1; i >= 0 && a[i] == '\\'; i--) n++;
            return "\"" + a + new string('\\', n) + "\"";
        }

        /// <summary>Đường dẫn thư mục cho robocopy: bỏ dấu \ cuối (riêng gốc ổ đĩa "D:\" → "D:\.").</summary>
        private static string DirArg(string dir)
        {
            if (dir.EndsWith(":\\")) return dir + ".";
            return dir.TrimEnd('\\');
        }

        /// <summary>Chạy script cập nhật ẩn: chờ chương trình này thoát (tối đa ~10 phút) → robocopy từ thư mục tạm vào thư mục chương trình
        /// (lỗi → chép lại bản đang dùng đã sao lưu ở &lt;thư mục tạm&gt;_bak) → mở lại với --updated. Trước khi chạy: sao lưu các file sắp bị
        /// thay, tạo file đánh dấu đang cập nhật (LockFile). Tham số truyền qua biến môi trường (giữ nguyên tiếng Việt, ký tự % không bị cmd
        /// hiểu nhầm). Gọi xong thì phải thoát chương trình. Trả về false nếu không chạy được script.</summary>
        public static bool LaunchUpdate(string stageDir, IEnumerable<string> files, IEnumerable<string> restartArgs)
        {
            try
            {
                // Sao lưu bản đang dùng (đọc được cả file exe/dll đang chạy) để chép lại nếu cập nhật lỗi giữa chừng
                string bak = stageDir.TrimEnd('\\') + "_bak";
                if (Directory.Exists(bak)) Directory.Delete(bak, true);
                Directory.CreateDirectory(bak);
                foreach (string rel in files)
                {
                    if (!SafeRelative(rel)) continue;
                    string cur = Path.Combine(LocalDir, rel);
                    if (!File.Exists(cur)) continue;
                    string d = Path.Combine(bak, rel);
                    Directory.CreateDirectory(Path.GetDirectoryName(d));
                    File.Copy(cur, d, true);
                }

                string script = Path.Combine(Path.GetTempPath(), "LamTester_update.cmd");
                var sb = new StringBuilder();
                sb.AppendLine("@echo off");
                sb.AppendLine("rem LamTester auto update. Tham so: LAM_UPD_PID, LAM_UPD_SRC, LAM_UPD_BAK, LAM_UPD_DST, LAM_UPD_EXE, LAM_UPD_ARGS, LAM_UPD_LOCK");
                sb.AppendLine("set n=0");
                sb.AppendLine(":wait");
                sb.AppendLine("tasklist /FI \"PID eq %LAM_UPD_PID%\" 2>nul | find \"%LAM_UPD_PID%\" >nul");
                sb.AppendLine("if errorlevel 1 goto copy");
                sb.AppendLine("set /a n+=1");
                sb.AppendLine("if %n% GEQ 600 goto timeout");
                sb.AppendLine("ping -n 2 127.0.0.1 >nul");
                sb.AppendLine("goto wait");
                sb.AppendLine(":timeout");
                sb.AppendLine("echo %date% %time% Timeout waiting for the program to close (PID %LAM_UPD_PID%), not updated. >> \"%TEMP%\\LamTester_update.log\"");
                sb.AppendLine("del \"%LAM_UPD_LOCK%\" 2>nul");
                sb.AppendLine("exit /b 1");
                sb.AppendLine(":copy");
                // /IS /IT: chép cả file trùng ngày giờ / kích thước (mã SHA-256 khác là đủ lý do thay)
                sb.AppendLine("robocopy \"%LAM_UPD_SRC%\" \"%LAM_UPD_DST%\" /E /IS /IT /R:2 /W:1 /NP /LOG+:\"%TEMP%\\LamTester_update.log\"");
                sb.AppendLine("if errorlevel 8 goto rollback");
                sb.AppendLine("rd /s /q \"%LAM_UPD_BAK%\" 2>nul");
                sb.AppendLine("goto start");
                sb.AppendLine(":rollback");
                sb.AppendLine("echo %date% %time% robocopy error (see above) - restoring the old version from %LAM_UPD_BAK% >> \"%TEMP%\\LamTester_update.log\"");
                sb.AppendLine("robocopy \"%LAM_UPD_BAK%\" \"%LAM_UPD_DST%\" /E /IS /IT /R:5 /W:2 /NP /LOG+:\"%TEMP%\\LamTester_update.log\"");
                sb.AppendLine("if errorlevel 8 echo %date% %time% RESTORING THE OLD VERSION FAILED TOO - it is still in %LAM_UPD_BAK% >> \"%TEMP%\\LamTester_update.log\"");
                sb.AppendLine(":start");
                sb.AppendLine("del \"%LAM_UPD_LOCK%\" 2>nul");
                sb.AppendLine("start \"\" \"%LAM_UPD_EXE%\" " + UpdatedFlag + " %LAM_UPD_ARGS%");
                sb.AppendLine("rd /s /q \"%LAM_UPD_SRC%\" 2>nul");
                File.WriteAllText(script, sb.ToString(), Encoding.ASCII);
                File.WriteAllText(LockFile, "0"); // ghi lại bằng mã tiến trình cmd ngay sau khi chạy script (xem UpdateInProgress)

                var psi = new ProcessStartInfo("cmd.exe", "/c \"" + QuoteArg(script) + "\"");
                psi.CreateNoWindow = true;
                psi.UseShellExecute = false;
                psi.WindowStyle = ProcessWindowStyle.Hidden;
                psi.EnvironmentVariables["LAM_UPD_PID"] = Process.GetCurrentProcess().Id.ToString();
                psi.EnvironmentVariables["LAM_UPD_SRC"] = DirArg(stageDir);
                psi.EnvironmentVariables["LAM_UPD_BAK"] = DirArg(bak);
                psi.EnvironmentVariables["LAM_UPD_LOCK"] = LockFile;
                psi.EnvironmentVariables["LAM_UPD_DST"] = DirArg(LocalDir);
                psi.EnvironmentVariables["LAM_UPD_EXE"] = LocalExe;
                psi.EnvironmentVariables["LAM_UPD_ARGS"] = string.Join(" ", restartArgs.Select(QuoteArg));
                Process p = Process.Start(psi);
                // Script đợi chương trình này thoát rồi mới xóa file đánh dấu → ghi mã tiến trình lúc này không bị chen.
                // Script không chạy được (bị chặn, cmd thoát ngay): lần mở sau thấy tiến trình không còn → xóa file đánh dấu, không chờ 10 phút.
                try
                {
                    if (p != null)
                    {
                        File.WriteAllText(LockFile, p.Id.ToString(System.Globalization.CultureInfo.InvariantCulture));
                        p.Dispose();
                    }
                }
                catch (Exception)
                {
                }
                return true;
            }
            catch (Exception ex)
            {
                Audit.Log("APP_UPDATE_FAIL", ex.Message);
                try { if (File.Exists(LockFile)) File.Delete(LockFile); }
                catch (Exception) { }
                return false;
            }
        }

        private static bool Excluded(string relative)
        {
            string r = relative.ToLowerInvariant();
            string[] dirs = { "images\\", "reports\\", "logs\\", "backup\\", "app\\", "out\\" };
            if (dirs.Any(d => r.StartsWith(d))) return true;
            string[] ext = { ".db", ".db-journal", ".tmp", ".log", ".cmd" };
            if (ext.Any(e => r.EndsWith(e))) return true;
            return r.Contains(".vshost.") || r == "termite\\termite.ini"; // ini của từng máy (khi chạy chương trình ngay trong thư mục gốc)
        }

        /// <summary>Phát hành chương trình đang chạy (cả thư mục, trừ dữ liệu) lên &lt;thư mục chung&gt;\app\&lt;mã bản&gt;, rồi ghi danh sách file +
        /// mã SHA-256 + tên thư mục vào database chung (cần quyền Admin trên dữ liệu chung – kiểm tra TRƯỚC khi chép). Bản đang dùng không bị
        /// đụng tới cho tới khi database chung trỏ sang bản mới; máy khác chỉ cập nhật khi file trên ổ mạng khớp đúng danh sách.
        /// Giữ lại KeepReleases bản gần nhất. Trả về số file.</summary>
        public static int Publish(string sharedDir)
        {
            string localDir = LocalDir;
            string appDir = AppDir(sharedDir);
            if (!Directory.Exists(NetPath.Clean(sharedDir))) throw new SharedUnavailableException("Cannot access the shared folder:\n" + sharedDir);
            // Còn quyền Admin trên dữ liệu chung + ghi được database chung: kiểm tra trước, không chép file nào nếu không được
            SyncService.CheckAdminShared();

            List<string> files = Directory.GetFiles(localDir, "*", SearchOption.AllDirectories)
                .Select(f => f.Substring(localDir.Length).TrimStart('\\'))
                .Where(rel => !Excluded(rel))
                .OrderBy(rel => rel, StringComparer.OrdinalIgnoreCase)
                .ToList();
            var manifest = new StringBuilder();
            var hashes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (string rel in files)
            {
                string h = Sha256(Path.Combine(localDir, rel));
                hashes[rel] = h;
                manifest.Append(rel).Append('\t').Append(h).Append('\n');
            }
            string id = ReleaseId(manifest.ToString());
            string target = Path.Combine(appDir, id);
            foreach (string rel in files)
            {
                string dst = Path.Combine(target, rel);
                Directory.CreateDirectory(Path.GetDirectoryName(dst));
                // đã có đúng file (phát hành lại cùng bản) thì thôi – máy khác có thể đang tải từ đây
                if (File.Exists(dst) && string.Equals(Sha256(dst), hashes[rel], StringComparison.OrdinalIgnoreCase)) continue;
                File.Copy(Path.Combine(localDir, rel), dst, true);
                if (!string.Equals(Sha256(dst), hashes[rel], StringComparison.OrdinalIgnoreCase))
                    throw new IOException("Copy to the shared drive failed (the file differs from the original): " + dst);
            }
            Version ver = Assembly.GetExecutingAssembly().GetName().Version;
            string info = "version " + ver + ", build " + File.GetLastWriteTime(LocalExe).ToString("yyyy-MM-dd HH:mm") +
                          ", published by " + Session.UserName + " (station " + Session.Settings.StationName + ") at " + Db.Now();
            // lịch sử mã exe đã phát hành: máy đang chạy 1 bản cũ hơn đã từng phát hành thì cập nhật luôn, không hỏi "giữ bản mới hơn?"
            List<string> history = SyncService.ReadSharedMeta(MetaHistory)[MetaHistory]
                .Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).Select(s => s.Trim()).ToList();
            string exeHash = hashes[Path.GetFileName(LocalExe)];
            history.RemoveAll(h => string.Equals(h, exeHash, StringComparison.OrdinalIgnoreCase));
            history.Add(exeHash);
            var meta = new Dictionary<string, string>();
            meta[MetaManifest] = manifest.ToString();
            meta[MetaInfo] = info;
            meta[MetaDir] = id;
            meta[MetaBuild] = LocalBuildTicks.ToString(System.Globalization.CultureInfo.InvariantCulture);
            meta[MetaHistory] = string.Join("\n", history.Skip(Math.Max(0, history.Count - KeepHistory)));
            SyncService.WriteSharedMeta(meta, "APP_PUBLISH", files.Count + " file – " + info);
            Audit.Log("APP_PUBLISH", target + " (" + files.Count + " file, " + info + ")");
            CleanOldReleases(appDir, id);
            return files.Count;
        }

        /// <summary>Xóa các thư mục bản phát hành cũ, giữ bản hiện tại + (KeepReleases - 1) bản gần nhất. Lỗi (máy khác đang đọc...) thì bỏ qua.</summary>
        private static void CleanOldReleases(string appDir, string currentId)
        {
            try
            {
                List<DirectoryInfo> old = new DirectoryInfo(appDir).GetDirectories()
                    .Where(d => d.Name.Length == 12 && d.Name.All(Uri.IsHexDigit)) // chỉ thư mục bản phát hành (mã 12 ký tự hex)
                    .Where(d => !string.Equals(d.Name, currentId, StringComparison.OrdinalIgnoreCase))
                    .Where(d => !NetPath.Same(NetPath.ToUnc(d.FullName), NetPath.ToUnc(LocalDir))) // bản đang chạy từ ổ mạng
                    .OrderByDescending(d => d.LastWriteTimeUtc)
                    .Skip(KeepReleases - 1)
                    .ToList();
                foreach (DirectoryInfo d in old)
                {
                    try { d.Delete(true); }
                    catch (Exception) { }
                }
            }
            catch (Exception)
            {
            }
        }
    }
}
