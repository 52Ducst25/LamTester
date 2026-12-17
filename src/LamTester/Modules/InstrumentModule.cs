using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Windows.Forms;
using System.Xml.Serialization;
using LamTester.Data;
using LamTester.Hardware.Instruments;
using LamTester.UI;

namespace LamTester.Modules
{
    /// <summary>
    /// Phần chung của các module dùng thiết bị (nguồn, DMM, tải điện tử, lệnh SCPI): chọn đúng model đang có ở xưởng và chọn cổng ngay trong module.
    /// Model nằm trong quy trình (mọi máy giống nhau); cổng là cài đặt riêng của máy này.
    /// </summary>
    public abstract class InstrumentModule : StepModule
    {
        protected InstrumentModule()
        {
            Instrument = "";
        }

        /// <summary>Loại thiết bị của module. null = loại nào cũng được.</summary>
        [XmlIgnore, Browsable(false)]
        public abstract InstrumentKind? Kind { get; }

        /// <summary>Tên model, hoặc tên riêng đã đặt trong Settings > Instruments (khi có 2 máy cùng model).</summary>
        [Category("1. Instrument"), DisplayName("Model"), RefreshProperties(RefreshProperties.All), TypeConverter(typeof(InstrumentModelConverter)),
         Description("Select the instrument that you really use. Instruments that are already connected to this PC are at the top. A model that is not in the list: Settings > Instruments > Command library.")]
        public string Instrument { get; set; }

        [XmlIgnore, Category("1. Instrument"), DisplayName("Connected to (this PC)"), RefreshProperties(RefreshProperties.All), TypeConverter(typeof(InstrumentPortConverter)),
         Description("Select the COM port, or type a LAN address (192.168.1.50) or a VISA address. It is saved at once for THIS PC only; on every other test PC select the port once. Then press Test connection.")]
        public string Connection
        {
            get { return Instrument.Length == 0 ? "" : InstrumentLibrary.PortOf(Session.Settings, Instrument); }
            set
            {
                string error = Connect(Instrument, value);
                if (error != null) UiUtil.Error(Form.ActiveForm, error);
            }
        }

        /// <summary>Lưu cổng của 1 thiết bị cho máy này. Trả về câu báo lỗi, null = đã lưu.</summary>
        internal static string Connect(string instrument, string port)
        {
            if (string.IsNullOrWhiteSpace(instrument)) return "Select the model first.";
            AppSettings s = AppSettings.Load();
            string error = InstrumentLibrary.SetPort(s, instrument, port);
            if (error != null) return error;
            s.Save();
            Session.Settings = AppSettings.Load();
            return null;
        }

        [XmlIgnore, Browsable(false)]
        public override InstrumentNeed Needs
        {
            get { return new InstrumentNeed(Instrument, Kind); }
        }

        public override string Problem()
        {
            return string.IsNullOrWhiteSpace(Instrument) ? "select the model of the instrument." : null;
        }

        /// <summary>Tên hiện trên màn hình và ghi vào log.</summary>
        protected string NameShown
        {
            get { return string.IsNullOrWhiteSpace(Instrument) ? InstrumentModelConverter.Choose : Instrument.Trim(); }
        }

        /// <summary>Module mới kéo vào bước: lấy sẵn model đang dùng ở các module cùng loại của quy trình, không có thì lấy thiết bị đã nối với máy này.</summary>
        internal virtual void SetDefaults(AppSettings s, IEnumerable<StepModule> others)
        {
            InstrumentModule used = others.OfType<InstrumentModule>().LastOrDefault(m => m != this && m.Kind == Kind && m.Instrument.Length > 0);
            if (used != null)
            {
                Instrument = used.Instrument;
                return;
            }
            if (Instrument.Length > 0) return;
            List<InstrumentDriver> drivers = InstrumentLibrary.Drivers(s);
            InstrumentConfig here = InstrumentLibrary.Instruments(s).FirstOrDefault(c => !Kind.HasValue || drivers.Any(d => d.Kind == Kind.Value && InstrumentLibrary.Same(d.Name, c.Driver)));
            if (here != null) Instrument = here.Name;
        }
    }
}
