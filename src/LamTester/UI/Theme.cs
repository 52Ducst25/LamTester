using System.Drawing;

namespace LamTester.UI
{
    /// <summary>Màu và font dùng chung. Đổi ở đây là đổi toàn chương trình.</summary>
    public static class Theme
    {
        public static readonly Color Primary = Color.FromArgb(25, 85, 140);
        public static readonly Color PrimaryDark = Color.FromArgb(16, 55, 92);
        public static readonly Color Pass = Color.FromArgb(46, 125, 50);
        public static readonly Color Fail = Color.FromArgb(198, 40, 40);
        public static readonly Color Warn = Color.FromArgb(214, 110, 0);
        public static readonly Color Running = Color.FromArgb(30, 136, 229);
        public static readonly Color Pending = Color.FromArgb(176, 184, 192);
        public static readonly Color Text = Color.FromArgb(33, 37, 41);
        public static readonly Color Muted = Color.FromArgb(100, 110, 120);
        public static readonly Color Back = Color.FromArgb(238, 241, 245);
        public static readonly Color Card = Color.White;
        public static readonly Color Border = Color.FromArgb(214, 219, 226);
        public static readonly Color NoteBack = Color.FromArgb(227, 239, 253);
        public static readonly Color WarnBack = Color.FromArgb(253, 236, 234);
        public static readonly Color PassBack = Color.FromArgb(232, 245, 233);
        public static readonly Color FailBack = Color.FromArgb(253, 236, 234);
        public static readonly Color SimBanner = Color.FromArgb(255, 193, 7);

        public static readonly Font Small = new Font("Segoe UI", 9f);
        public static readonly Font Base = new Font("Segoe UI", 10f);
        public static readonly Font BaseBold = new Font("Segoe UI", 10f, FontStyle.Bold);
        public static readonly Font Big = new Font("Segoe UI", 12f);
        public static readonly Font BigBold = new Font("Segoe UI", 12f, FontStyle.Bold);
        public static readonly Font Step = new Font("Segoe UI", 15f);
        public static readonly Font StepBold = new Font("Segoe UI", 15f, FontStyle.Bold);
        public static readonly Font Title = new Font("Segoe UI", 18f, FontStyle.Bold);
        public static readonly Font Input = new Font("Segoe UI", 16f);
        public static readonly Font Huge = new Font("Segoe UI", 48f, FontStyle.Bold);
        public static readonly Font Mono = new Font("Consolas", 10f);
    }
}
