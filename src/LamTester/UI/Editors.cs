using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing.Design;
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
            using (var dlg = new OpenFileDialog())
            {
                dlg.Title = "Select a picture";
                dlg.Filter = "Pictures (*.png;*.jpg;*.jpeg;*.bmp;*.gif)|*.png;*.jpg;*.jpeg;*.bmp;*.gif";
                AppPaths.EnsureDirs();
                dlg.InitialDirectory = AppPaths.ImagesDir;
                if (dlg.ShowDialog() != DialogResult.OK) return value;
                if (!Data.SyncService.ImageExtensions.Contains(Path.GetExtension(dlg.FileName).ToLowerInvariant()))
                {
                    // các máy khác chỉ nhận ảnh có đuôi trong SyncService.ImageExtensions (gõ thẳng tên file vào hộp chọn thì vẫn chọn được kiểu khác)
                    MessageBox.Show("Only .png, .jpg, .jpeg, .bmp or .gif pictures can be used (the other PCs only accept these types).", UiUtil.Caption,
                        MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return value;
                }
                try
                {
                    string file = Path.GetFileName(dlg.FileName);
                    string dest = Path.Combine(AppPaths.ImagesDir, file);
                    // chọn ngay ảnh trong thư mục images: ở máy này chắc chắn đúng ảnh đó, nhưng trên ổ mạng chung có thể là ảnh KHÁC cùng tên
                    bool inImages = string.Equals(Path.GetFullPath(dlg.FileName), Path.GetFullPath(dest), StringComparison.OrdinalIgnoreCase);
                    // Không bao giờ ghi đè ảnh có sẵn: phiên bản quy trình cũ (và các máy khác) đang dùng ảnh đó theo tên.
                    // Đã có ảnh KHÁC cùng tên (ở máy này hoặc trên ổ mạng chung) → lưu ảnh mới với tên mới.
                    bool unknown;
                    bool taken = NameTaken(file, dlg.FileName, out unknown);
                    if (!taken && inImages) return file;
                    if (taken)
                    {
                        string stem = Path.GetFileNameWithoutExtension(file) + "_" + DateTime.Now.ToString("yyyyMMdd_HHmmss");
                        string ext = Path.GetExtension(file);
                        file = stem + ext;
                        for (int n = 2; NameUsed(file); n++)
                        {
                            file = stem + "_" + n + ext;
                        }
                        dest = Path.Combine(AppPaths.ImagesDir, file);
                        string why = unknown
                            ? "Cannot check the picture '" + Path.GetFileName(dlg.FileName) + "' on the shared drive."
                            : "There is already a different picture with the name '" + Path.GetFileName(dlg.FileName) + "'" + (inImages ? " on the shared drive." : ".");
                        MessageBox.Show(why + "\nTo avoid a conflict the picture is saved as '" + file +
                                        "' (the old picture is kept for the procedure versions that use it).", UiUtil.Caption,
                            MessageBoxButtons.OK, MessageBoxIcon.Information);
                    }
                    if (!File.Exists(dest)) File.Copy(dlg.FileName, dest, false);
                    return file;
                }
                catch (Exception ex)
                {
                    MessageBox.Show("Cannot copy the picture: " + ex.Message, UiUtil.Caption, MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return value;
                }
            }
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

    /// <summary>Tên thiết bị cho module: các tên đã khai báo ở máy này (đúng loại module cần), kèm tên mặc định.</summary>
    public class InstrumentAliasConverter : ListConverter
    {
        protected override IEnumerable<string> Values(ITypeDescriptorContext context)
        {
            var m = context == null ? null : context.Instance as StepModule;
            InstrumentKind? kind = m == null || m.Needs == null ? null : m.Needs.Kind;
            List<InstrumentDriver> drivers = InstrumentLibrary.Drivers(Session.Settings);
            IEnumerable<string> mine = InstrumentLibrary.Instruments(Session.Settings)
                .Where(i => !kind.HasValue || drivers.Any(d => InstrumentLibrary.Same(d.Name, i.Driver) && d.Kind == kind.Value)).Select(i => i.Alias);
            string[] usual = kind == InstrumentKind.DMM ? new[] { "DMM1" } : kind == InstrumentKind.Load ? new[] { "LOAD1" } : kind == InstrumentKind.Supply ? new[] { "PSU1" } : new[] { "DMM1", "LOAD1", "PSU1" };
            return mine.Concat(usual);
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

    /// <summary>Loại máy trong thư viện lệnh (kể cả loại vừa thêm trong cửa sổ Instruments, chưa lưu).</summary>
    public class DriverNameConverter : ListConverter
    {
        internal static Func<IEnumerable<string>> Source;

        protected override IEnumerable<string> Values(ITypeDescriptorContext context)
        {
            return Source != null ? Source() : InstrumentLibrary.Drivers(Session.Settings).Select(d => d.Name);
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
