using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Reflection;
using System.Xml.Serialization;
using LamTester.Data;
using LamTester.Hardware;
using LamTester.Hardware.Instruments;

namespace LamTester.Modules
{
    /// <summary>Gắn lên class module để module tự hiện trong hộp công cụ của trình sửa quy trình.</summary>
    [AttributeUsage(AttributeTargets.Class, Inherited = false)]
    public sealed class ModuleInfoAttribute : Attribute
    {
        public ModuleInfoAttribute(string name, string description)
        {
            Name = name;
            Description = description;
            Order = 100;
            Group = "Other";
        }

        public string Name { get; private set; }
        public string Description { get; private set; }
        /// <summary>Thứ tự trong hộp công cụ.</summary>
        public int Order { get; set; }
        /// <summary>Nhóm trong hộp công cụ. Các module cùng nhóm phải có Order liền nhau.</summary>
        public string Group { get; set; }
    }

    /// <summary>Tên các nhóm trong hộp công cụ.</summary>
    public static class ModuleGroups
    {
        public const string Equipment = "Power supply, DMM, electronic load";
        public const string Operator = "Done by the operator";
        public const string Commands = "Commands and waiting";
    }

    /// <summary>
    /// Lớp gốc của mọi module (khối kéo thả vào bước).
    ///
    /// THÊM MODULE MỚI:
    ///   1. Tạo file mới trong thư mục Modules (VS: Add > Class).
    ///   2. Viết class public kế thừa StepModule, gắn [ModuleInfo("Tên", "Mô tả")].
    ///      Các property public có get/set sẽ hiện trong bảng thuộc tính và được lưu tự động.
    ///      Constructor không tham số đặt giá trị mặc định.
    ///   3. Override CreateView(): trả về 1 class kế thừa ModuleView (giao diện khi chạy test).
    ///   Không cần sửa chỗ nào khác: module tự hiện trong trình sửa và tự lưu/đọc XML.
    ///   Xem ConfirmModule.cs làm mẫu đơn giản nhất. Module dùng thiết bị đo: kế thừa InstrumentModule (xem DmmModule.cs).
    /// </summary>
    [TypeConverter(typeof(ModuleConverter))]
    public abstract class StepModule
    {
        /// <summary>Tạo giao diện khi chạy test.</summary>
        public abstract ModuleView CreateView(RunContext ctx);

        /// <summary>Dòng mô tả ngắn hiện trong danh sách module của trình sửa.</summary>
        public virtual string Summary()
        {
            return ModuleRegistry.NameOf(GetType());
        }

        /// <summary>Mục này có hiện trong bảng thuộc tính không. Mục không có tác dụng với lựa chọn hiện tại thì ẩn đi cho gọn. property = tên trong code.</summary>
        public virtual bool Shows(string property)
        {
            return true;
        }

        /// <summary>Module còn thiếu hoặc sai gì (tiếng Anh, hiện khi lưu quy trình). null = đủ.</summary>
        public virtual string Problem()
        {
            return null;
        }

        [XmlIgnore, Browsable(false)]
        public virtual bool UsesPowerSupply
        {
            get { return false; }
        }

        [XmlIgnore, Browsable(false)]
        public virtual bool UsesUutPort
        {
            get { return false; }
        }

        /// <summary>Thiết bị trong Settings > Instruments mà module dùng (DMM, tải điện tử, nguồn...). null = không dùng.</summary>
        [XmlIgnore, Browsable(false)]
        public virtual InstrumentNeed Needs
        {
            get { return null; }
        }
    }

    /// <summary>Bảng thuộc tính của module: chỉ hiện các mục mà StepModule.Shows cho phép.</summary>
    public class ModuleConverter : TypeConverter
    {
        public override bool GetPropertiesSupported(ITypeDescriptorContext context)
        {
            return true;
        }

        public override PropertyDescriptorCollection GetProperties(ITypeDescriptorContext context, object value, Attribute[] attributes)
        {
            PropertyDescriptorCollection all = TypeDescriptor.GetProperties(value, attributes, true);
            var m = value as StepModule;
            return m == null ? all : new PropertyDescriptorCollection(all.Cast<PropertyDescriptor>().Where(p => m.Shows(p.Name)).ToArray());
        }
    }

    /// <summary>Thông tin chạy test truyền cho module: thiết bị, cài đặt, chế độ giả lập.</summary>
    public class RunContext
    {
        public IPowerSupply Psu { get; set; }
        /// <summary>Gửi lệnh tới UUT bằng Termite. null = không có (giả lập, xem thử).</summary>
        public TermiteLink Uut { get; set; }
        /// <summary>DMM, tải điện tử, nguồn... khai báo trong Settings > Instruments.</summary>
        public InstrumentHub Instruments { get; set; }
        public AppSettings Settings { get; set; }
        public bool Simulated { get; set; }
        /// <summary>Đang xem thử trong trình sửa (cho phép bỏ qua đếm ngược...).</summary>
        public bool Preview { get; set; }
        /// <summary>Cảnh báo khi bắt đầu test (ví dụ chưa kiểm tra được serial ở trạm khác vì mất kết nối ổ mạng chung). null = không có.</summary>
        public string Notice { get; set; }
    }

    public sealed class ModuleType
    {
        public Type Type { get; set; }
        public string Name { get; set; }
        public string Description { get; set; }
        public int Order { get; set; }
        public string Group { get; set; }

        public StepModule Create()
        {
            return (StepModule)Activator.CreateInstance(Type);
        }

        public override string ToString()
        {
            return Name;
        }
    }

    /// <summary>Tự tìm mọi class module trong chương trình (không cần đăng ký tay).</summary>
    public static class ModuleRegistry
    {
        private static List<ModuleType> _all;

        public static IList<ModuleType> All
        {
            get
            {
                if (_all == null) _all = Discover();
                return _all;
            }
        }

        private static List<ModuleType> Discover()
        {
            var list = new List<ModuleType>();
            foreach (Type t in typeof(StepModule).Assembly.GetTypes())
            {
                if (t.IsAbstract || !typeof(StepModule).IsAssignableFrom(t)) continue;
                var info = (ModuleInfoAttribute)t.GetCustomAttributes(typeof(ModuleInfoAttribute), false).FirstOrDefault();
                var mt = new ModuleType();
                mt.Type = t;
                mt.Name = info != null ? info.Name : t.Name;
                mt.Description = info != null ? info.Description : "";
                mt.Order = info != null ? info.Order : 1000;
                mt.Group = info != null ? info.Group : "Other";
                list.Add(mt);
            }
            return list.OrderBy(m => m.Order).ThenBy(m => m.Name).ToList();
        }

        public static string NameOf(Type t)
        {
            ModuleType mt = All.FirstOrDefault(m => m.Type == t);
            return mt != null ? mt.Name : t.Name;
        }
    }
}
