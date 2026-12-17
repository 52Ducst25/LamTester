using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Data;
using System.Drawing.Design;
using System.Globalization;
using System.Linq;
using System.Reflection;
using LamTester.UI;

namespace LamTester.Data
{
    /// <summary>Ký tự Termite thêm vào cuối lệnh. Giá trị "Auto" của bản 16/12/2026 đã bỏ: gặp trong database cũ thì dùng mặc định CR.</summary>
    public enum LineEnding { CR, LF, CRLF }

    /// <summary>Ô nhập ở trang bắt đầu test: Enabled = phải nhập, Disabled = ẩn, không phải nhập.</summary>
    public enum InputMode { Enabled, Disabled }

    /// <summary>Đánh dấu cài đặt riêng của từng máy (cổng COM, tên trạm...): không đồng bộ qua ổ mạng chung.
    /// Cài đặt không có dấu này là cài đặt chung: Admin sửa ở 1 máy → mọi máy nhận theo.</summary>
    [AttributeUsage(AttributeTargets.Property)]
    public sealed class StationLocalAttribute : Attribute
    {
    }

    /// <summary>Cài đặt của trạm test, lưu trong bảng settings (key/value).
    /// Thêm cài đặt mới: chỉ cần thêm 1 property có get/set và giá trị mặc định trong constructor
    /// (thêm [StationLocal] nếu đó là cài đặt riêng của từng máy).</summary>
    public class AppSettings
    {
        /// <summary>Mẫu S/N mặc định: 4–40 ký tự bất kỳ (chữ, số, dấu -, khoảng trắng...).</summary>
        public const string DefaultSerialRegex = @"^.{4,40}$";
        /// <summary>Mẫu mặc định của bản trước 17/12/2026 (không cho khoảng trắng), còn lưu trong các database đã có: Load đổi sang mẫu mới.</summary>
        private const string OldSerialRegex = @"^\S{4,40}$";

        public AppSettings()
        {
            SharedDir = "";
            AutoUpdate = true;
            StationName = Environment.MachineName;
            SerialInput = InputMode.Enabled;
            WorkOrderInput = InputMode.Enabled;
            SerialRegex = DefaultSerialRegex;
            WorkOrderRegex = @"^WO\d{4,12}$";
            Simulation = false;

            PsuPort = "AUTO";
            PsuBaud = 115200;
            PsuIdnMatch = "SP6101";
            PsuVoltage = 24;
            PsuCurrent = 5;
            OverCurrentTripA = 0;

            PsuCmdRemote = "SYST:REM";
            PsuCmdLocal = "SYST:LOC";
            PsuCmdSetVoltage = "VOLT {0}";
            PsuCmdSetCurrent = "CURR {0}";
            PsuCmdOutputOn = "OUTP ON";
            PsuCmdOutputOff = "OUTP OFF";
            PsuCmdMeasVoltage = "MEAS:VOLT?";
            PsuCmdMeasCurrent = "MEAS:CURR?";
            PsuCmdGapMs = 60;

            UutPort = "";
            UutBaud = 19200;
            TermiteLineEnding = LineEnding.CR;

            InstrumentsXml = "";
            InstrumentDriversXml = "";
        }

        // ----- 1. Trạm test -----
        [Category("1. Test station"), DisplayName("Station name"), Description("Name of this PC / station, written to the test log. (This PC only, not synchronized.)"), StationLocal]
        public string StationName { get; set; }

        [Category("1. Test station"), DisplayName("Enter S/N before test"),
         Description("Enabled: the operator must scan/enter the serial number before every test. Disabled: the S/N box is hidden and the run is logged as NO-SN. (This PC only, not synchronized.)"),
         StationLocal]
        public InputMode SerialInput { get; set; }

        [Category("1. Test station"), DisplayName("Enter WO before test"),
         Description("Enabled: the operator must enter the work order before every test; the test log is saved in logs\\<WO>. Disabled: the WO box is hidden and the log is saved in logs\\NO-WO. (This PC only, not synchronized.)"),
         StationLocal]
        public InputMode WorkOrderInput { get; set; }

        [Category("1. Test station"), DisplayName("S/N format (regex)"),
         Description("Regular expression that checks the scanned serial number. Default: ^.{4,40}$ (4-40 characters: letters, digits, dashes, spaces...).")]
        public string SerialRegex { get; set; }

        [Category("1. Test station"), DisplayName("WO format (regex)"),
         Description("Regular expression that checks the work order (upper/lower case ignored). The operator types the number only; the program adds \"WO\" in front before this check. Example: ^WO\\d{4,12}$ accepts 0029289 and WO0029289.")]
        public string WorkOrderRegex { get; set; }

        [Category("1. Test station"), DisplayName("SIMULATION mode"),
         Description("True: no OWON power supply and no UUT cable needed, for trying the program and for training. The run is marked SIMULATED in the log. (This PC only, not synchronized.)"),
         StationLocal]
        public bool Simulation { get; set; }

        // ----- 2. Nguồn OWON -----
        [Category("2. OWON SP6101 power supply"), DisplayName("Power supply COM port"),
         Description("AUTO: scan all COM ports with the *IDN? command. Or choose a fixed COMx. (This PC only, not synchronized.)"),
         TypeConverter(typeof(PsuPortConverter)), StationLocal]
        public string PsuPort { get; set; }

        [Category("2. OWON SP6101 power supply"), DisplayName("Baud rate"), Description("Baud rate of the power supply (see the Utility menu of the instrument).")]
        public int PsuBaud { get; set; }

        [Category("2. OWON SP6101 power supply"), DisplayName("Identification text (*IDN?)"),
         Description("The *IDN? reply must contain this text to be accepted as the correct power supply.")]
        public string PsuIdnMatch { get; set; }

        [Category("2. OWON SP6101 power supply"), DisplayName("Default voltage (V)"), Description("TPI section 7: +24 VDC.")]
        public double PsuVoltage { get; set; }

        [Category("2. OWON SP6101 power supply"), DisplayName("Default current limit (A)"), Description("TPI section 7: 5 A.")]
        public double PsuCurrent { get; set; }

        [Category("2. OWON SP6101 power supply"), DisplayName("Overcurrent trip (A)"),
         Description("During a test the power supply is switched OFF automatically when the measured current is above this value. 0 = not used.")]
        public double OverCurrentTripA { get; set; }

        // ----- 3. Lệnh SCPI -----
        [Category("3. Power supply SCPI commands (advanced)"), DisplayName("Remote mode command"), Description("Sent when connecting. Leave empty if not needed.")]
        public string PsuCmdRemote { get; set; }

        [Category("3. Power supply SCPI commands (advanced)"), DisplayName("Local mode command"), Description("Sent when the program closes. Leave empty if not needed.")]
        public string PsuCmdLocal { get; set; }

        [Category("3. Power supply SCPI commands (advanced)"), DisplayName("Set voltage"), Description("{0} = value, for example VOLT {0}")]
        public string PsuCmdSetVoltage { get; set; }

        [Category("3. Power supply SCPI commands (advanced)"), DisplayName("Set current limit"), Description("{0} = value, for example CURR {0}")]
        public string PsuCmdSetCurrent { get; set; }

        [Category("3. Power supply SCPI commands (advanced)"), DisplayName("Output ON")]
        public string PsuCmdOutputOn { get; set; }

        [Category("3. Power supply SCPI commands (advanced)"), DisplayName("Output OFF")]
        public string PsuCmdOutputOff { get; set; }

        [Category("3. Power supply SCPI commands (advanced)"), DisplayName("Measure voltage")]
        public string PsuCmdMeasVoltage { get; set; }

        [Category("3. Power supply SCPI commands (advanced)"), DisplayName("Measure current")]
        public string PsuCmdMeasCurrent { get; set; }

        [Category("3. Power supply SCPI commands (advanced)"), DisplayName("Delay between commands (ms)"), Description("Some power supplies need a pause between commands.")]
        public int PsuCmdGapMs { get; set; }

        // ----- 4. Cổng UUT -----
        [Category("4. UUT COM port (RS232-USB)"), DisplayName("UUT COM port"),
         Description("Port of the RS232-USB cable connected to P12 pins 48/49/50. Termite opens this port for GET_BOARD_VERSION, RQ_VERSION, GET_FAN_RPM. (This PC only, not synchronized.)"),
         TypeConverter(typeof(UutPortConverter)), StationLocal]
        public string UutPort { get; set; }

        [Category("4. UUT COM port (RS232-USB)"), DisplayName("Baud rate"), Description("TPI: 19200 N-8-1.")]
        public int UutBaud { get; set; }

        // Tên khóa khác với "UutLineEnding" của các bản trước 16/12/2026 (lưu sẵn CRLF cho phần tự gửi lệnh cũ), để giá trị cũ đó không được dùng lại
        [Category("4. UUT COM port (RS232-USB)"), DisplayName("Termite: append to command"),
         Description("What Termite adds after each command (\"Transmitted text\" in the Termite settings). " +
                     "Default: CR. Used when this program opens Termite; a Termite window that you opened yourself keeps its own setting.")]
        public LineEnding TermiteLineEnding { get; set; }

        // ----- 5. Ổ mạng chung -----
        [Category("5. Shared database on the network drive"), DisplayName("Shared folder"),
         Description("Folder on the network drive that contains LAM007_shared.db, for example \\\\SERVER\\LAM007 or Z:\\LAM007 (the \\\\SERVER\\... form is better). " +
                     "Empty = this PC works alone. When set: accounts, procedures and shared settings changed by an Admin are updated on every PC, " +
                     "and the test results of every PC are saved there. (This PC only.)"),
         Editor(typeof(FolderPathEditor), typeof(UITypeEditor)), StationLocal]
        public string SharedDir { get; set; }

        [Category("5. Shared database on the network drive"), DisplayName("Update the program automatically"),
         Description("True: when an Admin presses \"Publish program\" on one PC, this PC copies that version when the program starts (also when it is an older version). " +
                     "False: the program files are never updated automatically. (This PC only.)"),
         StationLocal]
        public bool AutoUpdate { get; set; }

        // ----- Thiết bị đo (sửa trong Settings > Instruments, không hiện trong bảng cài đặt) -----
        /// <summary>DMM, tải, nguồn... nối với máy này (InstrumentList dạng XML 1 dòng). Riêng từng máy vì mỗi máy có cổng khác nhau.</summary>
        [Browsable(false), DisplayName("Instruments (DMM, load, power supply)"), StationLocal]
        public string InstrumentsXml { get; set; }

        /// <summary>Bộ lệnh Admin đã sửa / thêm (DriverList dạng XML). Dùng chung cho mọi máy.</summary>
        [Browsable(false), DisplayName("Instrument command library")]
        public string InstrumentDriversXml { get; set; }

        // ---------- Lưu / đọc ----------

        private static PropertyInfo[] Props()
        {
            return typeof(AppSettings).GetProperties(BindingFlags.Public | BindingFlags.Instance);
        }

        public static bool IsStationLocal(PropertyInfo p)
        {
            return p.IsDefined(typeof(StationLocalAttribute), false);
        }

        /// <summary>Tên các cài đặt chung (đồng bộ qua ổ mạng).</summary>
        public static List<string> SharedKeys()
        {
            return Props().Where(p => p.CanWrite && !IsStationLocal(p)).Select(p => p.Name).ToList();
        }

        /// <summary>Tên các cài đặt riêng của từng máy (nhớ thêm ở ngoài thư mục dự án – xem StationMemory).</summary>
        public static List<string> StationLocalKeys()
        {
            return Props().Where(p => p.CanWrite && IsStationLocal(p)).Select(p => p.Name).ToList();
        }

        /// <summary>Tên hiển thị của các cài đặt riêng từng máy (để giải thích trên màn hình Cài đặt).</summary>
        public static List<string> StationLocalNames()
        {
            return Props().Where(p => p.CanWrite && IsStationLocal(p))
                .Select(p =>
                {
                    var dn = (DisplayNameAttribute)Attribute.GetCustomAttribute(p, typeof(DisplayNameAttribute));
                    return dn != null ? dn.DisplayName : p.Name;
                }).ToList();
        }

        private string TextOf(PropertyInfo p)
        {
            object v = p.GetValue(this, null);
            return v == null ? "" : TypeDescriptor.GetConverter(p.PropertyType).ConvertToInvariantString(v);
        }

        /// <summary>Các cài đặt chung có giá trị khác với bản other.</summary>
        public List<string> ChangedSharedKeys(AppSettings other)
        {
            return Props().Where(p => p.CanWrite && !IsStationLocal(p) && TextOf(p) != other.TextOf(p)).Select(p => p.Name).ToList();
        }

        /// <summary>Mọi cài đặt (chung và riêng) có giá trị khác với bản other.</summary>
        public List<string> ChangedKeys(AppSettings other)
        {
            return Props().Where(p => p.CanWrite && TextOf(p) != other.TextOf(p)).Select(p => p.Name).ToList();
        }

        /// <summary>Chép giá trị các cài đặt cho trước từ bản other sang bản này.</summary>
        public void CopyFrom(AppSettings other, IEnumerable<string> keys)
        {
            foreach (string k in keys)
            {
                PropertyInfo p = typeof(AppSettings).GetProperty(k);
                if (p != null && p.CanWrite) p.SetValue(this, p.GetValue(other, null), null);
            }
        }

        /// <summary>Giá trị dạng chữ (như lưu trong bảng settings) của các cài đặt cho trước.</summary>
        public Dictionary<string, string> ValuesText(IEnumerable<string> keys)
        {
            var d = new Dictionary<string, string>();
            foreach (string k in keys)
            {
                PropertyInfo p = typeof(AppSettings).GetProperty(k);
                if (p != null && p.CanWrite) d[k] = TextOf(p);
            }
            return d;
        }

        /// <summary>Lấy lại giá trị các cài đặt chung từ bản other (bỏ thay đổi cài đặt chung, giữ cài đặt riêng).</summary>
        public void CopySharedFrom(AppSettings other)
        {
            foreach (PropertyInfo p in Props())
            {
                if (p.CanWrite && !IsStationLocal(p)) p.SetValue(this, p.GetValue(other, null), null);
            }
        }

        public static AppSettings Load()
        {
            var s = new AppSettings();
            DataTable dt = Db.Query("SELECT key, value FROM settings");
            foreach (DataRow row in dt.Rows)
            {
                s.SetText(Convert.ToString(row["key"]), Convert.ToString(row["value"]));
            }
            if (s.SerialRegex == OldSerialRegex) s.SerialRegex = DefaultSerialRegex;
            return s;
        }

        private void SetText(string key, string text)
        {
            PropertyInfo p = typeof(AppSettings).GetProperty(key);
            if (p == null || !p.CanWrite) return;
            try
            {
                p.SetValue(this, TypeDescriptor.GetConverter(p.PropertyType).ConvertFromInvariantString(text), null);
            }
            catch (Exception)
            {
                // giữ giá trị đang có nếu dữ liệu cũ không hợp lệ
            }
        }

        /// <summary>Đặt các cài đặt cho trước từ giá trị dạng chữ (ngược với ValuesText).</summary>
        public void ApplyText(IDictionary<string, string> values, IEnumerable<string> keys)
        {
            foreach (string k in keys)
            {
                string v;
                if (values.TryGetValue(k, out v)) SetText(k, v);
            }
        }

        public void Save()
        {
            using (var c = Db.Open())
            using (var tx = c.BeginTransaction())
            {
                foreach (PropertyInfo p in Props())
                {
                    if (!p.CanWrite) continue;
                    // Giá trị không đổi thì giữ nguyên mốc rev đã nhận từ database chung; đổi thì mốc về 0 (= cũ nhất, database chung thắng)
                    string v = TextOf(p);
                    int n = Db.ExecuteOn(c, "UPDATE settings SET rev = CASE WHEN value IS @v THEN rev ELSE 0 END, value=@v WHERE key=@k", "@k", p.Name, "@v", v);
                    if (n == 0) Db.ExecuteOn(c, "INSERT INTO settings(key, value) VALUES(@k,@v)", "@k", p.Name, "@v", v);
                }
                tx.Commit();
            }
            Audit.Log("SETTINGS_SAVE", "");
            StationMemory.Remember(this);
        }

        public AppSettings Clone()
        {
            var copy = new AppSettings();
            foreach (PropertyInfo p in Props())
            {
                if (p.CanWrite) p.SetValue(copy, p.GetValue(this, null), null);
            }
            return copy;
        }

        public string FormatNumber(double v)
        {
            return v.ToString("0.###", CultureInfo.InvariantCulture);
        }
    }
}
