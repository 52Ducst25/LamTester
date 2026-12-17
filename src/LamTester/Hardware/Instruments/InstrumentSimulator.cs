using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace LamTester.Hardware.Instruments
{
    /// <summary>
    /// Thiết bị giả lập: nhận đúng các dòng lệnh mà chương trình gửi cho máy thật rồi trả lời theo bộ lệnh của loại máy đó.
    /// Dùng cho chế độ SIMULATION, xem thử bước, và bài tự kiểm tra (nối qua mạng nội bộ của máy như một thiết bị thật).
    /// </summary>
    public sealed class InstrumentSimulator
    {
        private sealed class Pattern
        {
            public string Key;
            public Regex Rx;
        }

        private readonly object _gate = new object();
        private readonly InstrumentDriver _driver;
        private readonly List<Pattern> _patterns = new List<Pattern>();
        private readonly Dictionary<string, double> _expect = new Dictionary<string, double>();
        private readonly Dictionary<int, double> _volts = new Dictionary<int, double>();
        private readonly Dictionary<int, double> _amps = new Dictionary<int, double>();
        private readonly HashSet<int> _on = new HashSet<int>();
        private readonly List<string> _lines = new List<string>();
        private int _channel = 1;
        private string _error = "";

        public InstrumentSimulator(InstrumentDriver driver)
        {
            _driver = driver;
            Idn = "SIMULATED," + driver.Name + ",0000,1.0";
            Function = "";
            Mode = "";
            foreach (CommandKey k in InstrumentLibrary.Keys)
            {
                foreach (string line in driver.Lines(k.Key))
                {
                    string rx = Regex.Escape(line).Replace(@"\{0}", @"(?<v>\S+)").Replace(@"\{ch0}", @"(?<ch0>\d+)").Replace(@"\{ch}", @"(?<ch>\d+)").Replace(@"\{fn}", @"(?<fn>[A-Z:]+)");
                    _patterns.Add(new Pattern { Key = k.Key, Rx = new Regex("^" + rx + "$", RegexOptions.IgnoreCase) });
                }
            }
        }

        public string Idn { get; set; }
        /// <summary>Chức năng DMM / chế độ tải đang chọn (khóa lệnh, ví dụ Dcv, SetCC).</summary>
        public string Function { get; private set; }
        public string Mode { get; private set; }
        public double Level { get; private set; }

        /// <summary>Giá trị thiết bị sẽ trả về cho 1 phép đo (Read, MeasV, MeasI).</summary>
        public void Expect(string key, double value)
        {
            lock (_gate) _expect[key] = value;
        }

        public bool IsOn(int channel)
        {
            lock (_gate) return _on.Contains(channel);
        }

        /// <summary>Các dòng lệnh đã nhận.</summary>
        public List<string> Received()
        {
            lock (_gate) return _lines.ToList();
        }

        private double Value(string key, double normal)
        {
            double v;
            return _expect.TryGetValue(key, out v) ? v : normal;
        }

        private static string Num(double v)
        {
            return double.IsInfinity(v) ? "9.90000000E+37" : v.ToString("+0.000000E+00;-0.000000E+00", CultureInfo.InvariantCulture);
        }

        /// <summary>Nhận 1 dòng lệnh. Trả về câu trả lời, null = không trả lời.</summary>
        public string Handle(string line)
        {
            lock (_gate)
            {
                line = (line ?? "").Trim();
                if (line.Length == 0) return null;
                _lines.Add(line);
                Match m = null;
                Pattern p = _patterns.FirstOrDefault(x => (m = x.Rx.Match(line)).Success);
                if (p == null)
                {
                    if (_error.Length == 0) _error = "-113,\"Undefined header\"";
                    return null;
                }
                double v;
                double.TryParse(m.Groups["v"].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out v);
                double level;
                switch (p.Key)
                {
                    case "Idn": return Idn;
                    case "Error":
                        string e = _error.Length > 0 ? _error : "0,\"No error\"";
                        _error = "";
                        return e;
                    case "Remote":
                    case "Local":
                    case "Range":
                        return null;
                    case "Select":
                        _channel = m.Groups["ch0"].Success ? int.Parse(m.Groups["ch0"].Value) + 1 : int.Parse(m.Groups["ch"].Value);
                        return null;
                    case "SetV": _volts[_channel] = v; return null;
                    case "SetI": _amps[_channel] = v; return null;
                    case "OutOn": _on.Add(_channel); return null;
                    case "OutOff": _on.Remove(_channel); return null;
                    case "InputOn": _on.Add(1); return null;
                    case "InputOff": _on.Remove(1); return null;
                    case "SetCC":
                    case "SetCV":
                    case "SetCR":
                    case "SetCP":
                        Mode = p.Key;
                        if (m.Groups["v"].Success) Level = v;
                        return null;
                    case "Read": return Num(Value("Read", 0));
                    case "MeasV":
                        if (_driver.Kind == InstrumentKind.Load) return Num(Value("MeasV", 12));
                        return Num(_on.Contains(_channel) ? Value("MeasV", _volts.TryGetValue(_channel, out level) ? level : 0) : 0);
                    case "MeasI":
                        if (_driver.Kind == InstrumentKind.Load) return Num(_on.Contains(1) ? Value("MeasI", Mode == "SetCC" ? Level : 1) : 0);
                        return Num(_on.Contains(_channel) ? Value("MeasI", Math.Min(0.3, _amps.TryGetValue(_channel, out level) ? level : 0.3)) : 0);
                    default:
                        Function = p.Key; // Dcv, Res...
                        return null;
                }
            }
        }
    }

    /// <summary>Đường dây tới thiết bị giả lập trong chương trình.</summary>
    internal sealed class SimLink : InstrumentLink
    {
        private readonly Queue<string> _replies = new Queue<string>();

        public SimLink(InstrumentSimulator device)
        {
            Device = device;
        }

        public InstrumentSimulator Device { get; private set; }

        public override void Write(string line)
        {
            string r = Device.Handle(line);
            if (r != null) _replies.Enqueue(r);
        }

        public override string Read(int timeoutMs, Func<bool> stop)
        {
            if (_replies.Count == 0) throw new TimeoutException("no reply");
            return _replies.Dequeue();
        }

        public override void Discard()
        {
            _replies.Clear();
        }

        public override void Dispose()
        {
        }
    }
}
