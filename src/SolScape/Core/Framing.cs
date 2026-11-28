using System;
using System.Drawing;

namespace SolScape.Core
{
    /// <summary>A rectangle in double precision (screen pixels, or 0..1 image fractions).</summary>
    public struct RectD
    {
        public double X, Y, W, H;

        public RectD(double x, double y, double w, double h) { X = x; Y = y; W = w; H = h; }

        public double Right => X + W;
        public double Bottom => Y + H;

        public override string ToString() => $"({X:0.###}, {Y:0.###}, {W:0.###} × {H:0.###})";
    }

    /// <summary>Where the Earth goes on a screen, in that screen's pixels.</summary>
    public struct Placement
    {
        public double Diameter, CenterX, CenterY;
    }

    /// <summary>
    /// Framing maths, shared by the wallpaper renderer and the settings preview. Pure functions: unit-tested.
    ///
    /// Every source delivers a square image with the Earth's disk centred in it, spanning
    /// <c>diskFraction</c> of the square's side. A <see cref="Placement"/> puts the disk on the screen; the square
    /// follows from it, and only the part of the square that lands on the screen is downloaded and drawn.
    /// </summary>
    public static class Framing
    {
        public const double MinSize = 10;       // % of screen height
        public const double MaxSize = 800;
        public const double MaxOffset = 400;    // % of screen width (across) / height (down)
        public const double WholeEarthPercent = 90;

        /// <summary>The framing values a preset stands for on a w×h screen (what "Custom" starts from).</summary>
        public static void PresetValues(string preset, int w, int h, out double size, out double offsetX, out double offsetY)
        {
            w = Math.Max(1, w); h = Math.Max(1, h);
            offsetX = 0;
            offsetY = 0;
            switch (preset)
            {
                case PresetIds.Fill:
                    // The disk spans the screen's longer side: no empty space left and right (or top and bottom).
                    size = 100.0 * Math.Max(w, h) / h;
                    break;
                case PresetIds.Horizon:
                {
                    // A huge Earth whose northern limb arcs across the lower part of the screen.
                    double d = 2.5 * w;
                    double top = 0.6 * h;
                    size = 100.0 * d / h;
                    offsetY = 100.0 * (top + d / 2 - h / 2.0) / h;
                    break;
                }
                default: // Whole: the full disk with a little space around it
                    size = WholeEarthPercent * Math.Min(w, h) / h;
                    break;
            }
            size = Math.Max(MinSize, Math.Min(MaxSize, size));
            offsetY = Math.Max(-MaxOffset, Math.Min(MaxOffset, offsetY));
        }

        /// <summary>The framing values in effect for <paramref name="c"/> on a w×h screen.</summary>
        public static void Values(ScreenConfig c, int w, int h, out double size, out double offsetX, out double offsetY)
        {
            if (c.Preset == PresetIds.Custom) { size = c.Size; offsetX = c.OffsetX; offsetY = c.OffsetY; }
            else PresetValues(c.Preset, w, h, out size, out offsetX, out offsetY);
        }

        public static Placement Resolve(ScreenConfig c, int w, int h)
        {
            Values(c, w, h, out double size, out double ox, out double oy);
            return new Placement
            {
                Diameter = size / 100.0 * h,
                CenterX = w / 2.0 + ox / 100.0 * w,
                CenterY = h / 2.0 + oy / 100.0 * h,
            };
        }

        /// <summary>The source's whole square image on the screen.</summary>
        public static RectD Square(Placement p, double diskFraction)
        {
            double side = p.Diameter / diskFraction;
            return new RectD(p.CenterX - side / 2, p.CenterY - side / 2, side, side);
        }

        /// <summary>
        /// The part of <paramref name="square"/> that lands on a w×h screen: <paramref name="dest"/> in whole screen
        /// pixels, and <paramref name="src"/> the matching region of the source image as 0..1 fractions (computed from
        /// the rounded <paramref name="dest"/>, so the two match exactly). False when nothing is visible.
        /// </summary>
        public static bool Visible(RectD square, int w, int h, out Rectangle dest, out RectD src)
        {
            int l = Clamp((int)Math.Round(square.X), 0, w);
            int t = Clamp((int)Math.Round(square.Y), 0, h);
            int r = Clamp((int)Math.Round(square.Right), 0, w);
            int b = Clamp((int)Math.Round(square.Bottom), 0, h);
            dest = Rectangle.FromLTRB(l, t, r, b);
            if (r <= l || b <= t || square.W <= 0)
            {
                src = default(RectD);
                return false;
            }
            src = new RectD((l - square.X) / square.W, (t - square.Y) / square.H, (r - l) / square.W, (b - t) / square.H);
            return true;
        }

        // ---------------- Himawari tiles ----------------

        public const int HimawariTile = 550;
        public static readonly int[] HimawariLevels = { 1, 2, 4, 8, 16, 20 };

        /// <summary>The smallest zoom level whose full image is at least as large as the square on screen.</summary>
        public static int HimawariLevel(double squareSidePx)
        {
            foreach (int level in HimawariLevels)
                if (HimawariTile * level >= squareSidePx * 0.97) return level;
            return HimawariLevels[HimawariLevels.Length - 1];
        }

        /// <summary>The tiles (inclusive index ranges) a source region needs at a zoom level.</summary>
        public static void TileRange(RectD src, int level, out int x0, out int y0, out int x1, out int y1)
        {
            const double eps = 1e-9;
            x0 = Clamp((int)Math.Floor(src.X * level + eps), 0, level - 1);
            y0 = Clamp((int)Math.Floor(src.Y * level + eps), 0, level - 1);
            x1 = Clamp((int)Math.Ceiling(src.Right * level - eps) - 1, 0, level - 1);
            y1 = Clamp((int)Math.Ceiling(src.Bottom * level - eps) - 1, 0, level - 1);
        }

        /// <summary>Tile (tx, ty)'s rectangle on screen, snapped to whole pixels so neighbouring tiles meet exactly.</summary>
        public static Rectangle TileRect(RectD square, int level, int tx, int ty)
        {
            int l = (int)Math.Round(square.X + square.W * tx / level);
            int r = (int)Math.Round(square.X + square.W * (tx + 1) / level);
            int t = (int)Math.Round(square.Y + square.H * ty / level);
            int b = (int)Math.Round(square.Y + square.H * (ty + 1) / level);
            return Rectangle.FromLTRB(l, t, r, b);
        }

        private static int Clamp(int v, int min, int max) => v < min ? min : v > max ? max : v;
    }
}
