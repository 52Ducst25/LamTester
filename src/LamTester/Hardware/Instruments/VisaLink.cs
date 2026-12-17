using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace LamTester.Hardware.Instruments
{
    /// <summary>
    /// Gọi thẳng thư viện NI-VISA (visa32.dll / visa64.dll) đã cài trên máy – cùng thư viện mà LabVIEW dùng.
    /// Nạp lúc cần: máy không cài VISA vẫn chạy được chương trình, chỉ không dùng được địa chỉ USB0::, GPIB0::...
    /// </summary>
    internal static class VisaNative
    {
        public const int Success = 0;
        public const int SuccessTermChar = 0x3FFF0005;
        public const int SuccessMaxCount = 0x3FFF0006;
        public const int ErrorTimeout = unchecked((int)0xBFFF0015);
        public const int ErrorNotFound = unchecked((int)0xBFFF0011);

        public const uint AttrSendEnd = 0x3FFF0016;
        public const uint AttrTermChar = 0x3FFF0018;
        public const uint AttrTimeout = 0x3FFF001A;
        public const uint AttrBaud = 0x3FFF0021;
        public const uint AttrDataBits = 0x3FFF0022;
        public const uint AttrParity = 0x3FFF0023;
        public const uint AttrStopBits = 0x3FFF0024; // 10 = 1 stop bit
        public const uint AttrFlow = 0x3FFF0025;
        public const uint AttrTermCharEnabled = 0x3FFF0038;
        public const uint AttrSerialEndIn = 0x3FFF00B3; // 2 = kết thúc khi gặp ký tự TERMCHAR

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int OpenDefaultRMFn(out uint rm);
        [UnmanagedFunctionPointer(CallingConvention.StdCall, CharSet = CharSet.Ansi)]
        private delegate int OpenFn(uint rm, [MarshalAs(UnmanagedType.LPStr)] string name, uint access, uint timeout, out uint vi);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int CloseFn(uint vi);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int WriteFn(uint vi, byte[] buf, uint count, out uint written);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int ReadFn(uint vi, byte[] buf, uint count, out uint read);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int SetAttributeFn(uint vi, uint attribute, UIntPtr value);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int StatusDescFn(uint vi, int status, byte[] text);
        [UnmanagedFunctionPointer(CallingConvention.StdCall, CharSet = CharSet.Ansi)]
        private delegate int FindRsrcFn(uint rm, [MarshalAs(UnmanagedType.LPStr)] string expression, out uint list, out uint count, byte[] text);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int FindNextFn(uint list, byte[] text);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr LoadLibrary(string file);
        [DllImport("kernel32.dll", CharSet = CharSet.Ansi, ExactSpelling = true)]
        private static extern IntPtr GetProcAddress(IntPtr module, string name);

        private static readonly object Gate = new object();
        private static IntPtr _dll;
        private static uint _rm;
        private static OpenFn _open;
        private static CloseFn _close;
        private static WriteFn _write;
        private static ReadFn _read;
        private static SetAttributeFn _set;
        private static StatusDescFn _desc;
        private static FindRsrcFn _find;
        private static FindNextFn _next;

        /// <summary>Chỉ dùng khi tự kiểm tra: nạp thư viện khác thay cho VISA của máy.</summary>
        internal static string DllOverride;

        private static T Get<T>(string name) where T : class
        {
            IntPtr p = GetProcAddress(_dll, name);
            if (p == IntPtr.Zero) throw new InvalidOperationException("The VISA library on this PC has no function " + name);
            return (T)(object)Marshal.GetDelegateForFunctionPointer(p, typeof(T));
        }

        /// <summary>Phiên làm việc chung với VISA (mở 1 lần cho cả chương trình).</summary>
        private static uint Manager()
        {
            lock (Gate)
            {
                if (_rm != 0) return _rm;
                if (_dll == IntPtr.Zero)
                {
                    foreach (string f in DllOverride != null ? new[] { DllOverride } : new[] { "visa32.dll", "visa64.dll" })
                    {
                        _dll = LoadLibrary(f);
                        if (_dll != IntPtr.Zero) break;
                    }
                }
                if (_dll == IntPtr.Zero)
                    throw new InvalidOperationException("NI-VISA is not installed on this PC. Install NI-VISA, or use a COM port or LAN address.");
                var openRm = Get<OpenDefaultRMFn>("viOpenDefaultRM");
                _open = Get<OpenFn>("viOpen");
                _close = Get<CloseFn>("viClose");
                _write = Get<WriteFn>("viWrite");
                _read = Get<ReadFn>("viRead");
                _set = Get<SetAttributeFn>("viSetAttribute");
                _desc = Get<StatusDescFn>("viStatusDesc");
                _find = Get<FindRsrcFn>("viFindRsrc");
                _next = Get<FindNextFn>("viFindNext");
                uint rm;
                int st = openRm(out rm);
                if (st < Success) throw new IOException("VISA could not start (0x" + st.ToString("X8") + ")");
                return _rm = rm;
            }
        }

        private static string Text(byte[] b)
        {
            int n = Array.IndexOf(b, (byte)0);
            return Encoding.ASCII.GetString(b, 0, n < 0 ? b.Length : n).Trim();
        }

        private static Exception Error(uint vi, int status, string what)
        {
            if (status == ErrorTimeout) return new TimeoutException("no reply");
            var b = new byte[512];
            try { _desc(vi, status, b); }
            catch (Exception) { }
            string t = Text(b);
            return new IOException(what + ": " + (t.Length > 0 ? t : "VISA error") + " (0x" + status.ToString("X8") + ")");
        }

        public static uint Open(string resource)
        {
            uint rm = Manager(), vi;
            int st = _open(rm, resource, 0, 2500, out vi);
            if (st < Success) throw Error(rm, st, "cannot open " + resource);
            return vi;
        }

        public static void Close(uint vi)
        {
            _close(vi);
        }

        /// <summary>Đặt thuộc tính; loại cổng không có thuộc tính đó thì bỏ qua.</summary>
        public static void Set(uint vi, uint attribute, uint value)
        {
            _set(vi, attribute, new UIntPtr(value));
        }

        public static void Write(uint vi, byte[] data)
        {
            uint n;
            int st = _write(vi, data, (uint)data.Length, out n);
            if (st < Success) throw Error(vi, st, "cannot send");
        }

        /// <summary>Đọc tới hết 1 câu trả lời (END hoặc ký tự kết thúc).</summary>
        public static string Read(uint vi)
        {
            var sb = new StringBuilder();
            var buf = new byte[1024];
            while (true)
            {
                uint n;
                int st = _read(vi, buf, (uint)buf.Length, out n);
                if (st < Success) throw Error(vi, st, "cannot read");
                sb.Append(Encoding.ASCII.GetString(buf, 0, (int)n));
                if (st != SuccessMaxCount) return sb.ToString();
            }
        }

        /// <summary>Danh sách thiết bị VISA đang nối với máy này.</summary>
        public static List<string> Find()
        {
            var found = new List<string>();
            uint rm = Manager(), list, count;
            var b = new byte[512];
            int st = _find(rm, "?*INSTR", out list, out count, b);
            if (st == ErrorNotFound) return found;
            if (st < Success) throw Error(rm, st, "VISA search");
            found.Add(Text(b));
            for (uint i = 1; i < count; i++)
            {
                b = new byte[512];
                if (_next(list, b) < Success) break;
                found.Add(Text(b));
            }
            _close(list);
            return found;
        }
    }

    internal sealed class VisaLink : InstrumentLink
    {
        private readonly bool _serial;
        private readonly string _ending;
        private uint _vi;
        private int _timeout = -1;

        public VisaLink(string resource, int baud, string ending)
        {
            _ending = ending;
            _serial = resource.StartsWith("ASRL", StringComparison.OrdinalIgnoreCase);
            _vi = VisaNative.Open(resource);
            VisaNative.Set(_vi, VisaNative.AttrSendEnd, 1);
            if (_serial)
            {
                char end = ending[ending.Length - 1];
                VisaNative.Set(_vi, VisaNative.AttrBaud, (uint)(baud > 0 ? baud : 9600));
                VisaNative.Set(_vi, VisaNative.AttrDataBits, 8);
                VisaNative.Set(_vi, VisaNative.AttrParity, 0);
                VisaNative.Set(_vi, VisaNative.AttrStopBits, 10);
                VisaNative.Set(_vi, VisaNative.AttrFlow, 0);
                VisaNative.Set(_vi, VisaNative.AttrTermChar, end);
                VisaNative.Set(_vi, VisaNative.AttrTermCharEnabled, 1);
                VisaNative.Set(_vi, VisaNative.AttrSerialEndIn, 2);
            }
        }

        public override bool NeedsRemote
        {
            get { return _serial; }
        }

        private void SetTimeout(int ms)
        {
            if (_timeout == ms) return;
            VisaNative.Set(_vi, VisaNative.AttrTimeout, (uint)ms);
            _timeout = ms;
        }

        public override void Write(string line)
        {
            SetTimeout(1500);
            VisaNative.Write(_vi, Encoding.ASCII.GetBytes(line + _ending));
        }

        public override string Read(int timeoutMs, Func<bool> stop)
        {
            if (stop != null && stop()) throw new OperationCanceledException();
            SetTimeout(timeoutMs);
            return VisaNative.Read(_vi).Trim('\0', ' ', '\t', '\r', '\n');
        }

        public override void Dispose()
        {
            if (_vi == 0) return;
            try { VisaNative.Close(_vi); }
            catch (Exception) { }
            _vi = 0;
        }
    }
}
