using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using LamTester.Hardware;

namespace LamTester
{
    /// <summary>
    /// Cửa sổ Termite GIẢ, chỉ dùng trong bài tự kiểm tra: cùng tên lớp cửa sổ và mã các ô như Termite 3.4, chạy trên luồng riêng.
    /// Nhờ vậy TermiteLink được kiểm tra (nhập lệnh, bấm Enter, đọc kết quả) mà không mở Termite thật và không đụng tới cổng COM.
    /// </summary>
    internal sealed class FakeTermite
    {
        private static readonly WndProc Proc = WindowProc; // giữ tham chiếu để không bị thu hồi
        private static readonly Dictionary<IntPtr, FakeTermite> All = new Dictionary<IntPtr, FakeTermite>();
        private static bool _registered;

        private readonly string _status;
        private readonly Func<string, string> _board;
        private readonly ManualResetEvent _ready = new ManualResetEvent(false);

        /// <summary>Các lệnh đã nhận qua nút Enter.</summary>
        public readonly List<string> Commands = new List<string>();
        /// <summary>Hiện lại lệnh đã gửi trong ô nhận (như tùy chọn "Local echo" của Termite).</summary>
        public bool Echo = true;
        /// <summary>true = không hiện gì trong cửa sổ, chỉ ghi vào log (để chắc chắn phản hồi được đọc từ log).</summary>
        public bool Blank;
        /// <summary>File log, như plug-in "Log File" của Termite: giữ file mở và ghi nguyên dữ liệu. null = không có log.</summary>
        private readonly string _logFile;
        private FileStream _log;

        public IntPtr Handle { get; private set; }

        public bool IsOpen
        {
            get { return IsWindow(Handle); }
        }

        public System.Drawing.Rectangle Bounds
        {
            get
            {
                RECT r;
                GetWindowRect(Handle, out r);
                return System.Drawing.Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom);
            }
        }

        public bool IsTopMost
        {
            get { return (GetWindowLong(Handle, -20) & 8) != 0; }
        }

        /// <param name="status">Chữ của ô trạng thái, ví dụ "COM8 19200 bps, 8N1, no handshake".</param>
        /// <param name="board">Board giả: lệnh → phản hồi (null = không trả lời).</param>
        /// <param name="exe">Đường dẫn Termite.exe mà chương trình định mở: đọc Termite.ini bên cạnh để biết có bật log không. null = Termite người dùng tự mở.</param>
        public FakeTermite(string status, Func<string, string> board, string exe = null)
        {
            _status = status;
            _board = board;
            if (exe != null)
            {
                string dir = Path.GetDirectoryName(exe), ini = Path.Combine(dir, "Termite.ini");
                if (File.Exists(Path.Combine(dir, "Log_File.flt")) && Ini(ini, "Filters", "Log File") == "1" && Ini(ini, "LogFile", "binarymode") == "1")
                    _logFile = Ini(ini, "LogFile", "filename");
            }
            var t = new Thread(Loop);
            t.IsBackground = true;
            t.SetApartmentState(ApartmentState.STA);
            t.Start();
            _ready.WaitOne(5000);
        }

        public void Close()
        {
            PostMessage(Handle, 0x10, IntPtr.Zero, IntPtr.Zero);
            for (int i = 0; i < 40 && IsOpen; i++) Thread.Sleep(25);
        }

        /// <summary>Thêm chữ vào ô nhận (như khi người dùng tự gõ lệnh trong Termite).</summary>
        public void Append(string text)
        {
            IntPtr box = GetDlgItem(Handle, TermiteLink.IdOutput);
            SetWindowText(box, Text(box) + text);
        }

        private static string Ini(string file, string section, string key)
        {
            var sb = new StringBuilder(260);
            GetPrivateProfileString(section, key, "", sb, sb.Capacity, file);
            return sb.ToString();
        }

        /// <summary>Dữ liệu tới: qua plug-in log trước, rồi mới hiện lên cửa sổ (đúng thứ tự của Termite).</summary>
        private void Received(string raw)
        {
            if (_logFile != null)
            {
                if (_log == null) _log = new FileStream(_logFile, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
                byte[] b = Encoding.Default.GetBytes(raw);
                _log.Write(b, 0, b.Length);
                _log.Flush();
            }
            if (!Blank) Append(raw.Replace("\r\n", "\n").Replace('\r', '\n').Replace("\n", "\r\n"));
        }

        private void Loop()
        {
            lock (All)
            {
                if (!_registered)
                {
                    var c = new WNDCLASS();
                    c.lpfnWndProc = Proc;
                    c.hInstance = GetModuleHandle(null);
                    c.lpszClassName = TermiteLink.WindowClass;
                    c.hbrBackground = new IntPtr(16); // COLOR_BTNFACE + 1
                    _registered = RegisterClass(ref c) != 0;
                }
                Handle = CreateWindowEx(0, TermiteLink.WindowClass, "Termite 3.4 (selftest)", 0x10CF0000, 60, 60, 420, 280, IntPtr.Zero, IntPtr.Zero, GetModuleHandle(null), IntPtr.Zero);
                All[Handle] = this;
            }
            Child("BUTTON", _status, 0, TermiteLink.IdStatus, 4, 4, 300, 22);
            Child("BUTTON", "Clear", 0, TermiteLink.IdClear, 310, 4, 80, 22);
            Child("EDIT", "Termite is initialized and ready.", 0x00200844, TermiteLink.IdOutput, 4, 30, 390, 170); // nhiều dòng, chỉ đọc
            Child("EDIT", "", 0x00800080, TermiteLink.IdInput, 4, 206, 340, 22);
            Child("BUTTON", "Enter", 0, TermiteLink.IdSend, 350, 206, 44, 22);
            _ready.Set();
            MSG m;
            while (GetMessage(out m, IntPtr.Zero, 0, 0) > 0)
            {
                TranslateMessage(ref m);
                DispatchMessage(ref m);
            }
        }

        private void Child(string cls, string text, int style, int id, int x, int y, int w, int h)
        {
            CreateWindowEx(0, cls, text, 0x50000000 | style, x, y, w, h, Handle, new IntPtr(id), GetModuleHandle(null), IntPtr.Zero);
        }

        private void OnCommand(int id)
        {
            IntPtr output = GetDlgItem(Handle, TermiteLink.IdOutput), input = GetDlgItem(Handle, TermiteLink.IdInput);
            if (id == TermiteLink.IdClear) SetWindowText(output, "");
            if (id != TermiteLink.IdSend) return;
            string cmd = Text(input);
            lock (Commands) Commands.Add(cmd);
            SetWindowText(input, "");
            string reply = _board(cmd);
            if (Echo) Received(cmd + "\r");
            if (reply == null) return;
            // Phản hồi tới từng phần, như dữ liệu thật từ cổng COM
            int half = reply.Length / 2;
            var t = new Thread(() =>
            {
                Thread.Sleep(120);
                Received(reply.Substring(0, half));
                Thread.Sleep(120);
                Received(reply.Substring(half));
            });
            t.IsBackground = true;
            t.Start();
        }

        private static IntPtr WindowProc(IntPtr w, uint msg, IntPtr wp, IntPtr lp)
        {
            if (msg == 0x111)
            {
                FakeTermite f;
                lock (All) All.TryGetValue(w, out f);
                if (f != null) f.OnCommand(wp.ToInt32() & 0xFFFF);
                return IntPtr.Zero;
            }
            if (msg == 0x02)
            {
                FakeTermite f;
                lock (All) All.TryGetValue(w, out f);
                if (f != null && f._log != null) f._log.Dispose();
                PostQuitMessage(0);
            }
            return DefWindowProc(w, msg, wp, lp);
        }

        private static string Text(IntPtr w)
        {
            var sb = new StringBuilder(GetWindowTextLength(w) + 1);
            GetWindowText(w, sb, sb.Capacity);
            return sb.ToString();
        }

        private delegate IntPtr WndProc(IntPtr w, uint msg, IntPtr wp, IntPtr lp);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct WNDCLASS
        {
            public uint style;
            public WndProc lpfnWndProc;
            public int cbClsExtra;
            public int cbWndExtra;
            public IntPtr hInstance;
            public IntPtr hIcon;
            public IntPtr hCursor;
            public IntPtr hbrBackground;
            public string lpszMenuName;
            public string lpszClassName;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MSG
        {
            public IntPtr hwnd;
            public uint message;
            public IntPtr wParam;
            public IntPtr lParam;
            public uint time;
            public int x;
            public int y;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT
        {
            public int Left, Top, Right, Bottom;
        }

        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr w, out RECT r);
        [DllImport("user32.dll")]
        private static extern int GetWindowLong(IntPtr w, int index);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern ushort RegisterClass(ref WNDCLASS c);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr CreateWindowEx(int ex, string cls, string text, int style, int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr inst, IntPtr param);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr DefWindowProc(IntPtr w, uint msg, IntPtr wp, IntPtr lp);
        [DllImport("user32.dll")]
        private static extern void PostQuitMessage(int code);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetMessage(out MSG m, IntPtr w, uint min, uint max);
        [DllImport("user32.dll")]
        private static extern bool TranslateMessage(ref MSG m);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr DispatchMessage(ref MSG m);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern bool PostMessage(IntPtr w, uint msg, IntPtr wp, IntPtr lp);
        [DllImport("user32.dll")]
        private static extern bool IsWindow(IntPtr w);
        [DllImport("user32.dll")]
        private static extern IntPtr GetDlgItem(IntPtr w, int id);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern bool SetWindowText(IntPtr w, string text);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetWindowText(IntPtr w, StringBuilder sb, int n);
        [DllImport("user32.dll")]
        private static extern int GetWindowTextLength(IntPtr w);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr GetModuleHandle(string name);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetPrivateProfileString(string section, string key, string def, StringBuilder sb, int n, string file);
    }
}
