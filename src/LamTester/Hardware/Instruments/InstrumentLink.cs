using System;
using System.Diagnostics;
using System.IO;
using System.IO.Ports;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using LamTester.Data;

namespace LamTester.Hardware.Instruments
{
    /// <summary>
    /// Đường dây tới 1 thiết bị đo (DMM, tải điện tử, nguồn...). Địa chỉ ghi trong 1 ô, chương trình tự nhận ra kiểu nối:
    ///   COM5                          cổng COM (RS232, hoặc USB hiện thành cổng COM)
    ///   192.168.1.50 / 192.168.1.50:5025    mạng LAN (raw socket; không ghi cổng = cổng mặc định của loại máy)
    ///   USB0::0x05E6::...::INSTR, GPIB0::16::INSTR...   NI-VISA (phải cài NI-VISA hoặc VISA của hãng khác)
    /// Mọi hàm đều chạy đồng bộ: chỉ gọi từ luồng nền (xem Instrument.Run).
    /// </summary>
    public abstract class InstrumentLink : IDisposable
    {
        /// <summary>RS232/USB-COM/LAN: phải gửi lệnh "Remote" trước khi điều khiển. USB và GPIB qua VISA tự chuyển sang remote.</summary>
        public virtual bool NeedsRemote
        {
            get { return true; }
        }

        /// <summary>Gửi 1 dòng lệnh (tự thêm ký tự kết thúc).</summary>
        public abstract void Write(string line);

        /// <summary>Đọc 1 dòng trả lời. Ném TimeoutException khi quá giờ, OperationCanceledException khi stop() trả về true.</summary>
        public abstract string Read(int timeoutMs, Func<bool> stop);

        /// <summary>Bỏ dữ liệu cũ còn nằm trong bộ đệm.</summary>
        public virtual void Discard()
        {
        }

        public abstract void Dispose();

        private static readonly Regex ComRx = new Regex(@"^COM\d+$", RegexOptions.IgnoreCase);
        private static readonly Regex BadComRx = new Regex(@"^COM\W*\d*(:\d*)?$", RegexOptions.IgnoreCase); // "COM", "COM 5", "COM5:9600"
        private static readonly Regex LanRx = new Regex(@"^(?<h>[A-Za-z0-9](?:[A-Za-z0-9\.\-]*[A-Za-z0-9])?)(?::(?<p>\d{1,5}))?$");
        private static readonly Regex VisaSocketRx = new Regex(@"^TCPIP\d*::(?<h>[^:]+)::(?<p>\d{1,5})::SOCKET$", RegexOptions.IgnoreCase);

        public static bool IsCom(string address)
        {
            return ComRx.IsMatch((address ?? "").Trim());
        }

        /// <summary>null = địa chỉ ghi đúng dạng; ngược lại là câu báo lỗi.</summary>
        public static string CheckAddress(string address)
        {
            string a = (address ?? "").Trim();
            if (a.Length == 0) return "No address. Examples: COM5, 192.168.1.50:5025, USB0::0x05E6::0x6500::...::INSTR";
            if (IsCom(a) || a.Contains("::")) return null;
            Match m = LanRx.Match(a);
            int port;
            if (!BadComRx.IsMatch(a) && m.Success && (!m.Groups["p"].Success || (int.TryParse(m.Groups["p"].Value, out port) && port >= 1 && port <= 65535))) return null;
            return "Address not understood: " + a + ". Examples: COM5, 192.168.1.50:5025, USB0::0x05E6::0x6500::...::INSTR";
        }

        /// <summary>Mở đường dây theo địa chỉ. Lỗi thì ném ngoại lệ có câu báo dễ hiểu.</summary>
        public static InstrumentLink Open(string address, InstrumentDriver driver, int baud)
        {
            string error = CheckAddress(address);
            if (error != null) throw new ArgumentException(error);
            string a = address.Trim();
            string ending = driver.Ending == LineEnding.CR ? "\r" : (driver.Ending == LineEnding.CRLF ? "\r\n" : "\n");
            int speed = baud > 0 ? baud : driver.Baud;
            if (IsCom(a)) return new SerialLink(a.ToUpperInvariant(), speed, ending, driver.Echo);
            Match s = VisaSocketRx.Match(a);
            if (s.Success) return new TcpLink(s.Groups["h"].Value, int.Parse(s.Groups["p"].Value), ending, driver.Echo);
            if (a.Contains("::")) return new VisaLink(a, speed, ending);
            Match m = LanRx.Match(a);
            int port = m.Groups["p"].Success ? int.Parse(m.Groups["p"].Value) : driver.TcpPort;
            if (port <= 0) throw new ArgumentException("Write the port number after the address, for example " + a + ":5025");
            return new TcpLink(m.Groups["h"].Value, port, ending, driver.Echo);
        }
    }

    /// <summary>Phần chung của cổng COM và mạng LAN: ghép byte thành dòng, xử lý máy nhắc lại (echo) từng ký tự.</summary>
    internal abstract class StreamLink : InstrumentLink
    {
        private const int Slice = 50;      // ms, để dừng được ngay khi bấm POWER OFF / Stop
        private const int EchoWait = 300;  // ms
        private readonly string _ending;
        private readonly bool _echo;
        private readonly StringBuilder _in = new StringBuilder();
        private readonly byte[] _buf = new byte[1024];

        protected StreamLink(string ending, bool echo)
        {
            _ending = ending;
            _echo = echo;
        }

        protected abstract void Send(byte[] data);

        /// <summary>Chờ tối đa waitMs, trả về số byte đã đọc vào buffer (0 = chưa có gì).</summary>
        protected abstract int Receive(byte[] buffer, int waitMs);

        public override void Write(string line)
        {
            byte[] data = Encoding.ASCII.GetBytes(line + _ending);
            if (!_echo)
            {
                Send(data);
                return;
            }
            // Máy nhắc lại từng ký tự: chỉ gửi ký tự kế tiếp khi đã nhận lại ký tự trước (BK Precision 2831E / 5491B)
            for (int i = 0; i < data.Length; i++)
            {
                Send(new[] { data[i] });
                if (Receive(_buf, EchoWait, 1) == 0 && i == 0)
                {
                    Send(Encoding.ASCII.GetBytes(line.Substring(1) + _ending)); // máy đang tắt echo: gửi một lần hết phần còn lại
                    return;
                }
            }
        }

        private int Receive(byte[] buffer, int waitMs, int count)
        {
            var one = new byte[count];
            int n = Receive(one, waitMs);
            Array.Copy(one, buffer, n);
            return n;
        }

        public override string Read(int timeoutMs, Func<bool> stop)
        {
            Stopwatch sw = Stopwatch.StartNew();
            while (true)
            {
                string line = TakeLine();
                if (line != null) return line;
                if (stop != null && stop()) throw new OperationCanceledException();
                int left = timeoutMs - (int)sw.ElapsedMilliseconds;
                if (left <= 0) throw new TimeoutException("no reply");
                int n = Receive(_buf, Math.Min(Slice, left));
                if (n > 0) _in.Append(Encoding.ASCII.GetString(_buf, 0, n));
            }
        }

        /// <summary>Dòng đầu tiên đã nhận đủ (bỏ dòng trống). Kết thúc bằng LF, CR hoặc CRLF đều được. null = chưa đủ 1 dòng.</summary>
        private string TakeLine()
        {
            while (true)
            {
                int end = -1;
                for (int i = 0; i < _in.Length; i++)
                {
                    if (_in[i] == '\n' || _in[i] == '\r') { end = i; break; }
                }
                if (end < 0) return null;
                string line = _in.ToString(0, end).Trim('\0', ' ', '\t');
                _in.Remove(0, end + 1);
                if (line.Length > 0) return line;
            }
        }

        public override void Discard()
        {
            _in.Clear();
            while (Receive(_buf, 0) > 0)
            {
            }
        }
    }

    internal sealed class SerialLink : StreamLink
    {
        private readonly SerialPort _port;

        public SerialLink(string name, int baud, string ending, bool echo)
            : base(ending, echo)
        {
            _port = new SerialPort(name, baud > 0 ? baud : 9600, Parity.None, 8, StopBits.One);
            _port.Handshake = Handshake.None;
            _port.DtrEnable = true; // một số máy chỉ trả lời khi có DTR/RTS
            _port.RtsEnable = true;
            _port.WriteTimeout = 1500;
            try
            {
                _port.Open();
            }
            catch (UnauthorizedAccessException)
            {
                _port.Dispose();
                throw new IOException(name + " is used by another program");
            }
            catch (Exception)
            {
                _port.Dispose();
                throw;
            }
            Thread.Sleep(80);
        }

        protected override void Send(byte[] data)
        {
            _port.Write(data, 0, data.Length);
        }

        protected override int Receive(byte[] buffer, int waitMs)
        {
            Stopwatch sw = Stopwatch.StartNew();
            while (true)
            {
                int n = _port.BytesToRead;
                if (n > 0) return _port.Read(buffer, 0, Math.Min(n, buffer.Length));
                if (sw.ElapsedMilliseconds >= waitMs) return 0;
                Thread.Sleep(5);
            }
        }

        public override void Dispose()
        {
            try { _port.Close(); }
            catch (Exception) { } // đã rút cáp USB
            _port.Dispose();
        }
    }

    internal sealed class TcpLink : StreamLink
    {
        private readonly TcpClient _client = new TcpClient();

        public TcpLink(string host, int port, string ending, bool echo)
            : base(ending, echo)
        {
            bool ok = false;
            try
            {
                IAsyncResult r = _client.BeginConnect(host, port, null, null);
                if (!r.AsyncWaitHandle.WaitOne(2500)) throw new TimeoutException("no answer from " + host + ":" + port);
                _client.EndConnect(r);
                _client.NoDelay = true;
                _client.SendTimeout = 1500;
                ok = true;
            }
            finally
            {
                if (!ok) _client.Close();
            }
        }

        protected override void Send(byte[] data)
        {
            // máy đo đã đóng kết nối thì Windows vẫn nhận lệnh gửi đầu tiên mà không báo lỗi: hỏi trước, để lệnh tắt không bị coi là đã gửi
            Socket s = _client.Client;
            if (s == null || (s.Poll(0, SelectMode.SelectRead) && s.Available == 0)) throw new IOException("the instrument closed the connection");
            _client.GetStream().Write(data, 0, data.Length);
        }

        protected override int Receive(byte[] buffer, int waitMs)
        {
            Socket s = _client.Client;
            if (s == null) throw new IOException("connection closed");
            if (!s.Poll(waitMs * 1000, SelectMode.SelectRead)) return 0;
            int n = s.Receive(buffer);
            if (n == 0) throw new IOException("the instrument closed the connection");
            return n;
        }

        public override void Dispose()
        {
            _client.Close();
        }
    }
}
