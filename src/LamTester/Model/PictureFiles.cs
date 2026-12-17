using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Serialization;
using LamTester.UI;

namespace LamTester.Model
{
    /// <summary>Phần của quy trình có ảnh: bước, module Picture, module Instruction. Image = tên file trong thư mục images.
    /// Tên property phải là Image: SyncService.ImageElements tìm đúng phần tử này trong XML.</summary>
    public interface IHasPicture
    {
        string Image { get; set; }
    }

    /// <summary>1 ảnh nằm trong file Export XML (base64).</summary>
    public class PictureFile
    {
        [XmlAttribute]
        public string Name { get; set; }
        [XmlText(DataType = "base64Binary")]
        public byte[] Data { get; set; }
    }

    /// <summary>Đưa ảnh vào file Export XML và lấy ra lại khi Import XML, để mang quy trình sang máy không chung ổ mạng mà vẫn có ảnh.
    /// Quy trình trong database không chứa ảnh, chỉ có tên file (ảnh đồng bộ riêng qua thư mục images).</summary>
    public static class PictureFiles
    {
        /// <summary>Ghi file Export XML kèm ảnh. Trả về tên các ảnh không có trên máy này (không kèm được).</summary>
        public static List<string> Export(TestProcedure p, string path)
        {
            var missing = new List<string>();
            var files = new List<PictureFile>();
            foreach (string name in p.PictureNames())
            {
                string file = AppPaths.ResolveImage(name);
                if (file == null) missing.Add(name);
                else files.Add(new PictureFile { Name = name, Data = File.ReadAllBytes(file) });
            }
            p.Pictures = files;
            try
            {
                ProcedureSerializer.SaveFile(p, path);
            }
            finally
            {
                p.Pictures = null;
            }
            return missing;
        }

        /// <summary>Đọc file XML; ảnh kèm theo được chép vào thư mục images. Máy này đã có ảnh KHÁC cùng tên thì ảnh trong file được đặt
        /// tên mới và quy trình vừa đọc dùng tên mới. problems: ảnh không lấy ra được.</summary>
        public static TestProcedure Import(string path, out List<string> problems)
        {
            TestProcedure p = ProcedureSerializer.LoadFile(path);
            problems = new List<string>();
            List<PictureFile> files = p.Pictures;
            p.Pictures = null;
            if (files == null || files.Count == 0) return p;
            string temp = Path.Combine(Path.GetTempPath(), "LamTester_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(temp);
            try
            {
                var renamed = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (PictureFile f in files)
                {
                    try
                    {
                        // tên lấy từ file ngoài: chỉ nhận tên file trần, không nhận đường dẫn
                        if (string.IsNullOrWhiteSpace(f.Name) || f.Name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) throw new ArgumentException("Invalid picture name.");
                        string source = Path.Combine(temp, f.Name);
                        File.WriteAllBytes(source, f.Data ?? new byte[0]);
                        string note;
                        renamed[f.Name] = ImageFileEditor.Store(source, out note);
                    }
                    catch (Exception ex)
                    {
                        problems.Add(f.Name + ": " + ex.Message);
                    }
                }
                foreach (IHasPicture x in p.WithPicture())
                {
                    string name;
                    if (renamed.TryGetValue(x.Image, out name)) x.Image = name;
                }
            }
            finally
            {
                try { Directory.Delete(temp, true); }
                catch (Exception) { }
            }
            return p;
        }
    }
}
