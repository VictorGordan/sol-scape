using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using SolScape.Core;
using SolScape.Platform;
using SolScape.Sources;

namespace SolScape.Engine
{
    internal sealed class SessionResult
    {
        public int Applied, Unchanged;
        public bool AnyEnabled;
        public readonly List<string> Errors = new List<string>();
        /// <summary>Newest image time per source key, for the sources that answered.</summary>
        public readonly Dictionary<string, DateTime> Latest = new Dictionary<string, DateTime>();
        public List<MonitorInfo> Monitors = new List<MonitorInfo>();

        /// <summary>Screens were meant to be updated, but not one is current.</summary>
        public bool Failed => AnyEnabled && Applied + Unchanged == 0 && Errors.Count > 0;

        public static SessionResult FromException(Exception ex)
        {
            var r = new SessionResult { AnyEnabled = true };
            r.Errors.Add(ex is SourceException ? ex.Message : "Something went wrong (see error.log)");
            return r;
        }
    }

    /// <summary>
    /// One update "session": ask each source in use for its newest image time, then, for each screen whose picture
    /// would change, download just the visible part of the image at the screen's resolution, render the wallpaper at
    /// the screen's exact size and hand it to Windows. Connections are closed at the end of the session.
    /// Run on a background STA thread (the wallpaper API is COM); one session at a time.
    /// </summary>
    internal sealed class WallpaperEngine
    {
        private readonly object _lock = new object();
        private readonly EngineState _state;

        public WallpaperEngine()
        {
            _state = Json.TryRead<EngineState>(Paths.StateFile) ?? new EngineState();
            _state.Normalize();
        }

        /// <summary>What a screen shows now (a copy, safe to use on any thread); null if SolScape hasn't set it.</summary>
        public AppliedRecord AppliedFor(string monitorId)
        {
            lock (_lock) return _state.FindApplied(monitorId)?.Clone();
        }

        public SessionResult Run(Settings settings, bool force)
        {
            var result = new SessionResult();
            using (var wp = new DesktopWallpaper())
            {
                var monitors = Monitors.Enumerate(wp);
                result.Monitors = monitors;

                var work = new List<(MonitorInfo m, ScreenConfig c, ImageSource src)>();
                foreach (var m in monitors)
                {
                    var c = settings.FindScreen(m.Id) ?? ScreenConfig.CreateDefault(m.Id, m.FriendlyName);
                    if (!c.Enabled)
                    {
                        RestoreOriginal(wp, m.Id);
                        continue;
                    }
                    var src = ImageSource.ForKey(c.SourceKey);
                    if (src != null) work.Add((m, c, src));
                }
                result.AnyEnabled = work.Count > 0;

                if (work.Count > 0)
                {
                    wp.EnsurePerMonitor();
                    using (var http = new SecureHttp())
                    {
                        foreach (var src in work.Select(w => w.src).Distinct())
                        {
                            try { result.Latest[src.Key] = src.FetchLatest(http); }
                            catch (Exception ex) { result.Errors.Add(Describe(ex)); }
                        }

                        foreach (var (m, c, src) in work)
                        {
                            if (!result.Latest.TryGetValue(src.Key, out var time)) continue;
                            string signature = SignatureFor(m, c);
                            AppliedRecord current;
                            lock (_lock) current = _state.FindApplied(m.Id);
                            // Unchanged: same look, and no image newer than the shown one (by more than the source's
                            // refresh limit, for slowly changing ones like the Sun and the Moon).
                            if (!force && current != null && current.SourceKey == src.Key && current.ImageTimeUtc is DateTime shown &&
                                time <= shown + src.MinRefresh && current.Signature == signature && File.Exists(current.File))
                            {
                                result.Unchanged++;
                                continue;
                            }

                            try
                            {
                                RememberOriginal(wp, m.Id);
                                string file = Render(http, m, c, src, time, settings.LosslessDownloads);
                                wp.Set(m.Id, file);
                                lock (_lock)
                                    _state.PutApplied(new AppliedRecord
                                    {
                                        MonitorId = m.Id,
                                        SourceKey = src.Key,
                                        ImageTime = AppliedRecord.Format(time),
                                        Signature = signature,
                                        File = file,
                                        AppliedAt = AppliedRecord.Format(DateTime.UtcNow),
                                    });
                                DeleteOldFiles(m.Id, file);
                                result.Applied++;
                            }
                            catch (Exception ex)
                            {
                                result.Errors.Add(Describe(ex));
                            }
                        }
                    } // connections closed here
                }
            }
            SaveState();
            return result;
        }

        /// <summary>Message for the user; unexpected errors also go to the log.</summary>
        private static string Describe(Exception ex)
        {
            if (ex is SourceException) return ex.Message;
            Program.LogError(ex);
            return ex is OutOfMemoryException ? "Not enough memory to render the wallpaper" : "Something went wrong (see error.log)";
        }

        /// <summary>Everything that decides the rendered picture besides the image itself.</summary>
        private static string SignatureFor(MonitorInfo m, ScreenConfig c)
        {
            string s = c.Signature + "|" + m.Width.ToString(CultureInfo.InvariantCulture) + "x" + m.Height.ToString(CultureInfo.InvariantCulture);
            if (c.Caption)
            {
                var w = m.WorkArea;
                s += $"|{w.X - m.Bounds.X},{w.Y - m.Bounds.Y},{w.Width},{w.Height}";
            }
            return s;
        }

        // ---------------- rendering ----------------

        private static string Render(SecureHttp http, MonitorInfo m, ScreenConfig c, ImageSource src, DateTime time, bool lossless)
        {
            Directory.CreateDirectory(Paths.WallpaperDir);
            string file = Path.Combine(Paths.WallpaperDir,
                $"{MonitorKey(m.Id)}-{DateTime.UtcNow.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture)}.png");
            RenderToFile(http, m, c, src, time, lossless, file);
            return file;
        }

        /// <summary>Renders a screen's wallpaper (exactly its size) into a PNG file.</summary>
        public static void RenderToFile(SecureHttp http, MonitorInfo m, ScreenConfig c, ImageSource src, DateTime time, bool lossless, string file)
        {
            int w = m.Width, h = m.Height;
            using (var bmp = new Bitmap(w, h, PixelFormat.Format24bppRgb))
            {
                using (var g = Graphics.FromImage(bmp))
                {
                    g.Clear(Color.Black);
                    var placement = Framing.Resolve(c, w, h);
                    var square = Framing.Square(placement, src.DiskFraction);
                    if (Framing.Visible(square, w, h, out var dest, out var region))
                    {
                        src.Render(http, time, g, square, dest, region, lossless);
                        if (src.MaskOutsideDisk) MaskOutsideDisk(g, placement, dest);
                    }
                    if (c.Caption) DrawCaption(g, m, src, time);
                }
                string tmp = file + ".tmp";
                bmp.Save(tmp, ImageFormat.Png); // lossless; Windows makes its own copy from it
                if (File.Exists(file)) File.Delete(file);
                File.Move(tmp, file);
            }
        }

        /// <summary>Paints black around the disk (smooth edge), hiding whatever the provider printed in the corners.</summary>
        private static void MaskOutsideDisk(Graphics g, Placement p, Rectangle dest)
        {
            float r = (float)(p.Diameter / 2 * 1.002);
            using (var path = new GraphicsPath(FillMode.Alternate))
            {
                path.AddRectangle(dest);
                path.AddEllipse((float)p.CenterX - r, (float)p.CenterY - r, 2 * r, 2 * r);
                g.CompositingMode = CompositingMode.SourceOver;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.FillPath(Brushes.Black, path);
                g.SmoothingMode = SmoothingMode.None;
            }
        }

        /// <summary>"Himawari-9 · 20 Nov 2026 18:20", small and quiet, in the bottom-right corner above the taskbar.</summary>
        private static void DrawCaption(Graphics g, MonitorInfo m, ImageSource src, DateTime timeUtc)
        {
            var work = m.WorkArea;
            work.Offset(-m.Bounds.X, -m.Bounds.Y);
            float px = Math.Max(11f, m.Height / 92f);
            string text = src.Satellite + "  ·  " + timeUtc.ToLocalTime().ToString("d MMM yyyy  HH:mm", CultureInfo.CurrentCulture);
            g.CompositingMode = CompositingMode.SourceOver;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            using (var font = new Font("Segoe UI", px, FontStyle.Regular, GraphicsUnit.Pixel))
            using (var shadow = new SolidBrush(Color.FromArgb(120, 0, 0, 0)))
            using (var brush = new SolidBrush(Color.FromArgb(165, 205, 207, 214)))
            {
                var size = g.MeasureString(text, font);
                float margin = px * 1.8f;
                float x = work.Right - margin - size.Width, y = work.Bottom - margin - size.Height;
                g.DrawString(text, font, shadow, x + 1, y + 1);
                g.DrawString(text, font, brush, x, y);
            }
        }

        // ---------------- files and originals ----------------

        private static string MonitorKey(string monitorId)
        {
            using (var sha = SHA1.Create())
            {
                var hash = sha.ComputeHash(Encoding.UTF8.GetBytes(monitorId.ToLowerInvariant()));
                return BitConverter.ToString(hash, 0, 6).Replace("-", "").ToLowerInvariant();
            }
        }

        private static bool IsOurs(string path) =>
            !string.IsNullOrEmpty(path) && path.StartsWith(Paths.WallpaperDir, StringComparison.OrdinalIgnoreCase);

        private static void DeleteOldFiles(string monitorId, string keep)
        {
            try
            {
                foreach (var f in Directory.GetFiles(Paths.WallpaperDir, MonitorKey(monitorId) + "-*"))
                    if (!string.Equals(f, keep, StringComparison.OrdinalIgnoreCase))
                        try { File.Delete(f); } catch (Exception) { }
            }
            catch (Exception) { }
        }

        private void RememberOriginal(DesktopWallpaper wp, string monitorId)
        {
            lock (_lock)
            {
                if (_state.FindOriginal(monitorId) != null) return;
                string current = wp.Get(monitorId);
                if (current == null || IsOurs(current)) return;
                _state.Originals.Add(new OriginalRecord { MonitorId = monitorId, Path = current });
            }
        }

        /// <summary>A screen set to Off gets back the wallpaper it had before SolScape.</summary>
        private void RestoreOriginal(DesktopWallpaper wp, string monitorId)
        {
            OriginalRecord original;
            lock (_lock)
            {
                if (_state.FindApplied(monitorId) == null) return; // SolScape doesn't own this screen's wallpaper
                original = _state.FindOriginal(monitorId);
                _state.RemoveApplied(monitorId);
                _state.Originals.RemoveAll(o => string.Equals(o.MonitorId, monitorId, StringComparison.OrdinalIgnoreCase));
            }
            try
            {
                string path = original?.Path ?? "";
                wp.Set(monitorId, path.Length > 0 && File.Exists(path) ? path : "");
            }
            catch (Exception ex) { Program.LogError(ex); }
            DeleteOldFiles(monitorId, null);
        }

        private void SaveState()
        {
            try { lock (_lock) Json.Write(Paths.StateFile, _state); }
            catch (Exception ex) { Program.LogError(ex); }
        }
    }
}
