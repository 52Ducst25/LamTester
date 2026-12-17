using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml;
using System.Xml.Serialization;
using LamTester.Data;
using LamTester.UI;

namespace LamTester.Hardware.Instruments
{
    public enum InstrumentKind
    {
        [Description("DMM (multimeter)")] DMM,
        [Description("Electronic load")] Load,
        [Description("Power supply")] Supply,
        [Description("Other SCPI instrument")] Other
    }

    /// <summary>1 lệnh trong thư viện: Key = việc cần làm (xem InstrumentLibrary.Keys), Text = lệnh SCPI gửi cho máy.</summary>
    public class DriverCommand
    {
        [XmlAttribute("K")]
        public string Key { get; set; }

        [XmlAttribute("T")]
        public string Text { get; set; }
    }

    /// <summary>
    /// Bộ lệnh của 1 loại máy. Bộ có sẵn nằm trong InstrumentLibrary; Admin sửa / thêm được trong Settings > Instruments > Command library
    /// mà không phải sửa code.
    /// </summary>
    public class InstrumentDriver
    {
        public InstrumentDriver()
        {
            Name = "";
            Note = "";
            Baud = 9600;
            Ending = LineEnding.LF;
            GapMs = 30;
            Channels = 1;
            Commands = new List<DriverCommand>();
        }

        [XmlAttribute, Browsable(false)]
        public string Name { get; set; }

        [XmlAttribute, ReadOnly(true), DisplayName("1. Kind"), Description("What the instrument is. A copied instrument type keeps the kind of the original.")]
        public InstrumentKind Kind { get; set; }

        [XmlAttribute, DisplayName("2. Baud rate"), Description("Used for a COM port when no baud rate is set for the instrument itself (8 data bits, no parity, 1 stop bit).")]
        public int Baud { get; set; }

        [XmlAttribute, DisplayName("3. LAN port"), Description("Port number used when the LAN address has none. Example: 5025. 0 = it must be written in the address.")]
        public int TcpPort { get; set; }

        [XmlAttribute, DisplayName("4. End of command"), Description("Character added after every command.")]
        public LineEnding Ending { get; set; }

        [XmlAttribute, DisplayName("5. Echo"), Description("True: the instrument sends every character back (BK Precision 2831E / 5491B).")]
        public bool Echo { get; set; }

        [XmlAttribute, DisplayName("6. Pause after a command (ms)")]
        public int GapMs { get; set; }

        [XmlAttribute, DisplayName("7. Wait after changing the function (ms)"), Description("DMM: time until the first reading of the new function is ready.")]
        public int SwitchMs { get; set; }

        [XmlAttribute, DisplayName("8. Channels"), Description("Number of outputs of a power supply. All of them are switched OFF when a test ends.")]
        public int Channels { get; set; }

        [XmlAttribute, DisplayName("9. Remark"), Description("Where the commands come from.")]
        public string Note { get; set; }

        [XmlElement("Cmd"), Browsable(false)]
        public List<DriverCommand> Commands { get; set; }

        public string Get(string key)
        {
            DriverCommand c = Commands.FirstOrDefault(x => x.Key == key);
            return c == null ? "" : (c.Text ?? "").Trim();
        }

        public void Set(string key, string text)
        {
            text = (text ?? "").Replace("\r", " ").Replace("\n", " ").Trim();
            DriverCommand c = Commands.FirstOrDefault(x => x.Key == key);
            if (c == null) Commands.Add(new DriverCommand { Key = key, Text = text });
            else c.Text = text;
        }

        /// <summary>Các dòng lệnh của 1 việc (nhiều lệnh cách nhau bằng dấu |).</summary>
        public string[] Lines(string key)
        {
            return Get(key).Split('|').Select(x => x.Trim()).Where(x => x.Length > 0).ToArray();
        }

        public override string ToString()
        {
            return Name;
        }
    }

    /// <summary>Thiết bị nối với máy này: model nào, nối vào đâu. Module chỉ ghi tên model, mỗi máy tự biết model đó nằm ở cổng nào.</summary>
    public class InstrumentConfig
    {
        public InstrumentConfig()
        {
            Alias = "";
            Driver = "";
            Address = "";
            Match = "";
        }

        [XmlAttribute, DisplayName("1. Model"), Description("Model of the instrument. A model that is not in the list: see the tab Command library."),
         TypeConverter(typeof(DriverNameConverter))]
        public string Driver { get; set; }

        [XmlAttribute, DisplayName("2. Connected to"),
         Description("COM5 = COM port (RS232, or USB shown as a COM port).  192.168.1.50 or 192.168.1.50:5025 = LAN.  USB0::...::INSTR, GPIB0::16::INSTR = NI-VISA."),
         TypeConverter(typeof(InstrumentAddressConverter))]
        public string Address { get; set; }

        [XmlAttribute, DisplayName("3. Baud rate"), Description("COM port only. 0 = the default of the model. Must be the same as in the menu of the instrument.")]
        public int Baud { get; set; }

        [XmlAttribute, DisplayName("4. *IDN? must contain"),
         Description("Optional, for example the serial number. Prevents a test with the wrong instrument when two COM ports are swapped. Empty = not checked.")]
        public string Match { get; set; }

        [XmlAttribute, DisplayName("5. Own name"),
         Description("Only needed when two instruments of the same model are connected, for example 'DMM left' and 'DMM right'. Empty = the model is the name. The modules show this name in their Model list.")]
        public string Alias { get; set; }

        /// <summary>Tên dùng trong module: tên riêng nếu có, không thì là model.</summary>
        [XmlIgnore, Browsable(false)]
        public string Name
        {
            get { return string.IsNullOrWhiteSpace(Alias) ? Driver : Alias.Trim(); }
        }

        public bool SameAs(InstrumentConfig o)
        {
            return o != null && Alias == o.Alias && Driver == o.Driver && Address == o.Address && Baud == o.Baud && Match == o.Match;
        }

        public override string ToString()
        {
            return Name;
        }
    }

    [XmlRoot("Drivers")]
    public class DriverList
    {
        [XmlElement("Driver")]
        public List<InstrumentDriver> Items = new List<InstrumentDriver>();
    }

    [XmlRoot("Instruments")]
    public class InstrumentList
    {
        [XmlElement("Item")]
        public List<InstrumentConfig> Items = new List<InstrumentConfig>();
    }

    /// <summary>Tên và giải thích của 1 việc trong bộ lệnh (cột bên trái của bảng Command library).</summary>
    public sealed class CommandKey
    {
        public CommandKey(string key, string text, params InstrumentKind[] kinds)
        {
            Key = key;
            Text = text;
            Kinds = kinds;
        }

        public string Key { get; private set; }
        public string Text { get; private set; }
        /// <summary>Trống = mọi loại máy.</summary>
        public InstrumentKind[] Kinds { get; private set; }

        public bool For(InstrumentKind k)
        {
            return Kinds.Length == 0 || Kinds.Contains(k);
        }
    }

    /// <summary>
    /// Thư viện lệnh. Bộ lệnh có sẵn viết ở đây; bộ Admin sửa / thêm lưu trong cài đặt chung (AppSettings.InstrumentDriversXml)
    /// nên mọi máy nhận theo. Trùng tên thì bộ của Admin được dùng thay bộ có sẵn.
    ///
    /// Trong lệnh: {0} = giá trị, {ch} = số kênh (từ 1), {ch0} = số kênh tính từ 0, {fn} = chức năng đang đo (VOLT:DC...), | = lệnh kế tiếp.
    /// </summary>
    public static class InstrumentLibrary
    {
        /// <summary>Nguồn chính của trạm, khai báo ở Settings nhóm 2 (chương trình tự dò cổng). Không nằm trong danh sách Instruments.</summary>
        public const string MainSupply = "OWON SP6101";

        public static readonly CommandKey[] Keys =
        {
            new CommandKey("Idn", "Identification"),
            new CommandKey("Remote", "Remote control on (COM / LAN)"),
            new CommandKey("Local", "Back to front panel control"),
            new CommandKey("Error", "Read the error queue"),
            new CommandKey("Dcv", "Select DC voltage, auto range", InstrumentKind.DMM),
            new CommandKey("Acv", "Select AC voltage, auto range", InstrumentKind.DMM),
            new CommandKey("Dci", "Select DC current, auto range", InstrumentKind.DMM),
            new CommandKey("Aci", "Select AC current, auto range", InstrumentKind.DMM),
            new CommandKey("Res", "Select resistance 2-wire, auto range", InstrumentKind.DMM),
            new CommandKey("Fres", "Select resistance 4-wire, auto range", InstrumentKind.DMM),
            new CommandKey("Cont", "Select continuity", InstrumentKind.DMM),
            new CommandKey("Diod", "Select diode test", InstrumentKind.DMM),
            new CommandKey("Freq", "Select frequency", InstrumentKind.DMM),
            new CommandKey("Per", "Select period", InstrumentKind.DMM),
            new CommandKey("Cap", "Select capacitance", InstrumentKind.DMM),
            new CommandKey("Temp", "Select temperature", InstrumentKind.DMM),
            new CommandKey("Range", "Fixed range ({fn} = function, {0} = range)", InstrumentKind.DMM),
            new CommandKey("Read", "Read the value", InstrumentKind.DMM),
            new CommandKey("SetCC", "Constant current, {0} = A", InstrumentKind.Load),
            new CommandKey("SetCV", "Constant voltage, {0} = V", InstrumentKind.Load),
            new CommandKey("SetCR", "Constant resistance, {0} = Ω", InstrumentKind.Load),
            new CommandKey("SetCP", "Constant power, {0} = W", InstrumentKind.Load),
            new CommandKey("InputOn", "Load input ON", InstrumentKind.Load),
            new CommandKey("InputOff", "Load input OFF", InstrumentKind.Load),
            new CommandKey("Select", "Select channel {ch}", InstrumentKind.Supply),
            new CommandKey("SetV", "Set voltage, {0} = V", InstrumentKind.Supply),
            new CommandKey("SetI", "Set current limit, {0} = A", InstrumentKind.Supply),
            new CommandKey("OutOn", "Output ON", InstrumentKind.Supply),
            new CommandKey("OutOff", "Output OFF", InstrumentKind.Supply),
            new CommandKey("MeasV", "Measure voltage", InstrumentKind.Load, InstrumentKind.Supply),
            new CommandKey("MeasI", "Measure current", InstrumentKind.Load, InstrumentKind.Supply)
        };

        private const string Checked = "Commands taken from the manual of the maker. Not tried on a real instrument yet. ";
        private const string NotChecked = "NOT CHECKED: the manual was not available. Try every command before use. ";

        private static InstrumentDriver New(string name, InstrumentKind kind, int baud, int tcpPort, string note, params string[] commands)
        {
            var d = new InstrumentDriver { Name = name, Kind = kind, Baud = baud, TcpPort = tcpPort, Note = note.Trim() };
            d.Set("Idn", "*IDN?");
            for (int i = 0; i + 1 < commands.Length; i += 2) d.Set(commands[i], commands[i + 1]);
            return d;
        }

        private static readonly string[] SimpleLoad =
        {
            "Remote", "SYST:REM", "Local", "SYST:LOC", "Error", "SYST:ERR?",
            "SetCC", "FUNC CURR | CURR {0}", "SetCV", "FUNC VOLT | VOLT {0}", "SetCR", "FUNC RES | RES {0}", "SetCP", "FUNC POW | POW {0}",
            "InputOn", "INP 1", "InputOff", "INP 0", "MeasV", "MEAS:VOLT?", "MeasI", "MEAS:CURR?"
        };

        private static readonly string[] SimpleSupply =
        {
            "Remote", "SYST:REM", "Local", "SYST:LOC", "Error", "SYST:ERR?",
            "SetV", "VOLT {0}", "SetI", "CURR {0}", "OutOn", "OUTP 1", "OutOff", "OUTP 0", "MeasV", "MEAS:VOLT?", "MeasI", "MEAS:CURR?"
        };

        /// <summary>Bộ lệnh có sẵn (tạo mới mỗi lần gọi: người gọi sửa thoải mái).</summary>
        public static List<InstrumentDriver> BuiltIn()
        {
            var list = new List<InstrumentDriver>();

            // ----- DMM -----
            InstrumentDriver d = New("HP / Agilent / Keysight 34401A", InstrumentKind.DMM, 9600, 5025,
                Checked + "Many other DMMs accept the same commands; add Capacitance / Temperature if the DMM has them.",
                "Remote", "SYST:REM", "Local", "SYST:LOC", "Error", "SYST:ERR?",
                "Dcv", "CONF:VOLT:DC", "Acv", "CONF:VOLT:AC", "Dci", "CONF:CURR:DC", "Aci", "CONF:CURR:AC", "Res", "CONF:RES", "Fres", "CONF:FRES",
                "Cont", "CONF:CONT", "Diod", "CONF:DIOD", "Freq", "CONF:FREQ", "Per", "CONF:PER", "Range", "SENS:{fn}:RANG {0}", "Read", "READ?");
            list.Add(d);

            d = New("Keithley 2000", InstrumentKind.DMM, 9600, 0, Checked + "GPIB address is 16 from the factory.",
                "Error", "SYST:ERR?",
                "Dcv", "CONF:VOLT:DC", "Acv", "CONF:VOLT:AC", "Dci", "CONF:CURR:DC", "Aci", "CONF:CURR:AC", "Res", "CONF:RES", "Fres", "CONF:FRES",
                "Cont", "CONF:CONT", "Diod", "CONF:DIOD", "Freq", "CONF:FREQ", "Per", "CONF:PER", "Temp", "CONF:TEMP", "Range", "SENS:{fn}:RANG {0}", "Read", "READ?");
            list.Add(d);

            d = New("Keithley DMM6500", InstrumentKind.DMM, 9600, 5025,
                "Commands taken from an open-source driver and the user manual. Not tried on a real instrument yet. The DMM must be set to the SCPI command set.",
                "Error", "SYST:ERR?",
                "Dcv", "SENS:FUNC \"VOLT:DC\" | SENS:VOLT:DC:RANG:AUTO 1", "Acv", "SENS:FUNC \"VOLT:AC\" | SENS:VOLT:AC:RANG:AUTO 1",
                "Dci", "SENS:FUNC \"CURR:DC\" | SENS:CURR:DC:RANG:AUTO 1", "Aci", "SENS:FUNC \"CURR:AC\" | SENS:CURR:AC:RANG:AUTO 1",
                "Res", "SENS:FUNC \"RES\" | SENS:RES:RANG:AUTO 1", "Fres", "SENS:FUNC \"FRES\" | SENS:FRES:RANG:AUTO 1",
                "Cont", "SENS:FUNC \"CONT\"", "Diod", "SENS:FUNC \"DIOD\"", "Freq", "SENS:FUNC \"FREQ:VOLT\"", "Per", "SENS:FUNC \"PER:VOLT\"",
                "Cap", "SENS:FUNC \"CAP\" | SENS:CAP:RANG:AUTO 1", "Temp", "SENS:FUNC \"TEMP\"", "Range", "SENS:{fn}:RANG {0}", "Read", "READ?");
            list.Add(d);

            d = New("OWON XDM1041 / 1241 / 2041", InstrumentKind.DMM, 115200, 0,
                "Commands taken from a list tried by users on an XDM1041. No 4-wire command known. The DMM has no error query: a command it does not know is ignored without a message.",
                "Remote", "SYST:REM", "Local", "SYST:LOC",
                "Dcv", "CONF:VOLT:DC AUTO", "Acv", "CONF:VOLT:AC AUTO", "Dci", "CONF:CURR:DC AUTO", "Aci", "CONF:CURR:AC AUTO", "Res", "CONF:RES AUTO",
                "Cont", "CONF:CONT", "Diod", "CONF:DIOD", "Freq", "CONF:FREQ", "Per", "CONF:PER", "Cap", "CONF:CAP AUTO", "Temp", "CONF:TEMP:RTD KITS90",
                "Range", "CONF:{fn} {0}", "Read", "MEAS1?");
            d.SwitchMs = 1500; // máy đo liên tục, MEAS1? trả về số đo gần nhất: phải chờ số đo của chức năng mới
            list.Add(d);

            d = New("BK Precision 2831E / 5491B", InstrumentKind.DMM, 9600, 0, Checked + "The meter repeats every character (Echo = True).",
                "Error", ":SYST:ERR?",
                "Dcv", ":FUNC VOLT:DC | :VOLT:DC:RANG:AUTO ON", "Acv", ":FUNC VOLT:AC | :VOLT:AC:RANG:AUTO ON",
                "Dci", ":FUNC CURR:DC | :CURR:DC:RANG:AUTO ON", "Aci", ":FUNC CURR:AC | :CURR:AC:RANG:AUTO ON", "Res", ":FUNC RES | :RES:RANG:AUTO ON",
                "Cont", ":FUNC CONT", "Diod", ":FUNC DIOD", "Freq", ":FUNC FREQ", "Per", ":FUNC PER", "Range", ":{fn}:RANG {0}", "Read", ":FETC?");
            d.Echo = true;
            d.SwitchMs = 1500;
            list.Add(d);

            // ----- Tải điện tử -----
            list.Add(New("Keithley 2380", InstrumentKind.Load, 9600, 0, Checked, SimpleLoad));
            list.Add(New("BK Precision 8600", InstrumentKind.Load, 4800, 0,
                NotChecked + "Uses the same commands as the Keithley 2380. The older BK 8500 series (not 8500B) does not use SCPI and cannot be used.", SimpleLoad));
            d = New("OWON OEL15 / OEL30", InstrumentKind.Load, 115200, 0,
                "Commands taken from an open-source driver tried on an OEL1530.", SimpleLoad);
            d.Set("Error", "");
            d.GapMs = 50;
            list.Add(d);
            list.Add(New("Siglent SDL1000X", InstrumentKind.Load, 9600, 5025, Checked,
                "SetCC", ":SOUR:FUNC CURR | :SOUR:CURR:LEV:IMM {0}", "SetCV", ":SOUR:FUNC VOLT | :SOUR:VOLT:LEV:IMM {0}",
                "SetCR", ":SOUR:FUNC RES | :SOUR:RES:LEV:IMM {0}", "SetCP", ":SOUR:FUNC POW | :SOUR:POW:LEV:IMM {0}",
                "InputOn", ":SOUR:INP:STAT ON", "InputOff", ":SOUR:INP:STAT OFF", "MeasV", "MEAS:VOLT:DC?", "MeasI", "MEAS:CURR:DC?"));

            // ----- Nguồn -----
            d = New("Keithley 2260B", InstrumentKind.Supply, 9600, 2268, Checked, SimpleSupply);
            d.Set("Remote", "");
            d.Set("Local", "");
            d.Set("OutOn", "OUTP ON");
            d.Set("OutOff", "OUTP OFF");
            list.Add(d);
            d = New("Keithley 2230G (3 channels)", InstrumentKind.Supply, 9600, 0,
                "Commands taken from an open-source driver. NOT CHECKED: Output ON / OFF. Output OFF switches all channels off.", SimpleSupply);
            d.Set("Select", "INST:SEL CH{ch}");
            d.Set("OutOn", "SOUR:OUTP:ENAB 1 | OUTP 1");
            d.Channels = 3;
            list.Add(d);
            list.Add(New("BK Precision 9120 series", InstrumentKind.Supply, 9600, 0, Checked, SimpleSupply));
            d = New("BK Precision 9130 (3 channels)", InstrumentKind.Supply, 9600, 0, Checked, SimpleSupply);
            d.Set("Select", "INST:NSEL {ch}");
            d.Channels = 3;
            list.Add(d);
            d = New("BK Precision MPS (4 channels)", InstrumentKind.Supply, 9600, 5025, Checked + "Set Channels to the number of installed modules.", SimpleSupply);
            d.Set("Select", "INST {ch0}");
            d.Channels = 4;
            list.Add(d);
            list.Add(New("BK Precision 9115 / 9200", InstrumentKind.Supply, 4800, 0, NotChecked + "Uses the same commands as the BK 9120 series.", SimpleSupply));
            d = New("OWON SP series (not the SP6101)", InstrumentKind.Supply, 115200, 0,
                "Same commands as the OWON SP6101 settings of this program. Not tried on a real instrument yet.", SimpleSupply);
            d.Set("Error", "");
            d.Set("OutOn", "OUTP ON");
            d.Set("OutOff", "OUTP OFF");
            d.GapMs = 60;
            list.Add(d);

            // ----- Khác -----
            list.Add(New("Other SCPI instrument", InstrumentKind.Other, 9600, 5025, "For the module SCPI command only: no measuring commands."));
            return list;
        }

        /// <summary>Bộ lệnh dùng khi chạy giả lập mà máy này chưa khai báo thiết bị.</summary>
        public static InstrumentDriver DefaultFor(InstrumentKind kind)
        {
            return BuiltIn().First(d => d.Kind == kind);
        }

        /// <summary>Bộ có sẵn + bộ Admin sửa / thêm (trùng tên: lấy bộ của Admin).</summary>
        public static List<InstrumentDriver> Drivers(AppSettings s)
        {
            List<InstrumentDriver> mine = Custom(s);
            List<InstrumentDriver> all = BuiltIn().Select(b => mine.FirstOrDefault(m => Same(m.Name, b.Name)) ?? b).ToList();
            all.AddRange(mine.Where(m => !all.Contains(m)));
            return all;
        }

        public static List<InstrumentDriver> Custom(AppSettings s)
        {
            List<InstrumentDriver> l = Read<DriverList>(s == null ? "" : s.InstrumentDriversXml).Items.Where(d => !string.IsNullOrEmpty(d.Name)).ToList();
            foreach (InstrumentDriver d in l) d.Name = ModelName(d.Name);
            return l;
        }

        public static List<InstrumentConfig> Instruments(AppSettings s)
        {
            List<InstrumentConfig> l = Read<InstrumentList>(s == null ? "" : s.InstrumentsXml).Items;
            foreach (InstrumentConfig c in l) c.Driver = ModelName(c.Driver);
            return l;
        }

        /// <summary>Bản 16/12/2026 lưu tên có loại máy ở trước ("DMM: Keithley 2000"): đổi sang tên model đang dùng.</summary>
        internal static string ModelName(string stored)
        {
            string n = (stored ?? "").Trim();
            foreach (string kind in new[] { "DMM: ", "Load: ", "Supply: " })
            {
                if (n.StartsWith(kind, StringComparison.Ordinal)) n = n.Substring(kind.Length);
            }
            if (n == "34401A compatible") return "HP / Agilent / Keysight 34401A";
            return n == "OWON SP series" ? "OWON SP series (not the SP6101)" : n;
        }

        /// <summary>Thiết bị của máy này ứng với tên ghi trong module: đúng tên trước, rồi tới đúng model. null = máy này chưa khai báo.</summary>
        public static InstrumentConfig Find(IEnumerable<InstrumentConfig> configs, string name)
        {
            List<InstrumentConfig> l = configs.ToList();
            return l.FirstOrDefault(c => Same(c.Name, name)) ?? l.FirstOrDefault(c => Same(c.Driver, name));
        }

        /// <summary>
        /// Như trên, nhưng không nhận bừa khi máy này có tên riêng: module ghi "Keithley 2000" chỉ được dùng máy "DMM left" (cùng model)
        /// khi đó là máy duy nhất của model này và quy trình không gọi riêng "DMM left". Nếu không, 2 đồng hồ bị đọc thành 1. null = chưa khai báo.
        /// </summary>
        public static InstrumentConfig Find(IEnumerable<InstrumentConfig> configs, string name, IEnumerable<InstrumentNeed> needs)
        {
            List<InstrumentConfig> l = configs.ToList();
            InstrumentConfig exact = l.FirstOrDefault(c => Same(c.Name, name));
            if (exact != null) return exact;
            List<InstrumentConfig> model = l.Where(c => Same(c.Driver, name)).ToList();
            return model.Count == 1 && !needs.Any(n => Same(n.Alias, model[0].Name)) ? model[0] : null;
        }

        /// <summary>Danh sách để chọn trong module: thiết bị đã nối với máy này trước, rồi mọi model khác trong thư viện. kind = null: mọi loại.</summary>
        public static List<string> Names(AppSettings s, InstrumentKind? kind)
        {
            List<InstrumentDriver> drivers = Drivers(s).Where(d => !kind.HasValue || d.Kind == kind.Value).OrderBy(d => d.Name, StringComparer.OrdinalIgnoreCase).ToList();
            IEnumerable<string> here = Instruments(s).Where(c => drivers.Any(d => Same(d.Name, c.Driver))).Select(c => c.Name);
            return here.Concat(drivers.Select(d => d.Name)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }

        /// <summary>Bộ lệnh ứng với tên ghi trong module (tên model, hoặc tên riêng đã khai báo ở máy này). null = không biết.</summary>
        public static InstrumentDriver DriverOf(AppSettings s, string name)
        {
            List<InstrumentDriver> drivers = Drivers(s);
            InstrumentConfig c = Find(Instruments(s), name);
            return (c == null ? null : drivers.FirstOrDefault(d => Same(d.Name, c.Driver))) ?? drivers.FirstOrDefault(d => Same(d.Name, name));
        }

        /// <summary>Thiết bị này đang nối vào đâu trên máy này. "" = chưa chọn.</summary>
        public static string PortOf(AppSettings s, string name)
        {
            if (Same(name, MainSupply)) return HardwareManager.IsAuto(s.PsuPort) ? "AUTO" : s.PsuPort.Trim();
            InstrumentConfig c = Find(Instruments(s), name);
            return c == null ? "" : c.Address;
        }

        /// <summary>Ghi vào cài đặt s: thiết bị này nối vào port (trống = bỏ khỏi máy này). Trả về câu báo lỗi, null = được.</summary>
        public static string SetPort(AppSettings s, string name, string port)
        {
            port = (port ?? "").Trim();
            string use = (s.UutPort ?? "").Trim();
            if (use.Length > 0 && Same(port, use)) return port + " is the port of the UUT. Select another port.";
            List<InstrumentConfig> all = Instruments(s);
            if (Same(name, MainSupply))
            {
                if (!HardwareManager.IsAuto(port) && !InstrumentLink.IsCom(port)) return "Select AUTO or a COM port, for example COM5.";
                InstrumentConfig other = port.Length == 0 ? null : all.FirstOrDefault(x => Same(x.Address, port));
                if (other != null) return UsedFor(port, other);
                s.PsuPort = HardwareManager.IsAuto(port) ? "AUTO" : port.ToUpperInvariant();
                return null;
            }
            // chỉ lấy đúng tên: "Keithley 2000" không được sửa cổng của "DMM left" (cùng model, máy khác)
            InstrumentConfig c = all.FirstOrDefault(x => Same(x.Name, name));
            if (port.Length == 0)
            {
                InstrumentConfig owner = c ?? Find(all, name);
                if (c == null && owner != null) return "This port belongs to '" + owner.Name + "'. Select that name as the model to change it.";
                if (c != null && string.IsNullOrWhiteSpace(c.Alias)) all.Remove(c);
                else if (c != null) c.Address = ""; // có tên riêng: giữ tên, baud rate và số serial để chọn lại cổng khác
            }
            else
            {
                string error = InstrumentLink.CheckAddress(port);
                if (error != null) return error;
                InstrumentConfig twin = all.FirstOrDefault(x => x != c && Same(x.Address, port));
                if (twin != null) return UsedFor(port, twin);
                IPowerSupply psu = Session.Hardware == null ? null : Session.Hardware.Psu;
                string supply = !HardwareManager.IsAuto(s.PsuPort) ? s.PsuPort : psu != null && !psu.IsSimulated ? psu.PortName : "";
                if (Same(supply, port)) return port + " is already used for " + MainSupply + ".";
                if (c == null)
                {
                    InstrumentDriver d = Drivers(s).FirstOrDefault(x => Same(x.Name, name));
                    if (d == null) return "'" + name.Trim() + "' is an own name that is not set up on this PC. Add it in Settings > Instruments (Own name), or with Set up... on the equipment page.";
                    all.Add(c = new InstrumentConfig { Driver = d.Name });
                }
                c.Address = InstrumentLink.IsCom(port) ? port.ToUpperInvariant() : port;
            }
            s.InstrumentsXml = ToXml(all);
            return null;
        }

        private static string UsedFor(string port, InstrumentConfig c)
        {
            return port + " is already used for " + c.Name + ". If that instrument is no longer connected there: select it as the model and clear its port, or delete it in Settings > Instruments.";
        }

        public static string ToXml(IEnumerable<InstrumentDriver> custom)
        {
            var l = new DriverList { Items = custom.ToList() };
            return l.Items.Count == 0 ? "" : Write(l);
        }

        public static string ToXml(IEnumerable<InstrumentConfig> instruments)
        {
            var l = new InstrumentList { Items = instruments.ToList() };
            return l.Items.Count == 0 ? "" : Write(l);
        }

        public static bool Same(string a, string b)
        {
            return string.Equals((a ?? "").Trim(), (b ?? "").Trim(), StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>Các cổng COM đã giao cho thiết bị đo: không dò nguồn OWON trên các cổng này.</summary>
        public static List<string> ComPorts(AppSettings s)
        {
            return Instruments(s).Where(i => InstrumentLink.IsCom(i.Address)).Select(i => i.Address.Trim()).ToList();
        }

        private static T Read<T>(string xml) where T : new()
        {
            if (string.IsNullOrWhiteSpace(xml)) return new T();
            try
            {
                using (var r = new StringReader(xml)) return (T)new XmlSerializer(typeof(T)).Deserialize(r);
            }
            catch (InvalidOperationException)
            {
                return new T(); // dữ liệu hỏng: coi như chưa khai báo, trang kiểm tra thiết bị sẽ báo thiếu
            }
        }

        /// <summary>XML nằm trên 1 dòng (file nhớ cài đặt của máy chỉ giữ được giá trị 1 dòng).</summary>
        private static string Write(object o)
        {
            var sb = new StringBuilder();
            var ns = new XmlSerializerNamespaces();
            ns.Add("", "");
            using (var w = XmlWriter.Create(sb, new XmlWriterSettings { OmitXmlDeclaration = true, Indent = false }))
            {
                new XmlSerializer(o.GetType()).Serialize(w, o, ns);
            }
            return sb.ToString();
        }
    }
}
