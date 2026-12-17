using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Ports;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using LamTester.Data;

namespace LamTester.Hardware
{
    /// <summary>
    /// Gửi lệnh tới UUT bằng chương trình Termite thật (CompuPhase). Chương trình này KHÔNG giữ cổng COM của UUT:
    /// mở Termite trên màn hình, nhập lệnh vào ô nhập, bấm Enter rồi đọc phản hồi.
    ///
    /// Đọc phản hồi từ file log của Termite (plug-in "Log File" của CompuPhase, ghi nguyên từng byte nhận được vào WorkDir\termite.log).
    /// Log không có dữ liệu (thiếu plug-in, hoặc là Termite người dùng tự mở) thì đọc chữ trong cửa sổ Termite.
    /// Termite bật "Local echo" nên lệnh gửi đi cũng nằm trong log, ngay trước phản hồi: WithoutEcho bỏ đi phần đó.
    ///
    /// Đang có sẵn 1 cửa sổ Termite nối đúng cổng thì dùng luôn cửa sổ đó (không đóng của người dùng).
    /// Không có thì mở bản Termite đi kèm, chạy từ &lt;thư mục gốc&gt;\termite với file Termite.ini riêng.
    /// </summary>
    public sealed class TermiteLink : IDisposable
    {
        // Cửa sổ chính của Termite và mã các ô trong đó
        public const string WindowClass = "TermiteMain";
        public const int IdSend = 1;       // nút Enter
        public const int IdStatus = 100;   // ô trạng thái: "COM8 19200 bps, 8N1, no handshake" khi đã nối
        public const int IdInput = 101;    // ô nhập lệnh
        public const int IdOutput = 102;   // ô chữ đã gửi / đã nhận
        public const int IdClear = 103;    // nút xóa ô nhận

        private const string ExeName = "Termite.exe";
        private const string IniName = "Termite.ini";
        private const string FilterName = "Log_File.flt";
        private const string FilterKey = "Log File"; // tên plug-in trong mục [Filters] của Termite.ini: Termite đổi dấu "_" thành khoảng trắng, bỏ đuôi .flt
        private const long MaxLogBytes = 1000000;    // file log của Termite lớn hơn mức này thì ghi lại từ đầu

        private readonly SemaphoreSlim _lock = new SemaphoreSlim(1, 1);
        private bool _used;         // đã dùng Termite từ lần nhả gần nhất
        private IntPtr _own;        // cửa sổ do chương trình mở
        private IntPtr _placed;     // cửa sổ đã được đặt vào vị trí (người dùng kéo đi chỗ khác thì giữ nguyên)
        private IntPtr _shown;      // cửa sổ đang để nổi trên cùng
        private Rectangle _area;
        private IntPtr _owner;

        public TermiteLink(string portName, int baud, LineEnding ending)
        {
            PortName = (portName ?? "").Trim();
            Baud = baud;
            Ending = ending;
        }

        public string PortName { get; private set; }
        public int Baud { get; private set; }
        public LineEnding Ending { get; private set; }

        /// <summary>Phản hồi gần nhất được đọc từ đâu: file log hay cửa sổ Termite (để kiểm tra khi lắp đặt máy).</summary>
        public string LastSource { get; private set; }

        /// <summary>Thư mục chạy Termite của chương trình (ghi được, riêng từng máy).</summary>
        public static string WorkDir
        {
            get { return Path.Combine(AppPaths.BaseDir, "termite"); }
        }

        /// <summary>File log do plug-in "Log File" của Termite ghi. AppUpdater không phát hành file .log.</summary>
        public static string LogFile
        {
            get { return Path.GetFullPath(Path.Combine(WorkDir, "termite.log")); }
        }

        /// <summary>Mở Termite. Bài tự kiểm tra thay bằng 1 cửa sổ giả, để không bao giờ mở Termite thật.</summary>
        internal static Action<string> Launch = StartProcess;

        private static void StartProcess(string exe)
        {
            var i = new ProcessStartInfo(exe);
            i.WorkingDirectory = Path.GetDirectoryName(exe);
            i.UseShellExecute = false;
            using (Process.Start(i)) { }
        }

        // ---------------------------------------------------------------- Dùng từ các màn hình

        /// <summary>Kiểm tra trước khi test: có Termite, và cổng COM mở được (hoặc đang được mở bằng Termite).</summary>
        public static bool CheckReady(string portName, int baud, out string text)
        {
            if (SourceExe() == null)
            {
                text = "Termite.exe not found in " + Path.GetDirectoryName(BundledExe) + ". Copy the complete program folder again.";
                return false;
            }
            foreach (IntPtr w in Windows())
            {
                string port;
                int b;
                if (!ParseStatus(ItemText(w, IdStatus), out port, out b) || !SamePort(port, portName)) continue;
                if (b != baud)
                {
                    text = WrongBaud(portName, b, baud);
                    return false;
                }
                text = portName + "  " + baud + " 8N1 (already open in Termite)";
                return true;
            }
            if (!TestOpen(portName, baud, out text)) return false;
            text = portName + "  " + baud + " 8N1 (commands are sent with Termite)";
            return true;
        }

        /// <summary>Vùng màn hình để đặt Termite (góc dưới bên phải của vùng này) và cửa sổ nhận lại con trỏ sau khi Termite mở.</summary>
        public void Place(Rectangle area, IntPtr owner)
        {
            _area = area;
            _owner = owner;
        }

        /// <summary>
        /// Nhập lệnh vào Termite, bấm Enter và đọc phản hồi.
        /// Dừng đọc khi: gặp endMarker (nếu có), hoặc hết timeoutMs, hoặc (nếu không có endMarker) đã nhận dữ liệu rồi im lặng 400 ms.
        /// </summary>
        public Task<string> SendAsync(string command, string endMarker, int timeoutMs, CancellationToken ct)
        {
            return Locked(() => SendCore(command, endMarker, timeoutMs, ct), ct);
        }

        /// <summary>Đọc phản hồi đang hiện trong Termite (khi người test tự gõ lệnh trong Termite).</summary>
        public Task<string> ReadAsync(string command, CancellationToken ct)
        {
            return Locked(() =>
            {
                IntPtr w = Connected();
                if (w == IntPtr.Zero) throw new InvalidOperationException("Termite is not open on " + PortName);
                return AfterLastCommand(ItemText(w, IdOutput), command);
            }, ct);
        }

        /// <summary>Hạ Termite xuống để không che hộp thoại của chương trình (lần gửi lệnh sau tự nổi lên lại).</summary>
        public void Lower()
        {
            IntPtr w = _shown;
            _shown = IntPtr.Zero;
            if (w != IntPtr.Zero && IsWindow(w))
                SetWindowPos(w, HWND_NOTOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_ASYNCWINDOWPOS);
        }

        /// <summary>Rời bước gửi lệnh: đóng Termite do chương trình mở (nhả cổng COM). Termite của người dùng chỉ bị hạ xuống, không đóng.</summary>
        public void Release()
        {
            Lower();
            if (!_used) return;
            Task t = Task.Run(() => ReleaseNow(Timeout.Infinite));
        }

        public void Dispose()
        {
            Lower();
            ReleaseNow(3000);
        }

        private void ReleaseNow(int waitMs)
        {
            if (!_lock.Wait(waitMs)) return;
            try
            {
                if (_used) CloseOwn();
                _used = false;
            }
            catch (Exception) { }
            finally { _lock.Release(); }
        }

        private async Task<string> Locked(Func<string> work, CancellationToken ct)
        {
            await _lock.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                return await Task.Run(work).ConfigureAwait(false);
            }
            finally
            {
                _lock.Release();
            }
        }

        // ---------------------------------------------------------------- Gửi lệnh

        private string SendCore(string command, string endMarker, int timeoutMs, CancellationToken ct)
        {
            command = (command ?? "").Trim();
            _used = true;
            IntPtr w = EnsureWindow(ct);
            ShowOnTop(w);
            ThrowIfBlocked(w);

            // Xóa ô nhận trước: phản hồi cũ không bao giờ bị đọc nhầm thành phản hồi mới
            Click(w, IdClear);
            if (!WaitFor(() => ItemText(w, IdOutput).Length == 0, 2000, ct))
                throw new InvalidOperationException("Termite does not react (the received text cannot be cleared).");

            SetItemText(w, IdInput, command);
            Pause(300, ct); // để người test thấy lệnh được nhập
            if (ItemText(w, IdInput) != command)
                throw new InvalidOperationException("The command could not be typed into Termite. Do not type in Termite at the same time, then press Send again.");
            string log = w == _own || IsOwnExe(w) ? LogFile : null;
            long from = LogLength(log); // chỉ đọc phần log được ghi thêm từ lúc này
            Click(w, IdSend);

            var sw = Stopwatch.StartNew();
            bool hasMarker = !string.IsNullOrEmpty(endMarker);
            string reply = "";
            long lastChange = 0;
            while (true)
            {
                ct.ThrowIfCancellationRequested();
                if (!IsWindow(w)) throw new InvalidOperationException("Termite was closed before the reply was received.");
                string now = Reply(w, log, from, command);
                if (now != reply)
                {
                    reply = now;
                    lastChange = sw.ElapsedMilliseconds;
                }
                if (hasMarker && reply.IndexOf(endMarker, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    Pause(80, ct);
                    return Reply(w, log, from, command);
                }
                if (!hasMarker && reply.Trim().Length > 0 && sw.ElapsedMilliseconds - lastChange > 400) return reply;
                if (sw.ElapsedMilliseconds > timeoutMs) break;
                Pause(40, ct);
            }

            if (reply.Trim().Length == 0)
            {
                // Không có phản hồi: phân biệt "Termite không gửi được" với "board không trả lời"
                ThrowIfBlocked(w);
                if (ItemText(w, IdInput) == command) throw new InvalidOperationException("Termite did not send the command.");
                if (!IsConnected(w)) throw new InvalidOperationException("Termite lost " + PortName + " (status: " + ItemText(w, IdStatus) + "). Check the RS232-USB cable.");
            }
            return reply;
        }

        /// <summary>Phản hồi nhận được tới lúc này, không gồm lệnh vừa gửi.</summary>
        private string Reply(IntPtr w, string log, long from, string command)
        {
            // Đọc cửa sổ trước, log sau: Termite đưa dữ liệu qua plug-in trước khi hiện lên, nên cửa sổ đã có chữ thì log (nếu hoạt động) cũng đã có
            string shown = ItemText(w, IdOutput);
            string logged = ReadLog(log, from);
            LastSource = logged.Length > 0 ? "Termite log file" : "Termite window";
            return WithoutEcho(logged.Length > 0 ? logged : shown, command);
        }

        private static long LogLength(string log)
        {
            try { return log != null && File.Exists(log) ? new FileInfo(log).Length : 0; }
            catch (IOException) { return 0; }
        }

        /// <summary>Phần log của Termite từ vị trí from. Không có / không đọc được = "".</summary>
        private static string ReadLog(string log, long from)
        {
            if (log == null) return "";
            try
            {
                // Termite đang giữ file để ghi: phải mở với quyền chia sẻ ghi
                using (var f = new FileStream(log, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    if (f.Length <= from) return "";
                    f.Position = from;
                    var m = new MemoryStream();
                    f.CopyTo(m);
                    return Printable(Encoding.Default.GetString(m.ToArray()));
                }
            }
            catch (IOException) { return ""; }
            catch (UnauthorizedAccessException) { return ""; }
        }

        /// <summary>Dữ liệu thô → chữ giống như Termite hiện: xuống dòng thống nhất \r\n, ký tự điều khiển thành [mã hex].</summary>
        internal static string Printable(string raw)
        {
            string s = Regex.Replace(raw, "\r\n|\r|\n", "\r\n");
            return Regex.Replace(s, @"[\x00-\x08\x0B\x0C\x0E-\x1F\x7F]", x => "[" + ((int)x.Value[0]).ToString("X2") + "]");
        }

        /// <summary>Bỏ dòng lệnh do Termite ghi lại (local echo) ở đầu.</summary>
        internal static string WithoutEcho(string text, string command)
        {
            string t = (text ?? "").TrimStart();
            return command.Length > 0 && t.StartsWith(command, StringComparison.OrdinalIgnoreCase) ? t.Substring(command.Length) : text ?? "";
        }

        /// <summary>Phần chữ sau lần gõ lệnh cuối cùng (dòng chỉ chứa đúng lệnh đó). Không thấy dòng lệnh thì trả về tất cả.</summary>
        internal static string AfterLastCommand(string text, string command)
        {
            string[] lines = (text ?? "").Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            int at = Array.FindLastIndex(lines, l => string.Equals(l.Trim(), (command ?? "").Trim(), StringComparison.OrdinalIgnoreCase));
            return string.Join("\r\n", lines.Skip(at + 1));
        }

        // ---------------------------------------------------------------- Tìm / mở / đóng cửa sổ Termite

        private static string WrongBaud(string port, int found, int wanted)
        {
            return "Termite is open on " + port + " with " + found + " bps, but " + wanted + " bps is needed. Change it in Termite (Settings) or close Termite.";
        }

        private bool IsConnected(IntPtr w)
        {
            string port;
            int baud;
            return ParseStatus(ItemText(w, IdStatus), out port, out baud) && SamePort(port, PortName) && baud == Baud;
        }

        private IntPtr Connected()
        {
            return Windows().FirstOrDefault(IsConnected);
        }

        private IntPtr EnsureWindow(CancellationToken ct)
        {
            IntPtr w = Connected();
            if (w != IntPtr.Zero) return w;

            CloseOwn(); // bản của chương trình nhưng sai cổng / mất cổng: mở lại từ đầu
            foreach (IntPtr other in Windows())
            {
                string port;
                int baud;
                if (ParseStatus(ItemText(other, IdStatus), out port, out baud) && SamePort(port, PortName))
                    throw new InvalidOperationException(WrongBaud(PortName, baud, Baud));
            }

            string error = "";
            bool free = false;
            for (int i = 0; i < 4 && !free; i++) // cổng USB-COM có thể nhả chậm sau khi vừa đóng
            {
                if (i > 0) Pause(300, ct);
                free = TestOpen(PortName, Baud, out error);
            }
            if (!free) throw new InvalidOperationException(error);

            string exe = PrepareFiles();
            List<IntPtr> before = Windows();
            Launch(exe);
            IntPtr opened = IntPtr.Zero;
            if (!WaitFor(() => (opened = Windows().FirstOrDefault(x => !before.Contains(x))) != IntPtr.Zero, 10000, ct))
            {
                CloseOwn();
                throw new InvalidOperationException("Termite did not open (" + exe + ").");
            }
            _own = opened;
            ShowOnTop(opened);
            string popup = null;
            WaitFor(() => IsConnected(opened) || (popup = PopupText(opened)) != null, 6000, ct);
            if (!IsConnected(opened))
            {
                string status = ItemText(opened, IdStatus);
                CloseOwn();
                throw new InvalidOperationException("Termite cannot open " + PortName + ": " + OneLine(popup ?? status));
            }
            // Termite vừa mở lấy mất con trỏ: trả lại cho chương trình, để phím tắt / máy quét vẫn vào đúng chỗ
            if (_owner != IntPtr.Zero && GetForegroundWindow() == opened) SetForegroundWindow(_owner);
            return opened;
        }

        /// <summary>Đóng Termite do chương trình mở (kể cả bản còn sót lại từ lần chạy trước).</summary>
        private void CloseOwn()
        {
            foreach (IntPtr w in Windows().Where(x => x == _own || IsOwnExe(x)))
            {
                IntPtr popup = Popup(w);
                if (popup != IntPtr.Zero) PostMessage(popup, WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
                PostMessage(w, WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
                WaitFor(() => !IsWindow(w), 2000, CancellationToken.None);
            }
            _own = IntPtr.Zero;
            // Chờ thoát hẳn để nhả cổng COM; chỉ buộc dừng đúng bản Termite chạy từ thư mục của chương trình, không đụng Termite của người dùng
            foreach (Process p in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(ExeName)))
            {
                using (p)
                {
                    try
                    {
                        if (IsOwnPath(ExeOf((uint)p.Id)) && !p.WaitForExit(1000)) p.Kill();
                    }
                    catch (Exception)
                    {
                        // đã thoát
                    }
                }
            }
        }

        private void ShowOnTop(IntPtr w)
        {
            if (IsIconic(w)) ShowWindow(w, SW_SHOWNOACTIVATE);
            uint flags = SWP_NOACTIVATE | SWP_SHOWWINDOW | SWP_ASYNCWINDOWPOS;
            if (_placed == w || _area.Width < 200 || _area.Height < 150)
            {
                SetWindowPos(w, HWND_TOPMOST, 0, 0, 0, 0, flags | SWP_NOMOVE | SWP_NOSIZE);
            }
            else
            {
                int width = Math.Min(460, _area.Width), height = Math.Min(300, _area.Height);
                SetWindowPos(w, HWND_TOPMOST, _area.Right - width - 8, _area.Bottom - height - 8, width, height, flags);
                _placed = w;
            }
            _shown = w;
        }

        /// <summary>Termite đang hiện 1 hộp thoại (lỗi cổng, Settings...): không nhập lệnh được.</summary>
        private static void ThrowIfBlocked(IntPtr w)
        {
            string popup = PopupText(w);
            if (popup != null) throw new InvalidOperationException("Termite shows a message: \"" + OneLine(popup) + "\". Close it, then press Send again.");
        }

        private static string OneLine(string s)
        {
            return (s ?? "").Replace("\r", "").Replace("\n", " ").Trim();
        }

        // ---------------------------------------------------------------- File Termite và Termite.ini

        private static string BundledExe
        {
            get { return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "termite", ExeName); }
        }

        private static string OwnExe
        {
            get { return Path.Combine(WorkDir, ExeName); }
        }

        private static IEnumerable<string> InstalledDirs()
        {
            yield return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Termite");
            yield return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Termite");
        }

        /// <summary>Termite.exe đi kèm chương trình; mất file thì dùng bản cài trên máy. null = không có.</summary>
        private static string SourceExe()
        {
            return new[] { BundledExe }.Concat(InstalledDirs().Select(d => Path.Combine(d, ExeName))).FirstOrDefault(File.Exists);
        }

        private string PrepareFiles()
        {
            string src = SourceExe();
            if (src == null) throw new FileNotFoundException("Termite.exe not found in " + Path.GetDirectoryName(BundledExe));
            Directory.CreateDirectory(WorkDir);
            CopyIfDifferent(src, OwnExe);
            string ini = Path.Combine(WorkDir, IniName);
            WriteIni(ini);
            WriteLogIni(ini);
            return OwnExe;
        }

        private static void CopyIfDifferent(string src, string dst)
        {
            if (!File.Exists(dst) || !File.ReadAllBytes(src).SequenceEqual(File.ReadAllBytes(dst))) File.Copy(src, dst, true);
        }

        /// <summary>Bật plug-in "Log File" (chế độ nhị phân: ghi đúng từng byte nhận được, không thêm dòng tiêu đề).
        /// Thiếu plug-in hoặc không ghi được file log thì tắt: chương trình đọc phản hồi từ cửa sổ Termite.</summary>
        private void WriteLogIni(string ini)
        {
            bool on = false;
            try
            {
                string flt = new[] { Path.GetDirectoryName(BundledExe) }.Concat(InstalledDirs()).Select(d => Path.Combine(d, FilterName)).FirstOrDefault(File.Exists);
                if (flt != null)
                {
                    CopyIfDifferent(flt, Path.Combine(WorkDir, FilterName));
                    string head = "\r\n=== " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + PortName + " " + Baud + " 8N1, commands end with " + Ending + " ===\r\n";
                    if (LogLength(LogFile) > MaxLogBytes) File.WriteAllText(LogFile, head, Encoding.ASCII);
                    else File.AppendAllText(LogFile, head, Encoding.ASCII);
                    on = true;
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            IniSet(ini, "LogFile", "filename", LogFile);
            IniSet(ini, "LogFile", "binarymode", "1");
            IniSet(ini, "Filters", FilterKey, on ? "1" : "0");
        }

        private void WriteIni(string ini)
        {
            IniSet(ini, "Settings", "Port", PortName);
            IniSet(ini, "Settings", "Baud", Baud.ToString(System.Globalization.CultureInfo.InvariantCulture));
            IniSet(ini, "Settings", "DataBits", "8");
            IniSet(ini, "Settings", "StopBits", "1");
            IniSet(ini, "Settings", "Parity", "0");
            IniSet(ini, "Settings", "Handshake", "0");
            IniSet(ini, "Options", "LocalEcho", "1");
            IniSet(ini, "Options", "AutoClosePort", "0"); // 1 = đóng cổng khi Termite không phải cửa sổ đang chọn
            IniSet(ini, "Options", "AutoComplete", "0");  // không tự điền thêm vào lệnh đang nhập
            IniSet(ini, "Options", "AppendLine", Ending == LineEnding.LF ? "2" : (Ending == LineEnding.CRLF ? "3" : "1")); // 0 = không thêm, 1 = CR, 2 = LF, 3 = CR+LF
        }

        private static void IniSet(string ini, string section, string key, string value)
        {
            if (!WritePrivateProfileString(section, key, value, ini))
                throw new IOException("Cannot write " + ini + " (Windows error " + Marshal.GetLastWin32Error() + ").");
        }

        // ---------------------------------------------------------------- Cổng COM

        /// <summary>Thử mở rồi đóng cổng: kiểm tra cổng tồn tại và không bị chương trình khác chiếm.</summary>
        private static bool TestOpen(string portName, int baud, out string error)
        {
            if (PortCheck != null) return PortCheck(portName, out error);
            error = "";
            try
            {
                using (var p = new SerialPort(portName, baud, Parity.None, 8, StopBits.One))
                {
                    p.Open();
                    p.Close();
                }
                return true;
            }
            catch (UnauthorizedAccessException)
            {
                error = portName + " is used by another program. Close that program, then try again.";
                return false;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }

        internal delegate bool PortCheckHandler(string portName, out string error);

        /// <summary>Chỉ dùng trong bài tự kiểm tra (không đụng tới cổng COM thật). null = thử mở cổng thật.</summary>
        internal static PortCheckHandler PortCheck;

        private static bool SamePort(string a, string b)
        {
            return string.Equals((a ?? "").Trim(), (b ?? "").Trim(), StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>"COM8 19200 bps, 8N1, no handshake" → COM8, 19200. Chưa nối cổng ("Disconnected...") → false.</summary>
        internal static bool ParseStatus(string status, out string port, out int baud)
        {
            Match m = Regex.Match(status ?? "", @"^\s*(COM\d+)\W+(\d+)", RegexOptions.IgnoreCase);
            port = m.Success ? m.Groups[1].Value : "";
            baud = 0;
            return m.Success && int.TryParse(m.Groups[2].Value, out baud);
        }

        // ---------------------------------------------------------------- Windows API

        private static bool WaitFor(Func<bool> done, int timeoutMs, CancellationToken ct)
        {
            var sw = Stopwatch.StartNew();
            while (!done())
            {
                if (sw.ElapsedMilliseconds > timeoutMs) return false;
                Pause(50, ct);
            }
            return true;
        }

        private static void Pause(int ms, CancellationToken ct)
        {
            ct.WaitHandle.WaitOne(ms);
            ct.ThrowIfCancellationRequested();
        }

        private static string ClassOf(IntPtr w)
        {
            var sb = new StringBuilder(64);
            GetClassName(w, sb, sb.Capacity);
            return sb.ToString();
        }

        /// <summary>Mọi cửa sổ Termite đang mở có đủ các ô cần dùng.</summary>
        private static List<IntPtr> Windows()
        {
            var found = new List<IntPtr>();
            EnumWindows((w, l) =>
            {
                if (ClassOf(w) == WindowClass && new[] { IdSend, IdStatus, IdInput, IdOutput, IdClear }.All(id => GetDlgItem(w, id) != IntPtr.Zero)) found.Add(w);
                return true;
            }, IntPtr.Zero);
            return found;
        }

        /// <summary>Hộp thoại (thông báo lỗi, Settings...) mà Termite đang hiện; Zero = không có.</summary>
        private static IntPtr Popup(IntPtr main)
        {
            uint pid;
            GetWindowThreadProcessId(main, out pid);
            IntPtr found = IntPtr.Zero;
            EnumWindows((w, l) =>
            {
                uint p;
                GetWindowThreadProcessId(w, out p);
                if (p != pid || !IsWindowVisible(w) || ClassOf(w) != "#32770") return true;
                found = w;
                return false;
            }, IntPtr.Zero);
            return found;
        }

        private static string PopupText(IntPtr main)
        {
            IntPtr p = Popup(main);
            if (p == IntPtr.Zero) return null;
            string t = TextOf(GetDlgItem(p, 0xFFFF)); // dòng chữ của MessageBox
            return t.Trim().Length > 0 ? t : TextOf(p);
        }

        private static string ExeOf(IntPtr w)
        {
            uint pid;
            GetWindowThreadProcessId(w, out pid);
            return ExeOf(pid);
        }

        private static string ExeOf(uint pid)
        {
            IntPtr h = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
            if (h == IntPtr.Zero) return null;
            try
            {
                var sb = new StringBuilder(1024);
                int n = sb.Capacity;
                return QueryFullProcessImageName(h, 0, sb, ref n) ? sb.ToString() : null;
            }
            finally
            {
                CloseHandle(h);
            }
        }

        private static bool IsOwnExe(IntPtr w)
        {
            return IsOwnPath(ExeOf(w));
        }

        private static bool IsOwnPath(string exe)
        {
            return string.Equals(exe, Path.GetFullPath(OwnExe), StringComparison.OrdinalIgnoreCase);
        }

        private static void Click(IntPtr w, int id)
        {
            // Post (không chờ): nếu Termite hiện hộp thoại lỗi khi xử lý nút thì chương trình này không bị treo theo
            if (!PostMessage(w, WM_COMMAND, new IntPtr(id), GetDlgItem(w, id)))
                throw new InvalidOperationException("Cannot control Termite. If Termite was started \"as administrator\", close it and try again.");
        }

        private static string ItemText(IntPtr w, int id)
        {
            return TextOf(GetDlgItem(w, id));
        }

        private static string TextOf(IntPtr h)
        {
            if (h == IntPtr.Zero) return "";
            IntPtr n;
            if (SendMessageTimeout(h, WM_GETTEXTLENGTH, IntPtr.Zero, IntPtr.Zero, SMTO_ABORTIFHUNG, 2000, out n) == IntPtr.Zero) return "";
            var sb = new StringBuilder(n.ToInt32() + 256); // dư 1 ít: chữ có thể vừa dài thêm
            IntPtr r;
            if (SendMessageTimeout(h, WM_GETTEXT, new IntPtr(sb.Capacity), sb, SMTO_ABORTIFHUNG, 2000, out r) == IntPtr.Zero) return "";
            return sb.ToString();
        }

        private static void SetItemText(IntPtr w, int id, string text)
        {
            IntPtr r;
            if (SendMessageTimeout(GetDlgItem(w, id), WM_SETTEXT, IntPtr.Zero, text, SMTO_ABORTIFHUNG, 2000, out r) == IntPtr.Zero)
                throw new InvalidOperationException("Cannot control Termite. If Termite was started \"as administrator\", close it and try again.");
        }

        private const uint WM_CLOSE = 0x10, WM_COMMAND = 0x111, WM_SETTEXT = 0x0C, WM_GETTEXT = 0x0D, WM_GETTEXTLENGTH = 0x0E;
        private const uint SMTO_ABORTIFHUNG = 2;
        private const int SW_SHOWNOACTIVATE = 4;
        private const uint SWP_NOSIZE = 1, SWP_NOMOVE = 2, SWP_NOACTIVATE = 0x10, SWP_SHOWWINDOW = 0x40, SWP_ASYNCWINDOWPOS = 0x4000;
        private const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;
        private static readonly IntPtr HWND_TOPMOST = new IntPtr(-1), HWND_NOTOPMOST = new IntPtr(-2);

        private delegate bool EnumProc(IntPtr w, IntPtr l);

        [DllImport("user32.dll")]
        private static extern bool EnumWindows(EnumProc f, IntPtr l);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetClassName(IntPtr w, StringBuilder sb, int n);
        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr w, out uint pid);
        [DllImport("user32.dll")]
        private static extern IntPtr GetDlgItem(IntPtr w, int id);
        [DllImport("user32.dll")]
        private static extern bool IsWindow(IntPtr w);
        [DllImport("user32.dll")]
        private static extern bool IsWindowVisible(IntPtr w);
        [DllImport("user32.dll")]
        private static extern bool IsIconic(IntPtr w);
        [DllImport("user32.dll")]
        private static extern bool ShowWindow(IntPtr w, int cmd);
        [DllImport("user32.dll")]
        private static extern bool SetWindowPos(IntPtr w, IntPtr after, int x, int y, int cx, int cy, uint flags);
        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr w);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern bool PostMessage(IntPtr w, uint msg, IntPtr wp, IntPtr lp);
        [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "SendMessageTimeoutW")]
        private static extern IntPtr SendMessageTimeout(IntPtr w, uint msg, IntPtr wp, IntPtr lp, uint flags, uint ms, out IntPtr result);
        [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "SendMessageTimeoutW")]
        private static extern IntPtr SendMessageTimeout(IntPtr w, uint msg, IntPtr wp, StringBuilder lp, uint flags, uint ms, out IntPtr result);
        [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "SendMessageTimeoutW")]
        private static extern IntPtr SendMessageTimeout(IntPtr w, uint msg, IntPtr wp, string lp, uint flags, uint ms, out IntPtr result);
        [DllImport("kernel32.dll")]
        private static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
        [DllImport("kernel32.dll")]
        private static extern bool CloseHandle(IntPtr h);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "QueryFullProcessImageNameW")]
        private static extern bool QueryFullProcessImageName(IntPtr h, uint flags, StringBuilder sb, ref int n);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool WritePrivateProfileString(string section, string key, string value, string file);
    }
}
