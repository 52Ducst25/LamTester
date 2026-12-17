using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml;
using System.Xml.Serialization;
using LamTester.Modules;

namespace LamTester.Model
{
    /// <summary>Chuyển quy trình sang XML và ngược lại. Các loại module được tự tìm qua ModuleRegistry.</summary>
    public static class ProcedureSerializer
    {
        private static readonly Dictionary<Type, XmlSerializer> Cache = new Dictionary<Type, XmlSerializer>();

        private static XmlSerializer For(Type t)
        {
            lock (Cache)
            {
                XmlSerializer s;
                if (!Cache.TryGetValue(t, out s))
                {
                    Type[] extra = ModuleRegistry.All.Select(m => m.Type).ToArray();
                    s = new XmlSerializer(t, extra);
                    Cache[t] = s;
                }
                return s;
            }
        }

        public static string ToXml(TestProcedure p)
        {
            return Serialize(typeof(TestProcedure), p);
        }

        /// <summary>Cảnh báo có trong quy trình LAM007 mặc định tới 17/12/2026, đã bỏ. Database đang dùng còn lưu nó: bỏ lúc đọc.</summary>
        internal const string OldWarning = "BEFORE THE FPGA TEST (U32 has been blown in section 9.4 before): no jumper on J13, J14, J16; no flying wire clipped; no probe touching the board.";

        public static TestProcedure FromXml(string xml)
        {
            // bản 16/12/2026 có 2 module nguồn; nay chỉ còn 1, các mục bên trong trùng tên
            var p = (TestProcedure)Deserialize(typeof(TestProcedure), xml.Replace("xsi:type=\"SupplyModule\"", "xsi:type=\"PowerSupplyModule\""));
            foreach (TestStep s in p.Steps)
            {
                s.Modules.RemoveAll(m => m is InstructionModule && (((InstructionModule)m).Text ?? "").Trim() == OldWarning);
            }
            return p;
        }

        public static void SaveFile(TestProcedure p, string path)
        {
            var settings = new XmlWriterSettings();
            settings.Indent = true;
            settings.Encoding = new UTF8Encoding(true);
            using (var w = XmlWriter.Create(path, settings))
            {
                For(typeof(TestProcedure)).Serialize(w, p);
            }
        }

        public static TestProcedure LoadFile(string path)
        {
            return FromXml(File.ReadAllText(path));
        }

        /// <summary>Sao chép sâu (dùng cho nhân bản bước/module và chỉnh sửa trên bản sao).</summary>
        public static T Clone<T>(T obj) where T : class
        {
            return (T)Deserialize(typeof(T), Serialize(typeof(T), obj));
        }

        private static string Serialize(Type t, object obj)
        {
            var sb = new StringBuilder();
            var settings = new XmlWriterSettings();
            settings.Indent = true;
            settings.OmitXmlDeclaration = true;
            using (var w = XmlWriter.Create(sb, settings))
            {
                For(t).Serialize(w, obj);
            }
            return sb.ToString();
        }

        private static object Deserialize(Type t, string xml)
        {
            using (var r = new StringReader(xml))
            {
                return For(t).Deserialize(r);
            }
        }
    }
}
