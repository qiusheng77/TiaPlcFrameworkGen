using System.Windows.Media;

namespace TiaPlcGen.Desktop.Rendering
{
    /// <summary>
    /// 全部静态冻结（Frozen）画刷与字体缓存：彻底消除高频渲染与表格绑定时的 SolidColorBrush GC 分配与卡顿！
    /// </summary>
    public static class UiBrushes
    {
        public static readonly SolidColorBrush Accent = Freeze(Color.FromRgb(37, 99, 235));
        public static readonly SolidColorBrush AccentDark = Freeze(Color.FromRgb(30, 58, 138));
        public static readonly SolidColorBrush AccentSoft = Freeze(Color.FromRgb(239, 246, 255));
        public static readonly SolidColorBrush AccentLightText = Freeze(Color.FromRgb(147, 197, 253));
        public static readonly SolidColorBrush AccentBorderLight = Freeze(Color.FromRgb(96, 165, 250));
        public static readonly SolidColorBrush AccentBorderMid = Freeze(Color.FromRgb(147, 197, 253));
        public static readonly SolidColorBrush AccentPillSub = Freeze(Color.FromRgb(219, 234, 254));

        public static readonly SolidColorBrush DarkNavy = Freeze(Color.FromRgb(15, 23, 42));
        public static readonly SolidColorBrush DarkSlateBorder = Freeze(Color.FromRgb(51, 65, 85));
        public static readonly SolidColorBrush SurfaceOffWhite = Freeze(Color.FromRgb(248, 250, 252));
        public static readonly SolidColorBrush SurfaceMuted = Freeze(Color.FromRgb(241, 245, 249));
        public static readonly SolidColorBrush BorderLight = Freeze(Color.FromRgb(226, 232, 240));
        public static readonly SolidColorBrush BorderInput = Freeze(Color.FromRgb(203, 213, 225));
        public static readonly SolidColorBrush LineNormal = Freeze(Color.FromRgb(148, 163, 184));
        public static readonly SolidColorBrush TextMuted = Freeze(Color.FromRgb(100, 116, 139));
        public static readonly SolidColorBrush TextDark = Freeze(Color.FromRgb(15, 23, 42));

        public static readonly SolidColorBrush GreenSuccess = Freeze(Color.FromRgb(16, 185, 129));
        public static readonly SolidColorBrush GreenText = Freeze(Color.FromRgb(21, 128, 61));
        public static readonly SolidColorBrush GreenBadgeBg = Freeze(Color.FromRgb(220, 252, 231));
        public static readonly SolidColorBrush BlueBadgeBg = Freeze(Color.FromRgb(219, 234, 254));
        public static readonly SolidColorBrush BlueBadgeFg = Freeze(Color.FromRgb(29, 78, 216));
        public static readonly SolidColorBrush PurpleBadgeBg = Freeze(Color.FromRgb(243, 232, 255));
        public static readonly SolidColorBrush PurpleBadgeFg = Freeze(Color.FromRgb(126, 34, 206));
        public static readonly SolidColorBrush OrangeBadgeBg = Freeze(Color.FromRgb(255, 237, 213));
        public static readonly SolidColorBrush OrangeBadgeFg = Freeze(Color.FromRgb(194, 65, 12));
        public static readonly SolidColorBrush AmberSoft = Freeze(Color.FromRgb(254, 243, 199));
        public static readonly SolidColorBrush AmberText = Freeze(Color.FromRgb(180, 83, 9));
        public static readonly SolidColorBrush PurpleDot = Freeze(Color.FromRgb(124, 58, 237));
        public static readonly SolidColorBrush AmberDot = Freeze(Color.FromRgb(245, 158, 11));
        public static readonly SolidColorBrush DangerRed = Freeze(Color.FromRgb(239, 68, 68));
        public static readonly SolidColorBrush RedDot = Freeze(Color.FromRgb(220, 38, 38));
        public static readonly SolidColorBrush BlueDot = Freeze(Color.FromRgb(59, 130, 246));

        public static readonly FontFamily MonoFont = new FontFamily("Consolas, Microsoft YaHei UI");

        private static SolidColorBrush Freeze(Color c)
        {
            var b = new SolidColorBrush(c);
            b.Freeze();
            return b;
        }
    }
}
