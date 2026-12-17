using System;
using System.Collections.Generic;
using System.IO.Ports;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using LamTester.Data;
using LamTester.Hardware.Instruments;

namespace LamTester.Hardware
{
    /// <summary>Kết quả quét thiết bị (hiện trên trang "Kiểm tra thiết bị").</summary>
    public class ScanReport
    {
        public ScanReport()
        {
            Ports = new string[0];
            PsuNeeded = true;
            PsuText = "";
            UutText = "";
            Instruments = new List<InstrumentStatus>();
        }

        public bool PsuNeeded { get; set; }
        public bool PsuOk { get; set; }
        public string PsuText { get; set; }
        public bool UutNeeded { get; set; }
        public bool UutOk { get; set; }
        public string UutText { get; set; }
        public string[] Ports { get; set; }
        /// <summary>DMM, tải, nguồn... trong Settings > Instruments mà quy trình cần.</summary>
        public List<InstrumentStatus> Instruments { get; set; }

        public bool AllOk
        {
            get { return (!PsuNeeded || PsuOk) && (!UutNeeded || UutOk) && Instruments.All(i => i.Ok); }
        }
    }

    /// <summary>Giữ kết nối tới nguồn cho cả chương trình. Cổng COM của UUT không được giữ: Termite dùng cổng đó (xem TermiteLink).</summary>
    public class HardwareManager
    {
        public HardwareManager()
        {
            Instruments = new InstrumentHub();
        }

        /// <summary>DMM, tải điện tử, nguồn... khai báo trong Settings > Instruments.</summary>
        public InstrumentHub Instruments { get; private set; }
        public IPowerSupply Psu { get; private set; }
        public TermiteLink Uut { get; private set; }
        public bool Simulated { get; private set; }

        public static bool IsAuto(string port)
        {
            return string.IsNullOrWhiteSpace(port) || port.Trim().Equals("AUTO", StringComparison.OrdinalIgnoreCase);
        }

        public static string[] PortNames()
        {
            try
            {
                return SerialPort.GetPortNames().Distinct()
                    .OrderBy(p => p.Length).ThenBy(p => p, StringComparer.OrdinalIgnoreCase).ToArray();
            }
            catch (Exception)
            {
                return new string[0];
            }
        }

        /// <summary>Mỗi lúc chỉ 1 lần quét (trang Kiểm tra thiết bị và cửa sổ Cài đặt có thể cùng bấm quét).</summary>
        private readonly SemaphoreSlim _scanGate = new SemaphoreSlim(1, 1);

        public Task<ScanReport> ScanAsync(AppSettings s, bool needUut)
        {
            return ScanAsync(s, true, needUut, null);
        }

        /// <summary>Quét nguồn OWON, cổng UUT và các thiết bị đo, mỗi thứ chỉ khi quy trình đang chọn cần.</summary>
        /// <param name="instruments">null = không đụng tới các thiết bị đo.</param>
        public async Task<ScanReport> ScanAsync(AppSettings s, bool needPsu, bool needUut, IList<InstrumentNeed> instruments)
        {
            await _scanGate.WaitAsync();
            try
            {
                if (instruments != null) await Instruments.ReleaseUnusedAsync(s, instruments);
                ScanReport r = await ScanCoreAsync(s, needPsu, needUut);
                if (instruments != null)
                {
                    var used = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    if (needUut && !string.IsNullOrWhiteSpace(s.UutPort)) used[s.UutPort.Trim()] = "the UUT";
                    if (Psu != null && !Psu.IsSimulated) used[Psu.PortName] = "the OWON SP6101 power supply";
                    r.Instruments = await Instruments.ConnectAsync(s, instruments, used);
                }
                return r;
            }
            finally
            {
                _scanGate.Release();
            }
        }

        private async Task<ScanReport> ScanCoreAsync(AppSettings s, bool needPsu, bool needUut)
        {
            var r = new ScanReport();
            r.PsuNeeded = needPsu;
            r.UutNeeded = needUut;
            r.Ports = PortNames();

            if (s.Simulation)
            {
                ReleasePsu();
                await Task.Run(() => ReleaseUut());
                Simulated = true;
                Psu = new SimulatedPowerSupply();
                r.PsuOk = true;
                r.PsuText = "SIMULATION – no real power supply used";
                if (needUut)
                {
                    r.UutOk = true;
                    r.UutText = "SIMULATION – UUT replies come from the procedure";
                }
                return r;
            }

            if (Simulated)
            {
                ReleasePsu();
                Simulated = false;
            }

            // ----- Nguồn -----
            var owon = Psu as OwonPowerSupply;
            // Giữ kết nối cũ chỉ khi vẫn đúng cổng / tốc độ trong cài đặt (Admin có thể vừa đổi)
            bool sameLink = owon != null && owon.IsOpen && owon.BaudRate == s.PsuBaud &&
                            (IsAuto(s.PsuPort) || owon.PortName.Equals(s.PsuPort.Trim(), StringComparison.OrdinalIgnoreCase));
            if (sameLink)
            {
                try
                {
                    string idn = await owon.PingAsync();
                    if (idn.IndexOf(s.PsuIdnMatch ?? "", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        owon.UpdateSettings(s); // lệnh SCPI / thời gian chờ mới
                        r.PsuOk = true;
                        r.PsuText = idn + "  (" + owon.PortName + ")";
                    }
                }
                catch (Exception)
                {
                    // mất kết nối: quét lại
                }
            }

            if (!r.PsuOk) ReleasePsu();
            if (!r.PsuOk && needPsu)
            {
                var candidates = new List<string>();
                if (!IsAuto(s.PsuPort)) candidates.Add(s.PsuPort.Trim());
                else
                {
                    // không gửi *IDN? tới UUT và tới các thiết bị đã khai báo trong Settings > Instruments
                    List<string> skip = InstrumentLibrary.ComPorts(s);
                    skip.Add((s.UutPort ?? "").Trim());
                    candidates.AddRange(r.Ports.Where(p => !skip.Contains(p, StringComparer.OrdinalIgnoreCase)));
                }

                var tried = new List<string>();
                foreach (string port in candidates)
                {
                    string info = "";
                    string portCopy = port;
                    Task<OwonPowerSupply> t = Task.Run(() =>
                    {
                        string i;
                        OwonPowerSupply p = OwonPowerSupply.TryConnect(portCopy, s, out i);
                        info = i;
                        return p;
                    });
                    // Một số cổng ảo (Bluetooth) có thể treo khi mở: bỏ qua sau 4 giây
                    Task done = await Task.WhenAny(t, Task.Delay(4000));
                    if (done == t && t.Result != null)
                    {
                        Psu = t.Result;
                        r.PsuOk = true;
                        r.PsuText = t.Result.Idn + "  (" + port + ")";
                        break;
                    }
                    if (done != t)
                    {
                        info = "no response (blocked while opening the port)";
                        Task cleanup = t.ContinueWith(x => { if (x.Status == TaskStatus.RanToCompletion && x.Result != null) x.Result.Dispose(); });
                    }
                    tried.Add(port + (string.IsNullOrEmpty(info) ? "" : ": " + Shorten(info)));
                }

                if (!r.PsuOk)
                {
                    if (candidates.Count == 0)
                        r.PsuText = "No COM port found. Check the USB cable of the power supply and its driver.";
                    else
                        r.PsuText = "No power supply answered *IDN? with '" + s.PsuIdnMatch + "'. Tried: " + string.Join("; ", tried);
                    if (IsAuto(s.PsuPort))
                    {
                        string held = string.Join(", ", InstrumentLibrary.Instruments(s).Where(i => r.Ports.Contains((i.Address ?? "").Trim(), StringComparer.OrdinalIgnoreCase)).Select(i => i.Address.Trim() + " (" + i.Name + ")"));
                        if (held.Length > 0) r.PsuText += " Not tried, used in Settings > Instruments: " + held + ".";
                    }
                }
            }

            // ----- Cổng UUT -----
            if (needUut)
            {
                string up = (s.UutPort ?? "").Trim();
                await Task.Run(() => ReleaseUut());
                if (up.Length == 0)
                {
                    r.UutText = "UUT COM port not selected (Admin: Settings > UUT COM port).";
                }
                else if (Psu != null && !Psu.IsSimulated && up.Equals(Psu.PortName, StringComparison.OrdinalIgnoreCase))
                {
                    r.UutText = up + " is the port of the power supply. Select another UUT port in Settings.";
                }
                else if (!r.Ports.Any(p => p.Equals(up, StringComparison.OrdinalIgnoreCase)))
                {
                    r.UutText = "Port not found: " + up + ". Check the RS232-USB cable.";
                }
                else
                {
                    string text = "";
                    r.UutOk = await Task.Run(() => TermiteLink.CheckReady(up, s.UutBaud, out text));
                    r.UutText = text;
                    if (r.UutOk) Uut = new TermiteLink(up, s.UutBaud, s.TermiteLineEnding);
                }
            }
            return r;
        }

        private static string Shorten(string s)
        {
            s = (s ?? "").Replace("\r", " ").Replace("\n", " ").Trim();
            return s.Length > 60 ? s.Substring(0, 60) + "…" : s;
        }

        private void ReleasePsu()
        {
            if (Psu == null) return;
            // không để nguồn BẬT khi bỏ kết nối (kết nối mới sẽ không biết đầu ra đang bật)
            try { Psu.EmergencyOff(); }
            catch (Exception) { }
            try { Psu.Dispose(); }
            catch (Exception) { }
            Psu = null;
        }

        private void ReleaseUut()
        {
            if (Uut == null) return;
            try { Uut.Dispose(); }
            catch (Exception) { }
            Uut = null;
        }

        /// <summary>Tắt ngay output nguồn OWON, mọi nguồn khác và tải điện tử (dừng khẩn, lỗi, hết test, thoát).</summary>
        public void EmergencyOff()
        {
            Task others = Task.Run(() => Instruments.AllOff());
            IPowerSupply p = Psu;
            try { if (p != null) p.EmergencyOff(); }
            catch (Exception) { }
            try { others.Wait(3500); }
            catch (AggregateException) { }
        }

        /// <summary>Nguồn / tải mà chương trình đã bật và lệnh tắt không gửi được. "" = đã tắt hết.</summary>
        public string StillOn()
        {
            List<string> l = Instruments.StillOn();
            if (Psu != null && Psu.LastOutputState == true) l.Insert(0, InstrumentLibrary.MainSupply);
            return string.Join(", ", l);
        }

        /// <summary>Câu báo khi lệnh tắt không gửi được hoặc máy không trả lời nữa.</summary>
        public static string NotOffText(string names)
        {
            return "No answer to the OFF command from: " + names + ".\nThe output may still be ON. Switch it off by hand before you touch the board.";
        }

        public void Shutdown()
        {
            EmergencyOff();
            Instruments.ReleaseAll();
            ReleasePsu();
            ReleaseUut();
        }
    }
}
