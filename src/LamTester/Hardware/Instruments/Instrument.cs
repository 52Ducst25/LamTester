using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace LamTester.Hardware.Instruments
{
    public enum DmmFunction
    {
        [Description("DC voltage")] VoltageDC,
        [Description("AC voltage")] VoltageAC,
        [Description("DC current")] CurrentDC,
        [Description("AC current")] CurrentAC,
        [Description("Resistance (2-wire)")] Resistance2W,
        [Description("Resistance (4-wire)")] Resistance4W,
        [Description("Continuity")] Continuity,
        [Description("Diode")] Diode,
        [Description("Frequency")] Frequency,
        [Description("Period")] Period,
        [Description("Capacitance")] Capacitance,
        [Description("Temperature")] Temperature
    }

    public enum LoadMode
    {
        [Description("CC")] ConstantCurrent,
        [Description("CV")] ConstantVoltage,
        [Description("CR")] ConstantResistance,
        [Description("CP")] ConstantPower
    }

    /// <summary>1 thiết bị đo đang nối: gửi lệnh theo bộ lệnh của loại máy (InstrumentDriver). Mọi lệnh chạy ở luồng nền, mỗi lúc 1 lệnh.</summary>
    public sealed class Instrument : IDisposable
    {
        /// <summary>DMM báo quá thang đo / hở mạch.</summary>
        public const double Overload = double.PositiveInfinity;
        private const int IdnTimeout = 1500;
        private const int ReplyTimeout = 3000;
        private const int ReadTimeout = 8000; // đo tụ điện hoặc điện trở lớn có thể mất vài giây

        private static readonly Regex NumberRx = new Regex(@"[-+]?\d+(\.\d*)?([eE][-+]?\d+)?", RegexOptions.Compiled);

        private readonly InstrumentLink _link;
        private readonly SemaphoreSlim _lock = new SemaphoreSlim(1, 1);
        private readonly Dictionary<int, bool> _on = new Dictionary<int, bool>();
        private volatile bool _stop;
        /// <summary>Đã gửi lệnh tự viết (module SCPI command) tới tải / nguồn: đầu ra có thể đang BẬT mà _on không biết.</summary>
        private volatile bool _raw;
        private volatile bool _disposed;
        private bool _asksErrors;

        private Instrument(InstrumentConfig config, InstrumentDriver driver, InstrumentLink link)
        {
            Config = config;
            Driver = driver;
            _link = link;
            Idn = "";
            _asksErrors = driver.Get("Error").Length > 0;
        }

        public InstrumentConfig Config { get; private set; }
        public InstrumentDriver Driver { get; private set; }
        public string Idn { get; private set; }

        public string Name
        {
            get { return Config.Name; }
        }

        /// <summary>null = thiết bị thật.</summary>
        public InstrumentSimulator Simulator
        {
            get
            {
                var s = _link as SimLink;
                return s == null ? null : s.Device;
            }
        }

        // ------------------------------------------------------------------ Kết nối

        /// <summary>Mở kết nối, hỏi *IDN?, đưa tải / nguồn về trạng thái TẮT. Chạy đồng bộ (gọi từ luồng nền). Lỗi thì ném ngoại lệ.</summary>
        public static Instrument Open(InstrumentConfig config, InstrumentDriver driver)
        {
            return Start(config, driver, InstrumentLink.Open(config.Address, driver, config.Baud));
        }

        public static Instrument OpenSimulated(InstrumentConfig config, InstrumentDriver driver)
        {
            return Start(config, driver, new SimLink(new InstrumentSimulator(driver)));
        }

        private static Instrument Start(InstrumentConfig config, InstrumentDriver driver, InstrumentLink link)
        {
            var x = new Instrument(config, driver, link);
            bool ok = false;
            try
            {
                link.Discard();
                if (link.NeedsRemote) x.Send("Remote", true, null, 1, null, null);
                x.Idn = x.AskIdn();
                string match = (config.Match ?? "").Trim();
                if (match.Length > 0 && x.Idn.IndexOf(match, StringComparison.OrdinalIgnoreCase) < 0)
                    throw new IOException("wrong instrument: the *IDN? reply is '" + x.Idn + "', it does not contain '" + match + "'");
                x.ClearErrors(null);
                // Đưa tải / nguồn về trạng thái đã biết (TẮT). Máy từ chối lệnh TẮT thì không dùng được: sau này không tắt khẩn được.
                x.SendOff(false);
                x.CheckErrors("switch off", null);
                ok = true;
                return x;
            }
            finally
            {
                if (!ok) link.Dispose();
            }
        }

        private string AskIdn()
        {
            string[] lines = Driver.Lines("Idn");
            if (lines.Length == 0) return "(no identification command)";
            try
            {
                return SendLine(lines[0], IdnTimeout, null);
            }
            catch (TimeoutException)
            {
                return SendLine(lines[0], IdnTimeout, null); // một số máy bỏ qua lệnh đầu tiên sau khi mở cổng
            }
        }

        /// <summary>Hỏi lại *IDN? để chắc thiết bị còn nối.</summary>
        public Task<string> PingAsync()
        {
            return Run(() => Idn = AskIdn(), CancellationToken.None);
        }

        // ------------------------------------------------------------------ Gửi lệnh

        private async Task<T> Run<T>(Func<T> work, CancellationToken ct)
        {
            if (_disposed) throw new ObjectDisposedException(Name, Name + " is disconnected");
            await _lock.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                return await Task.Run(() =>
                {
                    ct.ThrowIfCancellationRequested();
                    return work();
                }).ConfigureAwait(false);
            }
            finally
            {
                _lock.Release();
            }
        }

        private Func<bool> Stop(CancellationToken ct)
        {
            return () => _stop || ct.IsCancellationRequested;
        }

        private void Pause(int ms, Func<bool> stop)
        {
            if (Simulator != null) return;
            while (ms > 0)
            {
                if (stop != null && stop()) throw new OperationCanceledException();
                Thread.Sleep(Math.Min(50, ms));
                ms -= 50;
            }
        }

        /// <summary>Lệnh có dấu ? ở cuối tên lệnh là câu hỏi (máy sẽ trả lời): "MEAS:VOLT?", "MEAS:VOLT? (@1)", "VOLT 5;VOLT?".</summary>
        public static bool IsQuery(string line)
        {
            return (line ?? "").Split(';').Any(p => p.Trim().Split(' ')[0].EndsWith("?"));
        }

        /// <summary>Gửi 1 dòng. Câu hỏi thì trả về câu trả lời, lệnh thường thì trả về null.</summary>
        private string SendLine(string line, int timeoutMs, Func<bool> stop)
        {
            bool query = IsQuery(line);
            if (query) _link.Discard();
            _link.Write(line);
            string reply = null;
            if (query)
            {
                try
                {
                    reply = _link.Read(timeoutMs, stop);
                }
                catch (TimeoutException)
                {
                    throw new TimeoutException(Name + " did not answer the command " + line);
                }
            }
            if (Driver.GapMs > 0) Pause(Driver.GapMs, null);
            return reply;
        }

        /// <summary>Gửi các lệnh của 1 việc trong bộ lệnh. Trả về câu trả lời cuối cùng (nếu có).</summary>
        private string Send(string key, bool optional, double? value, int channel, string function, Func<bool> stop)
        {
            string[] lines = Driver.Lines(key);
            if (lines.Length == 0)
            {
                if (optional) return null;
                CommandKey k = InstrumentLibrary.Keys.FirstOrDefault(x => x.Key == key);
                throw new NotSupportedException(Name + " (" + Driver.Name + ") has no command for \"" + (k == null ? key : k.Text) + "\". Admin: Settings > Instruments > Command library.");
            }
            string reply = null;
            foreach (string l in lines)
            {
                string line = l.Replace("{ch0}", (channel - 1).ToString()).Replace("{ch}", channel.ToString()).Replace("{fn}", function ?? "");
                if (value.HasValue) line = line.Replace("{0}", value.Value.ToString("0.######", CultureInfo.InvariantCulture));
                reply = SendLine(line, key == "Read" ? ReadTimeout : ReplyTimeout, stop) ?? reply;
            }
            return reply;
        }

        private static int ErrorCode(string reply)
        {
            Match m = Regex.Match(reply ?? "", @"^\s*([-+]?\d+)");
            int code;
            return m.Success && int.TryParse(m.Groups[1].Value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out code) ? code : 0;
        }

        /// <summary>Đọc hết hàng đợi lỗi. Trả về lỗi đầu tiên, "" = không có lỗi.</summary>
        private string ClearErrors(Func<bool> stop)
        {
            string first = "";
            for (int i = 0; _asksErrors && i < 20; i++)
            {
                string r;
                try
                {
                    r = Send("Error", true, null, 1, null, stop);
                }
                catch (TimeoutException)
                {
                    _asksErrors = false; // máy không có lệnh hỏi lỗi
                    break;
                }
                if (ErrorCode(r) == 0) break;
                if (first.Length == 0) first = r.Trim();
            }
            return first;
        }

        /// <summary>Máy từ chối lệnh vừa gửi (sai lệnh, ngoài dải...) → báo lỗi ngay, không đo tiếp bằng chức năng / mức đặt cũ.</summary>
        private void CheckErrors(string what, Func<bool> stop)
        {
            string e = ClearErrors(stop);
            if (e.Length > 0) throw new InvalidOperationException(Name + " did not accept the command (" + what + "): " + e);
        }

        /// <summary>Số trong câu trả lời. Quá thang (9.9E37, 1E9, "OL") → Overload.</summary>
        public static double ParseReading(string text)
        {
            Match m = NumberRx.Match(text ?? "");
            double v;
            if (m.Success && double.TryParse(m.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out v)) return Math.Abs(v) >= 1e9 ? Overload : v;
            if (Regex.IsMatch(text ?? "", "OL|OVER|OVL", RegexOptions.IgnoreCase)) return Overload;
            throw new FormatException("The reply is not a number: '" + text + "'");
        }

        private double Number(string key, int channel, Func<bool> stop)
        {
            double v = ParseReading(Send(key, false, null, channel, null, stop));
            if (double.IsInfinity(v)) throw new FormatException(Name + ": the reading is out of range");
            return v;
        }

        /// <summary>Module "SCPI command": gửi các dòng lệnh tự do, trả về câu trả lời của câu hỏi cuối cùng ("" = không có câu hỏi nào).</summary>
        public Task<string> SendRawAsync(IEnumerable<string> lines, int timeoutMs, CancellationToken ct)
        {
            return Run(() =>
            {
                string reply = "";
                foreach (string l in lines)
                {
                    ct.ThrowIfCancellationRequested();
                    if (!IsQuery(l) && (Driver.Kind == InstrumentKind.Load || Driver.Kind == InstrumentKind.Supply)) _raw = true;
                    reply = SendLine(l, timeoutMs, Stop(ct)) ?? reply;
                }
                return reply;
            }, ct);
        }

        // ------------------------------------------------------------------ DMM

        private static readonly Dictionary<DmmFunction, string[]> Functions = new Dictionary<DmmFunction, string[]>
        {
            // khóa lệnh, tên chức năng trong lệnh chọn thang ("" = không có thang), đơn vị
            { DmmFunction.VoltageDC, new[] { "Dcv", "VOLT:DC", "V" } },
            { DmmFunction.VoltageAC, new[] { "Acv", "VOLT:AC", "V" } },
            { DmmFunction.CurrentDC, new[] { "Dci", "CURR:DC", "A" } },
            { DmmFunction.CurrentAC, new[] { "Aci", "CURR:AC", "A" } },
            { DmmFunction.Resistance2W, new[] { "Res", "RES", "Ω" } },
            { DmmFunction.Resistance4W, new[] { "Fres", "FRES", "Ω" } },
            { DmmFunction.Continuity, new[] { "Cont", "", "Ω" } },
            { DmmFunction.Diode, new[] { "Diod", "", "V" } },
            { DmmFunction.Frequency, new[] { "Freq", "", "Hz" } },
            { DmmFunction.Period, new[] { "Per", "", "s" } },
            { DmmFunction.Capacitance, new[] { "Cap", "CAP", "F" } },
            { DmmFunction.Temperature, new[] { "Temp", "", "°C" } }
        };

        public static string BaseUnit(DmmFunction f)
        {
            return Functions[f][2];
        }

        /// <summary>Chọn chức năng đo. range trống = tự chọn thang.</summary>
        public Task SetFunctionAsync(DmmFunction f, string range, CancellationToken ct)
        {
            return Run(() =>
            {
                string[] info = Functions[f];
                Send(info[0], false, null, 1, info[1], Stop(ct));
                range = (range ?? "").Trim();
                if (range.Length > 0)
                {
                    if (info[1].Length == 0) throw new NotSupportedException("This DMM function has no range: leave Range empty");
                    string[] lines = Driver.Lines("Range");
                    if (lines.Length == 0) throw new NotSupportedException(Name + " (" + Driver.Name + ") has no command for a fixed range");
                    foreach (string l in lines) SendLine(l.Replace("{fn}", info[1]).Replace("{0}", range), ReplyTimeout, Stop(ct));
                }
                CheckErrors("select function", Stop(ct));
                Pause(Driver.SwitchMs, Stop(ct));
                return 0;
            }, ct);
        }

        /// <summary>Đọc 1 số đo (đơn vị gốc V, A, Ω...). Overload = quá thang / hở mạch.</summary>
        public Task<double> ReadAsync(CancellationToken ct)
        {
            return Run(() => ParseReading(Send("Read", false, null, 1, null, Stop(ct))), ct);
        }

        // ------------------------------------------------------------------ Tải điện tử

        /// <summary>Tắt tải rồi đặt chế độ + mức.</summary>
        public Task SetLoadAsync(LoadMode mode, double level, CancellationToken ct)
        {
            return Run(() =>
            {
                Send("InputOff", false, null, 1, null, Stop(ct));
                _on[1] = false;
                string key = mode == LoadMode.ConstantCurrent ? "SetCC" : mode == LoadMode.ConstantVoltage ? "SetCV" : mode == LoadMode.ConstantResistance ? "SetCR" : "SetCP";
                Send(key, false, level, 1, null, Stop(ct));
                CheckErrors("set the load", Stop(ct));
                return 0;
            }, ct);
        }

        public Task SetInputAsync(bool on, CancellationToken ct)
        {
            return Run(() =>
            {
                if (on) _on[1] = true; // ghi trước: gửi lỗi giữa chừng vẫn coi là có thể đang BẬT
                Send(on ? "InputOn" : "InputOff", false, null, 1, null, Stop(ct));
                _on[1] = on;
                CheckErrors(on ? "load ON" : "load OFF", Stop(ct));
                return 0;
            }, ct);
        }

        // ------------------------------------------------------------------ Nguồn

        private void SelectChannel(int channel, Func<bool> stop)
        {
            if (channel < 1 || channel > Math.Max(1, Driver.Channels))
                throw new ArgumentException(Name + " (" + Driver.Name + ") has no channel " + channel);
            if (Driver.Channels > 1) Send("Select", false, null, channel, null, stop);
        }

        public Task SetLevelAsync(string key, int channel, double value, CancellationToken ct)
        {
            return Run(() =>
            {
                SelectChannel(channel, Stop(ct));
                Send(key, false, value, channel, null, Stop(ct));
                CheckErrors(key == "SetV" ? "set the voltage" : "set the current limit", Stop(ct));
                return 0;
            }, ct);
        }

        public Task SetOutputAsync(int channel, bool on, CancellationToken ct)
        {
            return Run(() =>
            {
                SelectChannel(channel, Stop(ct));
                if (on) _on[channel] = true;
                Send(on ? "OutOn" : "OutOff", false, null, channel, null, Stop(ct));
                _on[channel] = on;
                CheckErrors(on ? "output ON" : "output OFF", Stop(ct));
                return 0;
            }, ct);
        }

        // ------------------------------------------------------------------ Tải + nguồn

        /// <summary>Đo điện áp (MeasV) hoặc dòng (MeasI) tại tải / nguồn.</summary>
        public Task<double> MeasureAsync(string key, int channel, CancellationToken ct)
        {
            return Run(() =>
            {
                if (Driver.Kind == InstrumentKind.Supply) SelectChannel(channel, Stop(ct));
                return Number(key, channel, Stop(ct));
            }, ct);
        }

        /// <summary>true = chương trình đã bật tải / đầu ra này; false = đã tắt.</summary>
        public bool IsOn(int channel)
        {
            bool on;
            return _on.TryGetValue(channel, out on) && on;
        }

        /// <summary>Có thể đang BẬT: chương trình đã bật mà chưa tắt được.</summary>
        public bool MayBeOn
        {
            get { return _raw || Enumerable.Range(1, Math.Max(1, Driver.Channels)).Any(IsOn); }
        }

        /// <param name="quiet">true = bỏ qua lỗi của từng kênh để vẫn tắt được các kênh còn lại.</param>
        private void SendOff(bool quiet)
        {
            if (Driver.Kind != InstrumentKind.Load && Driver.Kind != InstrumentKind.Supply) return;
            bool supply = Driver.Kind == InstrumentKind.Supply, all = true;
            for (int ch = 1; ch <= (supply ? Math.Max(1, Driver.Channels) : 1); ch++)
            {
                try
                {
                    if (supply) SelectChannel(ch, null);
                    Send(supply ? "OutOff" : "InputOff", false, null, ch, null, null);
                    _on[ch] = false; // gửi lỗi thì vẫn coi là đang BẬT, để báo người test tắt tay
                }
                catch (Exception)
                {
                    if (!quiet) throw;
                    all = false;
                }
            }
            if (all) _raw = false;
        }

        /// <summary>Sau lệnh tắt: hỏi lại 1 câu ngắn. Tuột cáp RS232 / LAN thì lệnh tắt vẫn "gửi được" nhưng máy không nhận.</summary>
        private bool Answers(bool locked)
        {
            string[] idn = Driver.Lines("Idn");
            if (Simulator != null || idn.Length == 0) return true;
            if (!locked) return false;
            try
            {
                SendLine(idn[0], 1000, null);
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>Tắt tải / nguồn ngay (POWER OFF, kết thúc hoặc dừng test, thoát). Lệnh đang chờ trả lời bị bỏ. Không ném lỗi.</summary>
        public void SafeOff()
        {
            if (_disposed || Driver.Kind == InstrumentKind.DMM || Driver.Kind == InstrumentKind.Other) return;
            _stop = true;
            bool got = _lock.Wait(1500);
            _stop = false;
            try
            {
                List<int> on = Enumerable.Range(1, Math.Max(1, Driver.Channels)).Where(IsOn).ToList();
                bool raw = _raw;
                SendOff(true);
                if ((on.Count > 0 || raw) && !Answers(got))
                {
                    foreach (int ch in on) _on[ch] = true;
                    _raw = raw;
                }
            }
            finally
            {
                if (got) _lock.Release();
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            SafeOff();
            bool got = _lock.Wait(1500);
            _disposed = true;
            try
            {
                if (_link.NeedsRemote) Send("Local", true, null, 1, null, null);
            }
            catch (Exception) { }
            try { _link.Dispose(); }
            catch (Exception) { }
            if (got) _lock.Release();
        }
    }
}
