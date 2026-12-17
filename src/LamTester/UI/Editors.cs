using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing.Design;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using LamTester.Hardware;
using LamTester.Hardware.Instruments;
using LamTester.Modules;

namespace LamTester.UI
{
    /// <summary>Nút "..." trong bảng thuộc tính để chọn ảnh minh họa. Ảnh được chép vào thư mục images.</summary>
    public class ImageFileEditor : UITypeEditor
    {
        public override UITypeEditorEditStyle GetEditStyle(ITypeDescriptorContext context)
        {
            return UITypeEditorEditStyle.Modal;
        }

        public override object EditValue(ITypeDescriptorContext context, IServiceProvider provider, object value)
        {
            return Pick() ?? value;
        }

        /// <summary>Hộp chọn file ảnh. Trả về tên ảnh trong thư mục images, null nếu bấm Cancel hoặc file không dùng được (đã báo lỗi).</summary>
        internal static string Pick()
        {
            using (var dlg = new OpenFileDialog())
            {
                dlg.Title = "Select a picture";
                dlg.Filter = "Pictures (*.png;*.jpg;*.jpeg;*.bmp;*.gif)|*.png;*.jpg;*.jpeg;*.bmp;*.gif";
                AppPaths.EnsureDirs();
                dlg.InitialDirectory = AppPaths.ImagesDir;
                return dlg.ShowDialog() == DialogResult.OK ? StoreOrTell(dlg.FileName) : null;
            }
        }

        /// <summary>Như Store, nhưng báo lỗi / báo tên mới bằng hộp thoại. null = không dùng được.</summary>
        internal static string StoreOrTell(string path)
        {
            try
            {
                string note;
                string file = Store(path, out note);
                if (note != null) MessageBox.Show(note, UiUtil.Caption, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return file;
            }
            catch (Exception ex)
            {
                MessageBox.Show("Cannot use this picture: " + ex.Message, UiUtil.Caption, MessageBoxButtons.OK, MessageBoxIcon.Error);
                return null;
            }
        }

        /// <summary>Chép ảnh từ 1 đường dẫn bất kỳ vào thư mục images của chương trình, trả về tên file đã lưu. Sau đó không cần file gốc nữa.
        /// Không bao giờ ghi đè ảnh có sẵn: phiên bản quy trình cũ (và các máy khác) đang dùng ảnh đó theo tên. Đã có ảnh KHÁC cùng tên
        /// (ở máy này hoặc trên ổ mạng chung) → lưu với tên mới, note nói rõ. Ném lỗi nếu không phải ảnh dùng được.</summary>
        internal static string Store(string path, out string note)
        {
            note = null;
            // các máy khác chỉ nhận ảnh có đuôi trong SyncService.ImageExtensions
            if (!Data.SyncService.ImageExtensions.Contains(Path.GetExtension(path).ToLowerInvariant()))
                throw new ArgumentException("Only .png, .jpg, .jpeg, .bmp or .gif pictures can be used.");
            if (!File.Exists(path)) throw new FileNotFoundException("File not found: " + path);
            using (System.Drawing.Image test = AppPaths.LoadImage(path))
            {
                // ví dụ ảnh .webp tải từ web về rồi đổi đuôi thành .jpg
                if (test == null) throw new ArgumentException("'" + Path.GetFileName(path) + "' is not a picture that Windows can show. Open it in Paint and save it as PNG.");
            }
            AppPaths.EnsureDirs();
            string file = Path.GetFileName(path);
            string dest = Path.Combine(AppPaths.ImagesDir, file);
            // chọn ngay ảnh trong thư mục images: ở máy này chắc chắn đúng ảnh đó, nhưng trên ổ mạng chung có thể là ảnh KHÁC cùng tên
            bool inImages = string.Equals(Path.GetFullPath(path), Path.GetFullPath(dest), StringComparison.OrdinalIgnoreCase);
            bool unknown;
            bool taken = NameTaken(file, path, out unknown);
            if (!taken && inImages) return file;
            if (taken)
            {
                string stem = Path.GetFileNameWithoutExtension(file) + "_" + DateTime.Now.ToString("yyyyMMdd_HHmmss");
                string ext = Path.GetExtension(file);
                string old = file;
                file = stem + ext;
                for (int n = 2; NameUsed(file); n++)
                {
                    file = stem + "_" + n + ext;
                }
                dest = Path.Combine(AppPaths.ImagesDir, file);
                note = (unknown
                    ? "Cannot check the picture '" + old + "' on the shared drive."
                    : "There is already a different picture with the name '" + old + "'" + (inImages ? " on the shared drive." : ".")) +
                    "\nTo avoid a conflict the picture is saved as '" + file + "' (the old picture is kept for the procedure versions that use it).";
            }
            if (!File.Exists(dest)) File.Copy(path, dest, false);
            File.SetAttributes(dest, FileAttributes.Normal); // ảnh chép từ USB / ổ mạng có thể mang cờ chỉ đọc
            return file;
        }

        /// <summary>Tên ảnh đã được dùng cho 1 ảnh KHÁC (nội dung khác) ở thư mục images máy này hoặc trên ổ mạng chung.
        /// Không đọc được ảnh trên ổ mạng → coi như đã dùng (đặt tên mới cho chắc).</summary>
        internal static bool NameTaken(string file, string source)
        {
            bool unknown;
            return NameTaken(file, source, out unknown);
        }

        /// <param name="unknown">true nếu trả về true chỉ vì không kiểm tra được ổ mạng chung.</param>
        internal static bool NameTaken(string file, string source, out bool unknown)
        {
            unknown = false;
            string local = Path.Combine(AppPaths.ImagesDir, file);
            if (File.Exists(local) && !SameContent(source, local)) return true;
            if (Data.SyncService.Enabled)
            {
                string shared = Data.SyncService.SharedDir;
                string remote = Path.Combine(Data.SyncService.SharedImagesDir(shared), file);
                bool? exists = Data.NetPath.FileExists(remote, 3000);
                // File.Exists trả false cả khi lỗi mạng / thiếu quyền: chỉ tin "chưa có" khi thư mục chung trả lời được
                if (exists == false && Data.NetPath.DirectoryExists(shared, 3000) != true) exists = null;
                if (exists == null)
                {
                    unknown = true; // ổ mạng không trả lời: không biết → đặt tên mới
                    return true;
                }
                if (exists == true)
                {
                    try
                    {
                        if (!SameContent(source, remote)) return true;
                    }
                    catch (Exception)
                    {
                        unknown = true;
                        return true;
                    }
                }
            }
            return false;
        }

        /// <summary>Tên mới (có ngày giờ) đã có file nào dùng chưa – ở máy này hoặc (nếu trả lời được) trên ổ mạng chung.</summary>
        private static bool NameUsed(string file)
        {
            if (File.Exists(Path.Combine(AppPaths.ImagesDir, file))) return true;
            if (!Data.SyncService.Enabled) return false;
            return Data.NetPath.FileExists(Path.Combine(Data.SyncService.SharedImagesDir(Data.SyncService.SharedDir), file), 3000) == true;
        }

        internal static bool SameContent(string a, string b)
        {
            return Data.NetPath.SameFile(a, b);
        }
    }

    /// <summary>Nút "..." trong bảng cài đặt để chọn thư mục chung trên ổ mạng. Ổ mạng đã map (Z:) được đổi sang dạng \\SERVER\...</summary>
    public class FolderPathEditor : UITypeEditor
    {
        public override UITypeEditorEditStyle GetEditStyle(ITypeDescriptorContext context)
        {
            return UITypeEditorEditStyle.Modal;
        }

        public override object EditValue(ITypeDescriptorContext context, IServiceProvider provider, object value)
        {
            using (var dlg = new FolderBrowserDialog())
            {
                dlg.Description = "Select the shared folder on the network drive (every test PC needs read and write access).";
                dlg.ShowNewFolderButton = true;
                string cur = Data.NetPath.Clean(Convert.ToString(value));
                // ổ mạng không truy cập được / không trả lời trong 3 giây: mở hộp thoại từ đầu (không treo bảng cài đặt)
                if (cur.Length > 0 && Data.NetPath.DirectoryExists(cur, 3000) == true) dlg.SelectedPath = cur;
                if (dlg.ShowDialog() != DialogResult.OK) return value;
                return Data.NetPath.ToUnc(dlg.SelectedPath);
            }
        }
    }

    /// <summary>Danh sách thả xuống: AUTO + các cổng COM đang có.</summary>
    public class PsuPortConverter : StringConverter
    {
        public override bool GetStandardValuesSupported(ITypeDescriptorContext context)
        {
            return true;
        }

        public override bool GetStandardValuesExclusive(ITypeDescriptorContext context)
        {
            return false;
        }

        public override StandardValuesCollection GetStandardValues(ITypeDescriptorContext context)
        {
            return new StandardValuesCollection(new[] { "AUTO" }.Concat(HardwareManager.PortNames()).ToArray());
        }
    }

    /// <summary>Phần chung của các danh sách thả xuống: chọn trong danh sách hoặc tự gõ.</summary>
    public abstract class ListConverter : StringConverter
    {
        protected abstract IEnumerable<string> Values(ITypeDescriptorContext context);

        public override bool GetStandardValuesSupported(ITypeDescriptorContext context)
        {
            return true;
        }

        public override bool GetStandardValuesExclusive(ITypeDescriptorContext context)
        {
            return false;
        }

        public override StandardValuesCollection GetStandardValues(ITypeDescriptorContext context)
        {
            return new StandardValuesCollection(Values(context).Distinct(StringComparer.OrdinalIgnoreCase).ToArray());
        }
    }

    /// <summary>Danh sách thả xuống có câu nhắc khi chưa chọn gì (câu nhắc chỉ để hiện, không được lưu).</summary>
    public abstract class PromptListConverter : ListConverter
    {
        protected abstract string Prompt { get; }

        public override object ConvertTo(ITypeDescriptorContext context, CultureInfo culture, object value, Type destinationType)
        {
            if (destinationType == typeof(string) && string.IsNullOrEmpty(value as string)) return Prompt;
            return base.ConvertTo(context, culture, value, destinationType);
        }

        public override object ConvertFrom(ITypeDescriptorContext context, CultureInfo culture, object value)
        {
            var s = value as string;
            return s != null && s.Trim() == Prompt ? "" : base.ConvertFrom(context, culture, value);
        }
    }

    /// <summary>Model thiết bị cho module: thiết bị đã nối với máy này trước, rồi mọi model cùng loại trong thư viện lệnh.</summary>
    public class InstrumentModelConverter : PromptListConverter
    {
        internal const string Choose = "(select the model)";

        protected override string Prompt
        {
            get { return Choose; }
        }

        protected override IEnumerable<string> Values(ITypeDescriptorContext context)
        {
            var m = context == null ? null : context.Instance as InstrumentModule;
            InstrumentKind? kind = m == null ? null : m.Kind;
            List<string> names = InstrumentLibrary.Names(Session.Settings, kind);
            if (kind == InstrumentKind.Supply) names.Insert(0, InstrumentLibrary.MainSupply);
            return names;
        }

        public override bool GetStandardValuesExclusive(ITypeDescriptorContext context)
        {
            return true;
        }
    }

    /// <summary>Cổng của thiết bị trong module: cổng COM đang có, thiết bị VISA đã tìm thấy; gõ được địa chỉ LAN. Nguồn OWON SP6101 có thêm AUTO (tự dò).</summary>
    public class InstrumentPortConverter : PromptListConverter
    {
        protected override string Prompt
        {
            get { return "(not set: select the port)"; }
        }

        protected override IEnumerable<string> Values(ITypeDescriptorContext context)
        {
            var m = context == null ? null : context.Instance as StepModule;
            return m != null && m.UsesPowerSupply ? new[] { "AUTO" }.Concat(HardwareManager.PortNames()) : HardwareManager.PortNames().Concat(InstrumentAddressConverter.Found);
        }
    }

    /// <summary>Hiện chữ dễ đọc ([Description]) thay cho tên trong code: "Power ON" thay cho "OutputOn".</summary>
    public class EnumTextConverter : EnumConverter
    {
        public EnumTextConverter(Type type)
            : base(type)
        {
        }

        public override object ConvertTo(ITypeDescriptorContext context, CultureInfo culture, object value, Type destinationType)
        {
            var e = value as Enum;
            return destinationType == typeof(string) && e != null ? UiUtil.EnumText(e) : base.ConvertTo(context, culture, value, destinationType);
        }

        public override object ConvertFrom(ITypeDescriptorContext context, CultureInfo culture, object value)
        {
            var s = value as string;
            return (s == null ? null : Enum.GetValues(EnumType).Cast<Enum>().FirstOrDefault(x => string.Equals(UiUtil.EnumText(x), s.Trim(), StringComparison.OrdinalIgnoreCase)))
                   ?? base.ConvertFrom(context, culture, value);
        }
    }

    /// <summary>Đơn vị hợp với chức năng đo của DMM.</summary>
    public class DmmUnitConverter : ListConverter
    {
        protected override IEnumerable<string> Values(ITypeDescriptorContext context)
        {
            var m = context == null ? null : context.Instance as DmmModule;
            switch (m == null ? "" : Instrument.BaseUnit(m.Function))
            {
                case "V": return new[] { "mV", "V" };
                case "A": return new[] { "µA", "mA", "A" };
                case "Ω": return new[] { "mΩ", "Ω", "kΩ", "MΩ" };
                case "Hz": return new[] { "Hz", "kHz", "MHz" };
                case "s": return new[] { "µs", "ms", "s" };
                case "F": return new[] { "pF", "nF", "µF", "mF" };
                case "°C": return new[] { "°C" };
                default: return new[] { "V", "A", "Ω" };
            }
        }
    }

    /// <summary>Model trong thư viện lệnh, cùng loại với thiết bị đang chọn (kể cả model vừa thêm trong cửa sổ Instruments, chưa lưu).</summary>
    public class DriverNameConverter : ListConverter
    {
        internal static Func<IEnumerable<InstrumentDriver>> Source;

        protected override IEnumerable<string> Values(ITypeDescriptorContext context)
        {
            List<InstrumentDriver> all = (Source != null ? Source() : InstrumentLibrary.Drivers(Session.Settings)).ToList();
            var c = context == null ? null : context.Instance as InstrumentConfig;
            InstrumentDriver now = c == null ? null : all.FirstOrDefault(d => InstrumentLibrary.Same(d.Name, c.Driver));
            return all.Where(d => now == null || d.Kind == now.Kind).Select(d => d.Name);
        }

        public override bool GetStandardValuesExclusive(ITypeDescriptorContext context)
        {
            return true;
        }
    }

    /// <summary>Địa chỉ thiết bị: các cổng COM đang có + thiết bị VISA tìm thấy bằng nút Search VISA.</summary>
    public class InstrumentAddressConverter : ListConverter
    {
        internal static readonly List<string> Found = new List<string>();

        protected override IEnumerable<string> Values(ITypeDescriptorContext context)
        {
            return HardwareManager.PortNames().Concat(Found);
        }
    }

    /// <summary>Danh sách thả xuống: các cổng COM đang có.</summary>
    public class UutPortConverter : StringConverter
    {
        public override bool GetStandardValuesSupported(ITypeDescriptorContext context)
        {
            return true;
        }

        public override bool GetStandardValuesExclusive(ITypeDescriptorContext context)
        {
            return false;
        }

        public override StandardValuesCollection GetStandardValues(ITypeDescriptorContext context)
        {
            return new StandardValuesCollection(HardwareManager.PortNames());
        }
    }
}
