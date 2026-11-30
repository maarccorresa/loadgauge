using System.Drawing;

namespace Loadgauge
{
    /// <summary>Paleta y tipografías de la interfaz (tema claro, plano y moderno).</summary>
    static class Theme
    {
        public static readonly Color Bg         = Color.FromArgb(244, 245, 248); // fondo de la ventana
        public static readonly Color Surface    = Color.White;                   // tarjetas
        public static readonly Color SurfaceAlt  = Color.FromArgb(247, 248, 250);
        public static readonly Color Border      = Color.FromArgb(226, 229, 234);
        public static readonly Color BorderSoft  = Color.FromArgb(240, 241, 244);
        public static readonly Color Text        = Color.FromArgb(24, 28, 35);
        public static readonly Color TextMuted   = Color.FromArgb(120, 127, 138);

        public static readonly Color Accent      = Color.FromArgb(37, 99, 235);  // azul primario
        public static readonly Color AccentDark  = Color.FromArgb(29, 78, 216);
        public static readonly Color Green        = Color.FromArgb(22, 163, 74);
        public static readonly Color GreenDark    = Color.FromArgb(21, 128, 61);
        public static readonly Color Red          = Color.FromArgb(220, 38, 38);
        public static readonly Color RedDark      = Color.FromArgb(185, 28, 28);
        public static readonly Color Amber        = Color.FromArgb(180, 120, 10);
        public static readonly Color AmberBg      = Color.FromArgb(255, 248, 225);
        public static readonly Color AmberBorder  = Color.FromArgb(246, 224, 160);

        public static readonly Color HeaderBg     = Color.FromArgb(18, 22, 31);
        public static readonly Color HeaderAccent = Color.FromArgb(96, 165, 250);
        public static readonly Color HeaderSub    = Color.FromArgb(158, 166, 180);

        public static readonly Color ChartRps     = Color.FromArgb(37, 99, 235);
        public static readonly Color ChartLat     = Color.FromArgb(234, 88, 12);

        public static readonly Font Base      = new Font("Segoe UI", 9f);
        public static readonly Font Semi      = new Font("Segoe UI Semibold", 9f);
        public static readonly Font H1        = new Font("Segoe UI Semibold", 14.5f);
        public static readonly Font Sub       = new Font("Segoe UI", 8.5f);
        public static readonly Font StatNum   = new Font("Segoe UI Semibold", 19f);
        public static readonly Font StatLabel = new Font("Segoe UI", 8f);
        public static readonly Font Small     = new Font("Segoe UI", 8f);
        public static readonly Font Mono      = new Font("Consolas", 9f);
    }
}
