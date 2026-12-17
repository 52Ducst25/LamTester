using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using System.Threading;
using System.Windows.Forms;
using LamTester.Data;
using LamTester.Model;
using LamTester.Modules;
using LamTester.UI;

namespace LamTester
{
    /// <summary>Tự kiểm tra module Picture: chọn ảnh 1 lần ở 1 máy, máy khác có ảnh dù không có đường dẫn gốc.</summary>
    internal static partial class SelfTest
    {
        /// <summary>Ảnh thử: nền 1 màu, góc trên bên trái màu khác (để biết ảnh có bị xoay không).</summary>
        private static void SavePhoto(string file, int width, int height, Color back, int orientation)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            using (var bmp = new Bitmap(width, height))
            {
                using (Graphics g = Graphics.FromImage(bmp))
                {
                    g.Clear(back);
                    g.FillRectangle(Brushes.Yellow, 0, 0, width / 4, height / 4);
                }
                if (orientation > 1)
                {
                    var tag = (PropertyItem)FormatterServices.GetUninitializedObject(typeof(PropertyItem));
                    tag.Id = 0x0112; // EXIF Orientation, kiểu SHORT
                    tag.Type = 3;
                    tag.Len = 2;
                    tag.Value = BitConverter.GetBytes((ushort)orientation);
                    bmp.SetPropertyItem(tag);
                }
                bmp.Save(file, file.EndsWith(".png", StringComparison.OrdinalIgnoreCase) ? ImageFormat.Png : ImageFormat.Jpeg);
            }
        }

        private static string StoreError(string path)
        {
            try
            {
                string note;
                ImageFileEditor.Store(path, out note);
                return null;
            }
            catch (Exception ex)
            {
                return ex.Message;
            }
        }

        private static void PictureTests()
        {
            Log.AppendLine("--- Module Picture: ảnh lưu vào chương trình và có trên mọi máy");
            string back = AppPaths.BaseDir;
            AppSettings backSettings = Session.Settings;
            User backUser = Session.CurrentUser;
            string name = Seed.Lam007Procedure.Name;
            string root = Path.Combine(_out, "pictures"), shared = Path.Combine(root, "shared"), pc = Path.Combine(root, "my documents");
            if (Directory.Exists(root)) Directory.Delete(root, true);
            Directory.CreateDirectory(shared);
            try
            {
                // ===== Máy A: chọn ảnh ở 1 thư mục bất kỳ
                NewStation(Path.Combine(root, "A"), "TRAM-PA", "admP", "pppp");
                string original = Path.Combine(pc, "J12 connector.png"), note;
                SavePhoto(original, 1600, 1000, Color.SteelBlue, 1);
                File.SetAttributes(original, FileAttributes.ReadOnly);
                string stored = ImageFileEditor.Store(original, out note);
                File.SetAttributes(original, FileAttributes.Normal);
                string copy = Path.Combine(AppPaths.ImagesDir, "J12 connector.png");
                Check(stored == "J12 connector.png" && note == null && NetPath.SameFile(original, copy) && (File.GetAttributes(copy) & FileAttributes.ReadOnly) == 0,
                    "Chọn ảnh: chép vào thư mục images, quy trình chỉ giữ tên file");
                string fake = Path.Combine(pc, "not a picture.png");
                File.WriteAllText(fake, "webp");
                string e1 = StoreError(fake), e2 = StoreError(Path.Combine(pc, "missing.png")), e3 = StoreError(Path.Combine(pc, "manual.pdf"));
                Check(e1 != null && e2 != null && e3 != null && !File.Exists(Path.Combine(AppPaths.ImagesDir, "not a picture.png")),
                    "File không phải ảnh / không tồn tại / sai kiểu: từ chối (" + e1 + " | " + e3 + ")");

                // ảnh điện thoại: cảm biến 3000x2000, chiều đúng là dọc (EXIF 6)
                string phone = Path.Combine(pc, "phone.jpg");
                SavePhoto(phone, 3000, 2000, Color.SteelBlue, 6);
                using (var img = (Bitmap)AppPaths.LoadImage(phone))
                {
                    Color corner = img.GetPixel(img.Width - 20, 20); // góc trên trái của cảm biến thành góc trên phải
                    Check(img.Height == 2000 && img.Width == 1333 && corner.R > 200 && corner.B < 100, "Ảnh điện thoại: xoay đúng chiều, thu nhỏ còn " + img.Width + "x" + img.Height);
                }

                // ===== Nối ổ chung, lưu quy trình có module Picture
                Session.Settings.SharedDir = shared;
                Session.Settings.Save();
                SyncResult first = SyncService.SyncNow(true);
                Check(first.Ok && first.Created, "A tạo database chung " + (first.Error ?? ""));
                TestProcedure p = ProcedureRepo.GetLatest(name);
                p.Steps[0].Modules.Insert(0, new PictureModule { Image = stored, Caption = "Connector J12" });
                ProcedureRepo.SaveNewVersion(p, "thêm ảnh", "admP");
                Check(File.Exists(Path.Combine(SyncService.SharedImagesDir(shared), stored)), "Lưu quy trình: ảnh lên ổ chung ngay");
                string export = Path.Combine(root, "export.xml");
                List<string> missing = PictureFiles.Export(p, export);
                Check(missing.Count == 0 && p.Pictures == null && !ProcedureSerializer.ToXml(p).Contains("PictureFile") && File.ReadAllText(export).Contains("PictureFile"),
                    "Export XML kèm ảnh (" + new FileInfo(export).Length / 1024 + " KB); quy trình trong database không chứa ảnh");

                // ===== Máy B: thư mục gốc của ảnh không còn, chỉ nối ổ chung
                Directory.Delete(pc, true);
                var errors = new List<string>();
                JoinAsNewStation(Path.Combine(root, "B"), "TRAM-PB", shared, errors);
                TestProcedure pb = ProcedureRepo.GetLatest(name);
                PictureModule m = pb.Steps[0].Modules.OfType<PictureModule>().FirstOrDefault();
                Check(errors.Count == 0 && m != null && m.Image == stored && AppPaths.ResolveImage(stored) == Path.Combine(AppPaths.ImagesDir, stored),
                    "Máy B (không có đường dẫn gốc): nhận quy trình và có ảnh " + string.Join(" ", errors));
                using (var f = new StepPreviewForm(pb.Steps[0], 0, 1))
                {
                    f.Show();
                    Pump(300);
                    PictureBox box = UiUtil.FindAll<PictureBox>(f).FirstOrDefault();
                    StepView view = Find<StepView>(f);
                    Check(box != null && box.Image != null && box.Height == 420 && Math.Abs(box.Width - 672) <= 1 && view.Views[0].IsComplete && view.Views[0].GetResults().Count == 0,
                        "Máy B: hiện ảnh đúng tỉ lệ " + (box == null ? "-" : box.Width + "x" + box.Height) + ", không chặn NEXT, không thêm dòng vào log");
                    Shot(f, "40_picture_module");
                    f.Width = 560;
                    Pump(200);
                    Check(box != null && box.Right <= box.Parent.Parent.ClientSize.Width && Math.Abs(box.Width * 1000.0 / 1600 - box.Height) <= 1.5,
                        "Cửa sổ hẹp: ảnh thu nhỏ theo, giữ tỉ lệ " + (box == null ? "-" : box.Width + "x" + box.Height));
                    f.Hide();
                }
                using (ModuleView lost = new PictureModule { Image = "gone.png" }.CreateView(new RunContext()))
                {
                    Check(lost.IsComplete && UiUtil.FindAll<Label>(lost).Any(x => x.Text.Contains("gone.png")), "Thiếu ảnh: báo tên ảnh, vẫn test tiếp được");
                }

                // ===== Máy C chạy độc lập (không có ổ chung): Import XML. Máy này có sẵn ảnh KHÁC cùng tên.
                NewStation(Path.Combine(root, "C"), "TRAM-PC", "admC", "cccc");
                SavePhoto(Path.Combine(AppPaths.ImagesDir, stored), 30, 20, Color.Red, 1);
                List<string> problems;
                TestProcedure pc2 = PictureFiles.Import(export, out problems);
                string now = pc2.Steps[0].Modules.OfType<PictureModule>().First().Image;
                Check(problems.Count == 0 && pc2.Pictures == null && now != stored && now.StartsWith("J12 connector_") &&
                      NetPath.SameFile(Path.Combine(AppPaths.ImagesDir, now), Path.Combine(root, "A", "images", stored)) && new FileInfo(Path.Combine(AppPaths.ImagesDir, stored)).Length < 5000,
                    "Import XML ở máy không có ổ chung: có ảnh; trùng tên với ảnh khác thì đặt tên mới (" + now + "), không đè ảnh cũ");
                string evil = Path.Combine(root, "evil.xml");
                File.WriteAllText(evil, File.ReadAllText(export).Replace("Name=\"J12 connector.png\"", "Name=\"..\\..\\x.png\""));
                PictureFiles.Import(evil, out problems);
                Check(problems.Count == 1 && !File.Exists(Path.Combine(root, "x.png")), "Import XML: tên ảnh có đường dẫn bị từ chối (" + string.Join("; ", problems) + ")");

                PictureEditorTests(Path.Combine(root, "typed"));
            }
            finally
            {
                UseStation(back);
                Session.Settings = backSettings;
                Session.CurrentUser = backUser;
            }
        }

        /// <summary>Trình sửa quy trình: dán đường dẫn vào ô Picture; thêm module thì hộp chọn ảnh tự mở.</summary>
        private static void PictureEditorTests(string folder)
        {
            string path = Path.Combine(folder, "SW1.png");
            SavePhoto(path, 400, 300, Color.Green, 1);
            using (var f = new ProcedureEditorForm())
            {
                f.WindowState = FormWindowState.Normal;
                f.StartPosition = FormStartPosition.Manual;
                f.Location = new Point(0, 0);
                f.Size = new Size(1500, 900);
                f.Show();
                Pump(400);
                var m = new PictureModule();
                var grid = (PropertyGrid)PrivateField(f, "_moduleGrid");
                grid.SelectedObject = m;
                Pump(100);
                GridItem top = grid.SelectedGridItem;
                while (top.Parent != null) top = top.Parent;
                GridItem cell = AllItems(top).First(x => x.Label == "Picture");
                m.Image = "\"" + path + "\"";
                MethodInfo typed = typeof(ProcedureEditorForm).GetMethod("StoreTypedPicture", BindingFlags.NonPublic | BindingFlags.Static);
                typed.Invoke(null, new object[] { grid, new PropertyValueChangedEventArgs(cell, null) });
                Check(m.Image == "SW1.png" && File.Exists(Path.Combine(AppPaths.ImagesDir, "SW1.png")), "Dán đường dẫn vào ô Picture: ảnh được chép vào chương trình, chỉ giữ tên (" + m.Image + ")");

                var mods = (ListBox)PrivateField(f, "_modules");
                int before = mods.Items.Count;
                bool opened = false;
                var closer = new Thread(() =>
                {
                    uint mine = (uint)System.Diagnostics.Process.GetCurrentProcess().Id;
                    for (int i = 0; i < 100 && !opened; i++)
                    {
                        Thread.Sleep(100);
                        uint pid;
                        IntPtr w = FindWindowEx(IntPtr.Zero, IntPtr.Zero, "#32770", "Select a picture");
                        if (w == IntPtr.Zero || GetWindowThreadProcessId(w, out pid) == 0 || pid != mine) continue;
                        opened = true;
                        Thread.Sleep(300);
                        PostMessage(w, 0x0111, (IntPtr)2, IntPtr.Zero); // WM_COMMAND IDCANCEL
                    }
                });
                closer.IsBackground = true;
                closer.Start();
                MethodInfo insert = typeof(ProcedureEditorForm).GetMethod("InsertModule", BindingFlags.NonPublic | BindingFlags.Instance);
                insert.Invoke(f, new object[] { ModuleRegistry.All.First(t => t.Type == typeof(PictureModule)), 0 });
                for (int i = 0; i < 100 && closer.IsAlive; i++) Pump(50);
                var added = mods.Items.Count == before + 1 ? mods.Items[0] as PictureModule : null;
                Check(opened && added != null && string.IsNullOrEmpty(added.Image), "Thêm module Picture: hộp chọn ảnh tự mở; bấm Cancel thì module vẫn còn, chưa có ảnh");
                var issues = (List<string>)typeof(ProcedureEditorForm).GetMethod("CheckProcedure", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(f, new[] { PrivateField(f, "_proc") });
                Check(issues.Any(x => x.Contains("without a picture")), "Lưu quy trình: nhắc module Picture chưa chọn ảnh");
                f.Hide();
            }
        }

        private static IEnumerable<GridItem> AllItems(GridItem item)
        {
            yield return item;
            foreach (GridItem child in item.GridItems)
            {
                foreach (GridItem x in AllItems(child)) yield return x;
            }
        }
    }
}
