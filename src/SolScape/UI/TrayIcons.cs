using System;
using System.Runtime.InteropServices;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Windows.Forms;
using SolScape.Platform;

namespace SolScape.UI
{
    /// <summary>
    /// The app's mark: the user's own sun drawing (assets/icon/sun.png, embedded; black on transparent) tinted in the
    /// theme's ink, on a rounded square in the theme colour. The same composition as assets/icon/solscape.ico
    /// (tools/make_icon.py).
    /// </summary>
    internal sealed class TrayIcons : IDisposable
    {
        private const string SunResource = "SolScape.sun.png";
        /// <summary>The sun spans this much of the square (make_icon.py's FILL).</summary>
        private const float SunFill = 0.80f;
        /// <summary>Drawn this many times larger, then scaled down: smooth edges even at 16 px.</summary>
        private const int Supersample = 4;

        public Icon Normal { get; }
        public Icon Paused { get; }

        public TrayIcons()
        {
            int size = Math.Max(16, SystemInformation.SmallIconSize.Width);
            using (var sun = LoadSun())
            {
                Normal = Make(Theme.Accent, Theme.Bg, size, sun);
                Paused = Make(Theme.Dim, Theme.Bg, size, sun);
            }
        }

        public static Icon Make(Color face, Color ink, int size, Bitmap sun = null)
        {
            using (var bmp = Render(face, ink, size, sun))
            {
                IntPtr h = bmp.GetHicon();
                try
                {
                    using (var tmp = Icon.FromHandle(h))
                        return (Icon)tmp.Clone(); // the clone owns its own handle
                }
                finally
                {
                    Native.DestroyIcon(h);
                }
            }
        }

        /// <summary>
        /// The sun drawing, cropped to its ink. Loaded only while icons are being made (a few times per run) and
        /// disposed right after, so the 1024 px drawing doesn't stay in memory.
        /// </summary>
        public static Bitmap LoadSun()
        {
            using (var s = typeof(TrayIcons).Assembly.GetManifestResourceStream(SunResource))
            {
                if (s == null) throw new InvalidOperationException("Missing resource " + SunResource);
                using (var img = new Bitmap(s))
                    return img.Clone(AlphaBounds(img), PixelFormat.Format32bppArgb);
            }
        }

        /// <summary>The smallest rectangle holding every visible pixel.</summary>
        private static Rectangle AlphaBounds(Bitmap img)
        {
            var data = img.LockBits(new Rectangle(0, 0, img.Width, img.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                var row = new byte[img.Width * 4];
                int l = img.Width, t = img.Height, r = -1, b = -1;
                for (int y = 0; y < img.Height; y++)
                {
                    Marshal.Copy(IntPtr.Add(data.Scan0, y * data.Stride), row, 0, row.Length);
                    for (int x = 0; x < img.Width; x++)
                    {
                        if (row[x * 4 + 3] == 0) continue;
                        if (x < l) l = x;
                        if (x > r) r = x;
                        if (y < t) t = y;
                        b = y;
                    }
                }
                return r < 0 ? new Rectangle(0, 0, img.Width, img.Height) : Rectangle.FromLTRB(l, t, r + 1, b + 1);
            }
            finally { img.UnlockBits(data); }
        }

        /// <summary>
        /// Rounded square in <paramref name="face"/> with the sun in <paramref name="ink"/>. Pass a <see cref="LoadSun"/>
        /// bitmap when making several sizes; otherwise it's loaded (and freed) for this one.
        /// </summary>
        public static Bitmap Render(Color face, Color ink, int size, Bitmap sun = null)
        {
            bool own = sun == null;
            if (own) sun = LoadSun();
            try
            {
                int s = size * Supersample;
                using (var big = new Bitmap(s, s, PixelFormat.Format32bppArgb))
                {
                    using (var g = Graphics.FromImage(big))
                    {
                        g.SmoothingMode = SmoothingMode.AntiAlias;
                        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                        g.Clear(Color.Transparent);
                        using (var path = Theme.RoundedRect(new RectangleF(0, 0, s - 0.5f, s - 0.5f), s * 0.22f))
                        using (var b = new SolidBrush(face))
                            g.FillPath(b, path);

                        float k = SunFill * s / Math.Max(sun.Width, sun.Height);
                        float w = sun.Width * k, h = sun.Height * k, x = (s - w) / 2f, y = (s - h) / 2f;
                        using (var ia = new ImageAttributes())
                        {
                            // Keep the drawing's alpha, replace its colour with the ink.
                            ia.SetColorMatrix(new ColorMatrix(new[]
                            {
                                new float[] { 0, 0, 0, 0, 0 },
                                new float[] { 0, 0, 0, 0, 0 },
                                new float[] { 0, 0, 0, 0, 0 },
                                new float[] { 0, 0, 0, 1, 0 },
                                new float[] { ink.R / 255f, ink.G / 255f, ink.B / 255f, 0, 1 },
                            }));
                            ia.SetWrapMode(WrapMode.TileFlipXY);
                            g.DrawImage(sun, new[] { new PointF(x, y), new PointF(x + w, y), new PointF(x, y + h) },
                                new RectangleF(0, 0, sun.Width, sun.Height), GraphicsUnit.Pixel, ia);
                        }
                    }

                    var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
                    using (var g = Graphics.FromImage(bmp))
                    {
                        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                        g.CompositingMode = CompositingMode.SourceCopy;
                        using (var ia = new ImageAttributes())
                        {
                            ia.SetWrapMode(WrapMode.TileFlipXY);
                            g.DrawImage(big, new Rectangle(0, 0, size, size), 0, 0, s, s, GraphicsUnit.Pixel, ia);
                        }
                    }
                    return bmp;
                }
            }
            finally
            {
                if (own) sun.Dispose();
            }
        }

        public void Dispose()
        {
            Normal.Dispose();
            Paused.Dispose();
        }
    }

    internal static class Screens
    {
        /// <summary>DPI scale of a monitor (1.0 = 100%). The app is per-monitor DPI aware.</summary>
        public static float Scale(Screen s) => ScaleAt(new Point(s.Bounds.Left + s.Bounds.Width / 2, s.Bounds.Top + s.Bounds.Height / 2));

        public static float ScaleAt(Point p)
        {
            try
            {
                IntPtr mon = Native.MonitorFromPoint(new Native.POINT(p.X, p.Y), Native.MONITOR_DEFAULTTONEAREST);
                if (Native.GetDpiForMonitor(mon, 0, out uint dpi, out _) == 0 && dpi > 0) return dpi / 96f;
            }
            catch (Exception) { }
            return 1f;
        }
    }

    /// <summary>Shows a big screen number in the middle of each monitor for a moment.</summary>
    internal sealed class IdentifyOverlay : Form
    {
        private readonly string _text;
        private readonly Font _font;

        public static void ShowAll(System.Collections.Generic.IEnumerable<MonitorInfo> monitors)
        {
            foreach (var m in monitors) new IdentifyOverlay(m.Bounds, m.Number.ToString()).Show();
        }

        private IdentifyOverlay(Rectangle bounds, string text)
        {
            _text = text;
            float scale = Screens.ScaleAt(new Point(bounds.Left + bounds.Width / 2, bounds.Top + bounds.Height / 2));
            int size = (int)Math.Round(160 * scale);
            _font = new Font("Segoe UI Semibold", 84 * scale, GraphicsUnit.Pixel);
            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            TopMost = true;
            BackColor = Theme.Surface;
            Bounds = new Rectangle(bounds.Left + (bounds.Width - size) / 2, bounds.Top + (bounds.Height - size) / 2, size, size);
            var t = new Timer { Interval = 1600 };
            t.Tick += (s, e) => { t.Dispose(); Close(); };
            t.Start();
        }

        protected override bool ShowWithoutActivation => true;

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ExStyle |= Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE | Native.WS_EX_TOPMOST;
                return cp;
            }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            int round = Native.DWMWCP_ROUND;
            Native.DwmSetWindowAttribute(Handle, Native.DWMWA_WINDOW_CORNER_PREFERENCE, ref round, sizeof(int));
            int border = Theme.ColorRef(Theme.Accent);
            Native.DwmSetWindowAttribute(Handle, Native.DWMWA_BORDER_COLOR, ref border, sizeof(int));
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == Native.WM_DPICHANGED) { m.Result = IntPtr.Zero; return; }
            base.WndProc(ref m);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Theme.DrawCentered(e.Graphics, _text, _font, ClientRectangle, Theme.Accent);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) _font.Dispose();
            base.Dispose(disposing);
        }
    }
}
