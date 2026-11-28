using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using SolScape.Core;
using SolScape.Platform;

namespace SolScape.UI
{
    /// <summary>One colour scheme: a quiet dark base and a single muted accent, named after something Greek.</summary>
    internal sealed class Palette
    {
        public string Id, Name, Greek, Description;
        public Color Bg, Surface, Control, ControlHover, Border, Accent, AccentHover;

        public static readonly Palette[] All =
        {
            new Palette
            {
                // The default. Burnt sienna, after a terracotta reference the user picked; neutrals warmed to match.
                Id = ThemeIds.Terracotta, Name = "Terracotta", Greek = "κέραμος", Description = "Burnt sienna, fired clay",
                Bg = Theme.Hex(0x1E1A19), Surface = Theme.Hex(0x2A2321), Control = Theme.Hex(0x342B28),
                ControlHover = Theme.Hex(0x3F3430), Border = Theme.Hex(0x4A3D39),
                Accent = Theme.Hex(0xB85A36), AccentHover = Theme.Hex(0xC86C49),
            },
            new Palette
            {
                // Light lagoon: shallow Aegean turquoise, after a reference the user picked; neutrals cooled to match.
                Id = ThemeIds.Aegean, Name = "Aegean", Greek = "Αἰγαῖον", Description = "Turquoise of the shallows",
                Bg = Theme.Hex(0x171C1F), Surface = Theme.Hex(0x1F272B), Control = Theme.Hex(0x283135),
                ControlHover = Theme.Hex(0x323C41), Border = Theme.Hex(0x3B474D),
                Accent = Theme.Hex(0x6BBACE), AccentHover = Theme.Hex(0x84C7D8),
            },
            new Palette
            {
                // Olive green: a fresher, truer olive than the original sage; neutrals tinted to match.
                Id = ThemeIds.Olive, Name = "Olive", Greek = "ἐλαία", Description = "Olive green",
                Bg = Theme.Hex(0x1A1C17), Surface = Theme.Hex(0x23271F), Control = Theme.Hex(0x2C3127),
                ControlHover = Theme.Hex(0x363C30), Border = Theme.Hex(0x40473A),
                Accent = Theme.Hex(0xA9B866), AccentHover = Theme.Hex(0xBBC882),
            },
            new Palette
            {
                // Antique bronze: deep, slightly brown metal; neutrals warmed to match.
                Id = ThemeIds.Bronze, Name = "Bronze", Greek = "χαλκός", Description = "Antique bronze",
                Bg = Theme.Hex(0x1E1B17), Surface = Theme.Hex(0x29241F), Control = Theme.Hex(0x332D27),
                ControlHover = Theme.Hex(0x3E362F), Border = Theme.Hex(0x4A4138),
                Accent = Theme.Hex(0xB98140), AccentHover = Theme.Hex(0xC79458),
            },
            new Palette
            {
                // Wine: a deep wine-rose; neutrals tinted to match.
                Id = ThemeIds.Wine, Name = "Wine", Greek = "οἶνος", Description = "Deep rose-red",
                Bg = Theme.Hex(0x1E191C), Surface = Theme.Hex(0x2A2227), Control = Theme.Hex(0x342A30),
                ControlHover = Theme.Hex(0x3F333A), Border = Theme.Hex(0x4A3C44),
                Accent = Theme.Hex(0xC25E7A), AccentHover = Theme.Hex(0xCE768F),
            },
        };

        public static Palette Get(string id) => Array.Find(All, p => p.Id == id) ?? All[0];
    }

    /// <summary>The colours in use: <see cref="Palette.Get"/> of the chosen theme (Terracotta by default).</summary>
    internal static class Theme
    {
        public static Palette Current { get; private set; }

        public static void Apply(string id) => Current = Palette.Get(id);

        private static Palette P => Current ?? Palette.All[0];
        public static Color Bg => P.Bg;
        public static Color Surface => P.Surface;
        public static Color Control => P.Control;
        public static Color ControlHover => P.ControlHover;
        public static Color Border => P.Border;
        public static Color Accent => P.Accent;
        public static Color AccentHover => P.AccentHover;
        public static readonly Color Text = Hex(0xE7E7EA);
        public static readonly Color Muted = Hex(0x9A9BA3);
        public static readonly Color Error = Hex(0xEE8A7A);
        public static readonly Color Dim = Hex(0x6E6F78);

        /// <summary>Point-sized font for menus (WinForms scales ToolStrip menus itself).</summary>
        public static readonly Font MenuFont = new Font("Segoe UI", 9F);

        /// <summary>The classical face for the few Greek words (it has full polytonic Greek).</summary>
        public const string GreekFontName = "Palatino Linotype";

        public static Color Hex(int rgb) => Color.FromArgb((rgb >> 16) & 0xFF, (rgb >> 8) & 0xFF, rgb & 0xFF);

        public static int ColorRef(Color c) => c.R | (c.G << 8) | (c.B << 16);

        /// <summary>Dark title bar + caption colour matching the window (Windows 10 2004+ / 11).</summary>
        public static void DarkTitleBar(IntPtr hwnd)
        {
            int on = 1;
            Native.DwmSetWindowAttribute(hwnd, Native.DWMWA_USE_IMMERSIVE_DARK_MODE, ref on, sizeof(int));
            int caption = ColorRef(Bg);
            Native.DwmSetWindowAttribute(hwnd, Native.DWMWA_CAPTION_COLOR, ref caption, sizeof(int));
        }

        /// <summary>A faint line between parts of a page.</summary>
        public static Color Divider => Blend(Bg, Border, 0.6f);

        public static Color Blend(Color a, Color b, float t) => Color.FromArgb(
            (int)Math.Round(a.R + (b.R - a.R) * t), (int)Math.Round(a.G + (b.G - a.G) * t), (int)Math.Round(a.B + (b.B - a.B) * t));

        public static GraphicsPath RoundedRect(RectangleF r, float radius) => RoundedRect(r, radius, true, true);

        /// <summary>A rectangle with its top and/or bottom corners rounded.</summary>
        public static GraphicsPath RoundedRect(RectangleF r, float radius, bool top, bool bottom)
        {
            var p = new GraphicsPath();
            float d = radius * 2;
            if (d <= 0 || (!top && !bottom)) { p.AddRectangle(r); return p; }
            if (top)
            {
                p.AddArc(r.Left, r.Top, d, d, 180, 90);
                p.AddArc(r.Right - d, r.Top, d, d, 270, 90);
            }
            else
            {
                p.AddLine(r.Left, r.Top, r.Right, r.Top);
            }
            if (bottom)
            {
                p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
                p.AddArc(r.Left, r.Bottom - d, d, d, 90, 90);
            }
            else
            {
                p.AddLine(r.Right, r.Bottom, r.Left, r.Bottom);
            }
            p.CloseFigure();
            return p;
        }

        /// <summary>
        /// Draws short text (a screen number) centred on its actual ink, not on the font's line box, whose room for
        /// accents above makes text look low.
        /// </summary>
        public static void DrawCentered(Graphics g, string text, Font font, RectangleF r, Color color)
        {
            using (var path = new GraphicsPath())
            {
                path.AddString(text, font.FontFamily, (int)font.Style, TextMetrics.EmPixels(font), PointF.Empty, StringFormat.GenericTypographic);
                var b = path.GetBounds();
                using (var m = new Matrix())
                {
                    m.Translate(r.X + (r.Width - b.Width) / 2f - b.X, r.Y + (r.Height - b.Height) / 2f - b.Y);
                    path.Transform(m);
                }
                var old = g.SmoothingMode;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                using (var brush = new SolidBrush(color)) g.FillPath(brush, path);
                g.SmoothingMode = old;
            }
        }

        /// <summary>
        /// A running meander (Greek key) along a strip: one continuous line, period 3 units, 2 units tall.
        /// Used once, faintly, at the bottom of the sidebar. With <paramref name="stretch"/>, the unit is adjusted
        /// slightly so a whole number of periods spans the strip exactly, from edge to edge.
        /// </summary>
        public static void DrawMeander(Graphics g, RectangleF strip, Color color, float unit, float penWidth, bool stretch = false)
        {
            if (unit <= 0 || strip.Width < unit * 3) return;
            int periods;
            float left;
            if (stretch)
            {
                periods = Math.Max(1, (int)Math.Round(strip.Width / (unit * 3)));
                unit = strip.Width / (periods * 3f);
                left = strip.X;
            }
            else
            {
                periods = (int)Math.Floor((strip.Width - penWidth) / (unit * 3));
                left = strip.X + (strip.Width - periods * unit * 3) / 2f;
            }
            float top = strip.Y + (strip.Height - unit * 2) / 2f;
            var pts = new System.Collections.Generic.List<PointF>();
            for (int i = 0; i < periods; i++)
            {
                float x = left + i * unit * 3;
                if (i == 0) pts.Add(new PointF(x, top + unit * 2));
                pts.Add(new PointF(x, top));
                pts.Add(new PointF(x + unit * 2, top));
                pts.Add(new PointF(x + unit * 2, top + unit));
                pts.Add(new PointF(x + unit, top + unit));
                pts.Add(new PointF(x + unit, top + unit * 2));
                pts.Add(new PointF(x + unit * 3, top + unit * 2));
            }
            var oldMode = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.None;
            using (var pen = new Pen(color, penWidth) { LineJoin = LineJoin.Miter, Alignment = PenAlignment.Center })
                g.DrawLines(pen, pts.ToArray());
            g.SmoothingMode = oldMode;
        }
    }

    /// <summary>Dark renderer for the tray menu.</summary>
    internal sealed class DarkMenuRenderer : ToolStripProfessionalRenderer
    {
        public DarkMenuRenderer() : base(new Colors()) { RoundedEdges = false; }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = e.Item.Enabled ? Theme.Text : Theme.Muted;
            base.OnRenderItemText(e);
        }

        protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
        {
            e.ArrowColor = Theme.Muted;
            base.OnRenderArrow(e);
        }

        protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var r = e.ImageRectangle;
            float s = Math.Min(r.Width, r.Height) * 0.36f;
            using (var b = new SolidBrush(Theme.Accent))
                g.FillEllipse(b, r.X + (r.Width - s) / 2f, r.Y + (r.Height - s) / 2f, s, s);
        }

        private sealed class Colors : ProfessionalColorTable
        {
            public override Color ToolStripDropDownBackground => Theme.Surface;
            public override Color ImageMarginGradientBegin => Theme.Surface;
            public override Color ImageMarginGradientMiddle => Theme.Surface;
            public override Color ImageMarginGradientEnd => Theme.Surface;
            public override Color MenuBorder => Theme.Border;
            public override Color MenuItemBorder => Theme.ControlHover;
            public override Color MenuItemSelected => Theme.ControlHover;
            public override Color MenuItemSelectedGradientBegin => Theme.ControlHover;
            public override Color MenuItemSelectedGradientEnd => Theme.ControlHover;
            public override Color MenuItemPressedGradientBegin => Theme.Control;
            public override Color MenuItemPressedGradientEnd => Theme.Control;
            public override Color SeparatorDark => Theme.Border;
            public override Color SeparatorLight => Theme.Surface;
            public override Color CheckBackground => Theme.Surface;
            public override Color CheckSelectedBackground => Theme.ControlHover;
            public override Color CheckPressedBackground => Theme.ControlHover;
        }
    }
}
