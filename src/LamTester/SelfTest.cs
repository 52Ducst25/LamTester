using System;
using System.Collections.Generic;
using System.Data;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using LamTester.Data;
using LamTester.Hardware;
using LamTester.Model;
using LamTester.Modules;
using LamTester.Reports;
using LamTester.UI;
using LamTester.UI.Pages;

namespace LamTester
{
    /// <summary>
    /// Tự kiểm tra không cần người: LamTester.exe --base "D:\Thu" --selftest "D:\Thu\out"
    /// Tạo database mới trong thư mục base, chạy hết quy trình LAM007 ở chế độ GIẢ LẬP (tự điền đáp án đúng),
    /// tạo phiếu kết quả, chụp ảnh các màn hình. Không bao giờ dùng database thật C:\Spartronics\LAM.
    /// Phần sau giả lập nhiều trạm (thư mục base, baseB, baseC..., mỗi trạm 1 database) dùng chung các thư mục out\shared* để thử đồng bộ ổ mạng chung.
    /// </summary>
    internal static partial class SelfTest
    {
        private static readonly StringBuilder Log = new StringBuilder();
        private static int _fails;
        private static string _out;

        private static void Check(bool ok, string what)
        {
            Log.AppendLine((ok ? "PASS  " : "FAIL  ") + what);
            if (!ok) _fails++;
        }

        private static void Note(string s)
        {
            Log.AppendLine("      " + s);
        }

        public static int Run(string outDir)
        {
            _out = Path.GetFullPath(outDir);
            Directory.CreateDirectory(_out);
            if (string.Equals(Path.GetFullPath(AppPaths.BaseDir).TrimEnd('\\'), Path.GetFullPath(AppPaths.DefaultBaseDir).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
            {
                AppPaths.BaseDir = Path.Combine(_out, "base");
            }
            Log.AppendLine("LamTester self-test " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            Log.AppendLine("Base dir: " + AppPaths.BaseDir);
            Application.ThreadException += (o, e) => Check(false, "Ngoại lệ trong giao diện: " + e.Exception); // không hiện hộp thoại lỗi (không có người bấm)
            StationMemory.FileOverride = ""; // không đụng tới file nhớ thật của máy (C:\ProgramData\LamTester)
            // Không bao giờ mở Termite thật hoặc cổng COM thật của UUT trong bài tự kiểm tra
            TermiteLink.Launch = exe => { throw new InvalidOperationException("selftest: Termite is not started"); };
            TermiteLink.PortCheck = (string port, out string error) => { error = port + ": selftest"; return false; };
            try
            {
                Core();
                string part = Environment.GetEnvironmentVariable("LAMTESTER_SELFTEST"); // chỉ chạy 1 phần (khi đang sửa code)
                // Như chương trình thật (Application.Run): phần sau "await" luôn chạy trên luồng giao diện. Không có 2 dòng này thì
                // WinForms gỡ context sau mỗi lần DoEvents, module gọi từ bài kiểm tra chạy tiếp trên luồng nền và tranh chấp với lúc đóng trang.
                System.Windows.Forms.WindowsFormsSynchronizationContext.AutoInstall = false;
                SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
                Control.CheckForIllegalCrossThreadCalls = true; // đụng vào giao diện từ luồng nền = lỗi ngay, không phải lúc được lúc không
                if (part == "ui") { UiRun(); return _fails; }
                PictureTests();
                if (part == "pic") return _fails;
                EditingTests();
                if (part == "edit") return _fails;
                InstrumentTests();
                if (part == "inst") return _fails;
                PowerOnTests();
                TermiteTests();
                HomeToCompanyTests();
                if (part == "r5")
                {
                    Request5Tests();
                }
                else
                {
                    UiRun();
                    SyncTests();
                }
            }
            catch (Exception ex)
            {
                Check(false, "Ngoại lệ: " + ex);
            }
            finally
            {
                try { Session.Hardware.Shutdown(); }
                catch (Exception) { }
                Log.AppendLine(_fails == 0 ? "== TẤT CẢ ĐẠT ==" : "== CÓ " + _fails + " LỖI ==");
                File.WriteAllText(Path.Combine(_out, "selftest.txt"), Log.ToString(), new UTF8Encoding(true));
            }
            return _fails;
        }

        // ------------------------------------------------------------------ phần lõi

        private static void Core()
        {
            Db.Initialize();
            Check(File.Exists(AppPaths.DbFile), "Tạo database " + AppPaths.DbFile);
            Check(ProcedureRepo.Count() >= 1, "Tự tạo quy trình mặc định");
            Db.Initialize(); // chạy lần 2 không lỗi, không tạo trùng
            Check(ProcedureRepo.Count() == 1, "Initialize lần 2 không tạo trùng quy trình");

            TestProcedure p = ProcedureRepo.GetLatest(Seed.Lam007Procedure.Name);
            Check(p != null && p.Version == 1, "Đọc LAM007 v1");
            Note("Số bước: " + p.Steps.Count + ", số module: " + p.Steps.Sum(s => s.Modules.Count));
            Check(p.Steps.Count == 138 && p.Steps.First().Number == "34" && p.Steps.Last().Number == "148" &&
                  p.Steps.All(s => LeadingNumber(s.Number) >= 34 && LeadingNumber(s.Number) <= 148),
                "LAM007 chỉ gồm TPI bước 34–148 (138 bước; không có lập trình PSoC/FPGA 1–33 và cao áp 149–157)");
            Check(p.UsesPowerSupply() && p.UsesUutPort(), "LAM007 dùng nguồn và cổng UUT");
            string xml = ProcedureSerializer.ToXml(p);
            string xml2 = ProcedureSerializer.ToXml(ProcedureSerializer.FromXml(xml));
            Check(xml == xml2, "XML lưu/đọc lại giống hệt (" + xml.Length + " ký tự)");
            TestStep clone = ProcedureSerializer.Clone(p.Steps[3]);
            Check(clone.Modules.Count == p.Steps[3].Modules.Count && clone != p.Steps[3], "Nhân bản bước (deep copy)");

            var case1 = p.Steps.First(s => s.Number == "74 · case 1");
            var st = case1.Modules.OfType<StateCheckModule>().First();
            Check(st.ParseRows().Count == 4 && st.ParseRows().Sum(r => r.Items.Count) == 8, "Bảng FPGA case 1: 4 dòng × 2 OUT");
            Check(p.Steps.Count(s => s.Number.StartsWith("74 · case")) == 33, "Đủ 33 test case FPGA (+2 mapper)");
            Check(case1.Modules.OfType<ChecklistModule>().First().Items.Contains("A5 ON   A4 ON   A3 ON   A2 ON   A1 ON   A0 OFF"), "Địa chỉ 1 = A0 OFF, còn lại ON");

            Check(ModuleRegistry.All.Count == 13, "Tìm thấy 13 loại module: " + string.Join(", ", ModuleRegistry.All.Select(m => m.Name)));

            // Tài khoản
            UserRepo.Create("admin", "Administrator", Roles.Admin, "1234");
            UserRepo.Create("op1", "Operator 1", Roles.Operator, "abcd");
            Check(UserRepo.Authenticate("admin", "1234") != null, "Đăng nhập admin đúng mật khẩu");
            Check(UserRepo.Authenticate("admin", "123x") == null, "Sai mật khẩu bị từ chối");
            bool dup = false;
            try { UserRepo.Create("op1", "", Roles.Operator, "abcd"); }
            catch (ArgumentException) { dup = true; }
            Check(dup, "Không tạo trùng tên đăng nhập");
            User op = UserRepo.Find("op1");
            UserRepo.SetActive(op.Id, false);
            Check(UserRepo.Authenticate("op1", "abcd") == null, "Tài khoản bị khóa không đăng nhập được");
            UserRepo.SetActive(op.Id, true);
            bool protect = false;
            try { UserRepo.SetActive(UserRepo.Find("1895").Id, false); }
            catch (InvalidOperationException) { protect = true; }
            bool protectRole = false;
            try { UserRepo.Update(UserRepo.Find("1895").Id, "", Roles.Operator); }
            catch (InvalidOperationException) { protectRole = true; }
            User builtIn = UserRepo.Authenticate("1895", "1895");
            Check(builtIn != null && builtIn.IsAdmin && protect && protectRole, "Tài khoản 1895 / 1895 có sẵn, là Admin, không khóa / không bỏ quyền được");

            // Cài đặt
            AppSettings s1 = AppSettings.Load();
            s1.PsuBaud = 9600;
            s1.TermiteLineEnding = LineEnding.LF;
            s1.Save();
            AppSettings s2 = AppSettings.Load();
            Check(s2.PsuBaud == 9600 && s2.TermiteLineEnding == LineEnding.LF, "Lưu/đọc cài đặt");
            Db.Execute("UPDATE settings SET value='Auto' WHERE key='TermiteLineEnding'");
            s2 = AppSettings.Load();
            Check(s2.TermiteLineEnding == LineEnding.CR, "Giá trị Auto của bản trước trong database: dùng mặc định CR");
            s2.PsuBaud = 115200;
            s2.Simulation = true;
            s2.Save();
            Session.Settings = AppSettings.Load();

            Db.Execute("UPDATE settings SET value=@v WHERE key='SerialRegex'", "@v", @"^\S{4,40}$");
            bool oldDefault = AppSettings.Load().SerialRegex == AppSettings.DefaultSerialRegex;
            Db.Execute("UPDATE settings SET value=@v WHERE key='SerialRegex'", "@v", @"^LAM\d{6}$");
            bool custom = AppSettings.Load().SerialRegex == @"^LAM\d{6}$";
            Db.Execute("UPDATE settings SET value=@v WHERE key='SerialRegex'", "@v", AppSettings.DefaultSerialRegex);
            Check(oldDefault && custom, "Mẫu S/N mặc định cũ trong database: tự đổi sang mẫu cho phép khoảng trắng; mẫu Admin tự đặt thì giữ nguyên");

            // Lưu phiên bản mới
            TestProcedure edit = ProcedureSerializer.Clone(p);
            edit.Name = p.Name;
            edit.Steps[0].Note = "Edited by selftest";
            int v = ProcedureRepo.SaveNewVersion(edit, "selftest", "admin");
            Check(v == 2 && ProcedureRepo.GetLatest(p.Name).Version == 2, "Lưu phiên bản mới = v2");
            Check(ProcedureRepo.GetVersion(p.Name, 1).Steps[0].Note != "Edited by selftest", "Bản v1 vẫn giữ nguyên");

            // Nguồn giả lập
            var sim = new SimulatedPowerSupply();
            sim.SetVoltageAsync(24).Wait();
            sim.SetOutputAsync(true).Wait();
            double mv = sim.MeasureVoltageAsync().Result;
            Check(Math.Abs(mv - 24) < 0.1, "Nguồn giả lập đo ~24 V (" + mv + ")");
        }

        // ------------------------------------------------------------------ đo điện áp sau khi bật nguồn

        /// <summary>Chạy 1 module nguồn với nguồn giả lập. during: gọi 1 lần sau duringMs. Trả về kết quả ghi vào log test.</summary>
        private static ModuleResult RunPsu(PowerSupplyModule m, SimulatedPowerSupply psu, int duringMs, Action<ModuleView> during, out long ms, out string screen)
        {
            var ctx = new RunContext();
            ctx.Psu = psu;
            ctx.Settings = Session.Settings;
            using (var host = new Form())
            using (ModuleView view = m.CreateView(ctx))
            {
                host.Controls.Add(view);
                host.Show();
                var sw = Stopwatch.StartNew();
                System.Threading.Tasks.Task task = view.RunAutoAsync();
                while (!task.IsCompleted && sw.ElapsedMilliseconds < 20000)
                {
                    Pump(20);
                    if (during != null && sw.ElapsedMilliseconds >= duringMs) { during(view); during = null; }
                }
                ms = sw.ElapsedMilliseconds;
                screen = string.Join(" | ", UiUtil.FindAll<Label>(view).Select(x => x.Text).Where(x => x.Length > 0));
                host.Hide();
                return view.GetResults()[0];
            }
        }

        private static double Volts(ModuleResult r)
        {
            return double.Parse(r.Measured.Split(' ')[0], System.Globalization.CultureInfo.InvariantCulture);
        }

        private static void PowerOnTests()
        {
            Log.AppendLine("--- Đo điện áp sau khi bật nguồn (nguồn giả lập lên chậm)");
            long ms;
            string screen;

            // Cách cũ (chờ cố định 800 ms rồi đo 1 lần): điện áp chưa lên hết. Dùng để chắc bài kiểm tra tái hiện đúng lỗi.
            var m = new PowerSupplyModule();
            m.VoltageWaitMs = 0;
            ModuleResult r = RunPsu(m, new SimulatedPowerSupply { RampMs = 1300 }, 0, null, out ms, out screen);
            Check(Volts(r) < 22, "Không chờ điện áp: tái hiện lỗi đọc sớm (" + r.Measured + " sau " + ms + " ms)");

            m = new PowerSupplyModule();
            r = RunPsu(m, new SimulatedPowerSupply { RampMs = 1300 }, 0, null, out ms, out screen);
            Check(Math.Abs(Volts(r) - 24) < 0.1 && r.Result == Verdict.Done && !r.Measured.Contains("(") && ms < 3500, "Bật nguồn, điện áp lên trong 1,3 s: log ghi " + r.Measured + " sau " + ms + " ms");
            r = RunPsu(m, new SimulatedPowerSupply { RampMs = 4000 }, 0, null, out ms, out screen);
            Check(Math.Abs(Volts(r) - 24) < 0.1 && ms >= 3900 && ms < 6500, "Điện áp lên rất chậm (4 s): log ghi " + r.Measured + " sau " + ms + " ms");
            r = RunPsu(m, new SimulatedPowerSupply(), 0, null, out ms, out screen);
            Check(Math.Abs(Volts(r) - 24) < 0.1 && ms < 2500, "Điện áp lên ngay: không phải chờ lâu (" + ms + " ms)");

            m = new PowerSupplyModule();
            m.Action = PsuAction.PowerCycle;
            m.OffTimeMs = 300;
            r = RunPsu(m, new SimulatedPowerSupply { RampMs = 2000 }, 0, null, out ms, out screen);
            Check(Math.Abs(Volts(r) - 24) < 0.1, "Tắt rồi bật lại: log ghi " + r.Measured);

            // Module "chỉ đo" ngay sau khi vừa bật
            var rising = new SimulatedPowerSupply { RampMs = 2000 };
            System.Threading.Tasks.Task.Run(() => rising.SetOutputAsync(true)).Wait();
            m = new PowerSupplyModule();
            m.Action = PsuAction.Measure;
            r = RunPsu(m, rising, 0, null, out ms, out screen);
            Check(Math.Abs(Volts(r) - 24) < 0.1, "Chỉ đo khi điện áp đang lên: log ghi " + r.Measured);

            // Không bao giờ tới 24 V (chập / chạm giới hạn dòng): không treo, ghi số thật và nói rõ
            m = new PowerSupplyModule();
            m.VoltageWaitMs = 2000;
            r = RunPsu(m, new SimulatedPowerSupply { MaxVolts = 18 }, 0, null, out ms, out screen);
            Check(Math.Abs(Volts(r) - 18) < 0.1 && r.Measured.Contains("24 V not reached") && screen.Contains("24 V not reached") && ms < 4500, "Không lên tới 24 V: " + r.Measured + " sau " + ms + " ms");

            // Dừng giữa chừng / bấm POWER OFF trong lúc chờ
            m = new PowerSupplyModule();
            r = RunPsu(m, new SimulatedPowerSupply { MaxVolts = 18 }, 1500, v => v.Cancel(), out ms, out screen);
            Check(r.Result == Verdict.Fail && r.Measured == "Cancelled" && ms < 2500, "Dừng test trong lúc chờ điện áp: dừng ngay (" + ms + " ms)");
            var off = new SimulatedPowerSupply { MaxVolts = 18 };
            r = RunPsu(m, off, 1500, v => off.EmergencyOff(), out ms, out screen);
            Check(r.Result == Verdict.Fail && r.Measured.Contains("switched OFF") && ms < 2500, "Bấm POWER OFF trong lúc chờ: " + r.Measured + " (" + ms + " ms)");

            // Quy trình lưu từ bản trước (XML chưa có mục mới) vẫn được chờ
            string xml = ProcedureSerializer.ToXml(ProcedureRepo.GetLatest(Seed.Lam007Procedure.Name));
            string old = System.Text.RegularExpressions.Regex.Replace(xml, @"\s*<VoltageWaitMs>\d+</VoltageWaitMs>", "");
            List<PowerSupplyModule> loaded = ProcedureSerializer.FromXml(old).Steps.SelectMany(x => x.Modules).OfType<PowerSupplyModule>().ToList();
            Check(old.Length < xml.Length && !old.Contains("VoltageWaitMs") && loaded.Count > 0 && loaded.All(x => x.VoltageWaitMs == 10000 && x.SettleMs == 800),
                "Quy trình lưu từ bản trước: " + loaded.Count + " module nguồn đều chờ điện áp, không phải lưu lại quy trình");
        }

        // ------------------------------------------------------------------ bước gửi lệnh bằng Termite (cửa sổ giả)

        private static string Board(string command)
        {
            switch (command)
            {
                case "GET_BOARD_VERSION": return "ACK\r\nVERSION=7\r\n_RDY\r\n";
                case "RQ_VERSION": return "ACK\r\nRobot uC VERSION 2.00\r\n_RDY\r\n";
                case "GET_FAN_RPM": return "ACK\r\nFan1 6000 Fan2 5700\r\n_RDY\r\n";
                default: return null;
            }
        }

        private static string Send(TermiteLink t, string command, int timeoutMs, out string error)
        {
            error = "";
            System.Threading.Tasks.Task<string> task = t.SendAsync(command, "_RDY", timeoutMs, CancellationToken.None);
            while (!task.IsCompleted) Pump(20);
            if (!task.IsFaulted) return task.Result;
            error = task.Exception.GetBaseException().Message;
            return null;
        }

        private static void TermiteTests()
        {
            Log.AppendLine("--- Bước gửi lệnh bằng Termite (cửa sổ Termite giả)");
            const string ok = "COM88 19200 bps, 8N1, no handshake";
            string port, err, text;
            int baud;
            Check(TermiteLink.ParseStatus(ok, out port, out baud) && port == "COM88" && baud == 19200 &&
                  !TermiteLink.ParseStatus("Disconnected - click to connect", out port, out baud) && !TermiteLink.ParseStatus("Waiting for port...", out port, out baud),
                "Đọc ô trạng thái của Termite");
            Check(File.Exists(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, @"termite\Termite.exe")), "Termite.exe đi kèm chương trình");

            // 1. Chưa có Termite nào mở: chương trình chuẩn bị file + ini rồi mở
            TermiteLink.PortCheckHandler free = (string p, out string e) => { e = ""; return true; };
            TermiteLink.PortCheckHandler busy = (string p, out string e) => { e = p + " is used by another program."; return false; };
            string ini = Path.Combine(TermiteLink.WorkDir, "Termite.ini");
            FakeTermite fake = null;
            string started = null;
            Action<string> none = TermiteLink.Launch;
            TermiteLink.PortCheckHandler blocked = TermiteLink.PortCheck;
            TermiteLink.PortCheck = free;
            TermiteLink.Launch = exe => { started = exe; fake = new FakeTermite(ok, Board, exe); };
            var link = new TermiteLink("COM88", 19200, new AppSettings().TermiteLineEnding);
            string r1 = Send(link, "GET_BOARD_VERSION", 3000, out err);
            Check(r1 != null && r1.Contains("VERSION=7") && r1.Contains("_RDY") && !r1.Contains("GET_BOARD_VERSION"), "Tự mở Termite, nhập lệnh, đọc phản hồi: " + (r1 ?? err).Replace("\r\n", " | "));
            string iniText = File.Exists(ini) ? File.ReadAllText(ini) : "";
            Check(started == Path.Combine(TermiteLink.WorkDir, "Termite.exe") && File.Exists(started) && iniText.Contains("Port=COM88") && iniText.Contains("Baud=19200") &&
                  iniText.Contains("AppendLine=1") && iniText.Contains("AutoClosePort=0"), "Termite chạy từ thư mục riêng, Termite.ini đúng cổng / tốc độ / CR (mặc định)");
            string logFile = TermiteLink.LogFile;
            Check(link.LastSource == "Termite log file" && iniText.Contains("[Filters]") && iniText.Contains("Log File=1") && iniText.Contains("filename=" + logFile) && iniText.Contains("binarymode=1") &&
                  File.Exists(Path.Combine(TermiteLink.WorkDir, "Log_File.flt")), "Bật plug-in Log File, phản hồi đọc từ file log của Termite");
            started = null;
            string r2 = Send(link, "RQ_VERSION", 3000, out err);
            Check(r2 != null && r2.Contains("VERSION 2.00") && !r2.Contains("VERSION=7") && started == null && fake.Commands.Count == 2, "Lệnh thứ 2 dùng lại cửa sổ đang mở, không lẫn phản hồi cũ");
            fake.Echo = false;
            string r3 = Send(link, "GET_FAN_RPM", 3000, out err);
            Check(r3 != null && r3.Contains("Fan1 6000"), "Termite tắt Local echo vẫn đọc được phản hồi");
            fake.Echo = true;
            fake.Blank = true;
            string rb = Send(link, "GET_BOARD_VERSION", 3000, out err);
            Check(rb != null && rb.Contains("VERSION=7") && !rb.Contains("GET_BOARD_VERSION") && link.LastSource == "Termite log file",
                "Không đọc được chữ trong cửa sổ: vẫn có phản hồi từ log, lệnh gửi đi (local echo) được tách ra");
            fake.Blank = false;
            Check(TermiteLink.Printable("A\0B\rC\nD\r\nE\x1B") == "A[00]B\r\nC\r\nD\r\nE[1B]", "Dữ liệu thô trong log: thống nhất xuống dòng, ký tự điều khiển hiện mã hex");
            string r4 = Send(link, "NO_SUCH_COMMAND", 700, out err);
            Check(r4 != null && r4.Trim().Length == 0 && err == "", "Board không trả lời: kết quả rỗng sau thời gian chờ, không báo lỗi Termite");

            // 2. Người test tự gõ lệnh trong Termite rồi bấm "Read from Termite"
            fake.Append("GET_FAN_RPM\r\nACK\r\nFan1 10 Fan2 20\r\n_RDY\r\nGET_FAN_RPM\r\nACK\r\nFan1 0 Fan2 0\r\n_RDY\r\n");
            string read = link.ReadAsync("GET_FAN_RPM", CancellationToken.None).Result;
            Check(read.Contains("Fan1 0 Fan2 0") && !read.Contains("Fan1 10"), "Đọc kết quả người test tự gõ: chỉ lấy lần gõ cuối");

            // 3. Rời bước: Termite do chương trình mở được đóng
            link.Release();
            for (int i = 0; i < 100 && fake.IsOpen; i++) Pump(30);
            Check(!fake.IsOpen, "Rời bước gửi lệnh: đóng Termite do chương trình mở (nhả cổng COM)");

            // Log không hoạt động (plug-in không nạp được / file log bị khóa): đọc cửa sổ như bình thường
            TermiteLink.Launch = exe => { fake = new FakeTermite(ok, Board); };
            string rw = Send(link, "GET_BOARD_VERSION", 3000, out err);
            Check(rw != null && rw.Contains("VERSION=7") && !rw.Contains("GET_BOARD_VERSION") && link.LastSource == "Termite window", "Plug-in log không chạy: tự chuyển sang đọc cửa sổ Termite");
            link.Dispose();
            TermiteLink.Launch = exe => { fake = new FakeTermite(ok, Board, exe); };
            using (new FileStream(logFile, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                rw = Send(link, "GET_BOARD_VERSION", 3000, out err);
                Check(rw != null && rw.Contains("VERSION=7") && link.LastSource == "Termite window" && File.ReadAllText(ini).Contains("Log File=0"),
                    "File log bị khóa: tắt log (Termite không báo lỗi), đọc cửa sổ" + (err == "" ? "" : ": " + err));
                link.Dispose();
            }
            File.WriteAllText(logFile, new string('x', 1000001));
            rw = Send(link, "GET_BOARD_VERSION", 3000, out err);
            Check(rw != null && rw.Contains("VERSION=7") && link.LastSource == "Termite log file" && new FileInfo(logFile).Length < 1000, "File log quá 1 MB: ghi lại từ đầu");
            link.Dispose();

            // 4. Người dùng đã mở sẵn Termite đúng cổng: dùng luôn, không mở thêm, không đóng
            TermiteLink.Launch = none;
            TermiteLink.PortCheck = busy;
            var mine = new FakeTermite(ok, Board);
            Check(TermiteLink.CheckReady("COM88", 19200, out text), "Kiểm tra thiết bị: cổng đang mở trong Termite vẫn đạt (" + text + ")");
            Check(!TermiteLink.CheckReady("COM88", 9600, out text) && text.Contains("19200") && text.Contains("9600"), "Termite mở sai tốc độ thì báo rõ: " + text);
            string r5 = Send(link, "GET_BOARD_VERSION", 3000, out err);
            Check(r5 != null && r5.Contains("VERSION=7") && link.LastSource == "Termite window", "Dùng cửa sổ Termite người dùng đã mở" + (err == "" ? "" : ": " + err));
            link.Dispose();
            Pump(300);
            Check(mine.IsOpen, "Termite của người dùng không bị đóng");
            mine.Close();

            // 5. Cổng bận / không có cổng, Termite không mở được cổng
            string r6 = Send(link, "GET_BOARD_VERSION", 1000, out err);
            Check(r6 == null && err.Contains("used by another program"), "Cổng bị chương trình khác chiếm: " + err);
            TermiteLink.PortCheck = free;
            TermiteLink.Launch = exe => { fake = new FakeTermite("Disconnected - click to connect", Board); };
            string r7 = Send(link, "GET_BOARD_VERSION", 1000, out err);
            Check(r7 == null && err.Contains("cannot open COM88") && !fake.IsOpen, "Termite không mở được cổng: " + err);

            // 6. Cài đặt CR / LF / CRLF được ghi vào Termite.ini
            TermiteLink.Launch = exe => { fake = new FakeTermite(ok, Board, exe); };
            var crlf = new TermiteLink("COM88", 19200, LineEnding.CRLF);
            Send(crlf, "GET_BOARD_VERSION", 3000, out err);
            crlf.Dispose();
            bool forced = File.ReadAllText(ini).Contains("AppendLine=3");
            Send(link, "GET_BOARD_VERSION", 3000, out err);
            link.Dispose();
            Check(forced && File.ReadAllText(ini).Contains("AppendLine=1"), "Cài đặt CRLF, rồi CR được ghi vào Termite.ini");

            // 7. Cả trang chạy test (không giả lập): bước gửi lệnh mở Termite, PASS, sang bước khác thì đóng
            TermiteLink.Launch = exe => { started = exe; fake = new FakeTermite(ok, Board, exe); };
            started = null;
            Session.CurrentUser = UserRepo.Find("admin");
            TestProcedure all = ProcedureRepo.GetLatest(Seed.Lam007Procedure.Name);
            var proc = new TestProcedure();
            proc.Name = all.Name;
            proc.Version = all.Version;
            proc.Steps.Add(all.Steps.First(s => s.Number == "39–40"));
            proc.Steps.Add(all.Steps.First(s => s.Number == "41–42"));
            proc.Steps.Add(all.Steps.First(s => s.Number == "43"));
            var ctx = new RunContext();
            ctx.Psu = new SimulatedPowerSupply();
            ctx.Uut = new TermiteLink("COM88", 19200, LineEnding.CR);
            ctx.Settings = Session.Settings;
            ctx.Simulated = false;
            using (var main = new MainForm())
            using (var host = new Form())
            {
                host.StartPosition = FormStartPosition.Manual;
                host.SetBounds(0, 0, 1366, 760);
                var runner = new RunnerPage(main, proc, "SN-TERMITE", "WO0029289", ctx);
                runner.Dock = DockStyle.Fill;
                host.Controls.Add(runner);
                host.Show();
                var sw = Stopwatch.StartNew();
                while ((Find<StepView>(runner) == null || !Find<StepView>(runner).IsComplete) && sw.ElapsedMilliseconds < 15000) Pump(50);
                Pump(400);
                Shot(host, "18_termite_step");
                Button nextBtn = FindButton(runner, "NEXT");
                Rectangle wnd = fake.Bounds, btn = nextBtn.RectangleToScreen(nextBtn.ClientRectangle);
                Check(fake.IsTopMost && host.Bounds.Contains(wnd) && !wnd.IntersectsWith(btn), "Termite nổi trên cùng, nằm trong vùng bước, không che nút NEXT (" + wnd + ")");
                StepView v1 = Find<StepView>(runner);
                List<StepResultRow> rows = v1.CollectResults();
                Check(v1.IsComplete && rows.Count == 1 && rows[0].Result.Result == Verdict.Pass && rows[0].Result.Measured.Contains("VERSION=7"),
                    "Bước 39–40 chạy qua Termite: " + rows[0].Result.Result + " – " + rows[0].Result.Measured);
                FakeTermite first = fake;
                FindButton(runner, "NEXT").PerformClick();
                sw.Restart();
                while (!Find<StepView>(runner).IsComplete && sw.ElapsedMilliseconds < 15000) Pump(50);
                rows = Find<StepView>(runner).CollectResults();
                Check(first.IsOpen && fake == first && rows[0].Result.Result == Verdict.Pass && ctx.Uut.LastSource == "Termite log file", "Bước 41–42 dùng tiếp cửa sổ đó: " + rows[0].Result.Measured);
                FindButton(runner, "NEXT").PerformClick();
                for (int i = 0; i < 100 && first.IsOpen; i++) Pump(30);
                Check(!first.IsOpen && Find<StepView>(runner).Step.Number == "43", "Sang bước 43 (không gửi lệnh): Termite được đóng");
                runner.Abort("selftest");
                host.Hide();
            }
            Session.CurrentUser = null;
            TermiteLink.Launch = none;
            TermiteLink.PortCheck = blocked;
        }

        // ------------------------------------------------------------------ chạy giao diện

        private static void Pump(int ms)
        {
            var sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < ms)
            {
                Application.DoEvents();
                Thread.Sleep(10);
            }
        }

        /// <summary>Chữ (có dấu tiếng Việt) còn hiện trên cửa sổ: giao diện phải hoàn toàn bằng tiếng Anh.</summary>
        private static readonly System.Text.RegularExpressions.Regex Vietnamese = new System.Text.RegularExpressions.Regex(
            "[àáảãạăằắẳẵặâầấẩẫậèéẻẽẹêềếểễệìíỉĩịòóỏõọôồốổỗộơờớởỡợùúủũụưừứửữựỳýỷỹỵđ]|\\b(Xong|Khi|Sai|Trang|Theo|Sang)\\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

        private static List<string> VietnameseTexts(Control root)
        {
            var found = new List<string>();
            if (Vietnamese.IsMatch(root.Text ?? "")) found.Add(root.Text);
            foreach (Control c in root.Controls) found.AddRange(VietnameseTexts(c));
            var grid = root as DataGridView;
            if (grid != null) found.AddRange(grid.Columns.Cast<DataGridViewColumn>().Select(x => x.HeaderText).Where(x => Vietnamese.IsMatch(x)));
            return found;
        }

        private static void Shot(Control c, string name)
        {
            Pump(150);
            List<string> vi = VietnameseTexts(c);
            if (vi.Count > 0) Check(false, "Còn chữ tiếng Việt trên màn hình " + name + ": " + string.Join(" | ", vi.Take(5)));
            try
            {
                using (var bmp = new Bitmap(c.Width, c.Height))
                {
                    c.DrawToBitmap(bmp, new Rectangle(0, 0, c.Width, c.Height));
                    bmp.Save(Path.Combine(_out, name + ".png"), ImageFormat.Png);
                }
            }
            catch (Exception ex)
            {
                Note("Không chụp được " + name + ": " + ex.Message);
            }
        }

        private static T Find<T>(Control root) where T : Control
        {
            return UiUtil.FindAll<T>(root).FirstOrDefault();
        }

        private static Button FindButton(Control root, string startsWith)
        {
            return UiUtil.FindAll<Button>(root).FirstOrDefault(b => b.Text.StartsWith(startsWith) && b.Visible);
        }

        private static void UiRun()
        {
            Session.CurrentUser = UserRepo.Find("admin");
            var main = new MainForm();
            main.WindowState = FormWindowState.Normal;
            main.StartPosition = FormStartPosition.Manual;
            main.Location = new Point(0, 0);
            main.Size = new Size(1366, 860);
            Session.CurrentUser = null;
            main.Show();
            Pump(300);
            Shot(main, "01_login");

            Session.CurrentUser = UserRepo.Authenticate("admin", "1234");
            main.OnLoggedIn();
            Pump(700);
            Shot(main, "02_equipment");
            Check(Session.Hardware.Psu != null && Session.Hardware.Psu.IsSimulated, "Quét thiết bị (giả lập) OK");

            main.GoScan();
            Pump(300);
            Shot(main, "03_scan");

            // Chạy hết quy trình với thời gian chờ rút ngắn
            TestProcedure p = ProcedureRepo.GetLatest(Seed.Lam007Procedure.Name);
            foreach (TestStep s in p.Steps)
            {
                foreach (DelayModule d in s.Modules.OfType<DelayModule>()) d.Seconds = 1;
                foreach (PowerSupplyModule m in s.Modules.OfType<PowerSupplyModule>()) { m.SettleMs = 50; m.OffTimeMs = 300; }
            }
            // Quy trình mặc định không còn dùng module Nhập chữ và Chờ (chỉ có ở các bước lập trình / cao áp đã bỏ):
            // thêm 1 bước cuối chỉ trong bộ nhớ (không lưu vào quy trình) để vẫn chạy thử 2 module này.
            var extra = new TestStep();
            extra.Section = "selftest";
            extra.SectionTitle = "Modules not used in the default procedure";
            extra.Number = "ST1";
            extra.Text = "Selftest: text input + wait / countdown.";
            var input = new TextInputModule();
            input.Label = "Test checksum";
            input.Expected = "30f967";
            extra.Modules.Add(input);
            var delay = new DelayModule();
            delay.Seconds = 1;
            delay.Message = "Test wait";
            extra.Modules.Add(delay);
            p.Steps.Add(extra);
            main.StartRun(p, "SIM-SELFTEST-001", "WO0029289", null);
            Pump(300);

            var shotsAt = new Dictionary<string, string>
            {
                { "34", "04_step_checklist" }, { "36", "05_step_power_on" }, { "39–40", "06_step_uut_command" },
                { "48", "07_step_state" }, { "74 · case 1", "08_step_fpga_case" }, { "77", "09_step_measure" },
                { "ST1", "10_step_input_delay" }
            };
            int done = 0;
            for (int guard = 0; guard < p.Steps.Count * 4; guard++)
            {
                var runner = Find<RunnerPage>(main);
                if (runner == null) break;
                StepView view = Find<StepView>(runner);
                if (view == null) { Pump(100); continue; }

                // chờ module tự chạy tới lượt, điền đáp án đúng
                var sw = Stopwatch.StartNew();
                while (!view.IsComplete && sw.ElapsedMilliseconds < 20000)
                {
                    foreach (ModuleView mv in view.Views)
                        if (mv.Enabled && !mv.IsComplete && !mv.IsAuto) mv.FillExpected();
                    Pump(60);
                }
                string number = view.Step.Number;
                string shotName;
                if (shotsAt.TryGetValue(number, out shotName))
                {
                    runner.Invalidate(true);
                    Shot(main, shotName);
                }
                if (!view.IsComplete)
                {
                    Check(false, "Bước " + number + " không hoàn thành được");
                    break;
                }
                List<ModuleResult> fails = view.CollectResults().Select(r => r.Result).Where(r => r.IsFail).ToList();
                if (fails.Count > 0)
                {
                    Check(false, "Bước " + number + " FAIL: " + string.Join("; ", fails.Select(f => f.Label + "=" + f.Measured)));
                    break;
                }
                Button next = FindButton(runner, "NEXT") ?? FindButton(runner, "FINISH");
                if (next == null || !next.Enabled) { Pump(200); continue; }
                next.PerformClick();
                done++;
                Pump(80);
            }
            Check(done == p.Steps.Count, "Chạy hết " + done + "/" + p.Steps.Count + " bước ở chế độ giả lập");

            Pump(300);
            var result = Find<ResultPage>(main);
            Check(result != null, "Hiện trang kết quả");
            Shot(main, "11_result");

            DataRowCollectionCheck();

            // Các cửa sổ phụ
            using (var f = new ProcedureEditorForm())
            {
                f.WindowState = FormWindowState.Normal;
                f.StartPosition = FormStartPosition.Manual;
                f.Location = new Point(0, 0);
                f.Size = new Size(1500, 900);
                f.Show();
                Pump(500);
                Shot(f, "12_editor");
                f.Hide();
            }
            using (var f = new SettingsForm())
            {
                f.Show();
                Pump(300);
                Shot(f, "13_settings");
                f.Hide();
            }
            using (var f = new LogViewerForm())
            {
                f.Show();
                Pump(500);
                Shot(f, "14_history");
                f.Hide();
            }
            using (var f = new UserManagerForm())
            {
                f.Show();
                Pump(300);
                Shot(f, "15_users");
                f.Hide();
            }
            var sampleFails = new List<StepResultRow>
            {
                new StepResultRow("Measurement", new ModuleResult("J13 pin 5 to pin 14", "20 – 24", "18.2", "V", Verdict.Fail))
            };
            using (var f = new FailDialog("9.4  77  Check the voltage at Pin# 5 with ref to Pin# 14 of J13 connector", sampleFails, false))
            {
                f.Show();
                Pump(200);
                Shot(f, "16_fail_dialog");
                f.Hide();
            }
            TestProcedure lp = ProcedureRepo.GetLatest(Seed.Lam007Procedure.Name);
            TestStep powerStep = lp.Steps.First(s => s.Number == "76");
            using (var f = new StepPreviewForm(powerStep, lp.Steps.IndexOf(powerStep), lp.Steps.Count))
            {
                f.Show();
                Pump(1200);
                Shot(f, "17_preview_power_cycle");
                f.Hide();
            }
            main.Hide();
            main.Dispose();
        }

        // ------------------------------------------------------------------ đồng bộ ổ mạng chung (nhiều trạm giả lập)

        private static long Count(SqliteDb db, string table)
        {
            return Convert.ToInt64(db.Scalar("SELECT COUNT(*) FROM " + table));
        }

        private static string Setting(SqliteDb db, string key)
        {
            object v = db.Scalar("SELECT value FROM settings WHERE key=@k", "@k", key);
            return v == null || v == DBNull.Value ? null : Convert.ToString(v);
        }

        /// <summary>Chuyển sang "máy" có thư mục gốc baseDir (database riêng của máy đó).</summary>
        private static void UseStation(string baseDir)
        {
            AppPaths.BaseDir = baseDir;
            Session.CurrentUser = null;
            Session.Settings = File.Exists(AppPaths.DbFile) ? AppSettings.Load() : null;
        }

        private static void SyncTests()
        {
            string baseA = AppPaths.BaseDir;
            string shared = Path.Combine(_out, "shared");
            string baseB = Path.Combine(_out, "baseB");
            string baseC = Path.Combine(_out, "baseC");
            foreach (string d in new[] { shared, baseB, baseC })
            {
                if (Directory.Exists(d)) Directory.Delete(d, true);
            }
            Directory.CreateDirectory(shared);
            string name = Seed.Lam007Procedure.Name;
            Log.AppendLine("--- Đồng bộ ổ mạng chung: " + shared);

            // ===== Trạm A bật ổ mạng chung → tạo database chung từ dữ liệu của A
            UseStation(baseA);
            Session.CurrentUser = UserRepo.Find("admin");
            Check(!SyncService.Enabled && SyncService.SyncNow(false).NotConfigured, "Chưa cài ổ mạng: chạy độc lập như cũ");
            AppSettings sa = AppSettings.Load();
            sa.StationName = "TRAM-A";
            sa.SharedDir = shared;
            sa.Save();
            Session.Settings = AppSettings.Load();
            long runsA = Count(Db.Local, "test_runs");
            SyncResult r1 = SyncService.SyncNow(true);
            Check(r1.Ok && r1.Created && r1.Seeded, "A tạo database chung: " + r1.Summary());
            var master = new SqliteDb(SyncService.MasterFile(shared), 30, true);
            Check(Count(master, "procedures") == ProcedureRepo.Count() && Count(master, "users") == UserRepo.Count(),
                "Database chung có đủ quy trình (" + Count(master, "procedures") + " phiên bản) + tài khoản (" + Count(master, "users") + ") của A");
            Check(Count(master, "test_runs") == runsA && Count(master, "step_results") == Count(Db.Local, "step_results"),
                "Kết quả test của A đã gửi lên: " + Count(master, "test_runs") + " lần, " + Count(master, "step_results") + " dòng");
            Check(Setting(master, "PsuVoltage") != null && Setting(master, "StationName") == null && Setting(master, "SharedDir") == null,
                "Database chung có cài đặt chung, không có cài đặt riêng (tên trạm, thư mục chung)");
            Check(RunRepo.PendingUpload() == 0, "A không còn lần test chờ gửi");
            SyncResult r2 = SyncService.SyncNow(false);
            Check(r2.Ok && !r2.Joined && r2.RunsPushed == 0 && r2.ProceduresChanged == 0 && r2.UsersChanged == 0 && r2.SettingKeys.Count == 0 &&
                  Count(master, "test_runs") == runsA, "Đồng bộ lần 2: không gửi trùng, không thay đổi (" + r2.Summary() + ")");

            // ===== Admin A sửa quy trình (kèm ảnh), tạo tài khoản, đổi cài đặt chung
            TestProcedure pa = ProcedureRepo.GetLatest(name);
            int vBefore = pa.Version;
            using (var bmp = new Bitmap(40, 30))
            {
                bmp.Save(Path.Combine(AppPaths.ImagesDir, "sync_test.png"), ImageFormat.Png);
            }
            pa.Steps[1].Note = "Sửa từ trạm A";
            pa.Steps[1].Image = "sync_test.png";
            int vA = ProcedureRepo.SaveNewVersion(pa, "sửa từ A", "admin");
            Check(vA == vBefore + 1 && Convert.ToInt32(master.Scalar("SELECT MAX(version) FROM procedures WHERE name=@n", "@n", name)) == vA &&
                  ProcedureRepo.GetLatest(name).Version == vA, "A lưu v" + vA + " lên database chung và chép về máy A");
            Check(File.Exists(Path.Combine(SyncService.SharedImagesDir(shared), "sync_test.png")), "Ảnh minh họa của bước được đẩy lên ổ mạng khi lưu");
            UserRepo.Create("op2", "Công nhân 2", Roles.Operator, "op2pw");
            Check(Convert.ToInt64(master.Scalar("SELECT COUNT(*) FROM users WHERE username='op2'")) == 1 && UserRepo.Find("op2") != null,
                "Tạo tài khoản op2 → có trên database chung và máy A");
            Check(Convert.ToInt64(master.Scalar("SELECT COUNT(*) FROM audit WHERE action='USER_CREATE' AND station='TRAM-A'")) == 1,
                "Nhật ký thao tác Admin ghi cả trên database chung (kèm tên trạm)");
            AppSettings changed = Session.Settings.Clone();
            changed.PsuVoltage = 23.5;
            changed.UutPort = "COM9";
            List<string> keys = changed.ChangedSharedKeys(Session.Settings);
            Check(keys.Count == 1 && keys[0] == "PsuVoltage", "Chỉ cài đặt chung đã đổi được gửi lên (" + string.Join(",", keys) + ")");
            SyncService.SaveSharedSettings(changed, keys);
            changed.Save();
            Session.Settings = AppSettings.Load();
            Check(Setting(master, "PsuVoltage") == "23.5" && Setting(master, "UutPort") == null, "Cài đặt chung 23.5 V lên ổ mạng, cổng COM riêng thì không");

            // ===== Trạm B: máy mới, chọn thư mục chung trong Cài đặt
            UseStation(baseB);
            Db.Initialize();
            Check(ProcedureRepo.Count() == 1 && UserRepo.Count() == 1 && UserRepo.Authenticate("1895", "1895") != null, "B: máy mới đăng nhập được ngay bằng 1895 (không phải tạo Admin)");
            string joinError;
            Check(JoinShared(shared, out joinError), "B: dùng dữ liệu từ ổ mạng chung " + (joinError ?? "OK"));
            Session.Settings.StationName = "TRAM-B";
            Session.Settings.Simulation = true;
            Session.Settings.Save();
            TestProcedure pb = ProcedureRepo.GetLatest(name);
            Check(pb != null && pb.Version == vA && pb.Steps[1].Note == "Sửa từ trạm A", "B nhận quy trình mới nhất v" + vA);
            Check(ProcedureRepo.Count() == Count(master, "procedures") &&
                  Convert.ToString(Db.Scalar("SELECT created_at || length(xml) FROM procedures WHERE name=@n AND version=1", "@n", name)) ==
                  Convert.ToString(master.Scalar("SELECT created_at || length(xml) FROM procedures WHERE name=@n AND version=1", "@n", name)),
                "B: bảng quy trình giống hệt database chung (v1 mặc định của B được thay bằng v1 chung)");
            Check(UserRepo.Authenticate("op2", "op2pw") != null && UserRepo.Authenticate("admin", "1234") != null, "B: đăng nhập bằng tài khoản chung (admin, op2)");
            AppSettings sbLoaded = AppSettings.Load();
            Check(Math.Abs(sbLoaded.PsuVoltage - 23.5) < 1e-9 && sbLoaded.StationName == "TRAM-B" && sbLoaded.UutPort == "",
                "B: nhận cài đặt chung 23.5 V, giữ tên trạm/cổng COM riêng");
            Check(File.Exists(Path.Combine(AppPaths.ImagesDir, "sync_test.png")), "B: nhận ảnh minh họa");

            // ===== B test 1 board → kết quả lên database chung
            Session.CurrentUser = UserRepo.Find("op2");
            long rid = RunRepo.StartRun("SIM-B-001", "WO0029289", pb, "op2", "TRAM-B", "SIM", true);
            RunRepo.SaveStepResults(rid, 0, pb.Steps[0], 1, new List<StepResultRow>
            {
                new StepResultRow("Đo giá trị", new ModuleResult("Thử", "1 – 2", "1.5", "V", Verdict.Pass))
            });
            Check(RunRepo.PendingUpload() == 0, "Lần test đang chạy (RUNNING) chưa gửi");
            RunRepo.Finish(rid, RunResults.Pass);
            SyncResult rb = SyncService.SyncNow(false);
            List<RunInfo> mh = RunRepo.HistoryForSerial(master, "SIM-B-001");
            Check(rb.Ok && rb.RunsPushed == 1 && mh.Count == 1 && mh[0].Station == "TRAM-B" && mh[0].Result == RunResults.Pass &&
                  RunRepo.StepResults(master, mh[0].Id).Rows.Count == 1, "B gửi lần test kèm chi tiết lên database chung");
            RunRepo.AppendRemark(rid, "ghi chú sau khi gửi");
            SyncResult rb2 = SyncService.SyncNow(false);
            mh = RunRepo.HistoryForSerial(master, "SIM-B-001");
            Check(rb2.RunsPushed == 1 && mh.Count == 1 && mh[0].Remark == "ghi chú sau khi gửi" && RunRepo.StepResults(master, mh[0].Id).Rows.Count == 1,
                "Thêm ghi chú sau khi gửi → cập nhật, không nhân đôi");

            // ===== A thấy lịch sử của B; A khóa op2 → B nhận
            UseStation(baseA);
            Session.CurrentUser = UserRepo.Find("admin");
            List<RunInfo> all = RunRepo.HistoryAllStations("SIM-B-001");
            Check(all.Count == 1 && all[0].Station == "TRAM-B", "A thấy serial SIM-B-001 đã PASS ở TRAM-B (cảnh báo test lại)");
            Check(RunRepo.HistoryAllStations("SIM-SELFTEST-001").Count == 1, "Lịch sử mọi trạm không bị trùng (cùng uid)");
            UserRepo.SetActive(UserRepo.Find("op2").Id, false);
            bool lastAdmin = false;
            try { UserRepo.SetActive(UserRepo.Find("1895").Id, false); }
            catch (InvalidOperationException) { lastAdmin = true; }
            Check(lastAdmin && Convert.ToInt64(master.Scalar("SELECT COUNT(*) FROM users WHERE username='1895' AND role='Admin' AND active=1")) == 1,
                "Database chung có tài khoản 1895 (Admin), không khóa được");
            UseStation(baseB);
            SyncResult rb3 = SyncService.SyncNow(false);
            Check(rb3.Ok && rb3.UsersChanged >= 1 && UserRepo.Authenticate("op2", "op2pw") == null, "B: op2 bị A khóa → không đăng nhập được nữa");

            // ===== Mất mạng ở B
            AppSettings sb = Session.Settings;
            sb.SharedDir = Path.Combine(_out, "khong_ton_tai");
            Session.CurrentUser = UserRepo.Find("admin");
            TestProcedure pOff = ProcedureRepo.GetLatest(name);
            pOff.Steps[2].Note = "offline";
            bool offProc = false;
            try { ProcedureRepo.SaveNewVersion(pOff, "offline", "admin"); }
            catch (SharedUnavailableException) { offProc = true; }
            Check(offProc && ProcedureRepo.GetLatest(name).Version == vA && !Directory.Exists(sb.SharedDir),
                "Mất mạng: Admin lưu quy trình bị từ chối rõ ràng, không lưu nửa vời, không tạo thư mục lạ");
            bool offUser = false;
            try { UserRepo.Create("op3", "", Roles.Operator, "1111"); }
            catch (SharedUnavailableException) { offUser = true; }
            Check(offUser && UserRepo.Find("op3") == null, "Mất mạng: tạo tài khoản bị từ chối");
            var sw = Stopwatch.StartNew();
            SyncResult rOff = SyncService.SyncNow(false);
            Check(!rOff.Ok && !string.IsNullOrEmpty(rOff.Error) && sw.ElapsedMilliseconds < 20000,
                "Mất mạng: đồng bộ báo lỗi sau " + sw.ElapsedMilliseconds + " ms: " + (rOff.Error ?? "").Replace("\n", " "));
            Check(UserRepo.Authenticate("admin", "1234") != null, "Mất mạng: vẫn đăng nhập được (tài khoản trên máy)");
            long rid2 = RunRepo.StartRun("SIM-B-002", "WO0029289", pb, "admin", "TRAM-B", "SIM", true);
            RunRepo.Finish(rid2, RunResults.Fail);
            Check(RunRepo.PendingUpload() == 1, "Mất mạng: vẫn test được, kết quả chờ gửi");
            sb.SharedDir = shared;
            SyncResult rOn = SyncService.SyncNow(false);
            Check(rOn.Ok && rOn.RunsPushed == 1 && RunRepo.PendingUpload() == 0 && RunRepo.HistoryForSerial(master, "SIM-B-002").Count == 1,
                "Có mạng lại: tự gửi kết quả đang chờ");
            Check(ProcedureRepo.LatestInfo(name).Version == vA, "Kiểm tra phiên bản mới nhất đọc từ database chung");

            // ===== Trạm C: đã có dữ liệu riêng (Admin riêng + 1 lần test) rồi mới nối vào
            UseStation(baseC);
            Db.Initialize();
            Session.Settings = AppSettings.Load();
            Session.Settings.StationName = "TRAM-C";
            Session.Settings.Save();
            UserRepo.Create("quanly", "Quản lý C", Roles.Admin, "9999");
            long rc = RunRepo.StartRun("SIM-C-001", "WO0029289", ProcedureRepo.GetLatest(name), "quanly", "TRAM-C", "SIM", true);
            RunRepo.Finish(rc, RunResults.Pass);
            Session.Settings.SharedDir = shared;
            Session.Settings.Save();
            SyncResult rc1 = SyncService.SyncNow(false);
            Check(rc1.Ok && rc1.Joined && rc1.BackupFile != null && File.Exists(rc1.BackupFile),
                "C nối vào: sao lưu database cũ trước (" + (rc1.BackupFile == null ? "-" : Path.GetFileName(rc1.BackupFile)) + ")");
            Check(UserRepo.Find("quanly") == null && UserRepo.Find("admin") != null && ProcedureRepo.GetLatest(name).Version == vA,
                "C: tài khoản + quy trình theo dữ liệu chung");
            Check(RunRepo.HistoryForSerial(master, "SIM-C-001").Count == 1, "C: lần test cũ của C được gửi lên database chung");
            SyncResult rc2 = SyncService.SyncNow(false);
            Check(rc2.Ok && !rc2.Joined && rc2.BackupFile == null, "C: lần đồng bộ sau không sao lưu lại");

            // ===== Nhiều máy ghi cùng lúc
            ConcurrencyTest(shared, "đĩa thường");
            string unc = shared.Length > 2 && shared[1] == ':' ? @"\\localhost\" + shared[0] + "$" + shared.Substring(2) : null;
            bool uncOk = false;
            try { uncOk = unc != null && Directory.Exists(unc); }
            catch (Exception) { }
            if (uncOk)
            {
                Session.Settings.SharedDir = unc;
                SyncResult ru = SyncService.SyncNow(false);
                Check(ru.Ok && !ru.Joined, "Đường dẫn UNC qua SMB (" + unc + "): mở được, cùng database chung");
                ConcurrencyTest(unc, "UNC/SMB");
                Session.Settings.SharedDir = shared;
            }
            else
            {
                Note("Bỏ qua thử UNC (không truy cập được " + unc + ")");
            }

            // ===== File database chung bị mất: đồng bộ thường không tự tạo lại; Admin tạo lại → các máy tự gửi lại dữ liệu
            string lost = SyncService.MasterFile(shared) + ".lost";
            File.Move(SyncService.MasterFile(shared), lost);
            SyncResult rMiss = SyncService.SyncNow(false);
            Check(!rMiss.Ok && !File.Exists(SyncService.MasterFile(shared)), "Mất file chung: đồng bộ nền báo lỗi, không tự tạo database chung mới");
            UseStation(baseA);
            SyncResult rA = SyncService.SyncNow(true);
            UseStation(baseB);
            SyncResult rB = SyncService.SyncNow(false);
            UseStation(baseC);
            SyncResult rC = SyncService.SyncNow(false);
            long runsNow = Count(master, "test_runs");
            Check(rA.Ok && rA.Created && rA.Seeded && rB.Ok && rB.Joined && rC.Ok && rC.Joined && runsNow == runsA + 3,
                "Khôi phục: A tạo lại database chung, B và C tự gửi lại kết quả (" + runsNow + " lần test)");
            File.Delete(lost);
            Check(Directory.GetFiles(shared, "*creating*").Length == 0, "Tạo database chung (qua file tạm rồi đổi tên): không để lại file tạm");

            MoreSyncTests(shared, baseA, baseB, baseC);
            FixRoundTests(shared, baseA, baseB);
            AppUpdateTest(shared, baseA);
            Round3Tests();
            Round4Tests();
            Request5Tests();

            // ===== Ảnh màn hình (trạm A)
            UseStation(baseA);
            SyncService.SyncNow(false);
            var main = new MainForm();
            main.WindowState = FormWindowState.Normal;
            main.StartPosition = FormStartPosition.Manual;
            main.Location = new Point(0, 0);
            main.Size = new Size(1366, 860);
            main.Show();
            Session.CurrentUser = UserRepo.Authenticate("admin", "1234"); // sau GoLogin của MainForm
            main.OnLoggedIn();
            Pump(800);
            main.GoScan();
            Pump(600);
            Shot(main, "18_scan_shared");
            Check(Find<ScanPage>(main) != null && !Find<ScanPage>(main).IsStarting, "Trang quét serial sẵn sàng");

            // Bấm BẮT ĐẦU TEST khi có mạng: nhận cập nhật + xem lịch sử mọi trạm rồi vào trang test, không cảnh báo
            RunnerPage rn = StartFromScan(main, "SIM-SCAN-001");
            Check(rn != null && SyncService.TestRunning, "Quét serial (có mạng) → vào trang test, đánh dấu TestRunning");
            if (rn != null) rn.Abort("selftest");
            Pump(500);
            Check(!SyncService.TestRunning, "Dừng test: bỏ đánh dấu TestRunning");
            RunInfo onlineRun = RunRepo.HistoryForSerial("SIM-SCAN-001").FirstOrDefault();
            Check(onlineRun != null && onlineRun.Remark == "selftest", "Có mạng: lần test không có cảnh báo");

            // Bấm BẮT ĐẦU TEST khi mất mạng: vẫn test bằng quy trình trên máy, có cảnh báo trên màn hình và trong ghi chú
            string goodDir = Session.Settings.SharedDir;
            Session.Settings.SharedDir = Path.Combine(_out, "khong_ton_tai");
            main.GoScan();
            Pump(300);
            var swOff = Stopwatch.StartNew();
            rn = StartFromScan(main, "SIM-SCAN-002");
            long offMs = swOff.ElapsedMilliseconds;
            Check(rn != null && offMs < 12000, "Quét serial (mất mạng) → vẫn vào trang test sau " + offMs + " ms");
            Shot(main, "22_runner_notice");
            if (rn != null) rn.Abort("selftest");
            Pump(500);
            RunInfo offRun = RunRepo.HistoryForSerial("SIM-SCAN-002").FirstOrDefault();
            Check(offRun != null && (offRun.Remark ?? "").Contains("Shared drive offline") && offRun.Remark.Contains("not checked at the other stations"),
                "Mất mạng: cảnh báo được ghi vào ghi chú của lần test (" + (offRun == null ? "-" : offRun.Remark) + ")");

            // Đang nối với dữ liệu chung mới (giả lập cờ Joining): không cho bắt đầu test
            System.Reflection.FieldInfo joiningField = typeof(SyncService).GetField("_joining", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
            joiningField.SetValue(null, true);
            main.GoScan();
            Pump(300);
            RunnerPage rjoin = StartFromScan(main, "SIM-SCAN-003", 10000);
            ScanPage spJoin = Find<ScanPage>(main);
            string joinMsg = spJoin == null ? "" : ((Label)PrivateField(spJoin, "_msg")).Text;
            joiningField.SetValue(null, false);
            Check(rjoin == null && !SyncService.TestRunning && joinMsg.Contains("Connecting"),
                "Đang nối với dữ liệu chung: không bắt đầu test, bỏ đánh dấu TestRunning (" + joinMsg + ")");
            if (rjoin != null) rjoin.Abort("selftest");
            Session.Settings.SharedDir = goodDir;

            // Tài khoản đang đăng nhập vừa bị khóa (đã nhận về máy này nhưng chưa kịp đăng xuất): không bắt đầu test
            User adminMe = Session.CurrentUser;
            UserRepo.Create("opscan", "", Roles.Operator, "scan1");
            User opscan = UserRepo.Find("opscan");
            Session.CurrentUser = opscan;
            Db.Local.Execute("UPDATE users SET active=0 WHERE username='opscan'");
            string why;
            bool canRun = main.PrepareForRun(out why);
            Check(!canRun && why == null, "Tài khoản đang đăng nhập đã bị khóa: không bắt đầu test (sẽ đăng xuất)");
            typeof(MainForm).GetField("_pendingUsers", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).SetValue(main, false);
            Db.Local.Execute("UPDATE users SET active=1 WHERE username='opscan'");
            Session.CurrentUser = adminMe;
            bool canRun2 = main.PrepareForRun(out why);
            Check(canRun2 && Session.CurrentUser != null && Session.CurrentUser.Username == "admin", "Tài khoản bình thường: chuẩn bị test OK");
            main.GoScan();
            Pump(300);
            using (var f = new SettingsForm())
            {
                f.Show();
                Pump(300);
                PropertyGrid grid = Find<PropertyGrid>(f);
                GridItem root = grid.SelectedGridItem;
                while (root != null && root.Parent != null) root = root.Parent;
                if (root != null)
                {
                    foreach (GridItem cat in root.GridItems)
                        foreach (GridItem it in cat.GridItems)
                            if (it.PropertyDescriptor != null && it.PropertyDescriptor.Name == "SharedDir") it.Select();
                }
                Pump(200);
                Shot(f, "19_settings_shared");
                f.Hide();
            }
            using (var f = new LogViewerForm())
            {
                f.Show();
                Pump(1500);
                Shot(f, "20_history_all_stations");
                f.Hide();
            }
            main.Hide();
            main.Dispose();
            Pump(100);
            // chờ lần đồng bộ nền (sau khi dừng test) xong trước khi thoát
            try { SyncService.SyncAsync().Wait(30000); }
            catch (Exception) { }
        }

        /// <summary>Gõ serial vào trang quét và bấm BẮT ĐẦU TEST (đúng luồng của công nhân). Trả về trang test, null nếu không vào được trong 20 giây.</summary>
        private static RunnerPage StartFromScan(MainForm main, string serial)
        {
            return StartFromScan(main, serial, 20000);
        }

        private static RunnerPage StartFromScan(MainForm main, string serial, int timeoutMs)
        {
            ScanPage sp = Find<ScanPage>(main);
            if (sp == null) return null;
            var sn = (TextBox)PrivateField(sp, "_sn");
            var wo = (TextBox)PrivateField(sp, "_wo");
            Button go = FindButton(sp, "START TEST");
            if (go == null) return null;
            if (wo != null && wo.TextLength == 0) wo.Text = "WO0029289";
            if (sn != null) sn.Text = serial;
            // Bấm bên trong vòng xử lý thông điệp (như người dùng thật): ngoài vòng đó WinForms không có SynchronizationContext,
            // phần sau "await" trong ScanPage.Start sẽ chạy nhầm trên luồng nền.
            main.BeginInvoke(new Action(() => go.PerformClick()));
            var sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < timeoutMs)
            {
                Pump(100);
                RunnerPage rp = Find<RunnerPage>(main);
                if (rp != null) return rp;
            }
            return null;
        }

        private static int MaxVersion(SqliteDb db, string name)
        {
            return Convert.ToInt32(db.Scalar("SELECT COALESCE(MAX(version),0) FROM procedures WHERE name=@n", "@n", name));
        }

        private static long CountUser(SqliteDb db, string username)
        {
            return Convert.ToInt64(db.Scalar("SELECT COUNT(*) FROM users WHERE username=@u", "@u", username));
        }

        /// <summary>Các tình huống thêm: chờ khóa, xung đột phiên bản, PullNow, quyền Admin trên dữ liệu chung, tên có dấu,
        /// khôi phục database chung từ bản sao lưu, chạy độc lập rồi nối lại.</summary>
        private static void MoreSyncTests(string shared, string baseA, string baseB, string baseC)
        {
            string name = Seed.Lam007Procedure.Name;
            string masterFile = SyncService.MasterFile(shared);
            var master = new SqliteDb(masterFile, 30, true);

            // ===== Máy khác đang ghi: lần ghi này tự chờ rồi thành công
            BusyWaitTest(masterFile);

            // ===== 2 Admin cùng sửa: lưu chen vào bị phát hiện
            UseStation(baseA);
            Session.CurrentUser = UserRepo.Find("admin");
            SyncService.SyncNow(false);
            int latest = ProcedureRepo.LatestInfo(name).Version;
            TestProcedure pc = ProcedureRepo.GetLatest(name);
            bool conflict = false;
            try { ProcedureRepo.SaveNewVersion(pc, "bản cũ", "admin", latest - 1); }
            catch (ProcedureConflictException ex) { conflict = ex.Latest != null && ex.Latest.Version == latest; }
            Check(conflict && MaxVersion(master, name) == latest, "Admin máy khác vừa lưu chen vào → báo xung đột, không ghi");
            int vOk = ProcedureRepo.SaveNewVersion(pc, "đúng bản mới nhất", "admin", latest);
            Check(vOk == latest + 1 && MaxVersion(master, name) == vOk, "Lưu khi biết đúng phiên bản mới nhất → v" + vOk);

            // ===== PullNow (trước khi test board): chỉ nhận về, không gửi kết quả test
            UseStation(baseB);
            long ridP = RunRepo.StartRun("SIM-B-PULL", "WO0029289", ProcedureRepo.GetLatest(name), "admin", "TRAM-B", "SIM", true);
            RunRepo.Finish(ridP, RunResults.Pass);
            SyncResult rp = SyncService.PullNow();
            Check(rp.Ok && rp.RunsPushed == 0 && RunRepo.PendingUpload() == 1 && ProcedureRepo.GetLatest(name).Version == vOk,
                "Nhận nhanh trước khi test (PullNow): có v" + vOk + ", chưa gửi kết quả test (" + rp.Summary() + ")");
            SyncResult rp2 = SyncService.SyncNow(false);
            Check(rp2.Ok && rp2.RunsPushed == 1 && RunRepo.PendingUpload() == 0, "Đồng bộ đầy đủ sau đó mới gửi kết quả");

            // ===== Quyền Admin kiểm tra trên database chung lúc ghi
            UseStation(baseA);
            Session.CurrentUser = UserRepo.Find("admin");
            UserRepo.Create("adm2", "Admin 2", Roles.Admin, "2222");
            UseStation(baseB);
            SyncService.SyncNow(false);
            User adm2B = UserRepo.Authenticate("adm2", "2222");
            Check(adm2B != null, "B: đăng nhập adm2 (tạo ở A)");
            UseStation(baseA);
            Session.CurrentUser = UserRepo.Find("admin");
            long adm2Id = UserRepo.Find("adm2").Id;
            UserRepo.SetActive(adm2Id, false);
            UseStation(baseB);
            Session.CurrentUser = adm2B; // B chưa đồng bộ: adm2 vẫn đang đăng nhập, cửa sổ sửa đang mở
            bool denied = false;
            try { ProcedureRepo.SaveNewVersion(ProcedureRepo.GetLatest(name), "adm2 bị khóa", "adm2"); }
            catch (AdminRequiredException) { denied = true; }
            Check(denied && MaxVersion(master, name) == vOk, "Admin bị khóa ở máy khác: không lưu được lên dữ liệu chung");
            UseStation(baseA);
            Session.CurrentUser = UserRepo.Find("admin");
            UserRepo.SetActive(adm2Id, true);
            UserRepo.SetPassword(adm2Id, "3333");
            UseStation(baseB);
            Session.CurrentUser = adm2B;
            bool deniedPwd = false;
            try { UserRepo.Create("op5", "", Roles.Operator, "5555"); }
            catch (AdminRequiredException) { deniedPwd = true; }
            Check(deniedPwd && CountUser(master, "op5") == 0, "Mật khẩu Admin đã đổi ở máy khác: phiên đăng nhập cũ không sửa được");
            SyncService.SyncNow(false);
            Session.CurrentUser = UserRepo.Authenticate("adm2", "3333");
            bool okNew = false;
            try
            {
                UserRepo.Create("op5", "", Roles.Operator, "5555");
                okNew = CountUser(master, "op5") == 1;
            }
            catch (Exception ex)
            {
                Note("op5: " + ex.Message);
            }
            Check(okNew, "Đăng nhập lại bằng mật khẩu mới → sửa được");

            // ===== Máy lạ có Admin trùng tên (mật khẩu khác) nối vào: không được sửa dữ liệu chung
            string baseD = Path.Combine(_out, "baseD");
            if (Directory.Exists(baseD)) Directory.Delete(baseD, true);
            UseStation(baseD);
            Db.Initialize();
            Session.Settings = AppSettings.Load();
            Session.Settings.StationName = "TRAM-D";
            Session.Settings.Save();
            UserRepo.Create("admin", "Giả", Roles.Admin, "hack");
            Session.CurrentUser = UserRepo.Authenticate("admin", "hack");
            Session.Settings.SharedDir = shared;
            Session.Settings.Save();
            bool fake = false;
            try { ProcedureRepo.SaveNewVersion(ProcedureRepo.GetLatest(name), "giả mạo", "admin"); }
            catch (AdminRequiredException) { fake = true; }
            Check(fake && MaxVersion(master, name) == vOk && UserRepo.Authenticate("admin", "hack") == null && UserRepo.Authenticate("admin", "1234") != null,
                "Máy lạ có Admin trùng tên khác mật khẩu: nối vào thì bị từ chối sửa, tài khoản theo dữ liệu chung");

            // ===== Tên tài khoản có dấu
            UseStation(baseA);
            Session.CurrentUser = UserRepo.Find("admin");
            UserRepo.Create("Đức", "Tên có dấu", Roles.Operator, "duc1");
            bool dupU = false;
            try { UserRepo.Create("đức", "", Roles.Operator, "duc2"); }
            catch (ArgumentException) { dupU = true; }
            UseStation(baseB);
            SyncResult ru1 = SyncService.SyncNow(false);
            SyncResult ru2 = SyncService.SyncNow(false);
            Check(dupU && ru1.Ok && UserRepo.Find("Đức") != null && ru2.Ok && ru2.UsersChanged == 0,
                "Tên có dấu 'Đức': chặn tạo 'đức', đồng bộ ổn định (lần 2: " + ru2.Summary() + ")");

            // ===== Khôi phục database chung từ bản sao lưu: dữ liệu ghi sau lần sao lưu được các máy gửi lại
            UseStation(baseA);
            Session.CurrentUser = UserRepo.Find("admin");
            string bk = Path.Combine(_out, "shared_backup.db");
            if (File.Exists(bk)) File.Delete(bk);
            SyncService.BackupShared(bk);
            Check(File.Exists(bk) && Convert.ToString(new SqliteDb(bk, 5, false).Scalar("PRAGMA integrity_check")) == "ok", "Sao lưu database chung (chép từng phần)");
            TestProcedure pr = ProcedureRepo.GetLatest(name);
            pr.Steps[3].Note = "sau sao lưu";
            int vR = ProcedureRepo.SaveNewVersion(pr, "sau sao lưu", "admin");
            UserRepo.Create("op6", "", Roles.Operator, "6666");
            // sửa dữ liệu CÓ SẴN (không chỉ thêm mới) sau lần sao lưu: đổi mật khẩu adm2, đổi cài đặt chung
            UserRepo.SetPassword(adm2Id, "4444");
            string adm2Hash = Convert.ToString(master.Scalar("SELECT pwd_hash FROM users WHERE username='adm2'"));
            AppSettings s24 = Session.Settings.Clone();
            s24.PsuVoltage = 24.0;
            SyncService.SaveSharedSettings(s24, new List<string> { "PsuVoltage" });
            s24.Save();
            Session.Settings = AppSettings.Load();
            UseStation(baseB);
            SyncService.SyncNow(false);
            long ridR = RunRepo.StartRun("SIM-B-RESTORE", "WO0029289", ProcedureRepo.GetLatest(name), "op6", "TRAM-B", "SIM", true);
            RunRepo.Finish(ridR, RunResults.Pass);
            SyncService.SyncNow(false);
            File.Copy(bk, masterFile, true);
            Check(MaxVersion(master, name) < vR && CountUser(master, "op6") == 0 && RunRepo.HistoryForSerial(master, "SIM-B-RESTORE").Count == 0 &&
                  Setting(master, "PsuVoltage") == "23.5" && Convert.ToString(master.Scalar("SELECT pwd_hash FROM users WHERE username='adm2'")) != adm2Hash,
                "Chép bản sao lưu đè database chung (mất v" + vR + ", op6, mật khẩu mới của adm2, 24 V, SIM-B-RESTORE)");

            // Trạm C (đồng bộ lần cuối từ TRƯỚC lần sao lưu) sửa dữ liệu chung SAU khi khôi phục: không bị máy khác đè ngược
            UseStation(baseC);
            Session.CurrentUser = UserRepo.Find("admin");
            UserRepo.Update(UserRepo.Find("op2").Id, "Sửa sau khôi phục", Roles.Operator);

            // Admin A lưu quy trình ngay sau khi khôi phục (chưa đồng bộ), với phiên bản mới nhất đọc từ database chung (đã cũ):
            // máy A phải gửi lại v{vR} trước rồi mới lưu → báo "phiên bản đã đổi", không lấy trùng số v{vR}
            UseStation(baseA);
            Session.CurrentUser = UserRepo.Find("admin");
            int seenOnMaster = MaxVersion(master, name);
            TestProcedure pAfter = ProcedureRepo.GetLatest(name);
            bool movedOn = false;
            try { ProcedureRepo.SaveNewVersion(pAfter, "ngay sau khôi phục", "admin", seenOnMaster); }
            catch (ProcedureConflictException ex) { movedOn = ex.Latest != null && ex.Latest.Version == vR; }
            SyncResult rRA = SyncService.Last;
            Check(movedOn && seenOnMaster == vR - 1 && MaxVersion(master, name) == vR &&
                  Convert.ToString(master.Scalar("SELECT created_at FROM procedures WHERE name=@n AND version=@v", "@n", name, "@v", vR)) ==
                  Convert.ToString(Db.Scalar("SELECT created_at FROM procedures WHERE name=@n AND version=@v", "@n", name, "@v", vR)),
                "Admin lưu ngay sau khi khôi phục: máy tự gửi lại v" + vR + " trước, báo phiên bản đã đổi, không lấy trùng số");
            UseStation(baseB);
            SyncResult rRB = SyncService.SyncNow(false);
            Check(rRA != null && rRA.Ok && rRB.Ok && MaxVersion(master, name) == vR && CountUser(master, "op6") == 1 &&
                  RunRepo.HistoryForSerial(master, "SIM-B-RESTORE").Count == 1,
                "Sau khôi phục: các máy tự gửi lại v" + vR + ", op6, kết quả test (A: " + (rRA == null ? "-" : rRA.Summary()) + " | B: " + rRB.Summary() + ")");
            Check(Convert.ToString(master.Scalar("SELECT pwd_hash FROM users WHERE username='adm2'")) == adm2Hash && Setting(master, "PsuVoltage") == "24",
                "Sau khôi phục: lần SỬA tài khoản / cài đặt chung có sẵn cũng được gửi lại (mật khẩu adm2, 24 V)");
            Check(Convert.ToString(master.Scalar("SELECT full_name FROM users WHERE username='op2'")) == "Sửa sau khôi phục" &&
                  UserRepo.Find("op2").FullName == "Sửa sau khôi phục",
                "Lần sửa của trạm C sau khi khôi phục được giữ (máy khác không gửi bản cũ đè lên)");
            Check(rRA != null && rRA.ProceduresRestored >= 1 && rRA.UsersRestored >= 2 && rRA.SettingsRestored >= 1 && rRB.RunsResent == 1,
                "Báo số mục gửi lại: " + (rRA == null ? "-" : rRA.ProceduresRestored + " phiên bản, " + rRA.UsersRestored + " tài khoản, " +
                                                             rRA.SettingsRestored + " cài đặt") + ", B: " + rRB.RunsResent + " lần test (chỉ đúng lần bị thiếu)");
            File.Delete(bk);

            // ===== Khôi phục rồi Admin máy khác (chưa có phiên bản bị mất) lưu bản mới TRÙNG SỐ: bản mới thắng, bản của máy cũ lưu ra file
            UseStation(baseA);
            Session.CurrentUser = UserRepo.Find("admin");
            string bk2 = Path.Combine(_out, "shared_backup2.db");
            if (File.Exists(bk2)) File.Delete(bk2);
            SyncService.BackupShared(bk2);
            TestProcedure pd = ProcedureRepo.GetLatest(name);
            pd.Steps[5].Note = "mất 1";
            int vD1 = ProcedureRepo.SaveNewVersion(pd, "sẽ mất 1", "admin");
            pd.Steps[5].Note = "mất 2";
            int vD2 = ProcedureRepo.SaveNewVersion(pd, "sẽ mất 2", "admin");
            File.Copy(bk2, masterFile, true);
            File.Delete(bk2);
            UseStation(baseC);
            Session.CurrentUser = UserRepo.Find("admin");
            TestProcedure pcN = ProcedureRepo.GetLatest(name);
            pcN.Steps[5].Note = "C sau khôi phục";
            int vC = ProcedureRepo.SaveNewVersion(pcN, "C sau khôi phục", "admin");
            UseStation(baseA);
            string[] before = Directory.Exists(AppPaths.BackupDir) ? Directory.GetDirectories(AppPaths.BackupDir, "procedures_conflict_*") : new string[0];
            SyncResult rDv = SyncService.SyncNow(false);
            string[] exported = Directory.GetDirectories(AppPaths.BackupDir, "procedures_conflict_*").Except(before).ToArray();
            TestProcedure aLatest = ProcedureRepo.GetLatest(name);
            Check(vC == vD1 && vD2 == vD1 + 1 && rDv.Ok && MaxVersion(master, name) == vD1 && aLatest.Version == vD1 &&
                  aLatest.Steps[5].Note == "C sau khôi phục" && (rDv.Warning ?? "").Contains("same number") &&
                  exported.Length == 1 && Directory.GetFiles(exported[0], "*.xml").Length == 2,
                "Trùng số phiên bản sau khôi phục: dùng bản C vừa lưu (v" + vC + "), không đẩy v" + vD2 + " cũ lên, 2 bản của A lưu ra " +
                (exported.Length == 1 ? Path.GetFileName(exported[0]) : "-") + " (" + rDv.Summary() + ")");

            // ===== Admin sửa lúc chạy độc lập rồi nối lại: sao lưu + dùng lại dữ liệu chung
            UseStation(baseC);
            Session.CurrentUser = UserRepo.Find("admin");
            Session.Settings.SharedDir = "";
            Session.Settings.Save();
            TestProcedure pl = ProcedureRepo.GetLatest(name);
            pl.Steps[4].Note = "chỉ ở C";
            int vLocal = ProcedureRepo.SaveNewVersion(pl, "sửa lúc chạy độc lập", "admin");
            Check(Convert.ToString(Db.Scalar("SELECT value FROM meta WHERE key='master_id'")) == "",
                "Sửa lúc chạy độc lập: máy không còn coi là bản sao của dữ liệu chung");
            Session.Settings.SharedDir = shared;
            Session.Settings.Save();
            SyncResult rj = SyncService.SyncNow(false);
            TestProcedure after = ProcedureRepo.GetVersion(name, vLocal);
            Check(rj.Ok && rj.Joined && rj.BackupFile != null && File.Exists(rj.BackupFile) && ProcedureRepo.GetLatest(name).Version == MaxVersion(master, name) &&
                  (after == null || after.Steps[4].Note != "chỉ ở C"),
                "Nối lại: sao lưu database máy (" + (rj.BackupFile == null ? "-" : Path.GetFileName(rj.BackupFile)) + "), dùng lại dữ liệu chung");
        }

        private static void SaveSolidPng(string file, Color color)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            using (var bmp = new Bitmap(24, 16))
            {
                using (Graphics g = Graphics.FromImage(bmp)) g.Clear(color);
                bmp.Save(file, ImageFormat.Png);
            }
        }

        private static object PrivateField(object target, string name)
        {
            return target.GetType().GetField(name, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).GetValue(target);
        }

        /// <summary>Các sửa lỗi sau đợt review: ảnh chỉ thêm không ghi đè, nhận file chung chưa có mã nhận diện, sửa tài khoản qua hộp thoại.</summary>
        private static void FixRoundTests(string shared, string baseA, string baseB)
        {
            Log.AppendLine("--- Sửa lỗi sau review");

            // ===== Ảnh minh họa: chỉ thêm file còn thiếu, không bao giờ ghi đè ảnh cùng tên
            UseStation(baseA);
            Session.CurrentUser = UserRepo.Find("admin");
            string imgA = Path.Combine(AppPaths.ImagesDir, "addonly.png");
            SaveSolidPng(imgA, Color.Red);
            SyncService.SyncNow(false);
            string imgShared = Path.Combine(SyncService.SharedImagesDir(shared), "addonly.png");
            byte[] red = File.Exists(imgShared) ? File.ReadAllBytes(imgShared) : new byte[0];
            UseStation(baseB);
            SyncService.SyncNow(false);
            string imgB = Path.Combine(AppPaths.ImagesDir, "addonly.png");
            Check(red.Length > 0 && File.Exists(imgB) && File.ReadAllBytes(imgB).SequenceEqual(red), "Ảnh mới của A được thêm lên ổ mạng và sang B");
            UseStation(baseA);
            SaveSolidPng(imgA, Color.Blue); // ai đó chép đè ảnh cùng tên trên máy A (mới hơn)
            File.SetLastWriteTimeUtc(imgA, DateTime.UtcNow.AddMinutes(5));
            SyncService.SyncNow(false);
            UseStation(baseB);
            SyncService.SyncNow(false);
            Check(File.Exists(imgShared) && File.Exists(imgB) && File.ReadAllBytes(imgShared).SequenceEqual(red) && File.ReadAllBytes(imgB).SequenceEqual(red),
                "Ảnh cùng tên mới hơn ở A KHÔNG đè ảnh trên ổ mạng / máy B (phiên bản quy trình cũ vẫn đúng ảnh)");
            string pick = Path.Combine(_out, "pick");
            string green = Path.Combine(pick, "addonly.png");
            SaveSolidPng(green, Color.Green);
            string redCopy = Path.Combine(pick, "red_copy.png");
            File.WriteAllBytes(redCopy, red);
            Check(ImageFileEditor.NameTaken("addonly.png", green) && !ImageFileEditor.NameTaken("addonly.png", redCopy) &&
                  !ImageFileEditor.NameTaken("chua_co_anh_nay.png", green),
                "Chọn ảnh trùng tên: khác nội dung → đặt tên mới; cùng nội dung → dùng lại; tên chưa có → giữ tên");
            UseStation(baseA);
            Check(ImageFileEditor.NameTaken("addonly.png", redCopy), "Máy có ảnh cùng tên khác nội dung với ổ mạng: cũng đặt tên mới");

            // ===== Sửa tên / quyền tài khoản có sẵn qua hộp thoại (trước đây lỗi NullReference vì không có ô mật khẩu)
            Session.CurrentUser = UserRepo.Find("admin");
            User op6 = UserRepo.Find("op6");
            using (var dlg = new UserEditDialog(op6))
            {
                dlg.Show();
                Pump(100);
                ((TextBox)PrivateField(dlg, "_fullName")).Text = "Sửa qua hộp thoại";
                typeof(UserEditDialog).GetMethod("Save", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).Invoke(dlg, null);
                Pump(100);
                string err = ((Label)PrivateField(dlg, "_err")).Text;
                var master = new SqliteDb(SyncService.MasterFile(shared), 30, true);
                Check(dlg.DialogResult == DialogResult.OK && UserRepo.Find("op6").FullName == "Sửa qua hộp thoại" &&
                      Convert.ToString(master.Scalar("SELECT full_name FROM users WHERE username='op6'")) == "Sửa qua hộp thoại",
                    "Sửa tên tài khoản có sẵn qua hộp thoại → lưu lên dữ liệu chung" + (string.IsNullOrEmpty(err) ? "" : " – LỖI: " + err));
                dlg.Hide();
            }

            // ===== File dữ liệu chung có sẵn nhưng chưa có mã nhận diện (file rỗng): chỉ nhận khi Admin đồng ý
            string shared2 = Path.Combine(_out, "shared_adopt");
            string baseE = Path.Combine(_out, "baseE");
            foreach (string d in new[] { shared2, baseE })
            {
                if (Directory.Exists(d)) Directory.Delete(d, true);
            }
            Directory.CreateDirectory(shared2);
            string file2 = SyncService.MasterFile(shared2);
            File.WriteAllBytes(file2, new byte[0]);
            UseStation(baseE);
            Db.Initialize();
            Session.Settings = AppSettings.Load();
            Session.Settings.StationName = "TRAM-E";
            Session.Settings.Save();
            UserRepo.Create("adminE", "Admin E", Roles.Admin, "eeee");
            Session.CurrentUser = UserRepo.Authenticate("adminE", "eeee");
            Session.Settings.SharedDir = shared2;
            Session.Settings.Save();
            SyncResult ra1 = SyncService.SyncNow(false);
            Check(!ra1.Ok && ra1.NeedsAdopt && new FileInfo(file2).Length == 0,
                "File chung rỗng (chưa có mã nhận diện): báo cần Admin xử lý, không ghi gì vào file (" + (ra1.Error ?? "").Replace("\n", " ") + ")");
            SyncResult ra2 = SyncService.SyncNow(true);
            var m2 = new SqliteDb(file2, 30, true);
            Check(ra2.Ok && !ra2.Created && ra2.Seeded && CountUser(m2, "adminE") == 1 && Count(m2, "procedures") > 0 &&
                  Convert.ToString(m2.Scalar("SELECT value FROM meta WHERE key='master_id'")).Length > 0,
                "Admin đồng ý nhận file: có mã nhận diện, bảng trống được chép từ máy này (" + ra2.Summary() + ")");
            SyncResult ra3 = SyncService.SyncNow(false);
            Check(ra3.Ok && !ra3.NeedsAdopt && !ra3.Joined, "Sau khi nhận: đồng bộ bình thường");
            UseStation(baseA);
        }

        /// <summary>Nối máy này vào thư mục chung đã có dữ liệu (như Admin chọn thư mục trong Cài đặt rồi bấm Save). Lỗi → máy vẫn chạy độc lập.</summary>
        private static bool JoinShared(string dir, out string error)
        {
            error = null;
            AppSettings s = AppSettings.Load();
            s.SharedDir = dir;
            s.Save();
            Session.Settings = s;
            SyncResult r = SyncService.SyncNow(false);
            if (r.Ok)
            {
                Session.Settings = AppSettings.Load();
                return true;
            }
            error = r.Error;
            s = AppSettings.Load();
            s.SharedDir = "";
            s.Save();
            Session.Settings = AppSettings.Load();
            SyncService.ForgetMaster();
            return false;
        }

        /// <summary>Chọn 1 nút trong module (như công nhân bấm).</summary>
        private static void PressChoice(Control root, string text)
        {
            foreach (Control c in UiUtil.FindAll<Control>(root))
            {
                var b = c as ButtonBase;
                if (b == null || b.Text != text) continue;
                var btn = b as Button;
                var radio = b as RadioButton;
                if (btn != null) btn.PerformClick();
                else if (radio != null) radio.PerformClick();
                return;
            }
            throw new InvalidOperationException("Không thấy nút " + text);
        }

        /// <summary>1 lần test đã xong trên máy đang dùng, có file log.</summary>
        private static long FinishedRun(string serial, string wo, string op)
        {
            TestProcedure p = ProcedureRepo.GetLatest(Seed.Lam007Procedure.Name);
            long id = RunRepo.StartRun(serial, wo, p, op, Session.Settings.StationName, "SIM", true);
            RunRepo.SaveStepResults(id, 0, p.Steps[0], 1, new List<StepResultRow>
            {
                new StepResultRow("State check", new ModuleResult("DS27 (board)", "YELLOW", "YELLOW", "", Verdict.Pass))
            });
            RunRepo.Finish(id, RunResults.Pass);
            TestLog.Write(id);
            return id;
        }

        /// <summary>Yêu cầu 15/12/2026: tài khoản 1895 có sẵn, công nhân tự tạo tài khoản (Operator), bật/tắt ô S/N và WO, file log theo WO,
        /// không gợi ý ở bước lựa chọn, quy trình / log tiếng Anh, chép test_log.db lên ổ mạng thành LAM007_shared.db.</summary>
        private static void Request5Tests()
        {
            Log.AppendLine("--- Tài khoản 1895, tự tạo tài khoản, WO / S/N, log theo WO, chép database lên ổ mạng");
            string name = Seed.Lam007Procedure.Name;
            string shared5 = Path.Combine(_out, "shared_r5");
            if (Directory.Exists(shared5)) Directory.Delete(shared5, true);
            Directory.CreateDirectory(shared5);
            string file5 = SyncService.MasterFile(shared5);
            string baseU = Path.Combine(_out, "baseU"), baseV = Path.Combine(_out, "baseV");

            // ===== Database của bản chương trình cũ: 1895 có mật khẩu khác, LAM007 v1 cũ do hệ thống tạo → mở bản mới thì tự sửa 1 lần
            NewStation(baseU, "TRAM-U", null, null);
            UserRepo.SetPassword(UserRepo.Find("1895").Id, "old-password");
            Db.Execute("UPDATE users SET role='Operator', active=0 WHERE username='1895'");
            Db.Execute("DELETE FROM meta WHERE key='builtin_admin'");
            TestProcedure oldProc = ProcedureRepo.GetLatest(name);
            oldProc.Steps[0].Note = "nội dung cũ";
            Db.Execute("UPDATE procedures SET xml=@x WHERE name=@n", "@x", ProcedureSerializer.ToXml(oldProc), "@n", name);
            Db.Initialize();
            User me = UserRepo.Authenticate("1895", "1895");
            TestProcedure upgraded = ProcedureRepo.GetLatest(name);
            Check(me != null && me.IsAdmin, "Database cũ: 1895 được đặt lại thành Admin / mật khẩu 1895 (1 lần)");
            Check(upgraded.Version == 2 && upgraded.Steps[0].Note == Seed.Lam007Procedure.Build().Steps[0].Note && ProcedureRepo.Count() == 2,
                "Database cũ: quy trình mặc định được nâng lên bản mới (v2), bản cũ vẫn giữ");
            UserRepo.SetPassword(me.Id, "new-password");
            Db.Initialize();
            Check(UserRepo.Authenticate("1895", "new-password") != null && UserRepo.Authenticate("1895", "1895") == null && ProcedureRepo.Count() == 2,
                "Mở lại chương trình: mật khẩu 1895 đã đổi được giữ nguyên, không tạo thêm phiên bản quy trình");
            UserRepo.SetPassword(me.Id, "1895");
            upgraded.Steps[0].Note = "Edited by admin";
            ProcedureRepo.SaveNewVersion(upgraded, "admin", "1895");
            Db.Initialize();
            Check(ProcedureRepo.GetLatest(name).Version == 3, "Quy trình đã được Admin sửa: không bị bản mặc định đè lên");
            Check(!Vietnamese.IsMatch(ProcedureSerializer.ToXml(Seed.Lam007Procedure.Build())), "Quy trình mặc định hoàn toàn tiếng Anh");

            // ===== Công nhân tự tạo tài khoản (máy chạy độc lập)
            Session.CurrentUser = null;
            bool sentU = UserRepo.Register("opU", "Công nhân", "opU1");
            User opU = UserRepo.Authenticate("opU", "opU1");
            string dupError = null, shortError = null, noName = null;
            try { UserRepo.Register("opU3", "  ", "opU3"); } catch (ArgumentException ex) { noName = ex.Message; }
            Check(noName != null && UserRepo.Find("opU3") == null && opU != null && opU.FullName == "Công nhân",
                "Tạo tài khoản: bắt buộc nhập tên, tên được lưu cùng Operation ID (" + noName + ")");
            try { UserRepo.Register("OPU", "Công nhân", "opU1"); } catch (ArgumentException ex) { dupError = ex.Message; }
            try { UserRepo.Register("opU2", "Công nhân", "123"); } catch (ArgumentException ex) { shortError = ex.Message; }
            Check(sentU && opU != null && !opU.IsAdmin && opU.Role == Roles.Operator && dupError != null && dupError.Contains("Công nhân") && shortError != null,
                "Tự tạo tài khoản: luôn là Operator; trùng tên / mật khẩu ngắn bị từ chối (" + dupError + " / " + shortError + ")");

            // ===== Màn hình đăng nhập + tạo tài khoản
            Session.Settings.Simulation = true;
            Session.Settings.Save();
            var main = new MainForm();
            main.WindowState = FormWindowState.Normal;
            main.StartPosition = FormStartPosition.Manual;
            main.Location = new Point(0, 0);
            main.Size = new Size(1366, 860);
            main.Show();
            Pump(300);
            var login = Find<LoginPage>(main);
            ((TextBox)PrivateField(login, "_newUser")).Text = "opForm";
            ((TextBox)PrivateField(login, "_newName")).Text = "Nguyen Van Thu";
            ((TextBox)PrivateField(login, "_newPwd")).Text = "form1";
            ((TextBox)PrivateField(login, "_newPwd2")).Text = "form2";
            Button createButton = FindButton(login, "CREATE ACCOUNT");
            main.BeginInvoke(new Action(() => createButton.PerformClick()));
            Pump(500);
            bool mismatch = UserRepo.Find("opForm") == null && ((Label)PrivateField(login, "_newMsg")).Text.Length > 0;
            ((TextBox)PrivateField(login, "_newPwd2")).Text = "form1";
            main.BeginInvoke(new Action(() => createButton.PerformClick()));
            var swCreate = Stopwatch.StartNew();
            while (swCreate.ElapsedMilliseconds < 15000 && ((ComboBox)PrivateField(login, "_user")).Text != "opForm") Pump(50);
            Note("Tạo tài khoản trên màn hình mất " + swCreate.ElapsedMilliseconds + " ms");
            User opForm = UserRepo.Authenticate("opForm", "form1");
            Check(mismatch && opForm != null && opForm.FullName == "Nguyen Van Thu" && opForm.Role == Roles.Operator && ((ComboBox)PrivateField(login, "_user")).Text == "opForm",
                "Màn hình đăng nhập: tạo tài khoản được, 2 mật khẩu khác nhau thì báo lỗi");
            Shot(main, "21_login_account_created");

            // ===== Ô WO + S/N: kiểm tra nhập sai, rồi test và ghi file log vào thư mục WO
            Session.CurrentUser = opForm;
            main.OnLoggedIn();
            Pump(800);
            main.GoScan();
            Pump(300);
            var scan = Find<ScanPage>(main);
            var woBox = (TextBox)PrivateField(scan, "_wo");
            var snBox = (TextBox)PrivateField(scan, "_sn");
            var msg = (Label)PrivateField(scan, "_msg");
            Button go = FindButton(scan, "START TEST");
            var errors = new List<string>();
            foreach (var t in new[] { Tuple.Create("", "SN-U-001"), Tuple.Create("292", "SN-U-001"), Tuple.Create("wo0029289", ""), Tuple.Create("WO0029289", "WO0029289"), Tuple.Create("0029289", "0029289") })
            {
                woBox.Text = t.Item1;
                snBox.Text = t.Item2;
                main.BeginInvoke(new Action(() => go.PerformClick()));
                Pump(200);
                errors.Add(msg.Text);
            }
            Check(errors.All(x => x.Length > 0) && errors.Distinct().Count() == 4 && Find<RunnerPage>(main) == null, "WO / S/N nhập sai: báo lỗi, không bắt đầu test (" + string.Join(" | ", errors) + ")");
            Shot(main, "23_scan_wo_sn");
            Check(ScanPage.FullWorkOrder(" 00034234 ") == "WO00034234" && ScanPage.FullWorkOrder("wo0029289") == "WO0029289" && ScanPage.FullWorkOrder("AB12") == "AB12", "WO chỉ gõ số: tự thêm chữ WO");
            woBox.Text = "0029289";
            RunnerPage rp = StartFromScan(main, "SN-U-001");
            if (rp != null) { rp.Abort("selftest"); main.ShowResult(rp.RunId); }
            Pump(400);
            RunInfo runU = RunRepo.HistoryForSerial("SN-U-001").FirstOrDefault();
            string logU = TestLog.PathOf(runU);
            Check(runU != null && runU.WorkOrder == "WO0029289" && logU != null && Path.GetFileName(Path.GetDirectoryName(logU)) == "WO0029289" &&
                  Path.GetDirectoryName(Path.GetDirectoryName(logU)) == AppPaths.LogsDir, "Dừng test: file log nằm trong thư mục WO (" + (runU == null ? "-" : runU.LogFile) + ")");
            Check(runU != null && runU.Result == "STOPPED" && logU != null && logU.EndsWith("_STOPPED.html") && File.ReadAllText(logU, Encoding.UTF8).Contains("STOPPED") &&
                  UiUtil.FindAll<Label>(main).Any(x => x.Text.Contains("STOPPED")) && !UiUtil.FindAll<Label>(main).Any(x => x.Text.Contains("ABORTED")), "Dừng test: kết quả, trang kết quả và file log đều ghi STOPPED");
            Shot(main, "24_result_wo");
            main.GoScan();
            Pump(300);
            Check(((TextBox)PrivateField(Find<ScanPage>(main), "_wo")).Text == "0029289", "Board tiếp theo: số WO được điền sẵn");
            RunnerPage rpS = StartFromScan(main, " AB-12 34   x/5 ");
            if (rpS != null) { rpS.Abort("selftest"); main.ShowResult(rpS.RunId); }
            Pump(400);
            RunInfo runS = RunRepo.HistoryForSerial("AB-12 34 x/5").FirstOrDefault();
            Check(runS != null && runS.WorkOrder == "WO0029289" && TestLog.PathOf(runS) != null && Path.GetFileName(TestLog.PathOf(runS)).StartsWith("AB-12 34 x_5_") &&
                  File.ReadAllText(TestLog.PathOf(runS), Encoding.UTF8).Contains("AB-12 34 x/5"), "S/N có chữ, số, dấu - và khoảng trắng: test và lưu log được (" + (runS == null ? "-" : runS.LogFile) + ")");
            main.GoScan();
            Pump(300);

            // ===== Thêm quy trình cho mã board khác: chọn được, log ghi đúng mã board, board sau vẫn giữ quy trình đó
            var other = new TestProcedure();
            other.Name = "TEST-B";
            other.PartNumber = "810-999999-001";
            other.DocumentRef = "TPI 510-999999-001 rev A";
            var otherStep = new TestStep();
            otherStep.Number = "1";
            otherStep.Text = "Check the board.";
            otherStep.Modules.Add(new ConfirmModule());
            other.Steps.Add(otherStep);
            Check(FindButton(Find<ScanPage>(main), "Change board") == null, "Chỉ có 1 quy trình: không phải chọn board");
            ProcedureRepo.SaveNewVersion(other, "selftest", "admin");
            main.GoScan();
            Pump(300);
            ScanPage spB = Find<ScanPage>(main);
            bool first = spB != null && ((Label)PrivateField(spB, "_board")).Text.StartsWith(name) && FindButton(spB, "Change board") != null;
            Shot(main, "29_scan_change_board");
            FindButton(spB, "Change board").PerformClick();
            Pump(300);
            Shot(main, "30_select_board");
            main.GoScan(); // chưa chọn thì không vào được trang quét S/N
            Pump(200);
            first = first && Find<ScanPage>(main) == null && FindButton(Find<BoardPage>(main), name) != null;
            FindButton(Find<BoardPage>(main), "TEST-B").PerformClick();
            Pump(500);
            Shot(main, "31_equipment_not_needed");
            var eq = Find<EquipmentPage>(main);
            bool notNeeded = eq != null && UiUtil.FindAll<Label>(eq).Count(x => x.Text == "Not needed for this board") == 2;
            for (int i = 0; i < 100 && Find<ScanPage>(main) == null; i++) Pump(50);
            Check(first && notNeeded && Find<ScanPage>(main) != null, "Có 2 mã board: phải chọn board trước, rồi chỉ kiểm tra thiết bị mà board đó cần");
            RunnerPage rpB = StartFromScan(main, "SN-B-001");
            if (rpB != null) { rpB.Abort("selftest"); main.ShowResult(rpB.RunId); }
            Pump(400);
            RunInfo runB = RunRepo.HistoryForSerial("SN-B-001").FirstOrDefault();
            string logB = runB == null || TestLog.PathOf(runB) == null ? "" : File.ReadAllText(TestLog.PathOf(runB), Encoding.UTF8);
            Check(first && runB != null && runB.ProcedureName == "TEST-B" && logB.Contains("810-999999-001") && logB.Contains("TPI 510-999999-001 rev A") && !logB.Contains("810-231016-007") &&
                  File.ReadAllText(logU, Encoding.UTF8).Contains("810-231016-007"), "Quy trình cho mã board khác: test được, log ghi đúng mã board của từng quy trình");
            main.GoScan();
            Pump(300);
            Check(((Label)PrivateField(Find<ScanPage>(main), "_board")).Text.StartsWith("TEST-B"), "Board tiếp theo: giữ quy trình vừa chọn");

            // Ẩn quy trình đang chọn: không tự chuyển sang mã board khác, phải chọn lại
            other.Active = false;
            ProcedureRepo.SaveNewVersion(other, "selftest: hide", "admin");
            Find<ScanPage>(main).RefreshProcedures(true);
            string hidden = ((Label)PrivateField(Find<ScanPage>(main), "_msg")).Text;
            main.GoScan();
            Pump(300);
            BoardPage bp = Find<BoardPage>(main);
            Check(hidden.Contains("no longer available") && bp != null && FindButton(bp, "TEST-B") == null && FindButton(bp, name) != null && ProcedureRepo.Names().Contains("TEST-B") &&
                  RunRepo.HistoryForSerial("SN-B-001").Count == 1, "Ẩn quy trình: công nhân không chọn được nữa, phải chọn lại board, log cũ còn nguyên");
            FindButton(bp, name).PerformClick();
            for (int i = 0; i < 200 && Find<ScanPage>(main) == null; i++) Pump(50);
            Check(Find<ScanPage>(main) != null && ((Label)PrivateField(Find<ScanPage>(main), "_board")).Text.StartsWith(name), "Chọn lại " + name);

            // Nút New procedure: trống hoặc chép từ quy trình có sẵn
            TestProcedure lam = ProcedureRepo.GetLatest(name);
            TestProcedure blank = NewProcedureForm.Build("LAM008", "810-000000-008", "", null), copyB = NewProcedureForm.Build("LAM009", "810-000000-009", "TPI 9", lam);
            string lamXml = ProcedureSerializer.ToXml(lam);
            copyB.Steps[0].Text = "changed";
            Check(blank.Name == "LAM008" && blank.Active && blank.Steps.Count == 1 && blank.Steps[0].Modules.Count == 0 && copyB.Steps.Count == lam.Steps.Count && copyB.PartNumber == "810-000000-009" &&
                  copyB.Steps.Sum(x => x.Modules.Count) == lam.Steps.Sum(x => x.Modules.Count) && ProcedureSerializer.ToXml(lam) == lamXml, "Tạo quy trình mới: trống có 1 bước, hoặc chép đủ bước mà không đụng quy trình gốc");
            Check(NewProcedureForm.Check("", "1", new[] { name }) != null && NewProcedureForm.Check(name.ToLower(), "1", new[] { name }) != null && NewProcedureForm.Check("LAM008", " ", new[] { name }) != null &&
                  NewProcedureForm.Check("LAM008", "1", new[] { name }) == null, "Tạo quy trình mới: bắt buộc có tên không trùng và mã board");
            string noActive = System.Text.RegularExpressions.Regex.Replace(lamXml, @"\s*<Active>\w+</Active>", "");
            Check(noActive.Length < lamXml.Length && ProcedureSerializer.FromXml(noActive).Active, "Quy trình lưu từ bản trước: mặc định đang dùng");
            using (var f = new NewProcedureForm(ProcedureRepo.Names()))
            {
                f.Show();
                Pump(200);
                Shot(f, "32_new_procedure");
                f.Hide();
            }

            // ===== Admin tắt nhập S/N và WO
            Session.Settings.SerialInput = InputMode.Disabled;
            main.GoScan();
            Pump(300);
            Check(PrivateField(Find<ScanPage>(main), "_sn") == null && PrivateField(Find<ScanPage>(main), "_wo") != null, "Tắt S/N: chỉ còn ô WO");
            Shot(main, "25_scan_wo_only");
            Session.Settings.WorkOrderInput = InputMode.Disabled;
            main.GoScan();
            Pump(300);
            Shot(main, "26_scan_no_input");
            RunnerPage rp2 = StartFromScan(main, null);
            if (rp2 != null) Shot(main, "27_runner_no_input");
            RunInfo runNo = rp2 == null ? null : RunRepo.Get(rp2.RunId);
            if (rp2 != null) rp2.Abort("selftest");
            runNo = runNo == null ? null : RunRepo.Get(runNo.Id);
            Pump(300);
            Check(runNo != null && runNo.NoSerial && runNo.WorkOrder == "" && (runNo.LogFile ?? "").StartsWith("NO-WO\\") && TestLog.PathOf(runNo) != null,
                "Tắt cả S/N và WO: bấm là test ngay, log vào NO-WO (" + (runNo == null ? "-" : runNo.LogFile) + ")");
            Session.Settings = AppSettings.Load();

            // ===== Bước lựa chọn: không gợi ý giá trị mong đợi, không báo đúng/sai khi chọn; vẫn chấm FAIL khi chọn sai
            var hintStep = new TestStep();
            hintStep.Number = "T1";
            hintStep.Text = "Hint test";
            var state = new StateCheckModule();
            state.Options = "OFF,AMBER,GREEN";
            state.Items = "Lamp=AMBER";
            hintStep.Modules.Add(state);
            var confirm = new ConfirmModule();
            hintStep.Modules.Add(confirm);
            var ctx = new RunContext();
            ctx.Settings = Session.Settings;
            ctx.Simulated = true;
            using (var host = new Form())
            {
                host.Size = new Size(1100, 600);
                var view = new StepView(hintStep, ctx, 0, 1);
                view.Dock = DockStyle.Fill;
                host.Controls.Add(view);
                host.Show();
                view.Start();
                Pump(200);
                Func<string> labels = () => string.Join("|", UiUtil.FindAll<Label>(view).Select(l => l.Text));
                string before = labels();
                PressChoice(view, "GREEN");
                PressChoice(view, "NO");
                Pump(150);
                string after = labels();
                Shot(host, "28_step_no_hint");
                List<ModuleResult> res = view.CollectResults().Select(r => r.Result).ToList();
                Check(!before.Contains("AMBER") && !after.Contains("AMBER") && !(before + after).ToLowerInvariant().Contains("expected") &&
                      !(after.Contains("CORRECT") || after.Contains("WRONG")) && view.IsComplete && res.Count == 2 && res.All(r => r.IsFail && r.HideExpected),
                    "Bước lựa chọn: không hiện giá trị mong đợi, không báo đúng/sai khi chọn, chọn sai vẫn bị chấm FAIL");
                using (var f = new FailDialog("T1", view.CollectResults(), false))
                {
                    f.Show();
                    Pump(150);
                    string list = string.Join("|", UiUtil.FindAll<ListBox>(f).SelectMany(l => l.Items.Cast<object>()).Select(Convert.ToString));
                    Check(list.Contains("Lamp") && list.Contains("GREEN") && !list.Contains("AMBER"), "Hộp FAIL không tiết lộ đáp án (" + list + ")");
                    f.Hide();
                }
                host.Hide();
            }

            // ===== File log: tiếng Anh, có WO, có giá trị chấp nhận
            long done = FinishedRun("SN-U-002", "WO0029289", "opU");
            string logText = File.ReadAllText(TestLog.PathOf(RunRepo.Get(done)), Encoding.UTF8);
            string whoU = System.Net.WebUtility.HtmlEncode("Công nhân"); // tên người test: chỗ duy nhất có thể là tiếng Việt
            DataTable foundU = RunRepo.Search("SN-U-002", DateTime.Today.AddDays(-1), DateTime.Today, "");
            Check(logText.Contains("<td>Name of the Test Operator</td><td>" + whoU + "</td>") && logText.Contains("<td>Operation ID</td><td>opU</td>") &&
                  foundU.Rows.Count == 1 && Convert.ToString(foundU.Rows[0]["Operation ID"]) == "opU" && Convert.ToString(foundU.Rows[0]["Operator name"]) == "Công nhân",
                "Log và lịch sử test: hiện tên nhân viên và Operation ID");
            Check(foundU.Columns.Cast<DataColumn>().Concat(RunRepo.StepResults(done).Columns.Cast<DataColumn>()).All(x => !Vietnamese.IsMatch(x.ColumnName)),
                "Lịch sử test: tên cột toàn tiếng Anh");
            logText = logText.Replace(whoU, "");
            Check(logText.Contains("WO0029289") && logText.Contains("SN-U-002") && logText.Contains("Accepted level") && !Vietnamese.IsMatch(logText),
                "File log có WO, S/N, mức chấp nhận, hoàn toàn tiếng Anh");
            Db.Execute("UPDATE test_runs SET log_file=NULL WHERE id=@id", "@id", done);
            TestLog.WriteMissing();
            Check(TestLog.PathOf(RunRepo.Get(done)) != null, "File log còn thiếu được ghi lại khi mở chương trình");

            // ===== Kế hoạch của người dùng: chép test_log.db của máy này lên ổ mạng thành LAM007_shared.db, test tiếp, rồi chọn thư mục trong Settings
            Db.Local.BackupTo(file5);
            FinishedRun("SN-U-003", "WO0030000", "opU"); // test thêm sau khi chép
            Session.CurrentUser = UserRepo.Authenticate("1895", "1895");
            long runsU = Count(Db.Local, "test_runs"), stepsU = Count(Db.Local, "step_results"), usersU = UserRepo.Count(), procsU = ProcedureRepo.Count();
            Session.Settings.SharedDir = shared5;
            Session.Settings.Save();
            SyncResult u1 = SyncService.SyncNow(false);
            Check(!u1.Ok && u1.NeedsAdopt, "File chép lên: chương trình hỏi Admin có dùng file này làm database chung không");
            SyncResult u2 = SyncService.SyncNow(true);
            var m5 = new SqliteDb(file5, 30, true);
            Check(u2.Ok && Count(m5, "test_runs") == runsU && Count(m5, "step_results") == stepsU && Count(m5, "users") == usersU && Count(m5, "procedures") == procsU,
                "Đồng ý: database chung có đủ " + runsU + " lần test, " + usersU + " tài khoản, " + procsU + " phiên bản quy trình, không trùng (" + u2.Summary() + ")");
            Check(Count(Db.Local, "test_runs") == runsU && UserRepo.Count() == usersU && UserRepo.Authenticate("opU", "opU1") != null && UserRepo.Authenticate("1895", "1895") != null &&
                  ProcedureRepo.GetLatest(name).Version == 3, "Máy này vẫn đủ dữ liệu sau khi nối");
            Check(File.Exists(Path.Combine(SyncService.SharedLogsDir(shared5), RunRepo.Get(done).LogFile)) &&
                  Directory.GetFiles(SyncService.SharedLogsDir(shared5), "*.html", SearchOption.AllDirectories).Length == runsU,
                "File log theo WO được chép lên ổ mạng (" + runsU + " file)");
            Check(Setting(m5, "StationName") == null || Session.Settings.StationName == "TRAM-U", "Cài đặt riêng của máy giữ nguyên");
            SyncResult u3 = SyncService.SyncNow(false);
            Check(u3.Ok && !u3.Joined && u3.RunsPushed == 0 && u3.LogsPushed == 0 && Count(m5, "test_runs") == runsU, "Đồng bộ tiếp theo: không gửi lại (" + u3.Summary() + ")");
            foreach (SqliteDb x in new[] { Db.Local, m5 }) x.Execute("UPDATE test_runs SET result='ABORTED', synced=1 WHERE serial='SN-U-001'");
            Db.Initialize();
            SyncResult uOld = SyncService.SyncNow(false);
            Check(uOld.Ok && Count(m5, "test_runs") == runsU && RunRepo.HistoryForSerial("SN-U-001")[0].Result == "STOPPED" && RunRepo.HistoryForSerial(m5, "SN-U-001")[0].Result == "STOPPED",
                "Lần test cũ ghi ABORTED: đổi thành STOPPED ở máy này và trên database chung, không trùng");

            // ===== Máy khác: đăng nhập 1895, chọn thư mục; tài khoản Operator đã tạo riêng ở máy đó được gộp lên
            NewStation(baseV, "TRAM-V", null, null);
            UserRepo.Register("opV", "Công nhân", "opV1");
            FinishedRun("SN-V-001", "WO0029289", "opV");
            Session.CurrentUser = UserRepo.Authenticate("1895", "1895");
            string vErr;
            bool vOk = JoinShared(shared5, out vErr);
            Check(vOk && UserRepo.Authenticate("1895", "1895") != null && UserRepo.Authenticate("opU", "opU1") != null && UserRepo.Authenticate("opV", "opV1") != null &&
                  CountUser(m5, "opV") == 1 && CountUser(m5, "1895") == 1 && AppSettings.Load().StationName == "TRAM-V" && ProcedureRepo.GetLatest(name).Version == 3 &&
                  Count(m5, "test_runs") == runsU + 1, "Máy thứ 2 nối vào: dùng được mọi tài khoản, tài khoản và log của máy đó được gộp lên " + vErr);
            Check(RunRepo.HistoryForSerial(m5, "SN-V-001").Count == 1 && RunRepo.HistoryForSerial(m5, "SN-V-001")[0].WorkOrder == "WO0029289",
                "Log của máy thứ 2 có số WO trên database chung");

            // ===== Tự tạo tài khoản khi dùng ổ mạng: có mạng → ghi thẳng lên database chung; mất mạng → lưu ở máy, có mạng thì tự gửi
            Session.CurrentUser = null;
            bool sentNet = UserRepo.Register("opNet", "Công nhân", "net1");
            bool sentOff;
            Session.Settings.SharedDir = Path.Combine(_out, "khong_ton_tai_r5");
            sentOff = UserRepo.Register("opOff", "Công nhân", "off1");
            bool loginOff = UserRepo.Authenticate("opOff", "off1") != null;
            Session.Settings.SharedDir = shared5;
            bool notYet = CountUser(m5, "opOff") == 0;
            SyncResult v2 = SyncService.SyncNow(false);
            Check(sentNet && CountUser(m5, "opNet") == 1 && !sentOff && loginOff && notYet && v2.Ok && CountUser(m5, "opOff") == 1 && UserRepo.Authenticate("opOff", "off1") != null,
                "Tự tạo tài khoản trên ổ mạng: có mạng → lên database chung ngay; mất mạng → dùng được ở máy, sau đó tự gửi lên");
            UseStation(baseU);
            SyncResult u4 = SyncService.SyncNow(false);
            Check(u4.Ok && UserRepo.Authenticate("opNet", "net1") != null && UserRepo.Authenticate("opOff", "off1") != null && UserRepo.Authenticate("opV", "opV1") != null,
                "Máy thứ nhất nhận các tài khoản mới");

            // ===== Lịch sử: 1 nguồn duy nhất (database chung); mất mạng thì xem tạm của máy này và báo rõ
            Session.CurrentUser = UserRepo.Authenticate("1895", "1895");
            using (var f = new LogViewerForm())
            {
                f.Show();
                Pump(1500);
                string count = ((Label)PrivateField(f, "_count")).Text;
                Shot(f, "29_history_shared");
                f.Hide();
                Check(count.StartsWith((runsU + 1) + " test(s)") && count.Contains("all stations"), "Lịch sử test: đọc database chung, thấy mọi máy (" + count + ")");
            }
            Session.Settings.SharedDir = Path.Combine(_out, "khong_ton_tai_r5");
            using (var f = new LogViewerForm())
            {
                f.Show();
                Pump(2500);
                string count = ((Label)PrivateField(f, "_count")).Text;
                f.Hide();
                Check(count.Contains("OFFLINE") && ((DataGridView)PrivateField(f, "_runs")).Rows.Count == runsU, "Lịch sử test khi mất mạng: xem tạm log của máy này, báo rõ (" + count + ")");
            }
            Session.Settings.SharedDir = shared5;
            main.Hide();
            main.Dispose();
            Pump(100);
            try { SyncService.SyncAsync().Wait(30000); }
            catch (Exception) { }
        }

        /// <summary>Mở chương trình trên "máy" pc, giống thứ tự trong Program.Main: khôi phục cài đặt của máy, rồi nối database chung.</summary>
        private static string StartOn(string pc, string baseDir, string hintFile, Func<string, long, bool> ask, out SyncResult sync)
        {
            AppPaths.BaseDir = baseDir;
            Session.CurrentUser = null;
            Session.Settings = null;
            StationMemory.PcOverride = pc + "-id|" + pc;
            StationMemory.FileOverride = Path.Combine(_out, "memory", pc + ".txt");
            StationMemory.HintOverride = hintFile;
            bool had = File.Exists(AppPaths.DbFile);
            Db.Initialize();
            string notice = StationMemory.Restore(had, d => File.Exists(SyncService.MasterFile(d)), ask);
            Session.Settings = AppSettings.Load();
            sync = SyncService.Enabled ? SyncService.SyncNow(false) : null;
            Session.Settings = AppSettings.Load();
            return notice;
        }

        /// <summary>Sửa code ở nhà rồi mang lên công ty: chương trình tự nối lại database đang có trên ổ chung, không tạo mới, không mất log / tài khoản.</summary>
        private static void HomeToCompanyTests()
        {
            Log.AppendLine("--- Mang code mới từ nhà lên công ty: tự nối lại database chung");
            string keepBase = AppPaths.BaseDir, root = Path.Combine(_out, "home_company"), mem = Path.Combine(_out, "memory");
            foreach (string d in new[] { root, mem }) if (Directory.Exists(d)) Directory.Delete(d, true);
            string share = Path.Combine(root, "o_chung"), baseA = Path.Combine(root, "congty_A"), baseH = Path.Combine(root, "nha"), baseN = Path.Combine(root, "congty_moi");
            Directory.CreateDirectory(share);
            string file = SyncService.MasterFile(share), hint = Path.Combine(root, "shared_folder.txt"), noHint = Path.Combine(root, "khong_co.txt");
            File.WriteAllText(hint, "# ghi chú\r\n\r\n  " + share + "  \r\n", Encoding.UTF8);
            Func<string, long, bool> never = (d, n) => { throw new InvalidOperationException("không được hỏi"); };
            SyncResult r;

            // Máy công ty A đang dùng database chung, có tài khoản và log test
            string n0 = StartOn("PC-A", baseA, noHint, never, out r);
            Session.Settings.StationName = "TRAM-A";
            Session.Settings.UutPort = "COM77";
            Session.Settings.SharedDir = share;
            Session.Settings.Save();
            SyncService.SyncNow(true);
            UserRepo.Register("opA", "Công nhân", "opA1");
            for (int i = 1; i <= 3; i++) FinishedRun("SN-A-00" + i, "WO0029289", "opA");
            SyncService.SyncNow(false);
            var m = new SqliteDb(file, 30, true);
            string id = Convert.ToString(m.Scalar("SELECT value FROM meta WHERE key='master_id'"));
            Func<bool> intact = () => Count(m, "test_runs") == 3 && Count(m, "step_results") == 3 && CountUser(m, "opA") == 1 &&
                                      Convert.ToString(m.Scalar("SELECT value FROM meta WHERE key='master_id'")) == id;
            Check(n0 == null && intact() && File.Exists(Path.Combine(mem, "PC-A.txt")), "Máy công ty: database chung có 3 lần test, tài khoản opA; đường dẫn được nhớ ngoài thư mục dự án");
            string n1 = StartOn("PC-A", baseA, noHint, never, out r);
            Check(n1 == null && r.Ok && !r.Joined, "Mở lại bình thường: không có gì thay đổi");

            // Ở nhà: máy khác, không vào được ổ chung; có test thử và tài khoản riêng
            StartOn("PC-NHA", baseH, noHint, never, out r);
            Check(r == null && !SyncService.Enabled, "Ở nhà: chạy độc lập, không đòi ổ mạng");
            UserRepo.Register("opNha", "Công nhân", "nha1");
            FinishedRun("SN-NHA-1", "WO0000001", "opNha");

            // 1. Chép cả thư mục từ nhà đè lên máy công ty
            File.Copy(Path.Combine(baseH, "test_log.db"), Path.Combine(baseA, "test_log.db"), true);
            string n2 = StartOn("PC-A", baseA, noHint, never, out r);
            AppSettings s = AppSettings.Load();
            string[] aside = Directory.GetFiles(Path.Combine(baseA, "backup"), "test_log_from_PC-NHA_*.db");
            Check(n2 != null && n2.Contains("PC-NHA") && r.Ok && r.Joined && !r.Created && s.SharedDir == share && s.StationName == "TRAM-A" && s.UutPort == "COM77",
                "Chép đè cả thư mục từ nhà: tự nối lại database chung, giữ tên trạm và cổng COM của máy công ty");
            Check(intact() && CountUser(m, "opNha") == 0 && UserRepo.Authenticate("opA", "opA1") != null && UserRepo.Find("opNha") == null,
                "Database công ty giữ nguyên log và tài khoản; test thử ở nhà không bị gửi lên");
            Check(aside.Length == 1 && new SqliteDb(aside[0], 10, false).Scalar("SELECT serial FROM test_runs").ToString() == "SN-NHA-1", "Database mang từ nhà được cất trong backup, không bị xóa");
            Check(SyncService.ReadShared(x => RunRepo.HistoryForSerial(x, "SN-A-002").Count) == 1, "Xem được log test cũ từ database chung");

            // 2. Chép thư mục không có test_log.db, đúng lúc mất mạng: nhớ đường dẫn, không tạo database chung mới; có mạng thì nối lại
            File.Delete(Path.Combine(baseA, "test_log.db"));
            string away = share + "_mat_mang";
            Directory.Move(share, away);
            string n3 = StartOn("PC-A", baseA, noHint, never, out r);
            Check(n3 != null && !r.Ok && !r.NeedsAdopt && !Directory.Exists(share) && AppSettings.Load().SharedDir == share && AppSettings.Load().StationName == "TRAM-A",
                "Mất mạng lúc mở: vẫn nhớ đường dẫn, không tạo database chung mới");
            Directory.CreateDirectory(share);
            SyncResult empty = SyncService.SyncNow(false);
            Check(!empty.Ok && !File.Exists(file), "Thư mục chung trống: chỉ báo lỗi, không tự tạo database mới");
            Directory.Delete(share);
            Directory.Move(away, share);
            SyncResult back = SyncService.SyncNow(false);
            Check(back.Ok && back.Joined && intact() && UserRepo.Authenticate("opA", "opA1") != null, "Có mạng lại: nối đúng database cũ, đủ log và tài khoản");

            // 3. Mang database công ty về nhà: máy ở nhà vẫn chạy độc lập, sửa được quy trình
            File.Copy(Path.Combine(baseA, "test_log.db"), Path.Combine(baseH, "test_log.db"), true);
            Directory.Move(share, away);
            string n4 = StartOn("PC-NHA", baseH, hint, never, out r);
            Session.CurrentUser = UserRepo.Authenticate("1895", "1895");
            TestProcedure hp = ProcedureRepo.GetLatest(Seed.Lam007Procedure.Name);
            int hv = ProcedureRepo.SaveNewVersion(hp, "sửa ở nhà", "1895");
            Check(n4 == null && r == null && hv == hp.Version && SyncService.RememberedMaster() == "" && UserRepo.Authenticate("opA", "opA1") != null,
                "Mang database công ty về nhà: chạy độc lập, vẫn sửa và lưu được quy trình");
            Directory.Move(away, share);

            // 4. Máy công ty chưa từng cài: đọc shared_folder.txt cạnh file exe
            string n5 = StartOn("PC-MOI", baseN, hint, never, out r);
            Check(n5 != null && r != null && r.Ok && r.Joined && intact() && UserRepo.Authenticate("opA", "opA1") != null, "Máy mới: tự nối theo shared_folder.txt, dùng được tài khoản đã có");
            s = AppSettings.Load();
            s.SharedDir = "";
            s.Save();
            string n6 = StartOn("PC-MOI", baseN, hint, never, out r);
            Check(n6 == null && r == null && !SyncService.Enabled, "Admin đã bỏ thư mục chung trong Settings: không tự nối lại");

            // 5. Máy có log test riêng (bản chương trình cũ, chưa ghi tên máy): hỏi trước khi nối
            string baseO = Path.Combine(root, "congty_cu");
            StartOn("PC-CU", baseO, noHint, never, out r);
            FinishedRun("SN-CU-1", "WO0000002", "x");
            Db.Execute("DELETE FROM meta WHERE key='station_pc'");
            File.Delete(Path.Combine(mem, "PC-CU.txt"));
            long asked = 0;
            StartOn("PC-CU", baseO, hint, (d, n) => { asked = n; return false; }, out r);
            bool no = r == null && asked == 1 && intact();
            StartOn("PC-CU", baseO, hint, never, out r);
            Check(no && r == null && Count(Db.Local, "test_runs") == 1, "Máy có log riêng: hỏi trước khi nối; chọn No thì giữ nguyên và không hỏi lại");
            File.Delete(Path.Combine(mem, "PC-CU.txt"));
            Db.Execute("DELETE FROM meta WHERE key='station_pc'");
            StartOn("PC-CU", baseO, hint, (d, n) => true, out r);
            Check(r != null && r.Ok && Count(m, "test_runs") == 4 && CountUser(m, "opA") == 1 && RunRepo.HistoryForSerial(m, "SN-CU-1").Count == 1, "Chọn Yes: log của máy đó được thêm vào, log cũ còn đủ");

            OldSharedDatabase(root);

            StationMemory.FileOverride = "";
            StationMemory.HintOverride = StationMemory.PcOverride = null;
            UseStation(keepBase);
        }

        /// <summary>Kiểm tra thêm với 1 file LAM007_shared.db thật của bản chương trình cũ (chỉ khi đặt biến môi trường LAMTESTER_OLDDB = đường dẫn file;
        /// LAMTESTER_NEWDB = file mẫu mới, để xem chép đè thì mất gì). Chỉ làm việc trên bản sao.</summary>
        private static void OldSharedDatabase(string root)
        {
            string old = Environment.GetEnvironmentVariable("LAMTESTER_OLDDB"), starter = Environment.GetEnvironmentVariable("LAMTESTER_NEWDB");
            if (string.IsNullOrEmpty(old)) return;
            Log.AppendLine("--- Database chung của bản cũ: " + old);
            string share = Path.Combine(root, "o_chung_ban_cu"), hint = Path.Combine(root, "shared_folder_cu.txt"), file = SyncService.MasterFile(share);
            Directory.CreateDirectory(share);
            File.Copy(old, file);
            File.WriteAllText(hint, share, Encoding.UTF8);
            Func<string, long, bool> yes = (d, n) => true;
            var m = new SqliteDb(file, 30, true);
            long procs = Count(m, "procedures");
            SyncResult r;
            foreach (string pc in new[] { "A", "B" })
            {
                StartOn("PC-CU-" + pc, Path.Combine(root, "ban_cu_" + pc), hint, yes, out r);
                Check(r != null && r.Ok && r.Joined && !r.Created && Count(m, "procedures") == procs, "Máy " + pc + ": code mới nối vào database của bản cũ, không tạo mới, giữ nguyên " + procs + " phiên bản quy trình");
                UserRepo.Register("opCu" + pc, "Công nhân", "cu12");
                FinishedRun("SN-CU-" + pc, "WO0029289", "opCu" + pc);
                SyncService.SyncNow(false);
            }
            StartOn("PC-CU-A", Path.Combine(root, "ban_cu_A"), hint, yes, out r);
            TestProcedure p = ProcedureRepo.GetLatest(Seed.Lam007Procedure.Name);
            Check(r.Ok && Count(m, "test_runs") == 2 && CountUser(m, "opCuA") == 1 && CountUser(m, "opCuB") == 1 && UserRepo.Authenticate("opCuB", "cu12") != null && UserRepo.Authenticate("1895", "1895") != null,
                "Mở lại: đủ log và tài khoản của cả 2 máy");
            Check(p.Version == procs && p.Steps.SelectMany(x => x.Modules).OfType<PowerSupplyModule>().All(x => x.VoltageWaitMs == 10000) &&
                  AppSettings.Load().TermiteLineEnding == LineEnding.CR, "Quy trình v" + p.Version + " của bản cũ: có chờ điện áp 24 V, Termite gửi CR");
            if (string.IsNullOrEmpty(starter)) return;
            File.Copy(starter, file, true);
            Note("Vừa chép đè file mẫu: " + Count(m, "test_runs") + " lần test, " + Count(m, "users") + " tài khoản");
            StartOn("PC-CU-A", Path.Combine(root, "ban_cu_A"), hint, yes, out r);
            SyncService.SyncNow(false);
            Note("Sau khi máy A mở lại: " + Count(m, "test_runs") + "/2 lần test (log máy B: " + RunRepo.HistoryForSerial(m, "SN-CU-B").Count + "), " + Count(m, "users") + "/3 tài khoản");
        }

        /// <summary>Trạm mới cho thử nghiệm: database mới (quy trình mặc định), tên trạm; có Admin riêng nếu admin != null.</summary>
        private static void NewStation(string baseDir, string station, string admin, string password)
        {
            if (Directory.Exists(baseDir)) Directory.Delete(baseDir, true);
            UseStation(baseDir);
            Db.Initialize();
            Session.Settings = AppSettings.Load();
            Session.Settings.StationName = station;
            Session.Settings.Save();
            if (admin != null)
            {
                UserRepo.Create(admin, "Admin " + station, Roles.Admin, password);
                Session.CurrentUser = UserRepo.Authenticate(admin, password);
            }
        }

        private static void JoinAsNewStation(string baseDir, string station, string shared, List<string> errors)
        {
            NewStation(baseDir, station, null, null);
            string err;
            if (!JoinShared(shared, out err)) errors.Add(station + ": " + err);
            Session.Settings.StationName = station;
            Session.Settings.Save();
        }

        /// <summary>Sửa lỗi sau review vòng 3: tạo lại database chung từ máy thiếu dữ liệu / từ máy mới cài, bản chương trình cũ lưu cài đặt,
        /// ảnh trùng tên lúc nối mới, chọn ảnh trong thư mục images, lỗi sao lưu lúc nối là lỗi của máy này.</summary>
        private static void Round3Tests()
        {
            Log.AppendLine("--- Sửa lỗi sau review (vòng 3)");
            string name = Seed.Lam007Procedure.Name;
            string shared3 = Path.Combine(_out, "shared_r3");
            if (Directory.Exists(shared3)) Directory.Delete(shared3, true);
            Directory.CreateDirectory(shared3);
            string file3 = SyncService.MasterFile(shared3);
            var m3 = new SqliteDb(file3, 30, true);
            string baseG = Path.Combine(_out, "baseG"), baseH = Path.Combine(_out, "baseH"), baseK = Path.Combine(_out, "baseK");
            string baseF = Path.Combine(_out, "baseF"), baseJ = Path.Combine(_out, "baseJ"), baseL = Path.Combine(_out, "baseL");
            var joinErrors = new List<string>();

            // ===== G tạo dữ liệu chung; H, K là máy mới nối vào
            NewStation(baseG, "TRAM-G", "adminG", "gggg");
            UserRepo.Create("opX", "Công nhân X", Roles.Operator, "xxxx");
            Session.Settings.SharedDir = shared3;
            Session.Settings.Save();
            SyncResult g1 = SyncService.SyncNow(true);
            JoinAsNewStation(baseH, "TRAM-H", shared3, joinErrors);
            JoinAsNewStation(baseK, "TRAM-K", shared3, joinErrors);
            Check(g1.Ok && g1.Created && joinErrors.Count == 0, "G tạo dữ liệu chung, H và K nối vào " + string.Join("; ", joinErrors));

            // ===== Admin sửa trên H (K đang tắt): khóa opX, ngắt dòng 6 A, lưu phiên bản mới; G nhận
            UseStation(baseH);
            Session.CurrentUser = UserRepo.Authenticate("adminG", "gggg");
            UserRepo.SetActive(UserRepo.Find("opX").Id, false);
            AppSettings s6 = Session.Settings.Clone();
            s6.OverCurrentTripA = 6;
            SyncService.SaveSharedSettings(s6, new List<string> { "OverCurrentTripA" });
            s6.Save();
            Session.Settings = AppSettings.Load();
            TestProcedure ph = ProcedureRepo.GetLatest(name);
            ph.Steps[2].Note = "H sửa";
            int vH = ProcedureRepo.SaveNewVersion(ph, "H sửa", "adminG");
            UseStation(baseG);
            SyncService.SyncNow(false);

            // ===== Mất database chung; K (chưa nhận các sửa trên) tạo lại từ dữ liệu của nó → G gửi lại các lần sửa mới hơn
            File.Move(file3, file3 + ".mat1");
            UseStation(baseK);
            Session.CurrentUser = UserRepo.Authenticate("adminG", "gggg");
            SyncResult k1 = SyncService.SyncNow(true);
            UseStation(baseG);
            SyncResult g2 = SyncService.SyncNow(false);
            Check(k1.Ok && k1.Created && g2.Ok && g2.Joined &&
                  Convert.ToInt64(m3.Scalar("SELECT active FROM users WHERE username='opX'")) == 0 &&
                  Setting(m3, "OverCurrentTripA") == "6" && MaxVersion(m3, name) == vH && ProcedureRepo.GetLatest(name).Version == vH &&
                  !(g2.Warning ?? "").Contains("same number"),
                "Tạo lại database chung từ máy thiếu dữ liệu: máy khác gửi lại lần sửa mới hơn (khóa opX, 6 A, v" + vH + ") (" + g2.Summary() + ")");
            UseStation(baseK);
            SyncResult k2 = SyncService.SyncNow(false);
            Check(k2.Ok && UserRepo.Authenticate("opX", "xxxx") == null && Math.Abs(AppSettings.Load().OverCurrentTripA - 6) < 1e-9 &&
                  ProcedureRepo.GetLatest(name).Version == vH, "Máy tạo lại (K) cũng nhận các lần sửa đó");

            // ===== Mất lần nữa; máy MỚI CÀI F (bản 1 mặc định của riêng F) tạo lại → máy G không mất các phiên bản đã có
            File.Move(file3, file3 + ".mat2");
            NewStation(baseF, "TRAM-F", "adminF", "ffff");
            Thread.Sleep(1100); // tạo database chung sau khi cài máy (thực tế cách nhau nhiều phút)
            Session.Settings.SharedDir = shared3;
            Session.Settings.Save();
            SyncResult f1 = SyncService.SyncNow(true);
            UseStation(baseG);
            SyncResult g3 = SyncService.SyncNow(false);
            Check(f1.Ok && f1.Created && g3.Ok && g3.Joined && MaxVersion(m3, name) == vH && ProcedureRepo.GetLatest(name).Version == vH &&
                  !(g3.Warning ?? "").Contains("same number"),
                "Máy mới cài tạo lại database chung: G vẫn gửi lại v" + vH + ", bản 1 mặc định của máy mới không bị coi là trùng số (" + g3.Summary() + ")");

            // ===== Bản chương trình cũ (chưa có cột rev) lưu cài đặt chung: INSERT OR REPLACE (key, value) → trigger đóng mốc mới
            long revBefore = Convert.ToInt64(m3.Scalar("SELECT rev FROM settings WHERE key='PsuVoltage'"));
            m3.Execute("INSERT OR REPLACE INTO settings(key, value) VALUES('PsuVoltage', '22.5')");
            long revAfter = Convert.ToInt64(m3.Scalar("SELECT rev FROM settings WHERE key='PsuVoltage'"));
            SyncResult g4 = SyncService.SyncNow(false);
            Check(revBefore > 0 && revAfter > revBefore && g4.Ok && g4.SettingsRestored == 0 && Setting(m3, "PsuVoltage") == "22.5" &&
                  Math.Abs(AppSettings.Load().PsuVoltage - 22.5) < 1e-9,
                "Bản chương trình cũ lưu cài đặt chung: được đóng mốc mới, các máy nhận 22.5 V, không gửi đè giá trị cũ");

            // ===== Chọn ảnh ngay trong thư mục images mà ổ mạng chung có ảnh KHÁC cùng tên → đặt tên mới; không kiểm tra được ổ mạng → báo đúng lý do
            string gImg = Path.Combine(AppPaths.ImagesDir, "g_local.png");
            SaveSolidPng(gImg, Color.Red);
            SaveSolidPng(Path.Combine(SyncService.SharedImagesDir(shared3), "g_local.png"), Color.Blue);
            bool unk1, unk2;
            bool t1 = ImageFileEditor.NameTaken("g_local.png", gImg, out unk1);
            Session.Settings.SharedDir = Path.Combine(_out, "khong_ton_tai_r3");
            bool t2 = ImageFileEditor.NameTaken("moi_hoan_toan.png", gImg, out unk2);
            Session.Settings.SharedDir = shared3;
            Check(t1 && !unk1 && t2 && unk2,
                "Chọn ảnh trong thư mục images mà ổ mạng có ảnh khác cùng tên → tên mới; không kiểm tra được ổ mạng → tên mới, báo \"không kiểm tra được\"");

            // ===== Máy nối mới có ảnh trùng tên khác nội dung: dùng ảnh của ổ mạng chung, ảnh của máy chuyển vào backup
            string sharedImg = Path.Combine(SyncService.SharedImagesDir(shared3), "trung_ten.png");
            SaveSolidPng(sharedImg, Color.Blue);
            NewStation(baseJ, "TRAM-J", null, null);
            string jImg = Path.Combine(AppPaths.ImagesDir, "trung_ten.png");
            SaveSolidPng(jImg, Color.Red);
            string jErr;
            bool jJoined = JoinShared(shared3, out jErr);
            string[] aside = Directory.Exists(AppPaths.BackupDir) ? Directory.GetDirectories(AppPaths.BackupDir, "images_before_join_*") : new string[0];
            Check(jJoined && NetPath.SameFile(jImg, sharedImg) && aside.Length == 1 && File.Exists(Path.Combine(aside[0], "trung_ten.png")),
                "Máy nối mới có ảnh trùng tên khác nội dung: dùng ảnh trên ổ mạng, ảnh của máy chuyển vào " + (aside.Length == 1 ? Path.GetFileName(aside[0]) : "-") +
                (jErr == null ? "" : " – " + jErr));

            // ===== Không sao lưu được database máy trước khi nối (thư mục backup không ghi được): lỗi của máy này, không phải mất mạng
            NewStation(baseL, "TRAM-L", "adminL", "llll");
            if (Directory.Exists(AppPaths.BackupDir)) Directory.Delete(AppPaths.BackupDir, true);
            File.WriteAllText(AppPaths.BackupDir, "file trùng tên thư mục backup");
            Session.Settings.SharedDir = shared3;
            Session.Settings.Save();
            SyncResult l1 = SyncService.SyncNow(false);
            File.Delete(AppPaths.BackupDir);
            SyncResult l2 = SyncService.SyncNow(false);
            Check(!l1.Ok && l1.LocalError && (l1.Error ?? "").Contains("backed up") && l2.Ok && l2.Joined && l2.BackupFile != null,
                "Không sao lưu được database máy trước khi nối: báo lỗi của máy này (" + (l1.Error ?? "").Replace("\n", " ") + "), sửa xong thì nối được");

            foreach (string f in new[] { file3 + ".mat1", file3 + ".mat2" })
            {
                try { File.Delete(f); }
                catch (Exception) { }
            }
        }

        /// <summary>Sửa lỗi sau review vòng 4–5: phân biệt phiên bản lưu SAU khi tạo lại database chung bằng mốc id (không so đồng hồ các máy),
        /// database chung của bản cũ (chưa có mốc) thì so ngày giờ; máy tạo / nhận dữ liệu chung từ quy trình của nó mà ổ mạng còn ảnh KHÁC cùng tên
        /// → ảnh của máy được đổi tên trong dữ liệu chép lên (cả khi lần đồng bộ đó lỗi giữa chừng rồi làm lại; thông báo đổi tên được báo lại
        /// ở lần nối xong); nhận file là 1 transaction (lỗi trong transaction → không ghi gì, xóa bản sao ảnh tên mới).</summary>
        private static void Round4Tests()
        {
            Log.AppendLine("--- Sửa lỗi sau review (vòng 4–5)");
            string name = Seed.Lam007Procedure.Name;
            string shared4 = Path.Combine(_out, "shared_r4");
            if (Directory.Exists(shared4)) Directory.Delete(shared4, true);
            Directory.CreateDirectory(shared4);
            string file4 = SyncService.MasterFile(shared4);
            var m4 = new SqliteDb(file4, 30, true);
            string baseP = Path.Combine(_out, "baseP"), baseQ = Path.Combine(_out, "baseQ"), baseR = Path.Combine(_out, "baseR");
            string baseT = Path.Combine(_out, "baseT");
            var joinErrors = new List<string>();

            // ===== P tạo dữ liệu chung (v1); Q, R, T nối vào. Admin lưu v2, v3 trên Q; R, T nhận; P tắt máy (chỉ có v1)
            NewStation(baseP, "TRAM-P", "adminP", "pppp");
            Session.Settings.SharedDir = shared4;
            Session.Settings.Save();
            SyncResult p1 = SyncService.SyncNow(true);
            JoinAsNewStation(baseQ, "TRAM-Q", shared4, joinErrors);
            JoinAsNewStation(baseR, "TRAM-R", shared4, joinErrors);
            JoinAsNewStation(baseT, "TRAM-T", shared4, joinErrors);
            UseStation(baseQ);
            Session.CurrentUser = UserRepo.Authenticate("adminP", "pppp");
            TestProcedure pq = ProcedureRepo.GetLatest(name);
            pq.Steps[2].Note = "Q sửa lần 1";
            int v2 = ProcedureRepo.SaveNewVersion(pq, "Q v2", "adminP");
            pq.Steps[2].Note = "Q sửa lần 2";
            int v3 = ProcedureRepo.SaveNewVersion(pq, "Q v3", "adminP");
            UseStation(baseR);
            SyncService.SyncNow(false);
            int rBefore = ProcedureRepo.GetLatest(name).Version;
            UseStation(baseT);
            SyncService.SyncNow(false);
            int tBefore = ProcedureRepo.GetLatest(name).Version;
            Check(p1.Ok && p1.Created && joinErrors.Count == 0 && v3 == v2 + 1 && rBefore == v3 && tBefore == v3,
                "P tạo dữ liệu chung, Q lưu v" + v2 + " và v" + v3 + ", R và T nhận " + string.Join("; ", joinErrors));

            // ===== Mất database chung; P (chỉ có v1) tạo lại, Admin lưu v2 MỚI trên P nhưng đồng hồ của máy lưu chậm hơn máy tạo
            File.Move(file4, file4 + ".mat");
            UseStation(baseP);
            Session.CurrentUser = UserRepo.Authenticate("adminP", "pppp");
            SyncResult p2 = SyncService.SyncNow(true);
            TestProcedure pp = ProcedureRepo.GetLatest(name);
            pp.Steps[2].Note = "P sửa sau khi tạo lại";
            int v2p = ProcedureRepo.SaveNewVersion(pp, "P v2 mới", "adminP");
            // giả lập lệch đồng hồ: ngày giờ lưu sớm hơn ngày giờ tạo database chung
            m4.Execute("UPDATE procedures SET created_at='2000-01-01 00:00:00' WHERE name=@n AND version=@v", "@n", name, "@v", v2p);
            bool marked = Convert.ToString(m4.Scalar("SELECT value FROM meta WHERE key='seed_max_proc_id'")).Length > 0;

            // ===== R (còn v2, v3 của database chung cũ) nối vào: bản v2 mới của Admin thắng, v2/v3 cũ của R lưu ra file, không gửi đè lên
            UseStation(baseR);
            SyncResult r1 = SyncService.SyncNow(false);
            TestProcedure rLatest = ProcedureRepo.GetLatest(name);
            Check(p2.Ok && p2.Created && marked && v2p == v2 && r1.Ok && r1.Joined && MaxVersion(m4, name) == v2p &&
                  rLatest.Version == v2p && rLatest.Steps[2].Note == "P sửa sau khi tạo lại" && (r1.Warning ?? "").Contains("same number"),
                "Lưu sau khi tạo lại database chung (đồng hồ máy lưu chậm hơn máy tạo): vẫn nhận ra nhờ mốc id, bản cũ v" + v3 +
                " của R không đè lên (" + r1.Summary() + ")");

            // ===== Database chung của bản chương trình cũ (chưa có mốc seed_max_proc_id): so ngày giờ lưu với ngày giờ tạo database chung
            m4.Execute("DELETE FROM meta WHERE key='seed_max_proc_id'");
            // v2 mới có ngày lưu TRƯỚC lúc tạo (2000) → coi như được chép lên lúc tạo: Q (còn v2, v3 cũ) không bị coi là trùng số, gửi lại v3
            UseStation(baseQ);
            SyncResult q1 = SyncService.SyncNow(false);
            Check(q1.Ok && q1.Joined && !(q1.Warning ?? "").Contains("same number") && q1.ProceduresRestored == 1 && MaxVersion(m4, name) == v3 &&
                  ProcedureRepo.GetLatest(name).Version == v3,
                "Database chung chưa có mốc (bản cũ): phiên bản có ngày lưu trước lúc tạo không bị coi là trùng số, Q gửi lại v" + v3 + " (" + q1.Summary() + ")");
            // v2 mới có ngày lưu SAU lúc tạo → bản của Admin thắng: T (còn v2 cũ) lưu bản của nó ra file, cảnh báo trùng số
            m4.Execute("UPDATE procedures SET created_at='2999-01-01 00:00:00' WHERE name=@n AND version=@v", "@n", name, "@v", v2p);
            UseStation(baseT);
            SyncResult t1 = SyncService.SyncNow(false);
            TestProcedure tV2 = ProcedureRepo.GetVersion(name, v2p);
            Check(t1.Ok && t1.Joined && (t1.Warning ?? "").Contains("same number") && t1.ProceduresRestored == 0 && MaxVersion(m4, name) == v3 &&
                  tV2 != null && tV2.Steps[2].Note == "P sửa sau khi tạo lại",
                "Database chung chưa có mốc: phiên bản lưu sau lúc tạo thắng bản cũ trùng số của T (" + t1.Summary() + ")");

            // ===== Máy chạy độc lập có ảnh riêng (quy trình dùng ảnh), tạo dữ liệu chung ở thư mục còn ảnh KHÁC cùng tên
            string shared4b = NewSharedWithImage("shared_r4b", "tao_moi.png", false);
            string refS = StationWithImage(Path.Combine(_out, "baseS"), "TRAM-S", "adminS", "ssss", "tao_moi.png");
            Session.Settings.SharedDir = shared4b;
            Session.Settings.Save();
            SyncResult s1 = SyncService.SyncNow(true);
            string newS;
            bool okS = ImageRenamedOk(shared4b, "tao_moi.png", refS, out newS);
            Check(s1.Ok && s1.Created && okS && (s1.Warning ?? "").Contains("renamed"),
                "Máy tạo dữ liệu chung, ổ mạng còn ảnh khác cùng tên: ảnh của máy đổi tên thành " + newS + " trong quy trình (mọi máy hiện đúng ảnh), " +
                "tên cũ dùng ảnh của ổ mạng (" + s1.Summary() + ")");

            // ===== Như trên nhưng lần tạo bị lỗi giữa chừng (không sao lưu được database máy), làm lại bằng đồng bộ nền
            string shared4c = NewSharedWithImage("shared_r4c", "anh_x.png", false);
            string refS2 = StationWithImage(Path.Combine(_out, "baseS2"), "TRAM-S2", "adminS2", "s2s2", "anh_x.png");
            if (Directory.Exists(AppPaths.BackupDir)) Directory.Delete(AppPaths.BackupDir, true);
            File.WriteAllText(AppPaths.BackupDir, "file trùng tên thư mục backup");
            Session.Settings.SharedDir = shared4c;
            Session.Settings.Save();
            SyncResult s2a = SyncService.SyncNow(true);
            File.Delete(AppPaths.BackupDir);
            bool pendingS2 = PendingRenameNote();
            SyncResult s2b = SyncService.SyncNow(false);
            string newS2;
            bool okS2 = ImageRenamedOk(shared4c, "anh_x.png", refS2, out newS2);
            // thông báo đổi tên ảnh: hiện cả khi lần tạo lỗi ở bước sau, và lần nối xong báo lại (rồi xóa)
            Check(!s2a.Ok && s2a.LocalError && File.Exists(SyncService.MasterFile(shared4c)) && s2b.Ok && s2b.Joined && okS2 &&
                  s2a.Summary().Contains("renamed") && pendingS2 && (s2b.Warning ?? "").Contains("previous sync") &&
                  (s2b.Warning ?? "").Contains("renamed") && !PendingRenameNote(),
                "Tạo dữ liệu chung bị lỗi giữa chừng rồi làm lại: ảnh của máy vẫn đúng (" + newS2 + "), thông báo đổi tên ảnh hiện ở lần lỗi và " +
                "báo lại ở lần nối xong (" + s2a.Summary() + " | " + s2b.Summary() + ")");

            // ===== Nhận file chung rỗng (Admin đồng ý) từ máy có ảnh trùng tên khác nội dung, lần đó lỗi ở bước sau khi đã nhận (không sao lưu
            // được database máy): dữ liệu của máy (quy trình đã đổi tên ảnh, tài khoản, cài đặt) đã nằm trên database chung, làm lại bằng đồng bộ nền
            string shared4d = NewSharedWithImage("shared_r4d", "anh_y.png", true);
            string refS3 = StationWithImage(Path.Combine(_out, "baseS3"), "TRAM-S3", "adminS3", "s3s3", "anh_y.png");
            Session.Settings.SharedDir = shared4d;
            Session.Settings.Save();
            SyncResult s3a = SyncService.SyncNow(false);
            if (Directory.Exists(AppPaths.BackupDir)) Directory.Delete(AppPaths.BackupDir, true);
            File.WriteAllText(AppPaths.BackupDir, "file trùng tên thư mục backup");
            SyncResult s3b = SyncService.SyncNow(true);
            File.Delete(AppPaths.BackupDir);
            SyncResult s3c = SyncService.SyncNow(false);
            var m4d = new SqliteDb(SyncService.MasterFile(shared4d), 30, true);
            string newS3;
            bool okS3 = ImageRenamedOk(shared4d, "anh_y.png", refS3, out newS3);
            string seedMark = Convert.ToString(m4d.Scalar("SELECT value FROM meta WHERE key='seed_max_proc_id'"));
            string maxId = Convert.ToString(m4d.Scalar("SELECT MAX(id) FROM procedures"));
            Check(s3a.NeedsAdopt && !s3b.Ok && s3b.LocalError && s3c.Ok && s3c.Joined && okS3 && seedMark.Length > 0 && seedMark == maxId &&
                  CountUser(m4d, "adminS3") == 1 && Count(m4d, "settings") > 0 &&
                  s3b.Summary().Contains("renamed") && (s3c.Warning ?? "").Contains("previous sync") && !PendingRenameNote(),
                "Nhận file chung rỗng lỗi ở bước sau rồi làm lại: quy trình (ảnh đổi tên " + newS3 + "), tài khoản, cài đặt đều đã chép lên; " +
                "mốc seed_max_proc_id = " + seedMark + "; thông báo đổi tên ảnh báo lại ở lần nối xong (" + s3c.Summary() + ")");

            // ===== Nhận file chung lỗi NGAY TRONG transaction nhận (lệnh cuối cùng – ghi nhật ký SHARED_ADOPT – bị chặn): không có gì được ghi
            // (không mã nhận diện, không quy trình / tài khoản / cài đặt), bản sao ảnh tên mới bị xóa; làm lại thì nhận đủ
            string shared4e = NewSharedWithImage("shared_r4e", "anh_z.png", false);
            string file4e = SyncService.MasterFile(shared4e);
            var m4e = new SqliteDb(file4e, 30, true);
            using (var c = m4e.Open())
            {
                Db.EnsureSchema(c);
                Db.ExecuteOn(c, "CREATE TRIGGER t_selftest_fail BEFORE INSERT ON audit WHEN NEW.action='SHARED_ADOPT' " +
                                "BEGIN SELECT RAISE(ABORT, 'selftest: chặn nhận file'); END");
            }
            long preUsers = Count(m4e, "users"), preSettings = Count(m4e, "settings");
            string refS4 = StationWithImage(Path.Combine(_out, "baseS4"), "TRAM-S4", "adminS4", "s4s4", "anh_z.png");
            Session.Settings.SharedDir = shared4e;
            Session.Settings.Save();
            SyncResult s4a = SyncService.SyncNow(true);
            bool noIdentity = Convert.ToString(m4e.Scalar("SELECT value FROM meta WHERE key='master_id'")).Length == 0;
            bool nothingSeeded = Count(m4e, "procedures") == 0 && Count(m4e, "users") == preUsers && Count(m4e, "settings") == preSettings &&
                                 Convert.ToString(m4e.Scalar("SELECT value FROM meta WHERE key='seed_max_proc_id'")).Length == 0;
            bool copiesGone = Directory.GetFiles(AppPaths.ImagesDir, "anh_z_*").Length == 0 &&
                              Directory.GetFiles(SyncService.SharedImagesDir(shared4e), "anh_z_*").Length == 0;
            bool noNote = !PendingRenameNote() && !s4a.Summary().Contains("renamed");
            m4e.Execute("DROP TRIGGER t_selftest_fail");
            SyncResult s4b = SyncService.SyncNow(true);
            string newS4;
            bool okS4 = ImageRenamedOk(shared4e, "anh_z.png", refS4, out newS4);
            string seedMark4 = Convert.ToString(m4e.Scalar("SELECT value FROM meta WHERE key='seed_max_proc_id'"));
            string maxId4 = Convert.ToString(m4e.Scalar("SELECT MAX(id) FROM procedures"));
            Check(!s4a.Ok && noIdentity && nothingSeeded && copiesGone && noNote &&
                  s4b.Ok && s4b.Joined && okS4 && seedMark4.Length > 0 && seedMark4 == maxId4 && CountUser(m4e, "adminS4") == 1 &&
                  (s4b.Warning ?? "").Contains("renamed") && !PendingRenameNote(),
                "Nhận file chung lỗi trong transaction: không ghi gì (mã nhận diện " + !noIdentity + ", dữ liệu " + !nothingSeeded +
                "), xóa bản sao ảnh tên mới (" + copiesGone + "), không báo đổi tên; làm lại thì nhận đủ, ảnh " + newS4 +
                " (" + s4a.Summary() + " | " + s4b.Summary() + ")");

            try { File.Delete(file4 + ".mat"); }
            catch (Exception) { }
        }

        /// <summary>Database của trạm hiện tại còn nhớ thông báo đổi tên ảnh chưa báo lại (pending_image_renames).</summary>
        private static bool PendingRenameNote()
        {
            return Convert.ToInt64(Db.Local.Scalar("SELECT COUNT(*) FROM meta WHERE key='pending_image_renames'")) > 0;
        }

        /// <summary>Thư mục chung mới có sẵn images\image (màu xanh – ảnh khác cùng tên còn lại từ dữ liệu chung cũ); emptyMaster: thêm file
        /// LAM007_shared.db rỗng (chưa có mã nhận diện).</summary>
        private static string NewSharedWithImage(string folder, string image, bool emptyMaster)
        {
            string shared = Path.Combine(_out, folder);
            if (Directory.Exists(shared)) Directory.Delete(shared, true);
            Directory.CreateDirectory(shared);
            SaveSolidPng(Path.Combine(SyncService.SharedImagesDir(shared), image), Color.Blue);
            if (emptyMaster) File.WriteAllBytes(SyncService.MasterFile(shared), new byte[0]);
            return shared;
        }

        /// <summary>Trạm chạy độc lập có Admin, phiên bản quy trình mới dùng ảnh 'image' (màu đỏ) ở bước 2 và ở 1 module Hướng dẫn thêm vào bước đó.
        /// Trả về bản sao của ảnh (để so sau khi ảnh tên cũ bị thay).</summary>
        private static string StationWithImage(string baseDir, string station, string admin, string password, string image)
        {
            NewStation(baseDir, station, admin, password);
            string img = Path.Combine(AppPaths.ImagesDir, image);
            SaveSolidPng(img, Color.Red);
            string refCopy = Path.Combine(_out, "ref_" + station + "_" + image);
            File.Copy(img, refCopy, true);
            TestProcedure p = ProcedureRepo.GetLatest(Seed.Lam007Procedure.Name);
            p.Steps[1].Image = image;
            var ins = new InstructionModule();
            ins.Text = "Ảnh thử " + image;
            ins.Image = image;
            p.Steps[1].Modules.Add(ins);
            ProcedureRepo.SaveNewVersion(p, "dùng ảnh " + image, admin);
            return refCopy;
        }

        /// <summary>Trên trạm hiện tại: phiên bản mới nhất (cả trên database chung) dùng ảnh tên mới (tên cũ + ngày giờ) ở bước 2 và module Hướng dẫn,
        /// ảnh tên mới = ảnh gốc của máy (ở máy này và trên ổ mạng), ảnh tên cũ ở máy này = ảnh của ổ mạng.</summary>
        private static bool ImageRenamedOk(string shared, string image, string refCopy, out string newName)
        {
            string name = Seed.Lam007Procedure.Name;
            TestProcedure p = ProcedureRepo.GetLatest(name);
            newName = p.Steps[1].Image ?? "";
            InstructionModule ins = p.Steps[1].Modules.OfType<InstructionModule>().LastOrDefault();
            string remote = SyncService.SharedImagesDir(shared);
            string masterXml = Convert.ToString(new SqliteDb(SyncService.MasterFile(shared), 30, true)
                .Scalar("SELECT xml FROM procedures WHERE name=@n ORDER BY version DESC LIMIT 1", "@n", name));
            return newName.StartsWith(Path.GetFileNameWithoutExtension(image) + "_", StringComparison.OrdinalIgnoreCase) &&
                   ins != null && ins.Image == newName && masterXml.Contains(">" + newName + "<") && !masterXml.Contains(">" + image + "<") &&
                   NetPath.SameFile(Path.Combine(AppPaths.ImagesDir, newName), refCopy) &&
                   File.Exists(Path.Combine(remote, newName)) && NetPath.SameFile(Path.Combine(remote, newName), refCopy) &&
                   NetPath.SameFile(Path.Combine(AppPaths.ImagesDir, image), Path.Combine(remote, image));
        }

        /// <summary>Máy khác giữ khóa ghi 2,5 giây: lần ghi của máy này phải chờ (busy timeout) rồi thành công, không báo "database is locked".</summary>
        private static void BusyWaitTest(string masterFile)
        {
            var holder = new SqliteDb(masterFile, 30, true);
            var waiter = new SqliteDb(masterFile, 30, true);
            var locked = new ManualResetEventSlim(false);
            string holdErr = null;
            var t = new Thread(() =>
            {
                try
                {
                    holder.InTransaction(c =>
                    {
                        Db.ExecuteOn(c, "INSERT OR REPLACE INTO meta(key, value) VALUES('selftest_lock', @v)", "@v", Db.Now());
                        locked.Set();
                        Thread.Sleep(2500);
                    });
                }
                catch (Exception ex)
                {
                    holdErr = ex.Message;
                    locked.Set();
                }
            });
            t.Start();
            locked.Wait(10000);
            var sw = Stopwatch.StartNew();
            string err = null;
            try
            {
                waiter.InTransaction(c => Db.ExecuteOn(c, "INSERT OR REPLACE INTO meta(key, value) VALUES('selftest_wait', @v)", "@v", Db.Now()));
            }
            catch (Exception ex)
            {
                err = ex.Message;
            }
            long ms = sw.ElapsedMilliseconds;
            t.Join();
            Check(holdErr == null && err == null && ms >= 1500,
                "Máy khác đang ghi 2,5 giây: lần ghi này tự chờ " + ms + " ms rồi thành công" + (err != null ? " – LỖI: " + err : "") + (holdErr != null ? " – LỖI giữ khóa: " + holdErr : ""));
            holder.Execute("DELETE FROM meta WHERE key IN ('selftest_lock','selftest_wait')");
        }

        /// <summary>Tự cập nhật chương trình: phát hành, so mã SHA-256, tải về thư mục tạm + kiểm tra (không chạy script cập nhật).</summary>
        private static void AppUpdateTest(string shared, string baseA)
        {
            UseStation(baseA);
            Session.CurrentUser = UserRepo.Find("admin");
            string appDir = AppUpdater.AppDir(shared);
            string exe = Application.ExecutablePath;
            string exeName = Path.GetFileName(exe);
            int n = AppUpdater.Publish(shared);
            string relId = SyncService.ReadSharedMeta("app_dir")["app_dir"];
            string relDir = Path.Combine(appDir, relId);
            Check(n > 0 && relId.Length == 12 && File.Exists(Path.Combine(relDir, exeName)), "Phát hành chương trình: " + n + " file lên " + relDir);
            Check(AppUpdater.FindUpdate(shared, 8000) == null, "Máy cùng bản với bản phát hành: không cập nhật");

            // Không còn quyền Admin trên dữ liệu chung: từ chối TRƯỚC khi chép file nào; phát hành nhiều bản: giữ 3 bản gần nhất
            string localExtra = Path.Combine(Path.GetDirectoryName(exe), "selftest_publish_extra.txt");
            try
            {
                File.WriteAllText(localExtra, "0");
                int dirsBefore = Directory.GetDirectories(appDir).Length;
                Session.CurrentUser = UserRepo.Find("op6");
                bool deniedPub = false;
                try { AppUpdater.Publish(shared); }
                catch (AdminRequiredException) { deniedPub = true; }
                Check(deniedPub && Directory.GetDirectories(appDir).Length == dirsBefore && SyncService.ReadSharedMeta("app_dir")["app_dir"] == relId,
                    "Không phải Admin: phát hành bị từ chối trước khi chép file nào lên ổ mạng");
                Session.CurrentUser = UserRepo.Find("admin");
                for (int i = 1; i <= 3; i++)
                {
                    File.WriteAllText(localExtra, i.ToString());
                    AppUpdater.Publish(shared);
                    Thread.Sleep(30);
                }
                string[] rels = Directory.GetDirectories(appDir).Where(d => Path.GetFileName(d).Length == 12).ToArray();
                Check(rels.Length == 3 && !Directory.Exists(relDir), "Phát hành 4 bản liên tiếp: giữ 3 bản gần nhất trên ổ mạng");
                File.Delete(localExtra);
                AppUpdater.Release missing = AppUpdater.FindUpdate(shared, 8000);
                Check(missing != null && missing.Changed == 1 && missing.BuildTicks == AppUpdater.LocalBuildTicks,
                    "Bản phát hành ghi ngày build (để không thay bản mới hơn trên máy Admin bằng bản cũ)");
            }
            finally
            {
                if (File.Exists(localExtra)) File.Delete(localExtra);
            }
            AppUpdater.Publish(shared);
            relId = SyncService.ReadSharedMeta("app_dir")["app_dir"];
            relDir = Path.Combine(appDir, relId);
            Check(AppUpdater.FindUpdate(shared, 8000) == null, "Phát hành lại bản đầu: thư mục " + relId + " được chép lại, máy cùng bản");

            // Bản phát hành có thêm 1 file → cần cập nhật; tải về thư mục tạm và kiểm tra mã từng file
            // (giả lập 1 bản phát hành mới: thư mục mới = mã của danh sách file mới, chép các file của bản cũ + 1 file)
            Dictionary<string, string> meta = SyncService.ReadSharedMeta("app_manifest");
            string extraText = "x";
            string extraHash;
            string tmpExtra = Path.Combine(_out, "selftest_extra.txt");
            File.WriteAllText(tmpExtra, extraText);
            extraHash = AppUpdater.Sha256(tmpExtra);
            string newManifest = meta["app_manifest"] + "selftest_extra.txt\t" + extraHash + "\n";
            string newId = AppUpdater.ReleaseId(newManifest);
            string newDir = Path.Combine(appDir, newId);
            foreach (string f in Directory.GetFiles(relDir, "*", SearchOption.AllDirectories))
            {
                string dst = Path.Combine(newDir, f.Substring(relDir.Length).TrimStart('\\'));
                Directory.CreateDirectory(Path.GetDirectoryName(dst));
                File.Copy(f, dst, true);
            }
            string extra = Path.Combine(newDir, "selftest_extra.txt");
            File.Copy(tmpExtra, extra, true);
            var changedMeta = new Dictionary<string, string>();
            changedMeta["app_manifest"] = newManifest;
            changedMeta["app_dir"] = newId;
            SyncService.WriteSharedMeta(changedMeta, "SELFTEST", "thêm 1 file vào bản phát hành");
            AppUpdater.Release rel = AppUpdater.FindUpdate(shared, 8000);
            Check(rel != null && rel.Changed == 1 && !string.IsNullOrEmpty(rel.Info), "Bản phát hành khác 1 file → cần cập nhật (" + (rel == null ? "-" : rel.Info) + ")");
            string stage = null;
            try
            {
                if (rel != null) stage = AppUpdater.Stage(shared, rel);
            }
            catch (Exception ex)
            {
                Note("Stage: " + ex.Message);
            }
            Check(stage != null && File.Exists(Path.Combine(stage, "selftest_extra.txt")) && File.Exists(Path.Combine(stage, exeName)) &&
                  AppUpdater.Sha256(Path.Combine(stage, exeName)) == AppUpdater.Sha256(exe),
                "Tải bản mới về thư mục tạm, đúng mã SHA-256");
            if (stage != null) Directory.Delete(stage, true);

            // File trên ổ mạng bị thay sau khi phát hành → không cập nhật
            File.WriteAllText(extra, "bị sửa");
            bool rejected = false;
            string stage2 = null;
            try
            {
                if (rel != null) stage2 = AppUpdater.Stage(shared, rel);
            }
            catch (InvalidOperationException)
            {
                rejected = true;
            }
            Check(rejected && stage2 == null, "File trên ổ mạng khác lúc phát hành → từ chối cập nhật");
            bool relAskPublished = true, relAskNew = false, relAskClose = true, relAskUnknown = true;
            if (rel != null)
            {
                relAskPublished = AppUpdater.ShouldAskKeepLocal(rel, rel.BuildTicks + 2 * TimeSpan.TicksPerMinute);
                bool pub0 = rel.LocalExePublished;
                long bt0 = rel.BuildTicks;
                rel.LocalExePublished = false;
                relAskNew = AppUpdater.ShouldAskKeepLocal(rel, rel.BuildTicks + 2 * TimeSpan.TicksPerMinute);
                relAskClose = AppUpdater.ShouldAskKeepLocal(rel, rel.BuildTicks + 30 * TimeSpan.TicksPerSecond);
                rel.BuildTicks = 0;
                relAskUnknown = AppUpdater.ShouldAskKeepLocal(rel, bt0 + 2 * TimeSpan.TicksPerMinute);
                rel.BuildTicks = bt0;
                rel.LocalExePublished = pub0;
            }
            Check(rel != null && rel.LocalExePublished && !rel.Legacy && rel.BuildTicks > 0 && !relAskPublished && relAskNew && !relAskClose && !relAskUnknown &&
                  AppUpdater.CanInstall(rel),
                "Bản exe trên máy này đã từng phát hành (lịch sử phát hành) → không hỏi \"giữ bản mới hơn\", quay về bản cũ được " +
                "(bản mới hơn chưa từng phát hành → hỏi; chênh dưới 1 phút / không rõ ngày build → không hỏi)");

            // Bản chương trình cũ phát hành sau đó (chỉ ghi danh sách file, không ghi app_dir): bỏ app_dir cũ, đọc thư mục gốc app
            var legacyMeta = new Dictionary<string, string>();
            legacyMeta["app_manifest"] = meta["app_manifest"] + "selftest_legacy.txt\t" + extraHash + "\n";
            SyncService.WriteSharedMeta(legacyMeta, "SELFTEST", "giả lập bản cũ phát hành");
            string rootExe = Path.Combine(appDir, exeName);
            bool hadRootExe = File.Exists(rootExe);
            AppUpdater.Release legacy = AppUpdater.FindUpdate(shared, 8000);
            Check(legacy != null && NetPath.Same(legacy.Dir, appDir) &&
                  legacy.BuildTicks == (hadRootExe ? File.GetLastWriteTimeUtc(rootExe).Ticks : 0) &&
                  (hadRootExe || (!AppUpdater.CanInstall(legacy) && legacy.Info.Contains("exe file missing"))),
                "app_dir không khớp danh sách file (bản cũ phát hành sau) → lấy file ở thư mục gốc app, không lấy nhầm thư mục bản khác" +
                (hadRootExe ? "" : "; thư mục gốc app thiếu file exe → không cài được, không hỏi (" + (legacy == null ? "-" : legacy.Info) + ")"));
            if (!hadRootExe)
            {
                // file exe của bản cũ ở thư mục gốc app: ngày build = ngày giờ file đó (hiện trong Info); chuyển sang bản cũ là một chiều → luôn hỏi
                var rootBuilt = new DateTime(2025, 1, 2, 3, 4, 5, DateTimeKind.Utc);
                File.WriteAllText(rootExe, "selftest: exe bản cũ");
                File.SetLastWriteTimeUtc(rootExe, rootBuilt);
                AppUpdater.Release legacy2 = AppUpdater.FindUpdate(shared, 8000);
                File.Delete(rootExe);
                bool askNewer = false, askPublished = false, askClose = false, askOlder = false;
                if (legacy2 != null)
                {
                    bool pub = legacy2.LocalExePublished;
                    legacy2.LocalExePublished = false;
                    askNewer = AppUpdater.ShouldAskKeepLocal(legacy2, rootBuilt.Ticks + 2 * TimeSpan.TicksPerMinute);
                    askClose = AppUpdater.ShouldAskKeepLocal(legacy2, rootBuilt.Ticks + 30 * TimeSpan.TicksPerSecond);
                    legacy2.LocalExePublished = true;
                    askPublished = AppUpdater.ShouldAskKeepLocal(legacy2, rootBuilt.Ticks + 2 * TimeSpan.TicksPerMinute);
                    // bản cũ build / chép lại SAU bản trên máy (sửa lỗi trên nhánh cũ, quay về bằng cách build lại bản cũ)
                    askOlder = AppUpdater.ShouldAskKeepLocal(legacy2, rootBuilt.Ticks - TimeSpan.TicksPerDay);
                    legacy2.LocalExePublished = pub;
                }
                // (thư mục gốc app thiếu file exe – ngày build 0 – thì không cài được, không hỏi: kiểm tra ở bước trên với 'legacy')
                string rootDate = rootBuilt.ToLocalTime().ToString("yyyy-MM-dd HH:mm");
                Check(legacy2 != null && legacy2.Legacy && legacy2.BuildTicks == rootBuilt.Ticks && askNewer && askPublished && askClose && askOlder &&
                      AppUpdater.CanInstall(legacy2) && legacy2.Info.StartsWith("old program") && legacy2.Info.Contains("exe file dated " + rootDate),
                    "Bản phát hành ở thư mục gốc app (bản chương trình cũ): ngày build = ngày giờ file exe ở đó, hiện trong thông tin bản (" +
                    (legacy2 == null ? "-" : legacy2.Info) + "); luôn hỏi giữ bản trên máy, bất kể ngày build " +
                    "(bản cũ mới build lại, chênh dưới 1 phút) và kể cả khi bản trên máy đã từng phát hành");
            }
            changedMeta["app_manifest"] = newManifest;
            SyncService.WriteSharedMeta(changedMeta, "SELFTEST", "trả lại");

            // Chạy thẳng từ thư mục app trên ổ mạng (gốc hoặc thư mục 1 bản bất kỳ): không bao giờ tự cập nhật đè lên đó
            Check(AppUpdater.IsWithinAppDir(appDir, shared) && AppUpdater.IsWithinAppDir(Path.Combine(appDir, "0123456789ab"), shared) &&
                  !AppUpdater.IsWithinAppDir(appDir + "_khac", shared) && !AppUpdater.IsWithinAppDir(Path.GetDirectoryName(exe), shared),
                "Nhận ra chương trình chạy từ thư mục app trên ổ mạng (kể cả bản phát hành cũ)");

            // File đánh dấu đang cập nhật: script còn chạy → chờ; script đã thoát / không chạy được → bỏ file đánh dấu ngay
            string lockBak = File.Exists(AppUpdater.LockFile) ? File.ReadAllText(AppUpdater.LockFile) : null;
            try
            {
                using (Process dead = Process.Start(new ProcessStartInfo("cmd.exe", "/c exit 0") { CreateNoWindow = true, UseShellExecute = false }))
                {
                    dead.WaitForExit();
                    File.WriteAllText(AppUpdater.LockFile, dead.Id.ToString(System.Globalization.CultureInfo.InvariantCulture));
                }
                bool deadLock = AppUpdater.UpdateInProgress();
                bool deadGone = !File.Exists(AppUpdater.LockFile);
                bool liveLock;
                using (Process live = Process.Start(new ProcessStartInfo("cmd.exe", "/c ping -n 6 127.0.0.1 >nul") { CreateNoWindow = true, UseShellExecute = false }))
                {
                    File.WriteAllText(AppUpdater.LockFile, live.Id.ToString(System.Globalization.CultureInfo.InvariantCulture));
                    liveLock = AppUpdater.UpdateInProgress();
                    try { live.Kill(); }
                    catch (Exception) { }
                }
                Check(!deadLock && deadGone && liveLock, "File đánh dấu cập nhật: script còn chạy → chờ; script đã thoát → bỏ ngay (không chặn 10 phút)");
            }
            finally
            {
                try
                {
                    if (lockBak != null) File.WriteAllText(AppUpdater.LockFile, lockBak);
                    else if (File.Exists(AppUpdater.LockFile)) File.Delete(AppUpdater.LockFile);
                }
                catch (Exception) { }
            }
            if (rel != null)
            {
                string leftover = Path.Combine(Path.GetTempPath(), "LamTester_update_" + rel.Id);
                try { if (Directory.Exists(leftover)) Directory.Delete(leftover, true); }
                catch (Exception) { }
            }
            Check(AppUpdater.QuoteArg(@"D:\Thu muc\") == "\"D:\\Thu muc\\\\\"" && AppUpdater.QuoteArg("a b") == "\"a b\"",
                "Tham số dòng lệnh khi mở lại: dấu \\ cuối được nhân đôi");
        }

        /// <summary>4 luồng (4 "máy") cùng ghi 5 lần test × 200 dòng vào database chung + 1 luồng đọc liên tục.</summary>
        private static void ConcurrencyTest(string dir, string label)
        {
            string file = SyncService.MasterFile(dir);
            var master = new SqliteDb(file, 30, true);
            long before = Count(master, "test_runs");
            var errors = new List<string>();
            var threads = new List<Thread>();
            for (int t = 0; t < 4; t++)
            {
                int tn = t;
                threads.Add(new Thread(() =>
                {
                    try
                    {
                        var db = new SqliteDb(file, 30, true);
                        for (int i = 0; i < 5; i++)
                        {
                            int run = i;
                            db.InTransaction(c =>
                            {
                                Db.ExecuteOn(c, "INSERT INTO test_runs(uid, serial, station, started_at, result, synced) VALUES(@u,@s,@st,@t,'PASS',1)",
                                    "@u", Db.NewUid(), "@s", "CONC-" + tn + "-" + run, "@st", "T" + tn, "@t", Db.Now());
                                long id = c.LastInsertRowId;
                                for (int k = 0; k < 200; k++)
                                    Db.ExecuteOn(c, "INSERT INTO step_results(run_id, step_index, attempt, at) VALUES(@r,@k,1,@t)", "@r", id, "@k", k, "@t", Db.Now());
                            });
                        }
                    }
                    catch (Exception ex)
                    {
                        lock (errors) errors.Add(ex.Message);
                    }
                }));
            }
            threads.Add(new Thread(() =>
            {
                try
                {
                    for (int i = 0; i < 20; i++)
                    {
                        RunRepo.Search(master, "CONC", DateTime.Today.AddDays(-1), DateTime.Today, "");
                        Thread.Sleep(20);
                    }
                }
                catch (Exception ex)
                {
                    lock (errors) errors.Add("đọc: " + ex.Message);
                }
            }));
            var sw = Stopwatch.StartNew();
            foreach (Thread th in threads) th.Start();
            foreach (Thread th in threads) th.Join();
            long added = Count(master, "test_runs") - before;
            Check(errors.Count == 0 && added == 20,
                "Ghi đồng thời (" + label + "): 4 máy × 5 lần test + 1 máy đọc → " + added + "/20, " + errors.Count + " lỗi, " + sw.ElapsedMilliseconds + " ms" +
                (errors.Count > 0 ? ": " + errors[0] : ""));
            master.InTransaction(c =>
            {
                Db.ExecuteOn(c, "DELETE FROM step_results WHERE run_id IN (SELECT id FROM test_runs WHERE serial LIKE 'CONC-%')");
                Db.ExecuteOn(c, "DELETE FROM test_runs WHERE serial LIKE 'CONC-%'");
            });
            Check(Convert.ToString(master.Scalar("PRAGMA integrity_check")) == "ok", "Database chung toàn vẹn sau khi ghi đồng thời (" + label + ")");
        }

        /// <summary>Số đứng đầu của số bước ("74 · case 1" → 74, "45A" → 45, "139–142" → 139); không có số → -1.</summary>
        private static int LeadingNumber(string number)
        {
            string s = number ?? "";
            int i = 0;
            while (i < s.Length && s[i] >= '0' && s[i] <= '9') i++;
            return i == 0 ? -1 : int.Parse(s.Substring(0, i));
        }

        private static void DataRowCollectionCheck()
        {
            var runs = RunRepo.HistoryForSerial("SIM-SELFTEST-001");
            Check(runs.Count == 1 && runs[0].Result == RunResults.Pass && runs[0].Simulated, "Log: 1 lần test PASS, đánh dấu giả lập");
            if (runs.Count == 0) return;
            var rows = RunRepo.StepResults(runs[0].Id);
            Check(rows.Rows.Count > 300, "Log: " + rows.Rows.Count + " dòng kết quả chi tiết");
            string report = ReportBuilder.Build(runs[0].Id);
            Check(File.Exists(report) && new FileInfo(report).Length > 10000, "Phiếu kết quả HTML: " + Path.GetFileName(report));
            File.Copy(report, Path.Combine(_out, "report_sample.html"), true);
            string csv = Path.Combine(_out, "steps_sample.csv");
            CsvExport.Save(rows, csv);
            Check(File.Exists(csv), "Xuất CSV");
        }
    }
}
