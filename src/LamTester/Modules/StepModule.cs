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
        }

        public string Name { get; private set; }
        public string Description { get; private set; }
        /// <summary>Thứ tự trong hộp công cụ.</summary>
        public int Order { get; set; }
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
    ///   Xem ConfirmModule.cs làm mẫu đơn giản nhất.
    /// </summary>
    public abstract class StepModule
    {
        /// <summary>Tạo giao diện khi chạy test.</summary>
        public abstract ModuleView CreateView(RunContext ctx);

        /// <summary>Dòng mô tả ngắn hiện trong danh sách module của trình sửa.</summary>
        public virtual string Summary()
        {
            return ModuleRegistry.NameOf(GetType());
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
