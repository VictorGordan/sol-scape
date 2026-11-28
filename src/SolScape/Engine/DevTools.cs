using System;
using System.Diagnostics;
using System.IO;
using SolScape.Core;
using SolScape.Platform;
using SolScape.Sources;

namespace SolScape.Engine
{
    /// <summary>Developer helpers, reached through command-line flags. They never change the wallpaper.</summary>
    internal static class DevTools
    {
        /// <summary>
        /// <c>SolScape.exe --render-samples &lt;folder&gt;</c>: renders every source with every framing preset for each
        /// connected screen into PNG files (plus samples.log with timings and sizes). Exit code 0 when all worked.
        /// <c>--sample-time 2026-11-20T03:00Z</c> renders an older image instead of the newest (e.g. a daytime one).
        /// </summary>
        public static int RenderSamples(string folder, DateTime? timeUtc = null)
        {
            Directory.CreateDirectory(folder);
            string log = Path.Combine(folder, "samples.log");
            int failures = 0;
            using (var writer = new StreamWriter(log, false))
            using (var http = new SecureHttp())
            {
                var monitors = Monitors.Enumerate();
                foreach (var m in monitors)
                    writer.WriteLine($"screen {m.Number}: {m.Describe()}  bounds {m.Bounds}  work {m.WorkArea}  id {m.Id}");

                foreach (var src in ImageSource.All)
                {
                    DateTime time;
                    try { time = timeUtc ?? src.FetchLatest(http); }
                    catch (Exception ex) { writer.WriteLine($"{src.Key}: latest failed: {ex.Message}"); failures++; continue; }
                    writer.WriteLine($"{src.Key}: latest {time:yyyy-MM-dd HH:mm} UTC");

                    foreach (var m in monitors)
                    {
                        foreach (var preset in new[] { PresetIds.Whole, PresetIds.Fill, PresetIds.Horizon })
                        {
                            var c = ScreenConfig.CreateDefault(m.Id, m.FriendlyName);
                            c.Source = src.Key.StartsWith(SourceIds.Eumetsat, StringComparison.Ordinal) ? SourceIds.Eumetsat : src.Key;
                            c.Style = src.Key == ImageSource.EumetsatTrueColour.Key ? StyleIds.TrueColour : StyleIds.GeoColour;
                            c.Preset = preset;
                            c.Caption = preset == PresetIds.Whole;
                            string file = Path.Combine(folder, $"screen{m.Number}-{src.Key}-{preset}.png");
                            var sw = Stopwatch.StartNew();
                            try
                            {
                                WallpaperEngine.RenderToFile(http, m, c, src, time, false, file);
                                writer.WriteLine($"  {Path.GetFileName(file)}: {sw.ElapsedMilliseconds} ms, {new FileInfo(file).Length / 1024} KB");
                            }
                            catch (Exception ex)
                            {
                                failures++;
                                writer.WriteLine($"  {Path.GetFileName(file)}: FAILED {ex}");
                            }
                            writer.Flush();
                        }
                    }
                }
            }
            return failures == 0 ? 0 : 1;
        }
    }
}
