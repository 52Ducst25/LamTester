using System;
using System.Globalization;
using System.IO.Ports;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using LamTester.Data;

namespace LamTester.Hardware
{
    /// <summary>
    /// Nguồn OWON SP6101 qua cổng USB (hiện thành COM ảo), lệnh SCPI.
    /// Tất cả chuỗi lệnh lấy từ Cài đặt (nhóm "Lệnh SCPI nguồn") để chỉnh được mà không sửa code.
    /// </summary>
    public sealed class OwonPowerSupply : IPowerSupply
    {
        private static readonly Regex NumberRx = new Regex(@"[-+]?\d+(\.\d+)?([eE][-+]?\d+)?", RegexOptions.Compiled);

        private readonly SerialPort _port;
        /// <summary>Bản sao cài đặt (lệnh SCPI, thời gian chờ...). Thay cả đối tượng khi cài đặt đổi – xem UpdateSettings.</summary>
        private volatile AppSettings _s;
        private readonly SemaphoreSlim _lock = new SemaphoreSlim(1, 1);
        private bool? _lastOutput;
        private bool _disposed;

        private OwonPowerSupply(SerialPort port, AppSettings settings, string idn)
        {
            _port = port;
            _s = settings.Clone(); // không dùng chung đối tượng cài đặt đang sửa trên màn hình Cài đặt
            Idn = idn;
        }

        /// <summary>Dùng cài đặt mới (Admin sửa lệnh SCPI ở máy này hoặc máy khác) mà không cần mở lại cổng.</summary>
        public void UpdateSettings(AppSettings settings)
        {
            if (settings != null) _s = settings.Clone();
        }

        public int BaudRate
        {
            get { return _port.BaudRate; }
        }

        public string Idn { get; private set; }

        public string PortName
        {
            get { return _port.PortName; }
        }

        public bool IsSimulated
        {
            get { return false; }
        }

        public bool? LastOutputState
        {
            get { return _lastOutput; }
        }

        public bool IsOpen
        {
            get { return !_disposed && _port.IsOpen; }
        }

        /// <summary>Thử mở cổng và hỏi *IDN?. Trả về null nếu không phải nguồn cần tìm.</summary>
        public static OwonPowerSupply TryConnect(string portName, AppSettings settings, out string info)
        {
            info = "";
            SerialPort port = null;
            try
            {
                port = new SerialPort(portName, settings.PsuBaud, Parity.None, 8, StopBits.One);
                port.NewLine = "\n";
                port.ReadTimeout = 800;
                port.WriteTimeout = 800;
                port.Handshake = Handshake.None;
                port.Open();
                Thread.Sleep(80);
                port.DiscardInBuffer();
                port.Write("*IDN?\n");
                string idn = ReadLineSafe(port);
                if (string.IsNullOrEmpty(idn))
                {
                    // Một số máy bỏ qua lệnh đầu tiên sau khi mở cổng: thử lại 1 lần
                    port.DiscardInBuffer();
                    port.Write("*IDN?\n");
                    idn = ReadLineSafe(port);
                }
                info = idn ?? "";
                string match = settings.PsuIdnMatch ?? "";
                if (!string.IsNullOrEmpty(idn) && idn.IndexOf(match, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    var psu = new OwonPowerSupply(port, settings, idn.Trim());
                    port.ReadTimeout = 1500;
                    if (!string.IsNullOrWhiteSpace(settings.PsuCmdRemote))
                    {
                        try { psu.WriteNoLock(settings.PsuCmdRemote); }
                        catch (Exception) { /* không bắt buộc */ }
                    }
                    // Đưa đầu ra về trạng thái đã biết (TẮT): nguồn có thể còn BẬT từ lần chạy trước bị tắt đột ngột,
                    // mà chương trình chỉ kiểm tra quá dòng khi biết nguồn đang bật.
                    if (!string.IsNullOrWhiteSpace(settings.PsuCmdOutputOff))
                    {
                        try
                        {
                            psu.WriteNoLock(settings.PsuCmdOutputOff);
                            psu._lastOutput = false;
                        }
                        catch (Exception) { }
                    }
                    port = null; // đã chuyển quyền sở hữu
                    return psu;
                }
                return null;
            }
            catch (Exception ex)
            {
                info = ex.Message;
                return null;
            }
            finally
            {
                if (port != null)
                {
                    try { port.Close(); }
                    catch (Exception) { }
                    port.Dispose();
                }
            }
        }

        private static string ReadLineSafe(SerialPort port)
        {
            try { return port.ReadLine().Trim(); }
            catch (TimeoutException) { return null; }
        }

        private void WriteNoLock(string cmd)
        {
            _port.Write(cmd + "\n");
            if (_s.PsuCmdGapMs > 0) Thread.Sleep(_s.PsuCmdGapMs);
        }

        private string QueryNoLock(string cmd)
        {
            _port.DiscardInBuffer();
            _port.Write(cmd + "\n");
            string line;
            try { line = _port.ReadLine(); }
            catch (TimeoutException) { throw new TimeoutException("The power supply did not answer the command '" + cmd + "'"); }
            if (_s.PsuCmdGapMs > 0) Thread.Sleep(_s.PsuCmdGapMs);
            return line.Trim();
        }

        private async Task<T> RunLocked<T>(Func<T> work)
        {
            if (_disposed) throw new ObjectDisposedException("The power supply is disconnected");
            await _lock.WaitAsync().ConfigureAwait(false);
            try
            {
                return await Task.Run(work).ConfigureAwait(false);
            }
            finally
            {
                _lock.Release();
            }
        }

        private static string Fmt(string pattern, double v)
        {
            return string.Format(CultureInfo.InvariantCulture, pattern, v.ToString("0.###", CultureInfo.InvariantCulture));
        }

        private static double ParseNumber(string text)
        {
            Match m = NumberRx.Match(text ?? "");
            if (!m.Success) throw new FormatException("The power supply reply is not a number: '" + text + "'");
            return double.Parse(m.Value, NumberStyles.Float, CultureInfo.InvariantCulture);
        }

        public Task SetVoltageAsync(double volts)
        {
            return RunLocked(() => { WriteNoLock(Fmt(_s.PsuCmdSetVoltage, volts)); return 0; });
        }

        public Task SetCurrentAsync(double amps)
        {
            return RunLocked(() => { WriteNoLock(Fmt(_s.PsuCmdSetCurrent, amps)); return 0; });
        }

        public Task SetOutputAsync(bool on)
        {
            return RunLocked(() =>
            {
                WriteNoLock(on ? _s.PsuCmdOutputOn : _s.PsuCmdOutputOff);
                _lastOutput = on;
                return 0;
            });
        }

        public Task<double> MeasureVoltageAsync()
        {
            return RunLocked(() => ParseNumber(QueryNoLock(_s.PsuCmdMeasVoltage)));
        }

        public Task<double> MeasureCurrentAsync()
        {
            return RunLocked(() => ParseNumber(QueryNoLock(_s.PsuCmdMeasCurrent)));
        }

        public Task WriteRawAsync(string command)
        {
            return RunLocked(() => { WriteNoLock(command); return 0; });
        }

        public Task<string> QueryRawAsync(string command)
        {
            return RunLocked(() => QueryNoLock(command));
        }

        /// <summary>Hỏi lại *IDN? để chắc nguồn vẫn còn kết nối.</summary>
        public Task<string> PingAsync()
        {
            return RunLocked(() => QueryNoLock("*IDN?"));
        }

        public void EmergencyOff()
        {
            if (_disposed || !_port.IsOpen) return;
            bool got = _lock.Wait(1500);
            try
            {
                _port.Write(_s.PsuCmdOutputOff + "\n");
                _lastOutput = false;
                Thread.Sleep(Math.Max(50, _s.PsuCmdGapMs));
            }
            catch (Exception)
            {
                // cố gắng hết sức, không ném lỗi
            }
            finally
            {
                if (got) _lock.Release();
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            try
            {
                if (_port.IsOpen && !string.IsNullOrWhiteSpace(_s.PsuCmdLocal))
                {
                    _lock.Wait(1500);
                    _port.Write(_s.PsuCmdLocal + "\n");
                    Thread.Sleep(50);
                }
            }
            catch (Exception) { }
            _disposed = true;
            try { _port.Close(); }
            catch (Exception) { }
            _port.Dispose();
        }
    }
}
