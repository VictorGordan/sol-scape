using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using SolScape.Core;
using SolScape.Engine;
using SolScape.Platform;

namespace SolScape.UI
{
    /// <summary>
    /// Developer helper: <c>SolScape.exe --ui-screenshots &lt;folder&gt;</c> renders every settings page, in every
    /// theme, to PNG files. The window is placed off-screen and the settings are read but never saved, so a running
    /// SolScape and the desktop are left alone.
    /// </summary>
    internal static class UiScreenshots
    {
        private const uint PW_CLIENTONLY = 1, PW_RENDERFULLCONTENT = 2;

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool PrintWindow(IntPtr hwnd, IntPtr hdc, uint flags);

        public static int Run(string folder)
        {
            Directory.CreateDirectory(folder);
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            var settings = Settings.Load();
            using (var invoker = new Control())
            {
                invoker.CreateControl();
                var host = new Host(settings, new ThumbnailStore(invoker));
                foreach (var palette in Palette.All)
                {
                    settings.ThemeId = palette.Id;
                    Theme.Apply(palette.Id);
                    using (var form = new SettingsForm(host))
                    {
                        form.ShowInTaskbar = false;
                        form.Location = new Point(-30000, -30000);
                        form.Show();
                        foreach (var page in SettingsForm.PageNames)
                        {
                            // Only the default theme gets every page; the others show where the colour matters.
                            if (palette != Palette.All[0] && page != "Screens" && page != "Theme") continue;
                            form.ShowPage(page);
                            Application.DoEvents();
                            form.Refresh();
                            using (var bmp = new Bitmap(form.ClientSize.Width, form.ClientSize.Height))
                            {
                                // What's really on screen (DrawToBitmap misses the combo boxes' own painting).
                                using (var g = Graphics.FromImage(bmp))
                                {
                                    IntPtr hdc = g.GetHdc();
                                    try { PrintWindow(form.Handle, hdc, PW_CLIENTONLY | PW_RENDERFULLCONTENT); }
                                    finally { g.ReleaseHdc(hdc); }
                                }
                                string name = $"{palette.Id}-{page.Replace(' ', '-').ToLowerInvariant()}";
                                bmp.Save(Path.Combine(folder, name + ".png"), ImageFormat.Png);
                                // The page's last ⓘ, as if hovered.
                                var info = FindAll<InfoIcon>(form).LastOrDefault();
                                if (info != null)
                                {
                                    info.ShowBubble();
                                    Application.DoEvents();
                                    form.Refresh();
                                    using (var hb = new Bitmap(bmp.Width, bmp.Height))
                                    {
                                        using (var g = Graphics.FromImage(hb))
                                        {
                                            IntPtr hdc = g.GetHdc();
                                            try { PrintWindow(form.Handle, hdc, PW_CLIENTONLY | PW_RENDERFULLCONTENT); }
                                            finally { g.ReleaseHdc(hdc); }
                                        }
                                        hb.Save(Path.Combine(folder, name + "-info.png"), ImageFormat.Png);
                                    }
                                }
                                // The first drop-down on the page, open.
                                var drop = Find<DropDown>(form);
                                if (drop != null)
                                    using (var open = drop.RenderOpen())
                                        open.Save(Path.Combine(folder, name + "-dropdown.png"), ImageFormat.Png);
                            }
                        }
                        form.Close();
                    }
                }
            }
            return 0;
        }

        private static IEnumerable<T> FindAll<T>(Control root) where T : Control
        {
            foreach (Control c in root.Controls)
            {
                if (c is T t) yield return t;
                foreach (var inner in FindAll<T>(c)) yield return inner;
            }
        }

        private static T Find<T>(Control root) where T : Control
        {
            foreach (Control c in root.Controls)
            {
                if (c is T t) return t;
                var inner = Find<T>(c);
                if (inner != null) return inner;
            }
            return null;
        }

        /// <summary>Stands in for the tray app: real settings and monitors, nothing saved or applied.</summary>
        private sealed class Host : IAppHost
        {
            private readonly Settings _settings;
            private readonly ThumbnailStore _thumbs;
            private readonly EngineState _state = LoadState();

            private static EngineState LoadState()
            {
                var s = Json.TryRead<EngineState>(Paths.StateFile) ?? new EngineState();
                s.Normalize();
                return s;
            }

            public Host(Settings settings, ThumbnailStore thumbs) { _settings = settings; _thumbs = thumbs; }

            public Settings Settings => _settings;
            public ThumbnailStore Thumbnails => _thumbs;
            public bool Busy => false;
            public string StatusText() => "Earth as of 12:40\nNext check at 12:50";
            public AppliedRecord AppliedFor(string monitorId) => _state.FindApplied(monitorId);
            public List<MonitorInfo> CurrentMonitors() => Monitors.Enumerate();
            public void SaveSettings() { }
            public void ApplyScreens() { }
            public void IntervalChanged() { }
            public void ThemeChanged() { }
            public void QualityChanged() { }
            public void UpdateNow() { }
            public void Pause(TimeSpan? duration) { }
            public void Resume() { }
            public AppUpdateController AppUpdates { get; } = new AppUpdateController(a => a(), (path, backup) => { });
            public event Action StatusChanged { add { } remove { } }
        }
    }
}
