using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using LamTester.Data;
using LamTester.Hardware;
using LamTester.Hardware.Instruments;
using LamTester.Model;
using LamTester.Modules;
using LamTester.Reports;
using LamTester.UI;
using LamTester.UI.Pages;

namespace LamTester
{
    /// <summary>Tự kiểm tra phần thiết bị đo (DMM, tải điện tử, nguồn, lệnh SCPI). Thiết bị giả chạy trên mạng nội bộ của máy (127.0.0.1),
    /// nên đường gửi / nhận lệnh giống hệt thiết bị LAN thật. Không mở cổng COM nào.</summary>
    internal static partial class SelfTest
    {
        /// <summary>Thiết bị giả nghe ở 127.0.0.1, trả lời bằng InstrumentSimulator.</summary>
        private sealed class FakeInstrument : IDisposable
        {
            private readonly TcpListener _listener;
            private readonly List<TcpClient> _clients = new List<TcpClient>();
            private volatile bool _closed;

            public readonly InstrumentSimulator Device;
            public volatile bool Echo, Silent;
            public volatile int DelayMs;

            public FakeInstrument(InstrumentDriver driver, int port = 0)
            {
                Device = new InstrumentSimulator(driver);
                Device.Idn = "FAKE," + driver.Name + ",SN12345,1.0";
                _listener = new TcpListener(IPAddress.Loopback, port);
                _listener.Start();
                new Thread(Accept) { IsBackground = true }.Start();
            }

            public int Port
            {
                get { return ((IPEndPoint)_listener.LocalEndpoint).Port; }
            }

            public string Address
            {
                get { return "127.0.0.1:" + Port; }
            }

            private void Accept()
            {
                try
                {
                    while (!_closed)
                    {
                        TcpClient c = _listener.AcceptTcpClient();
                        lock (_clients) _clients.Add(c);
                        new Thread(() => Serve(c)) { IsBackground = true }.Start();
                    }
                }
                catch (Exception) { } // đã đóng
            }

            private void Serve(TcpClient c)
            {
                try
                {
                    NetworkStream s = c.GetStream();
                    var line = new StringBuilder();
                    int b;
                    while ((b = s.ReadByte()) >= 0)
                    {
                        if (Echo) s.WriteByte((byte)b);
                        if (b != '\n' && b != '\r') { line.Append((char)b); continue; }
                        if (line.Length == 0) continue;
                        string reply = Device.Handle(line.ToString());
                        line.Clear();
                        if (reply == null || Silent) continue;
                        if (DelayMs > 0) Thread.Sleep(DelayMs);
                        byte[] data = Encoding.ASCII.GetBytes(reply + "\r\n");
                        s.Write(data, 0, data.Length);
                    }
                }
                catch (Exception) { } // chương trình đã ngắt kết nối
            }

            public void Dispose()
            {
                _closed = true;
                _listener.Stop();
                lock (_clients) foreach (TcpClient c in _clients) c.Close();
            }
        }

        /// <summary>Chờ việc chạy nền xong mà giao diện vẫn xử lý thông điệp. Trả về câu lỗi, "" = không lỗi.</summary>
        private static string WaitFor(System.Threading.Tasks.Task t)
        {
            var sw = Stopwatch.StartNew();
            while (!t.IsCompleted && sw.ElapsedMilliseconds < 30000) Pump(10);
            if (!t.IsCompleted) return "quá 30 giây";
            return t.IsFaulted ? t.Exception.GetBaseException().Message : (t.IsCanceled ? "cancelled" : "");
        }

        private static InstrumentDriver Driver(string startsWith)
        {
            InstrumentDriver d = InstrumentLibrary.BuiltIn().First(x => x.Name.StartsWith(startsWith));
            d.SwitchMs = 0;
            return d;
        }

        /// <summary>Chạy 1 module, đợi xong. during: gọi 1 lần sau duringMs.</summary>
        private static List<ModuleResult> RunModule(StepModule m, RunContext ctx, int duringMs, Action<ModuleView> during, out long ms, out string screen, out bool complete)
        {
            using (var host = new Form())
            {
                host.Size = new Size(1000, 400);
                using (ModuleView view = m.CreateView(ctx))
                {
                    view.Dock = DockStyle.Top;
                    host.Controls.Add(view);
                    host.Show();
                    var sw = Stopwatch.StartNew();
                    System.Threading.Tasks.Task task = view.RunAutoAsync();
                    while (!task.IsCompleted && sw.ElapsedMilliseconds < 25000)
                    {
                        Pump(20);
                        if (during != null && sw.ElapsedMilliseconds >= duringMs) { during(view); during = null; }
                    }
                    ms = sw.ElapsedMilliseconds;
                    screen = string.Join(" | ", UiUtil.FindAll<Label>(view).Where(x => x.Visible).Select(x => x.Text).Where(x => x.Length > 0));
                    complete = view.IsComplete;
                    host.Hide();
                    return view.GetResults();
                }
            }
        }

        private static string Show(IEnumerable<ModuleResult> r)
        {
            return string.Join("; ", r.Select(x => x.Label + " [" + x.Expected + "] = " + x.Measured + " " + x.Unit + " " + x.Result));
        }

        private static void InstrumentTests()
        {
            Log.AppendLine("--- Thiết bị đo: DMM, tải điện tử, nguồn lập trình, lệnh SCPI (thiết bị giả trên 127.0.0.1)");
            string back = AppPaths.BaseDir;
            AppSettings backSettings = Session.Settings;
            User backUser = Session.CurrentUser;
            NewStation(Path.Combine(_out, "baseI"), "TRAM-I", "adminI", "adminI");
            try
            {
                LibraryTests();
                TransportTests();
                VisaTests();
                InstrumentModuleTests();
                InstrumentUiTests();
            }
            finally
            {
                Session.Hardware.Instruments.ReleaseAll();
                UseStation(back);
                Session.Settings = backSettings;
                Session.CurrentUser = backUser;
            }
        }

        // ------------------------------------------------------------------ thư viện lệnh

        private static void LibraryTests()
        {
            List<InstrumentDriver> all = InstrumentLibrary.BuiltIn();
            string xml = InstrumentLibrary.ToXml(all);
            var s = new AppSettings { InstrumentDriversXml = xml };
            Check(all.Count >= 15 && all.Select(d => d.Name).Distinct().Count() == all.Count && all.All(d => d.Note.Length > 0) && xml.IndexOfAny(new[] { '\r', '\n' }) < 0 &&
                  InstrumentLibrary.ToXml(InstrumentLibrary.Custom(s)) == xml, "Thư viện lệnh: " + all.Count + " loại máy, lưu / đọc lại giống hệt, nằm trên 1 dòng");
            var missing = new List<string>();
            foreach (InstrumentDriver d in all)
            {
                string[] must = d.Kind == InstrumentKind.DMM ? new[] { "Idn", "Dcv", "Acv", "Dci", "Res", "Read" }
                    : d.Kind == InstrumentKind.Load ? new[] { "Idn", "SetCC", "SetCV", "SetCR", "SetCP", "InputOn", "InputOff", "MeasV", "MeasI" }
                    : d.Kind == InstrumentKind.Supply ? new[] { "Idn", "SetV", "SetI", "OutOn", "OutOff", "MeasV", "MeasI" } : new[] { "Idn" };
                missing.AddRange(must.Where(k => d.Get(k).Length == 0).Select(k => d.Name + "/" + k));
                missing.AddRange(d.Commands.Where(c => !InstrumentLibrary.Keys.Any(k => k.Key == c.Key && k.For(d.Kind))).Select(c => d.Name + "/" + c.Key + "?"));
                if (d.Channels > 1 && d.Get("Select").Length == 0) missing.Add(d.Name + "/Select");
            }
            Check(missing.Count == 0, "Mỗi loại máy có đủ lệnh cần thiết " + string.Join(", ", missing));

            InstrumentDriver mine = all.First(d => d.Kind == InstrumentKind.DMM);
            mine.Set("Read", "FETCH?");
            s.InstrumentDriversXml = InstrumentLibrary.ToXml(new[] { mine });
            Check(InstrumentLibrary.Drivers(s).Count == all.Count && InstrumentLibrary.Drivers(s).First(d => d.Name == mine.Name).Get("Read") == "FETCH?", "Bộ lệnh Admin sửa được dùng thay bộ có sẵn cùng tên");
            s.InstrumentDriversXml = "<Drivers><hỏng";
            Check(InstrumentLibrary.Drivers(s).Count == all.Count, "Dữ liệu thư viện bị hỏng: vẫn dùng được bộ có sẵn");

            string[] good = { "COM5", "com12", "192.168.1.50", "192.168.1.50:5025", "dmm-line1.local:5025", "USB0::0x05E6::0x6500::123::INSTR", "GPIB0::16::INSTR" };
            string[] bad = { "", "COM", "COM 5", "COM5:9600", "192.168.1.50:99999", "a b", "192.168.1.50:" };
            Check(good.All(a => InstrumentLink.CheckAddress(a) == null) && bad.All(a => InstrumentLink.CheckAddress(a) != null), "Nhận ra địa chỉ COM / LAN / VISA, báo địa chỉ viết sai");
            Check(Math.Abs(Instrument.ParseReading("+1.23456E-03") - 0.00123456) < 1e-12 && Instrument.ParseReading(" 23.98 V") == 23.98 && double.IsInfinity(Instrument.ParseReading("+9.90000000E+37")) &&
                  double.IsInfinity(Instrument.ParseReading("1E+9")) && double.IsInfinity(Instrument.ParseReading("OL")), "Đọc số đo, nhận ra quá thang (OL)");
            Check(Instrument.IsQuery("*IDN?") && Instrument.IsQuery("MEAS:VOLT? (@1)") && Instrument.IsQuery("VOLT 5;VOLT?") && !Instrument.IsQuery("DISP:TEXT \"OK?\"") && !Instrument.IsQuery("OUTP ON"), "Phân biệt câu hỏi và lệnh");
            double k1, k2, k3, k4, k5;
            Check(DmmModule.TryScale("mV", "V", out k1) && k1 == 1e-3 && DmmModule.TryScale("kohm", "Ω", out k2) && k2 == 1e3 && DmmModule.TryScale("µA", "A", out k3) && k3 == 1e-6 &&
                  DmmModule.TryScale("MΩ", "Ω", out k4) && k4 == 1e6 && !DmmModule.TryScale("mA", "V", out k5) && !DmmModule.TryScale("xV", "V", out k5), "Đổi đơn vị mV, kΩ, µA...; đơn vị không hợp thì từ chối");
        }

        // ------------------------------------------------------------------ gửi / nhận lệnh

        private static void TransportTests()
        {
            CancellationToken none = CancellationToken.None;
            var problems = new List<string>();
            int tried = 0;
            foreach (string name in InstrumentLibrary.BuiltIn().Select(d => d.Name))
            {
                InstrumentDriver d = Driver(name);
                using (var fake = new FakeInstrument(d) { Echo = d.Echo })
                {
                    Instrument x = null;
                    try
                    {
                        System.Threading.Tasks.Task<Instrument> open = System.Threading.Tasks.Task.Run(() => Instrument.Open(new InstrumentConfig { Alias = "T1", Driver = name, Address = fake.Address, Match = "sn12345" }, d));
                        string e = WaitFor(open);
                        if (e.Length > 0) { problems.Add(name + ": " + e); continue; }
                        x = open.Result;
                        if (d.Kind == InstrumentKind.DMM)
                        {
                            foreach (DmmFunction f in Enum.GetValues(typeof(DmmFunction)))
                            {
                                fake.Device.Expect("Read", 1.5);
                                e = WaitFor(x.SetFunctionAsync(f, f == DmmFunction.VoltageDC ? "10" : "", none));
                                if (e.Contains("has no command")) continue; // máy này không có chức năng đó
                                System.Threading.Tasks.Task<double> r = x.ReadAsync(none);
                                if (e.Length == 0) e = WaitFor(r);
                                if (e.Length > 0 || r.Result != 1.5) problems.Add(name + " " + f + ": " + e);
                                tried++;
                            }
                        }
                        else if (d.Kind == InstrumentKind.Load)
                        {
                            foreach (LoadMode m in Enum.GetValues(typeof(LoadMode)))
                            {
                                e = WaitFor(x.SetLoadAsync(m, 2.5, none)) + WaitFor(x.SetInputAsync(true, none));
                                System.Threading.Tasks.Task<double> v = x.MeasureAsync("MeasV", 1, none), i = x.MeasureAsync("MeasI", 1, none);
                                e += WaitFor(v) + WaitFor(i);
                                if (e.Length > 0 || fake.Device.Level != 2.5 || !fake.Device.IsOn(1) || v.Result != 12) problems.Add(name + " " + m + ": " + e);
                                tried++;
                            }
                        }
                        else if (d.Kind == InstrumentKind.Supply)
                        {
                            for (int ch = 1; ch <= d.Channels; ch++)
                            {
                                e = WaitFor(x.SetLevelAsync("SetV", ch, 3.3 + ch, none)) + WaitFor(x.SetLevelAsync("SetI", ch, 0.5, none)) + WaitFor(x.SetOutputAsync(ch, true, none));
                                System.Threading.Tasks.Task<double> v = x.MeasureAsync("MeasV", ch, none);
                                e += WaitFor(v);
                                if (e.Length > 0 || Math.Abs(v.Result - 3.3 - ch) > 1e-6 || !fake.Device.IsOn(ch)) problems.Add(name + " CH" + ch + ": " + e);
                                tried++;
                            }
                        }
                        WaitFor(System.Threading.Tasks.Task.Run(() => x.SafeOff()));
                        if (Enumerable.Range(1, 4).Any(ch => fake.Device.IsOn(ch))) problems.Add(name + ": không tắt hết");
                    }
                    finally
                    {
                        if (x != null) x.Dispose();
                    }
                }
            }
            Check(problems.Count == 0 && tried > 60, "Mọi loại máy trong thư viện: gửi lệnh, đọc số đo, tắt hết đầu ra (" + tried + " phép thử) " + string.Join("; ", problems));
        }

        /// <summary>Gọi thư viện VISA. Máy không cài VISA: chỉ kiểm tra câu báo lỗi; có file VISA giả (biến môi trường LAMTESTER_VISA) thì thử gửi / nhận.</summary>
        private static void VisaTests()
        {
            string dll = Environment.GetEnvironmentVariable("LAMTESTER_VISA");
            if (string.IsNullOrEmpty(dll) || !File.Exists(dll))
            {
                Note("Không có file VISA giả: bỏ qua phần thử gọi VISA");
                return;
            }
            VisaNative.DllOverride = dll;
            InstrumentDriver d = Driver("HP / Agilent");
            string error = "";
            try
            {
                List<string> found = VisaNative.Find();
                using (Instrument x = Instrument.Open(new InstrumentConfig { Alias = "V1", Address = "USB0::0x05E6::0x6500::FAKE::INSTR", Driver = d.Name }, d))
                {
                    error = WaitFor(x.SetFunctionAsync(DmmFunction.VoltageDC, "", CancellationToken.None));
                    System.Threading.Tasks.Task<double> r = x.ReadAsync(CancellationToken.None);
                    System.Threading.Tasks.Task<string> big = x.SendRawAsync(new[] { "BIG?" }, 1000, CancellationToken.None);
                    System.Threading.Tasks.Task<string> none = x.SendRawAsync(new[] { "NONE?" }, 300, CancellationToken.None);
                    error += WaitFor(r) + WaitFor(big);
                    string timeout = WaitFor(none);
                    Check(found.Count == 2 && found[1].StartsWith("GPIB0") && x.Idn == "FAKE,VISA,1,1.0" && error.Length == 0 && r.Result == 3.3 && big.Result.Length == 3000 && timeout.Contains("did not answer"),
                        "VISA (thư viện giả): tìm thiết bị, gửi, đọc, câu trả lời dài, không trả lời " + error);
                }
                string notFound = "";
                try { Instrument.Open(new InstrumentConfig { Alias = "V2", Address = "USB0::NONE::INSTR" }, d); }
                catch (Exception ex) { notFound = ex.Message; }
                Check(notFound.Contains("cannot open") && notFound.Contains("fake: no such resource"), "VISA: địa chỉ không có thiết bị (" + notFound + ")");
            }
            catch (Exception ex)
            {
                Check(false, "VISA: " + ex);
            }
        }

        // ------------------------------------------------------------------ module

        private static void InstrumentModuleTests()
        {
            InstrumentDriver dd = Driver("HP / Agilent"), ld = Driver("Keithley 2380"), pd = Driver("BK Precision 9130");
            var dmm = new FakeInstrument(dd);
            var load = new FakeInstrument(ld);
            var psu = new FakeInstrument(pd);
            AppSettings s = Session.Settings;
            s.Simulation = false;
            var items = new List<InstrumentConfig>
            {
                new InstrumentConfig { Alias = "DMM1", Driver = dd.Name, Address = dmm.Address },
                new InstrumentConfig { Alias = "LOAD1", Driver = ld.Name, Address = load.Address, Match = "SN12345" },
                new InstrumentConfig { Alias = "PSU1", Driver = pd.Name, Address = psu.Address }
            };
            s.InstrumentsXml = InstrumentLibrary.ToXml(items);
            s.Save();
            Check(AppSettings.Load().InstrumentsXml == s.InstrumentsXml && AppSettings.StationLocalKeys().Contains("InstrumentsXml") && AppSettings.SharedKeys().Contains("InstrumentDriversXml"),
                "Thiết bị lưu riêng từng máy, thư viện lệnh là cài đặt chung");

            InstrumentHub hub = Session.Hardware.Instruments;
            var used = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            Func<InstrumentNeed[], List<InstrumentStatus>> connect = n =>
            {
                System.Threading.Tasks.Task<List<InstrumentStatus>> t = hub.ConnectAsync(s, n, used);
                string e = WaitFor(t);
                if (e.Length > 0) return new List<InstrumentStatus> { new InstrumentStatus { Text = e } };
                return t.Result;
            };
            var needs = new[] { new InstrumentNeed("dmm1", InstrumentKind.DMM), new InstrumentNeed("LOAD1", InstrumentKind.Load), new InstrumentNeed("PSU1", InstrumentKind.Supply) };
            List<InstrumentStatus> st = connect(needs);
            Check(st.Count == 3 && st.All(x => x.Ok && x.Text.Contains("SN12345")) && hub.Has(needs), "Nối DMM, tải, nguồn (" + string.Join(" / ", st.Select(x => x.Text)) + ")");
            int lines = dmm.Device.Received().Count;
            st = connect(needs);
            Check(st.All(x => x.Ok) && dmm.Device.Received().Count == lines + 1, "Kiểm tra lại: giữ kết nối cũ, chỉ hỏi *IDN?");

            // ----- Không nối được: câu báo rõ, không treo
            var sw = Stopwatch.StartNew();
            string refused = connect(new[] { new InstrumentNeed("DMM2", InstrumentKind.DMM) })[0].Text;
            string kind = connect(new[] { new InstrumentNeed("LOAD1", InstrumentKind.DMM) })[0].Text;
            items[1].Match = "OTHER";
            s.InstrumentsXml = InstrumentLibrary.ToXml(items);
            string wrong = connect(new[] { needs[1] })[0].Text;
            items[1].Match = "";
            items[0].Address = "COM77";
            s.InstrumentsXml = InstrumentLibrary.ToXml(items);
            used["com77"] = "the UUT";
            string port = connect(new[] { needs[0] })[0].Text;
            used.Clear();
            items[0].Address = dmm.Address;
            dmm.Silent = true;
            s.InstrumentsXml = InstrumentLibrary.ToXml(items);
            string silent = connect(new[] { needs[0] })[0].Text;
            dmm.Silent = false;
            Check(refused.StartsWith("Not set up on this PC") && kind.Contains("needs a DMM") && wrong.Contains("wrong instrument") && port.Contains("is the port of the UUT") && silent.Contains("no answer to *IDN?") && sw.ElapsedMilliseconds < 20000,
                "Không nối được: " + string.Join(" / ", new[] { refused, kind, wrong, port, silent }));
            st = connect(needs);
            Check(st.All(x => x.Ok), "Sửa xong thì nối lại được");

            // ----- Module ghi tên model, máy này chỉ có 1 máy mang tên riêng của model đó
            var byModel = new InstrumentNeed(dd.Name, InstrumentKind.DMM);
            bool alone = connect(new[] { byModel })[0].Ok;
            st = connect(new[] { needs[0], byModel });
            bool stale = hub.Has(new[] { byModel });
            connect(new[] { byModel });
            connect(new[] { needs[0] }); // đổi sang quy trình chỉ dùng tên riêng
            stale = stale || hub.Has(new[] { byModel }) || !hub.Has(new[] { needs[0] });
            List<InstrumentStatus> st2 = connect(new[] { byModel, needs[0] });
            Check(alone && st[0].Ok && !st[1].Ok && st[1].Text.Contains("is another") && !stale && !st2[0].Ok && st2[1].Ok,
                "Quy trình cần 2 DMM cùng model mà máy chỉ có 1: báo thiếu, không đọc 1 máy cho cả 2 (" + st[1].Text + ")");
            connect(needs);

            // ----- DMM
            var ctx = new RunContext { Settings = s, Instruments = hub };
            long ms;
            string screen;
            bool complete;
            var m = new DmmModule { Instrument = "DMM1", Label = "3V3", Min = 3.2, Max = 3.4, SettleMs = 50 };
            dmm.Device.Expect("Read", 3.3012);
            List<ModuleResult> r = RunModule(m, ctx, 0, null, out ms, out screen, out complete);
            Check(complete && r[0].Result == Verdict.Pass && r[0].Measured == "3.3012" && r[0].Unit == "V" && dmm.Device.Function == "Dcv" && screen.Contains("WITHIN LIMITS"), "DMM trong giới hạn: " + Show(r));
            dmm.Device.Expect("Read", 3.5);
            r = RunModule(m, ctx, 0, null, out ms, out screen, out complete);
            Check(complete && r[0].Result == Verdict.Fail && screen.Contains("OUT OF LIMITS"), "DMM ngoài giới hạn: " + Show(r));
            m = new DmmModule { Instrument = "DMM1", Label = "Ripple", Function = DmmFunction.VoltageAC, Unit = "mV", Min = 10, Max = 15, SettleMs = 0, Range = "0.1" };
            dmm.Device.Expect("Read", 0.0123);
            r = RunModule(m, ctx, 0, null, out ms, out screen, out complete);
            Check(r[0].Result == Verdict.Pass && r[0].Measured == "12.3" && r[0].Unit == "mV" && dmm.Device.Received().Contains("SENS:VOLT:AC:RANG 0.1"), "DMM đo mV, thang cố định: " + Show(r));
            m = new DmmModule { Instrument = "DMM1", Label = "Isolation", Function = DmmFunction.Resistance2W, Unit = "MΩ", Min = 10, Max = 100, SettleMs = 0 };
            dmm.Device.Expect("Read", Instrument.Overload);
            r = RunModule(m, ctx, 0, null, out ms, out screen, out complete);
            m.OpenIsPass = true;
            List<ModuleResult> r2 = RunModule(m, ctx, 0, null, out ms, out screen, out complete);
            Check(r[0].Result == Verdict.Fail && r2[0].Result == Verdict.Pass && r2[0].Measured == "OL" && dmm.Device.Function == "Res", "DMM hở mạch (OL): " + Show(r) + " / " + Show(r2));
            m = new DmmModule { Instrument = "DMM1", Label = "Slow", Min = 3.2, Max = 3.4, SettleMs = 0, WaitMs = 8000 };
            dmm.Device.Expect("Read", 1);
            r = RunModule(m, ctx, 900, v => dmm.Device.Expect("Read", 3.3), out ms, out screen, out complete);
            Check(r[0].Result == Verdict.Pass && ms >= 900 && ms < 3500, "DMM chờ điện áp lên tới giới hạn: " + Show(r) + " sau " + ms + " ms");
            m.WaitMs = 600;
            dmm.Device.Expect("Read", 1);
            r = RunModule(m, ctx, 0, null, out ms, out screen, out complete);
            Check(complete && r[0].Result == Verdict.Fail && r[0].Measured == "1" && ms < 3000, "DMM chờ quá giờ: ghi số đo thật, FAIL (" + ms + " ms)");
            r = RunModule(new DmmModule { Instrument = "DMM1", Unit = "kΩ" }, ctx, 0, null, out ms, out screen, out complete);
            r2 = RunModule(new DmmModule { Instrument = "DMM1", Function = DmmFunction.Temperature }, ctx, 0, null, out ms, out string1, out complete2);
            Check(!complete && !complete2 && screen.Contains("cannot be used for DC voltage") && string1.Contains("has no command"), "DMM khai báo sai đơn vị / máy không có chức năng: báo lỗi, chưa cho qua bước");
            dmm.DelayMs = 3000;
            r = RunModule(new DmmModule { Instrument = "DMM1", SettleMs = 0 }, ctx, 1000, v => v.Cancel(), out ms, out screen, out complete);
            Check(!complete && r[0].Result == Verdict.Fail && ms < 2000, "Dừng test trong lúc DMM chưa trả lời: dừng ngay (" + ms + " ms)");
            dmm.DelayMs = 0;
            Pump(2500);

            // ----- Tải điện tử
            var lm = new LoadModule { Instrument = "LOAD1", Level = 2, VoltageMin = 23, VoltageMax = 25, SettleMs = 100, CheckCurrent = true, CurrentMinA = 1.9, CurrentMaxA = 2.1 };
            load.Device.Expect("MeasV", 23.8);
            int from = load.Device.Received().Count;
            r = RunModule(lm, ctx, 0, null, out ms, out screen, out complete);
            string sent = string.Join(" | ", load.Device.Received().Skip(from).Where(x => !x.StartsWith("SYST:ERR")));
            Check(complete && r.Count == 3 && r.All(x => !x.IsFail) && r[1].Measured == "23.8" && r[2].Measured == "2" && !load.Device.IsOn(1) &&
                  sent == "INP 0 | FUNC CURR | CURR 2 | INP 1 | MEAS:VOLT? | MEAS:CURR? | INP 0", "Tải CC 2 A: " + Show(r) + "   (" + sent + ")");
            load.Device.Expect("MeasV", 18);
            lm.TurnOff = false;
            r = RunModule(lm, ctx, 0, null, out ms, out screen, out complete);
            bool stayed = load.Device.IsOn(1);
            Session.Hardware.EmergencyOff();
            Check(complete && r[1].Result == Verdict.Fail && stayed && !load.Device.IsOn(1), "Tải kéo điện áp tụt: FAIL; tải để BẬT được tắt khi hết test / POWER OFF");
            lm.SettleMs = 5000;
            r = RunModule(lm, ctx, 700, v => Session.Hardware.EmergencyOff(), out ms, out screen, out complete);
            bool off1 = !load.Device.IsOn(1);
            r2 = RunModule(lm, ctx, 700, v => v.Cancel(), out ms, out screen, out complete2);
            Check(!complete && off1 && r[0].Result == Verdict.Fail && !complete2 && ms < 2500 && !load.Device.IsOn(1), "POWER OFF / dừng test lúc tải đang bật: tải tắt, không cho qua (" + Show(r2.Take(1)) + ")");

            // ----- Lệnh tắt không gửi được: phải báo, không được nói là đã tắt
            string offText = Session.Hardware.StillOn();
            var gone = new FakeInstrument(ld);
            items[1].Address = gone.Address;
            s.InstrumentsXml = InstrumentLibrary.ToXml(items);
            connect(needs);
            lm.SettleMs = 0;
            RunModule(lm, ctx, 0, null, out ms, out screen, out complete);
            gone.Dispose();
            Pump(300);
            Session.Hardware.EmergencyOff();
            string stillOn = Session.Hardware.StillOn();
            Check(offText == "" && complete && stillOn == "LOAD1" && HardwareManager.NotOffText(stillOn).Contains("LOAD1"), "Mất kết nối lúc tải đang bật: POWER OFF báo chưa tắt được (" + stillOn + ")");
            items[1].Address = load.Address;
            s.InstrumentsXml = InstrumentLibrary.ToXml(items);
            Check(connect(needs).All(x => x.Ok) && Session.Hardware.StillOn() == "", "Nối lại máy: hết cảnh báo");
            // tuột cáp RS232: lệnh vẫn gửi đi được nhưng máy không trả lời
            RunModule(lm, ctx, 0, null, out ms, out screen, out complete);
            load.Silent = true;
            var offTime = Stopwatch.StartNew();
            Session.Hardware.EmergencyOff();
            long offMs = offTime.ElapsedMilliseconds;
            string mute = Session.Hardware.StillOn();
            load.Silent = false;
            Session.Hardware.EmergencyOff();
            string answered = Session.Hardware.StillOn();
            // bật bằng module SCPI command rồi mất kết nối
            RunModule(new InstrumentCommandModule { Instrument = "LOAD1", Commands = "INP 1" }, ctx, 0, null, out ms, out screen, out complete2);
            load.Silent = true;
            Session.Hardware.EmergencyOff();
            string raw = Session.Hardware.StillOn();
            load.Silent = false;
            Session.Hardware.EmergencyOff();
            Check(complete && complete2 && mute == "LOAD1" && offMs < 3200 && answered == "" && raw == "LOAD1" && Session.Hardware.StillOn() == "" && !load.Device.IsOn(1),
                "Máy không trả lời sau lệnh tắt: báo chưa tắt được, máy trả lời lại thì hết báo (" + offMs + " ms)");

            // ----- Nguồn lập trình
            var pm = new PowerSupplyModule { Instrument = "PSU1", Channel = 2, Voltage = 12, CurrentLimit = 1.5, SettleMs = 50, CheckVoltage = true, VoltageMin = 11.8, VoltageMax = 12.2, CheckCurrent = true, CurrentMinA = 0.1, CurrentMaxA = 1 };
            r = RunModule(pm, ctx, 0, null, out ms, out screen, out complete);
            Check(complete && r.Count == 3 && r.All(x => !x.IsFail) && r[0].Label.StartsWith("PSU1 CH2: Power ON") && psu.Device.IsOn(2) && !psu.Device.IsOn(1) && screen.Contains("WITHIN LIMITS"), "Nguồn PSU1 kênh 2: " + Show(r));
            pm.CurrentMaxA = 0.2;
            r = RunModule(pm, ctx, 0, null, out ms, out screen, out complete);
            Check(complete && r[1].Result == Verdict.Pass && r[2].Result == Verdict.Fail && screen.Contains("OUT OF LIMITS"), "Nguồn quá dòng cho phép: " + Show(r.Skip(2)));
            r = RunModule(new PowerSupplyModule { Instrument = "PSU1", Action = PsuAction.OutputOff, Channel = 2 }, ctx, 0, null, out ms, out screen, out complete);
            Check(complete && !psu.Device.IsOn(2), "Nguồn: lệnh tắt");
            psu.DelayMs = 400; // máy trả lời chậm: bấm dừng trong lúc đang đặt điện áp
            r = RunModule(pm, ctx, 300, v => { v.Cancel(); Session.Hardware.EmergencyOff(); }, out ms, out screen, out complete);
            psu.DelayMs = 0;
            Check(!complete && !psu.Device.IsOn(2), "Bấm POWER OFF ngay trước khi bật nguồn: nguồn không bị bật lên lại");
            string zero = "";
            try { new PowerSupplyModule { Instrument = "PSU1", CurrentLimit = 1 }.CreateView(ctx); }
            catch (InvalidOperationException ex) { zero = ex.Message; }
            bool noChannel;
            RunModule(new PowerSupplyModule { Instrument = "PSU1", Voltage = 5, CurrentLimit = 1, Channel = 4 }, ctx, 0, null, out ms, out screen, out noChannel);
            Check(zero.Contains("set the voltage") && !noChannel && screen.Contains("has no channel 4"), "Nguồn khai báo thiếu điện áp / sai kênh: báo lỗi");

            // ----- Lệnh SCPI tự do
            dmm.Device.Expect("Read", 5.01);
            var cm = new InstrumentCommandModule { Instrument = "DMM1", Commands = "CONF:VOLT:DC\r\nREAD?", Check = ReplyCheck.Number, Min = 4.9, Max = 5.1, Unit = "V", Label = "5 V rail" };
            r = RunModule(cm, ctx, 0, null, out ms, out screen, out complete);
            r2 = RunModule(new InstrumentCommandModule { Instrument = "DMM1", Commands = "*IDN?", Check = ReplyCheck.Text, Pattern = "sn\\d{5}" }, ctx, 0, null, out ms, out screen, out complete2);
            List<ModuleResult> r3 = RunModule(new InstrumentCommandModule { Instrument = "DMM1", Commands = "CONF:RES" }, ctx, 0, null, out ms, out screen, out complete3);
            Check(complete && complete2 && complete3 && r[0].Result == Verdict.Pass && r[0].Measured == "5.01" && r2[0].Result == Verdict.Pass && r3[0].Result == Verdict.Done, "Lệnh SCPI: " + Show(r.Concat(r2).Concat(r3)));
            RunModule(new InstrumentCommandModule { Instrument = "DMM1", Commands = "CONF:RES", Check = ReplyCheck.Number }, ctx, 0, null, out ms, out screen, out complete);
            RunModule(new InstrumentCommandModule { Instrument = "DMM1", Commands = "WHAT?", TimeoutMs = 500 }, ctx, 0, null, out ms, out string1, out complete2);
            Check(!complete && screen.Contains("no query") && !complete2 && string1.Contains("did not answer the command WHAT?") && ms < 3000, "Lệnh SCPI sai: " + string1.Split('|').Last().Trim());

            // ----- Máy từ chối lệnh: không được đo tiếp bằng chức năng cũ
            InstrumentDriver badDriver = Driver("HP / Agilent");
            badDriver.Name = "Bad DMM";
            badDriver.Set("Res", "CONF:RESISTOR");
            s.InstrumentDriversXml = InstrumentLibrary.ToXml(new[] { badDriver });
            items[0].Driver = badDriver.Name;
            s.InstrumentsXml = InstrumentLibrary.ToXml(items);
            connect(needs);
            RunModule(new DmmModule { Instrument = "DMM1", Function = DmmFunction.Resistance2W }, ctx, 0, null, out ms, out screen, out complete);
            Check(!complete && screen.Contains("did not accept the command") && screen.Contains("-113"), "Máy không hiểu lệnh: báo lỗi, không lấy số đo của chức năng cũ");
            items[0].Driver = dd.Name;
            s.InstrumentDriversXml = "";
            s.InstrumentsXml = InstrumentLibrary.ToXml(items);
            connect(needs);

            // ----- Mất kết nối giữa chừng rồi nối lại
            int port2 = dmm.Port;
            dmm.Dispose();
            Pump(200);
            RunModule(new DmmModule { Instrument = "DMM1" }, ctx, 0, null, out ms, out screen, out complete);
            bool lost = !complete && screen.Contains("ERROR") && ms < 5000;
            string down = connect(needs)[0].Text;
            dmm = new FakeInstrument(dd, port2);
            st = connect(needs);
            Check(lost && down.Length > 0 && st.All(x => x.Ok), "DMM mất kết nối: module báo lỗi (" + screen.Split('|').Last().Trim() + "), nối lại được khi có máy");
            WaitFor(hub.ConnectAsync(s, new InstrumentNeed[0], used));
            Check(hub.Names().Count == 0, "Quy trình không dùng thiết bị nào: nhả hết kết nối");
            dmm.Dispose();
            load.Dispose();
            psu.Dispose();
        }

        private static string string1 = "";
        private static bool complete2, complete3;

        // ------------------------------------------------------------------ giao diện

        private static void InstrumentUiTests()
        {
            InstrumentDriver dd = Driver("Keithley DMM6500"), ld = Driver("BK Precision 8600"), pd = Driver("Keithley 2260B");
            using (var dmm = new FakeInstrument(dd))
            using (var load = new FakeInstrument(ld))
            using (var psu = new FakeInstrument(pd))
            {
                // ===== Cửa sổ Instruments: thêm thiết bị, thử kết nối, chép loại máy mới, OK
                Session.CurrentUser = UserRepo.Authenticate("1895", "1895");
                AppSettings edit = AppSettings.Load();
                edit.InstrumentsXml = "";
                using (var f = new InstrumentsForm(edit))
                {
                    f.Show();
                    Pump(200);
                    f.Add(InstrumentKind.DMM);
                    f.Add(InstrumentKind.Load);
                    f.Add(InstrumentKind.Supply);
                    var items = (List<InstrumentConfig>)PrivateField(f, "_items");
                    bool names = string.Join(",", items.Select(i => i.Name)) == "HP / Agilent / Keysight 34401A,Keithley 2380,Keithley 2260B";
                    string noAddress = InstrumentsForm.Check(items, InstrumentLibrary.BuiltIn());
                    items[0].Driver = dd.Name; items[0].Address = dmm.Address;
                    items[1].Driver = ld.Name; items[1].Address = load.Address;
                    items[2].Driver = pd.Name; items[2].Address = dmm.Address;
                    string twice = InstrumentsForm.Check(items, InstrumentLibrary.BuiltIn());
                    items[2].Address = psu.Address;
                    var same = new InstrumentConfig { Driver = dd.Name, Address = "COM9" };
                    string sameModel = InstrumentsForm.Check(items.Concat(new[] { same }).ToList(), InstrumentLibrary.BuiltIn());
                    same.Alias = "DMM left";
                    Check(sameModel.Contains("Own name") && InstrumentsForm.Check(items.Concat(new[] { same }).ToList(), InstrumentLibrary.BuiltIn()) == null && InstrumentLibrary.Find(new[] { same, items[0] }, dd.Name) == items[0],
                        "2 máy cùng model: phải đặt tên riêng cho 1 máy (" + sameModel + ")");
                    var list = (ListBox)PrivateField(f, "_list");
                    list.SelectedIndex = 0;
                    ((PropertyGrid)PrivateField(f, "_grid")).Refresh();
                    f.BeginInvoke(new Action(() => FindButton(f, "Test connection").PerformClick()));
                    var output = (TextBox)PrivateField(f, "_out");
                    for (int i = 0; i < 100 && !output.Text.Contains("Connected:"); i++) Pump(50);
                    ((TextBox)PrivateField(f, "_cmd")).Text = "READ?";
                    Pump(200);
                    f.BeginInvoke(new Action(() => FindButton(f, "Send").PerformClick()));
                    for (int i = 0; i < 100 && !output.Text.Contains("E+00"); i++) Pump(50);
                    f.BeginInvoke(new Action(() => FindButton(f, "Search VISA").PerformClick()));
                    Pump(800);
                    Shot(f, "33_instruments");
                    Check(names && noAddress != null && twice.Contains("same address") && output.Text.Contains("Connected: FAKE") && output.Text.Contains("E+00"), "Cửa sổ Instruments: thêm thiết bị, thử kết nối, thử lệnh (" + noAddress + " / " + twice + ")");

                    ((TabControl)PrivateField(f, "_tabs")).SelectedIndex = 1;
                    Pump(200);
                    Shot(f, "34_command_library");
                    f.AddType(InstrumentLibrary.BuiltIn()[0], "My DMM");
                    var grid = (DataGridView)PrivateField(f, "_cmds");
                    DataGridViewRow row = grid.Rows.Cast<DataGridViewRow>().First(x => (string)x.Tag == "Temp");
                    grid.CurrentCell = row.Cells[1];
                    grid.BeginEdit(true);
                    if (grid.EditingControl != null) grid.EditingControl.Text = "CONF:TEMP";
                    else row.Cells[1].Value = "CONF:TEMP";
                    Pump(100);
                    bool accepted = f.Accept();
                    Pump(100);
                    InstrumentDriver own = InstrumentLibrary.Custom(edit).FirstOrDefault();
                    Check(accepted && InstrumentLibrary.Custom(edit).Count == 1 && own != null && own.Name == "My DMM" && own.Get("Temp") == "CONF:TEMP" && InstrumentLibrary.Instruments(edit).Count == 3,
                        "Thư viện lệnh: chép thành loại máy mới, sửa lệnh, chỉ lưu loại đã thêm / đã sửa (" + accepted + " | " + string.Join(", ", InstrumentLibrary.Custom(edit).Select(x => x.Name)) + " | " + (own == null ? "-" : own.Get("Temp")) + " | " + InstrumentLibrary.Instruments(edit).Count + ")");
                }
                edit.Simulation = false;
                edit.Save();
                Session.Settings = AppSettings.Load();

                // ===== Quy trình dùng DMM + tải + nguồn: kiểm tra thiết bị → test → log
                var p = new TestProcedure { Name = "INST-TEST", PartNumber = "810-000000-100", DocumentRef = "TPI 510-000000-100" };
                var step = new TestStep { Section = "1", SectionTitle = "DC/DC converter", Number = "1", Text = "Check the 5 V output without load and with 2 A load." };
                step.Modules.Add(new PowerSupplyModule { Instrument = pd.Name, Voltage = 24, CurrentLimit = 2, SettleMs = 100, CheckCurrent = true, CurrentMinA = 0.01, CurrentMaxA = 1.5 });
                step.Modules.Add(new DmmModule { Instrument = dd.Name, Label = "J5 pin 1 to pin 2", Hint = "Red probe on pin 1, black probe on pin 2", Min = 4.9, Max = 5.1, SettleMs = 50 });
                step.Modules.Add(new LoadModule { Instrument = ld.Name, Level = 2, VoltageMin = 4.75, VoltageMax = 5.25, SettleMs = 100 });
                step.Modules.Add(new InstrumentCommandModule { Instrument = ld.Name, Commands = "*IDN?", Check = ReplyCheck.Text, Pattern = "8600" });
                p.Steps.Add(step);
                var last = new TestStep { Section = "1", SectionTitle = "DC/DC converter", Number = "2", Text = "Switch off." };
                last.Modules.Add(new PowerSupplyModule { Instrument = pd.Name, Action = PsuAction.OutputOff });
                p.Steps.Add(last);
                string xml = ProcedureSerializer.ToXml(p);
                Check(ProcedureSerializer.ToXml(ProcedureSerializer.FromXml(xml)) == xml && p.Instruments().Count == 3 && !p.UsesPowerSupply() && !p.UsesUutPort(), "Quy trình có module thiết bị: lưu / đọc lại giống hệt, cần 3 thiết bị");
                ProcedureRepo.SaveNewVersion(p, "selftest", "1895");
                dmm.Device.Expect("Read", 5.02);
                load.Device.Expect("MeasV", 4.93);

                var main = new MainForm { WindowState = FormWindowState.Normal, StartPosition = FormStartPosition.Manual, Location = new Point(0, 0), Size = new Size(1366, 860) };
                main.Show();
                Pump(200);
                Session.CurrentUser = UserRepo.Authenticate("1895", "1895");
                main.BeginInvoke(new Action(() => main.SelectBoard("INST-TEST")));
                for (int i = 0; i < 100 && Session.Hardware.Instruments.Names().Count < 3; i++) Pump(30);
                Pump(100);
                var eq = Find<EquipmentPage>(main);
                Shot(main, "35_equipment_instruments");
                int oks = eq == null ? 0 : UiUtil.FindAll<Label>(eq).Count(x => x.Text.Contains("FAKE,"));
                for (int i = 0; i < 100 && Find<ScanPage>(main) == null; i++) Pump(50);
                Check(oks == 3 && Find<ScanPage>(main) != null, "Trang kiểm tra thiết bị: hiện và nối đủ 3 thiết bị của quy trình, không dò nguồn OWON");
                RunnerPage rp = StartFromScan(main, "SN-I-001");
                StepView view = rp == null ? null : Find<StepView>(rp);
                for (int i = 0; view != null && i < 100 && !view.Views[0].IsComplete; i++) Pump(50);
                bool waiting = view != null && view.Views[0].IsComplete && !view.Views[1].IsComplete && !view.Views[2].Started && psu.Device.IsOn(1) && !load.Device.IsOn(1);
                if (view != null) main.BeginInvoke(new Action(() => FindButton(view, "MEASURE").PerformClick()));
                for (int i = 0; view != null && i < 200 && !view.IsComplete; i++) Pump(50);
                if (rp != null) Shot(main, "36_step_instruments");
                Check(waiting && view.IsComplete && view.CollectResults().All(x => !x.Result.IsFail), "Chạy bước: nguồn tự bật, chờ công nhân bấm MEASURE rồi mới tới tải (" + (view == null ? "" : Show(view.CollectResults().Select(x => x.Result))) + ")");
                for (int n = 0; rp != null && n < 2; n++)
                {
                    for (int i = 0; i < 100 && (FindButton(rp, "NEXT") ?? FindButton(rp, "FINISH")) == null; i++) Pump(50);
                    Button next = FindButton(rp, "NEXT") ?? FindButton(rp, "FINISH");
                    for (int i = 0; i < 100 && !next.Enabled; i++) Pump(50);
                    next.PerformClick();
                    Pump(200);
                }
                RunInfo run = RunRepo.HistoryForSerial("SN-I-001").FirstOrDefault();
                string log = run == null || TestLog.PathOf(run) == null ? "" : File.ReadAllText(TestLog.PathOf(run), Encoding.UTF8);
                Check(run != null && run.Result == RunResults.Pass && !run.Simulated && log.Contains("Keithley DMM6500: FAKE,Keithley DMM6500") && log.Contains("J5 pin 1 to pin 2") && log.Contains("5.02") && log.Contains("4.93") &&
                      !Vietnamese.IsMatch(log) && !psu.Device.IsOn(1) && !load.Device.IsOn(1), "Test xong PASS: log có số đo và tên thiết bị, nguồn và tải đã tắt");

                // ----- POWER OFF giữa bước: module đang chạy dừng, nguồn và tải tắt, không tự bật lại
                main.GoScan();
                Pump(200);
                rp = StartFromScan(main, "SN-I-002");
                view = rp == null ? null : Find<StepView>(rp);
                for (int i = 0; view != null && i < 100 && !view.Views[0].IsComplete; i++) Pump(50);
                bool wasOn = psu.Device.IsOn(1);
                if (rp != null)
                {
                    // hộp thông báo "POWER OFF" được đóng bằng phím Enter gửi tới đúng cửa sổ đó
                    var closer = new System.Windows.Forms.Timer { Interval = 300 };
                    string boxText = "";
                    closer.Tick += (o, e) => { if (CloseMessageBox(out boxText)) closer.Stop(); };
                    closer.Start();
                    main.BeginInvoke(new Action(() => FindButton(rp, "POWER OFF").PerformClick()));
                    for (int i = 0; i < 100 && boxText.Length == 0; i++) Pump(50);
                    closer.Dispose();
                    Pump(300);
                    Check(wasOn && !psu.Device.IsOn(1) && boxText.Contains("electronic loads are OFF"), "Nút POWER OFF: tắt nguồn và tải (" + boxText.Replace("\n", " ") + ")");
                    rp.Abort("selftest");
                    main.ShowResult(rp.RunId);
                }
                Pump(200);

                // ----- Thiếu thiết bị: không cho test
                load.Dispose();
                Session.Hardware.Instruments.ReleaseAll();
                main.GoScan();
                Pump(200);
                var scan = Find<ScanPage>(main);
                if (scan != null)
                {
                    ((TextBox)PrivateField(scan, "_sn")).Text = "SN-I-003";
                    main.BeginInvoke(new Action(() => FindButton(scan, "START TEST").PerformClick()));
                }
                for (int i = 0; i < 200; i++)
                {
                    Pump(50);
                    eq = Find<EquipmentPage>(main);
                    if (eq != null && ((Label)PrivateField(eq, "_status")).Text.StartsWith("Equipment missing")) break;
                }
                bool blocked = eq != null && !((Button)PrivateField(eq, "_next")).Enabled && ((Label)PrivateField(eq, "_status")).Text.StartsWith("Equipment missing");
                Shot(main, "37_equipment_missing");
                Check(blocked && RunRepo.HistoryForSerial("SN-I-003").Count == 0, "Thiếu 1 thiết bị: quay về trang kiểm tra thiết bị, không cho test");
                int setUps = eq == null ? 0 : UiUtil.FindAll<Button>(eq).Count(x => x.Text.StartsWith("Set up") && x.Visible);
                using (var f = new InstrumentsForm(AppSettings.Load(), new InstrumentNeed("Keithley 2000", InstrumentKind.DMM), null))
                {
                    f.Show();
                    Pump(200);
                    var chosen = ((ListBox)PrivateField(f, "_list")).SelectedItem as InstrumentConfig;
                    Shot(f, "37b_set_up_missing");
                    Check(setUps == 1 && chosen != null && chosen.Driver == "Keithley 2000" && chosen.Address.Length == 0 && ((TabControl)PrivateField(f, "_tabs")).TabPages.Count == 1,
                        "Thiết bị thiếu có nút Set up (Admin): mở sẵn đúng model, chỉ cần chọn cổng (" + setUps + " nút)");
                    f.Hide();
                }

                // ----- SIMULATION: không cần thiết bị, kết quả đánh dấu SIMULATED
                Session.Settings.Simulation = true;
                main.BeginInvoke(new Action(() => main.GoEquipment()));
                for (int i = 0; i < 200 && Find<ScanPage>(main) == null; i++) Pump(50);
                rp = StartFromScan(main, "SN-I-004");
                view = rp == null ? null : Find<StepView>(rp);
                for (int i = 0; view != null && i < 200 && !view.IsComplete; i++)
                {
                    if (view.Views[0].IsComplete && !view.Views[1].IsComplete && !view.Views[1].IsBusy) view.Views[1].FillExpected();
                    Pump(50);
                }
                string simText = view == null ? "" : Show(view.CollectResults().Select(x => x.Result));
                // module lệnh SCPI trong bước này kiểm tra *IDN? của máy thật, chế độ giả lập không có câu trả lời mẫu → FAIL là đúng
                Check(view != null && view.IsComplete && view.CollectResults().Count(x => x.Result.IsFail) == 1 && view.CollectResults().Last().Result.IsFail, "Chế độ SIMULATION: chạy được không cần thiết bị (" + simText + ")");
                RunInfo simRun = rp == null ? null : RunRepo.Get(rp.RunId);
                if (rp != null) rp.Abort("selftest");
                Check(simRun != null && simRun.Simulated, "Lần test giả lập được đánh dấu SIMULATED");
                main.Hide();
                main.Dispose();
                Pump(100);

                // ----- Trình sửa quy trình: hộp công cụ và bảng thuộc tính
                using (var f = new ProcedureEditorForm())
                {
                    f.WindowState = FormWindowState.Normal;
                    f.StartPosition = FormStartPosition.Manual;
                    f.Location = new Point(0, 0);
                    f.Size = new Size(1500, 900);
                    f.Show();
                    Pump(400);
                    var tools = (ListBox)PrivateField(f, "_toolbox");
                    var mods = (ListBox)PrivateField(f, "_modules");
                    if (mods.Items.Count > 1) mods.SelectedIndex = 1;
                    Pump(200);
                    Shot(f, "38_editor_instruments");
                    int rows = tools.Items.OfType<ModuleType>().Count(), groups = tools.Items.OfType<string>().Count();
                    Rectangle lastRow = tools.GetItemRectangle(tools.Items.Count - 1);
                    Check(rows == 13 && groups == 3 && mods.Items.Count == 4 && tools.TopIndex == 0 && lastRow.Bottom <= tools.ClientSize.Height,
                        "Trình sửa quy trình: thấy hết 13 module trong hộp công cụ, không phải cuộn (" + lastRow.Bottom + "/" + tools.ClientSize.Height + " px)");
                    // Tên module phải hiện đủ, không bị cắt thành "D..."
                    using (Graphics g = tools.CreateGraphics())
                    {
                        MethodInfo widthOf = typeof(ProcedureEditorForm).GetMethod("ToolNameWidth", BindingFlags.NonPublic | BindingFlags.Static);
                        string cut = string.Join(", ", tools.Items.OfType<ModuleType>().Where(t =>
                        {
                            int w = (int)widthOf.Invoke(null, new object[] { g, t.Name });
                            return w < TextRenderer.MeasureText(t.Name, Theme.BaseBold).Width - 8 || w > tools.ClientSize.Width - 14;
                        }).Select(t => t.Name));
                        Check(cut.Length == 0, "Hộp công cụ: tên module hiện đủ" + (cut.Length == 0 ? "" : " – bị cắt: " + cut));
                    }
                    // Dòng tên nhóm: không chọn, không thêm vào bước được. Phím mũi tên nhảy qua nó.
                    var skipped = new List<string>();
                    for (int i = 0; i < tools.Items.Count; i++)
                    {
                        tools.SelectedIndex = i;
                        if (!(tools.SelectedItem is ModuleType)) skipped.Add("↓" + i);
                    }
                    for (int i = tools.Items.Count - 1; i >= 0; i--)
                    {
                        tools.SelectedIndex = i;
                        if (!(tools.SelectedItem is ModuleType)) skipped.Add("↑" + i);
                    }
                    Check(skipped.Count == 0, "Hộp công cụ: không chọn được dòng tên nhóm " + string.Join(", ", skipped));
                    f.Hide();
                }
                using (var f = new SettingsForm())
                {
                    f.Show();
                    Pump(300);
                    Shot(f, "39_settings_instruments");
                    Check(FindButton(f, "Instruments") != null, "Cửa sổ Settings có nút Instruments");
                    f.Hide();
                }
                // ----- Xem thử bước trong trình sửa: 4 module với giá trị mặc định
                var demo = new TestStep { Number = "P1", Text = "Preview" };
                demo.Modules.Add(new DmmModule { Instrument = dd.Name, AutoRun = true });
                demo.Modules.Add(new LoadModule { Instrument = ld.Name });
                demo.Modules.Add(new PowerSupplyModule { Instrument = pd.Name, Voltage = 5, CurrentLimit = 1, SettleMs = 50 });
                demo.Modules.Add(new InstrumentCommandModule { Instrument = dd.Name });
                using (var f = new StepPreviewForm(demo, 0, 1))
                {
                    f.Show();
                    StepView pv = Find<StepView>(f);
                    for (int i = 0; i < 200 && !pv.IsComplete; i++) Pump(50);
                    Check(pv.IsComplete && pv.CollectResults().All(x => !x.Result.IsFail), "Xem thử bước: cả 4 module chạy giả lập (" + Show(pv.CollectResults().Select(x => x.Result)) + ")");
                    f.Hide();
                }
            }
        }

        [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string title);
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr wnd, out uint pid);
        [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        private static extern int GetWindowText(IntPtr wnd, StringBuilder text, int max);
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern IntPtr GetDlgItem(IntPtr dialog, int id);
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool PostMessage(IntPtr wnd, uint msg, IntPtr w, IntPtr l);

        /// <summary>Đóng hộp thông báo của chính chương trình này (nếu đang hiện) và trả về nội dung.</summary>
        private static bool CloseMessageBox(out string text)
        {
            text = "";
            uint me = (uint)Process.GetCurrentProcess().Id;
            for (IntPtr w = FindWindowEx(IntPtr.Zero, IntPtr.Zero, "#32770", UiUtil.Caption); w != IntPtr.Zero; w = FindWindowEx(IntPtr.Zero, w, "#32770", UiUtil.Caption))
            {
                uint pid;
                GetWindowThreadProcessId(w, out pid);
                if (pid != me) continue;
                var sb = new StringBuilder(1000);
                GetWindowText(GetDlgItem(w, 0xFFFF), sb, sb.Capacity); // 0xFFFF = chữ trong hộp thông báo
                text = sb.ToString();
                PostMessage(w, 0x0010, IntPtr.Zero, IntPtr.Zero); // WM_CLOSE
                return true;
            }
            return false;
        }
    }
}
