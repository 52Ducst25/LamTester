using System.Collections.Generic;
using System.ComponentModel;
using System.ComponentModel.Design;
using System.Drawing.Design;
using System.Linq;
using System.Xml.Serialization;
using LamTester.Hardware.Instruments;
using LamTester.Modules;
using LamTester.UI;

namespace LamTester.Model
{
    /// <summary>Một quy trình test = danh sách bước. Lưu dạng XML trong bảng procedures.</summary>
    public class TestProcedure
    {
        public TestProcedure()
        {
            Name = "LAM007";
            Active = true;
            Steps = new List<TestStep>();
        }

        [Category("Procedure"), DisplayName("Procedure name"), Description("Changing the name creates a new procedure when you save.")]
        public string Name { get; set; }

        [Category("Procedure"), DisplayName("Part number UUT")]
        public string PartNumber { get; set; }

        [Category("Procedure"), DisplayName("Reference document"), Description("Example: TPI 510-231016-007 rev B")]
        public string DocumentRef { get; set; }

        [Category("Procedure"), DisplayName("Description"), Editor(typeof(MultilineStringEditor), typeof(UITypeEditor))]
        public string Description { get; set; }

        /// <summary>Quy trình lưu từ bản trước không có mục này trong XML: mặc định true.</summary>
        [Category("Procedure"), DisplayName("Available for testing"),
         Description("True: operators can select this procedure. False: hidden on the test pages (a draft, or a board that is no longer tested); its test logs are kept.")]
        public bool Active { get; set; }

        [Browsable(false)]
        public List<TestStep> Steps { get; set; }

        /// <summary>Ảnh kèm theo, chỉ có trong file Export XML (PictureFiles). Trong database luôn để trống.</summary>
        [Browsable(false)]
        public List<PictureFile> Pictures { get; set; }

        public bool ShouldSerializePictures()
        {
            return Pictures != null && Pictures.Count > 0;
        }

        [XmlIgnore, Browsable(false)]
        public int Version { get; set; }

        [XmlIgnore, Browsable(false)]
        public long DbId { get; set; }

        /// <summary>Các bước và module đang có ảnh.</summary>
        public IEnumerable<IHasPicture> WithPicture()
        {
            return Steps.Cast<IHasPicture>().Concat(Steps.SelectMany(s => s.Modules).OfType<IHasPicture>()).Where(x => !string.IsNullOrWhiteSpace(x.Image));
        }

        public List<string> PictureNames()
        {
            return WithPicture().Select(x => x.Image).Distinct(System.StringComparer.OrdinalIgnoreCase).ToList();
        }

        public bool UsesUutPort()
        {
            return Steps.Any(s => s.Modules.Any(m => m.UsesUutPort));
        }

        public bool UsesPowerSupply()
        {
            return Steps.Any(s => s.Modules.Any(m => m.UsesPowerSupply));
        }

        /// <summary>Các thiết bị (DMM1, LOAD1...) mà quy trình cần, mỗi tên 1 dòng. Cùng tên mà có module nói rõ loại thì lấy loại đó.</summary>
        public List<InstrumentNeed> Instruments()
        {
            return Steps.SelectMany(s => s.Modules).Select(m => m.Needs).Where(n => n != null && n.Alias.Length > 0)
                .GroupBy(n => n.Alias.ToUpperInvariant())
                .Select(g => g.FirstOrDefault(n => n.Kind.HasValue) ?? g.First()).ToList();
        }

        public override string ToString()
        {
            return Name + " (v" + Version + ")";
        }
    }

    /// <summary>Một bước test: chữ hướng dẫn + danh sách module (kiểm tra LED, đo, bật nguồn...).</summary>
    public class TestStep : IHasPicture
    {
        public TestStep()
        {
            Modules = new List<StepModule>();
        }

        [Category("1. Step"), DisplayName("Section"), Description("Example: 9.2")]
        public string Section { get; set; }

        [Category("1. Step"), DisplayName("Section title"), Description("Example: Testing U41 to U45, U57, K12 relay")]
        public string SectionTitle { get; set; }

        [Category("1. Step"), DisplayName("Step number"), Description("Step number in the TPI, for example 48 or 39–40")]
        public string Number { get; set; }

        [Category("1. Step"), DisplayName("Step text (TPI)"), Description("Text of the step, exactly as in the TPI. Press ... for bold, colours and symbols."),
         Editor(typeof(RichTextEditor), typeof(UITypeEditor))]
        public string Text { get; set; }

        [Category("1. Step"), DisplayName("Note for the operator"), Description("Shown in the blue box below the step text. Press ... for bold, colours and symbols."),
         Editor(typeof(RichTextEditor), typeof(UITypeEditor))]
        public string Note { get; set; }

        [Category("1. Step"), DisplayName("Picture"), Description("Press ... to select a picture (position of LEDs, jumpers, probes...)."),
         Editor(typeof(ImageFileEditor), typeof(UITypeEditor))]
        public string Image { get; set; }

        [Category("2. On FAIL"), DisplayName("Stop the test on FAIL"),
         Description("True: when this step fails the operator can only repeat it or stop the test, not continue.")]
        public bool StopOnFail { get; set; }

        [Browsable(false)]
        public List<StepModule> Modules { get; set; }

        public string Title()
        {
            string t = RichText.Plain(Text).Replace("\r", " ").Replace("\n", " ");
            return (string.IsNullOrEmpty(Section) ? "" : Section + "  ") + (Number ?? "") + "  " + t;
        }
    }
}
