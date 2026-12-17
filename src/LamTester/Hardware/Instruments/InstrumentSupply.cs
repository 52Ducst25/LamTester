using System.Threading;
using System.Threading.Tasks;

namespace LamTester.Hardware.Instruments
{
    /// <summary>1 đầu ra của nguồn trong Settings > Instruments, dùng như nguồn OWON của chương trình.</summary>
    internal sealed class InstrumentSupply : IPowerSupply
    {
        private readonly Instrument _x;
        private readonly int _ch;

        public InstrumentSupply(Instrument x, int channel)
        {
            _x = x;
            _ch = channel;
        }

        public string Idn
        {
            get { return _x.Idn; }
        }

        public string PortName
        {
            get { return _x.Config.Address; }
        }

        public bool IsSimulated
        {
            get { return _x.Simulator != null; }
        }

        public bool? LastOutputState
        {
            get { return _x.IsOn(_ch); }
        }

        public Task SetVoltageAsync(double volts)
        {
            return _x.SetLevelAsync("SetV", _ch, volts, CancellationToken.None);
        }

        public Task SetCurrentAsync(double amps)
        {
            return _x.SetLevelAsync("SetI", _ch, amps, CancellationToken.None);
        }

        public Task SetOutputAsync(bool on)
        {
            return _x.SetOutputAsync(_ch, on, CancellationToken.None);
        }

        public Task<double> MeasureVoltageAsync()
        {
            return _x.MeasureAsync("MeasV", _ch, CancellationToken.None);
        }

        public Task<double> MeasureCurrentAsync()
        {
            return _x.MeasureAsync("MeasI", _ch, CancellationToken.None);
        }

        public async Task WriteRawAsync(string command)
        {
            await _x.SendRawAsync(new[] { command }, 3000, CancellationToken.None);
        }

        public Task<string> QueryRawAsync(string command)
        {
            return _x.SendRawAsync(new[] { command }, 3000, CancellationToken.None);
        }

        public void EmergencyOff()
        {
            _x.SafeOff();
        }

        public void Dispose()
        {
            // kết nối do InstrumentHub giữ
        }
    }
}
