using System;
using System.Threading.Tasks;

namespace LamTester.Hardware
{
    /// <summary>Nguồn giả lập: dùng để thử chương trình / đào tạo khi không có máy OWON.</summary>
    public sealed class SimulatedPowerSupply : IPowerSupply
    {
        private readonly Random _rnd = new Random();
        private double _v = 24;
        private double _i = 5;
        private bool _on;
        private DateTime _onAt;

        /// <summary>Thời gian điện áp tăng từ 0 lên mức đặt sau khi bật (ms). 0 = lên ngay. Dùng trong bài tự kiểm tra.</summary>
        public int RampMs { get; set; }

        /// <summary>Điện áp cao nhất ra được, giả lập nguồn chạm giới hạn dòng. 0 = không giới hạn.</summary>
        public double MaxVolts { get; set; }

        public string Idn
        {
            get { return "SIMULATED,SP6101-SIM,0000,1.0"; }
        }

        public string PortName
        {
            get { return "SIM"; }
        }

        public bool IsSimulated
        {
            get { return true; }
        }

        public bool? LastOutputState
        {
            get { return _on; }
        }

        public bool OutputOn
        {
            get { return _on; }
        }

        private static Task Wait()
        {
            return Task.Delay(40);
        }

        public async Task SetVoltageAsync(double volts)
        {
            await Wait();
            _v = volts;
        }

        public async Task SetCurrentAsync(double amps)
        {
            await Wait();
            _i = amps;
        }

        public async Task SetOutputAsync(bool on)
        {
            await Wait();
            if (on && !_on) _onAt = DateTime.Now;
            _on = on;
        }

        public async Task<double> MeasureVoltageAsync()
        {
            await Wait();
            if (!_on) return 0.0;
            double v = _v;
            if (RampMs > 0) v *= Math.Min(1, (DateTime.Now - _onAt).TotalMilliseconds / RampMs);
            if (MaxVolts > 0) v = Math.Min(v, MaxVolts);
            return Math.Round(v + (_rnd.NextDouble() - 0.5) * 0.02, 3);
        }

        public async Task<double> MeasureCurrentAsync()
        {
            await Wait();
            return _on ? Math.Round(Math.Min(_i, 0.32 + _rnd.NextDouble() * 0.04), 3) : 0.0;
        }

        public async Task WriteRawAsync(string command)
        {
            await Wait();
        }

        public async Task<string> QueryRawAsync(string command)
        {
            await Wait();
            string c = (command ?? "").Trim().ToUpperInvariant();
            if (c == "*IDN?") return Idn;
            if (c.StartsWith("MEAS:VOLT")) return (await MeasureVoltageAsync()).ToString("0.000", System.Globalization.CultureInfo.InvariantCulture);
            if (c.StartsWith("MEAS:CURR")) return (await MeasureCurrentAsync()).ToString("0.000", System.Globalization.CultureInfo.InvariantCulture);
            return "OK (simulation)";
        }

        public void EmergencyOff()
        {
            _on = false;
        }

        public void Dispose()
        {
            _on = false;
        }
    }
}
