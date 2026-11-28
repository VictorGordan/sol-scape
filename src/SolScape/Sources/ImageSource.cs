using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using SolScape.Core;

namespace SolScape.Sources
{
    /// <summary>
    /// A full-disk image feed (the Earth, the Sun or the Moon). Each delivers a square image with the disk centred
    /// in it, spanning <see cref="DiskFraction"/> of the side (see <see cref="Framing"/>).
    /// </summary>
    internal abstract class ImageSource
    {
        public static readonly ImageSource Himawari = new HimawariSource();
        public static readonly ImageSource EumetsatGeoColour = new EumetsatSource(StyleIds.GeoColour);
        public static readonly ImageSource EumetsatTrueColour = new EumetsatSource(StyleIds.TrueColour);
        public static readonly ImageSource Sun = new SdoSource();
        public static readonly ImageSource Moon = new MoonSource();

        public static readonly ImageSource[] All = { Himawari, EumetsatGeoColour, EumetsatTrueColour, Sun, Moon };

        /// <summary>The feed for a <see cref="ScreenConfig.SourceKey"/>; null for "off" or unknown keys.</summary>
        public static ImageSource ForKey(string key) => Array.Find(All, s => s.Key == key);

        /// <summary>Same as <see cref="ScreenConfig.SourceKey"/> for screens that use this feed.</summary>
        public abstract string Key { get; }

        /// <summary>For captions and messages, e.g. "Himawari-9".</summary>
        public abstract string Satellite { get; }

        /// <summary>The server, for messages.</summary>
        public abstract string Host { get; }

        public abstract double DiskFraction { get; }

        /// <summary>"Earth", "Sun" or "Moon": for labels like "Whole Earth".</summary>
        public virtual string Body => "Earth";

        /// <summary>
        /// Slowly changing feeds aren't downloaded again until their newest image is at least this much newer than
        /// the one shown (a check is still a tiny request). Zero: every new image.
        /// </summary>
        public virtual TimeSpan MinRefresh => TimeSpan.Zero;

        /// <summary>Paint everything outside the disk black (hides text the provider prints in the corners).</summary>
        public virtual bool MaskOutsideDisk => false;

        /// <summary>The time (UTC) of the newest image. One small request.</summary>
        public abstract DateTime FetchLatest(SecureHttp http);

        /// <summary>
        /// Downloads just the <paramref name="src"/> region (0..1 fractions of the square image) of the image taken at
        /// <paramref name="timeUtc"/>, at the resolution needed, and draws it into <paramref name="dest"/>.
        /// </summary>
        public abstract void Render(SecureHttp http, DateTime timeUtc, Graphics g, RectD square, Rectangle dest, RectD src, bool lossless);

        /// <summary>A small picture of the whole disk (about 550 px), for the settings preview. Image file bytes.</summary>
        public abstract byte[] FetchThumbnail(SecureHttp http, DateTime timeUtc);

        // ---------------- shared helpers ----------------

        /// <summary>Decodes image bytes (fully validated) and hands the image to <paramref name="use"/>.</summary>
        protected void WithImage(byte[] bytes, int expectWidth, int expectHeight, Action<Image> use)
        {
            Image img;
            var ms = new MemoryStream(bytes, false);
            try { img = Image.FromStream(ms, false, true); }
            catch (ArgumentException ex) { ms.Dispose(); throw new SourceException($"{Host} sent an unreadable image", ex); }
            using (ms)
            using (img)
            {
                if (img.Width != expectWidth || img.Height != expectHeight)
                    throw new SourceException($"{Host} sent a {img.Width}×{img.Height} image instead of {expectWidth}×{expectHeight}");
                use(img);
            }
        }

        /// <summary>Checks that thumbnail bytes are a real image of a sensible size.</summary>
        protected byte[] CheckedThumbnail(byte[] bytes, int size)
        {
            WithImage(bytes, size, size, _ => { });
            return bytes;
        }

        /// <summary>
        /// Draws region <paramref name="src"/> (0..1 fractions) of a square of <paramref name="side"/> pixels whose
        /// top-left corner is at (<paramref name="left"/>, <paramref name="top"/>) in <paramref name="img"/> into
        /// <paramref name="dest"/>. Parts of the square beyond the image's edges are left as they are (black).
        /// </summary>
        protected static void DrawSquareRegion(Graphics g, Image img, double left, double top, double side, Rectangle dest, RectD src)
        {
            double sx0 = left + src.X * side, sy0 = top + src.Y * side;
            double sx1 = left + src.Right * side, sy1 = top + src.Bottom * side;
            double ix0 = Math.Max(0, sx0), iy0 = Math.Max(0, sy0);
            double ix1 = Math.Min(img.Width, sx1), iy1 = Math.Min(img.Height, sy1);
            if (ix1 <= ix0 || iy1 <= iy0 || sx1 <= sx0 || sy1 <= sy0) return;

            // Whole destination pixels for the part inside the image, and the source rectangle that matches them.
            double kx = dest.Width / (sx1 - sx0), ky = dest.Height / (sy1 - sy0);
            int dl = dest.X + (int)Math.Round((ix0 - sx0) * kx), dr = dest.X + (int)Math.Round((ix1 - sx0) * kx);
            int dt = dest.Y + (int)Math.Round((iy0 - sy0) * ky), db = dest.Y + (int)Math.Round((iy1 - sy0) * ky);
            if (dr <= dl || db <= dt) return;
            double ax0 = sx0 + (dl - dest.X) / kx, ax1 = sx0 + (dr - dest.X) / kx;
            double ay0 = sy0 + (dt - dest.Y) / ky, ay1 = sy0 + (db - dest.Y) / ky;
            DrawOpaque(g, img, Rectangle.FromLTRB(dl, dt, dr, db),
                new RectangleF((float)ax0, (float)ay0, (float)(ax1 - ax0), (float)(ay1 - ay0)));
        }

        /// <summary>
        /// Draws an opaque image into whole-pixel <paramref name="dest"/> without blending or soft edges: high-quality
        /// resampling, with the image's border pixels mirrored so its edges don't fade.
        /// </summary>
        protected static void DrawOpaque(Graphics g, Image img, Rectangle dest, RectangleF srcRect)
        {
            bool exact = Math.Abs(srcRect.Width - dest.Width) < 0.01 && Math.Abs(srcRect.Height - dest.Height) < 0.01;
            g.CompositingMode = CompositingMode.SourceCopy;
            g.InterpolationMode = exact ? InterpolationMode.NearestNeighbor : InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            g.SmoothingMode = SmoothingMode.None;
            using (var ia = new ImageAttributes())
            {
                ia.SetWrapMode(WrapMode.TileFlipXY);
                g.DrawImage(img, dest, srcRect.X, srcRect.Y, srcRect.Width, srcRect.Height, GraphicsUnit.Pixel, ia);
            }
            g.CompositingMode = CompositingMode.SourceOver;
        }
    }
}
