using System;
using System.ComponentModel;
using System.Drawing;
using System.Drawing.Design;
using System.Windows.Forms;
using LamTester.Model;
using LamTester.UI;

namespace LamTester.Modules
{
    /// <summary>Hiện 1 ảnh cho công nhân xem. Admin chọn file 1 lần: ảnh được chép vào thư mục images của chương trình (ImageFileEditor.Store),
    /// khi lưu quy trình thì gửi lên ổ mạng chung và các máy khác tự nhận (SyncService.SyncImages). Đường dẫn gốc không được lưu.</summary>
    [ModuleInfo("Picture", "Shows a picture to the operator. Select the file once: the program keeps its own copy and sends it to the other PCs.", Order = 12, Group = ModuleGroups.Operator)]
    public class PictureModule : StepModule, IHasPicture
    {
        public PictureModule()
        {
            MaxHeight = 420;
        }

        [Category("Content"), DisplayName("Picture"), Editor(typeof(ImageFileEditor), typeof(UITypeEditor)),
         Description("Press ... and select a picture (or paste its path). The program keeps its own copy; the other PCs receive it when the procedure is saved.")]
        public string Image { get; set; }

        [Category("Content"), DisplayName("Caption"), Description("Text above the picture (can be empty). Press ... for bold, colours and symbols."), Editor(typeof(RichTextEditor), typeof(UITypeEditor))]
        public string Caption { get; set; }

        [Category("Content"), DisplayName("Maximum height (pixels)"), Description("The picture keeps its proportions, is never enlarged and never wider than the window. Example: 420, or 800 for a large picture.")]
        public int MaxHeight { get; set; }

        public override string Summary()
        {
            string name = string.IsNullOrWhiteSpace(Image) ? "(no picture selected)" : Image;
            return string.IsNullOrWhiteSpace(Caption) ? name : UiUtil.Shorten(RichText.Plain(Caption), 60) + "  [" + name + "]";
        }

        public override ModuleView CreateView(RunContext ctx)
        {
            return new PictureView(this);
        }
    }

    internal class PictureView : ModuleView
    {
        private readonly PictureBox _box;
        private readonly Size _full;
        private readonly int _maxHeight;

        public PictureView(PictureModule m)
        {
            SetStatus(ModuleStatus.Info);
            if (!string.IsNullOrWhiteSpace(m.Caption)) AddText(m.Caption, Theme.Big, Theme.Text);
            Image img = AppPaths.LoadImage(m.Image);
            if (img == null)
            {
                // không chặn việc test: công nhân vẫn làm được theo chữ TPI
                AddWrapLabel(string.IsNullOrWhiteSpace(m.Image) ? "No picture selected." : "The picture '" + m.Image + "' is not on this PC.", Theme.BaseBold, Theme.Warn);
                return;
            }
            _full = img.Size;
            _maxHeight = Math.Max(50, m.MaxHeight);
            _box = new PictureBox();
            _box.SizeMode = PictureBoxSizeMode.Zoom;
            _box.Image = img;
            _box.Margin = new Padding(0, 4, 0, 4);
            Body.Controls.Add(_box);
            Disposed += (s, e) => img.Dispose();
            Fit();
        }

        /// <summary>Thu nhỏ cho vừa chiều cao tối đa và bề rộng cửa sổ, giữ tỉ lệ, không phóng to.</summary>
        private void Fit()
        {
            if (_box == null) return; // OnResize chạy từ constructor của lớp cha
            double room = Math.Max(50, Width - Padding.Horizontal - 4);
            double k = Math.Min(1.0, Math.Min((double)_maxHeight / _full.Height, room / _full.Width));
            _box.Size = new Size(Math.Max(1, (int)(_full.Width * k)), Math.Max(1, (int)(_full.Height * k)));
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            Fit();
        }
    }
}
