using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;
using SolScape.Core;
using SolScape.Platform;

namespace SolScape
{
    internal static class Program
    {
        /// <summary>Makes sure only one SolScape runs; a second start just opens the first one's settings.</summary>
        public const string MutexName = "SolScape.SingleInstance";
        private const string ShowEventName = "SolScape.ShowSettings";

        public static string Version => Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "?";

        /// <summary>
        /// Flags:
        ///   --background               start silently in the tray (used by "Start with Windows")
        ///   --render-samples FOLDER    developer: render every source and framing for each screen into FOLDER, then
        ///                              exit (the wallpaper isn't touched; see Engine/DevTools.cs)
        ///   --ui-screenshots FOLDER    developer: render every settings page into FOLDER, then exit (see UI/UiScreenshots.cs)
        ///   --sample-time TIME         developer: with --render-samples, use the image of TIME (UTC) instead of the newest
        ///   --update-url URL           developer: read latest.json from URL instead of GitHub (still signature-checked;
        ///                              plain http only to this PC)
        /// </summary>
        [STAThread]
        private static void Main(string[] args)
        {
            bool background = args.Any(a => string.Equals(a, "--background", StringComparison.OrdinalIgnoreCase));
            int feed = Array.FindIndex(args, a => string.Equals(a, "--update-url", StringComparison.OrdinalIgnoreCase));
            if (feed >= 0 && feed + 1 < args.Length) AppUpdateClient.FeedOverride = args[feed + 1];
            int samples = Array.FindIndex(args, a => string.Equals(a, "--render-samples", StringComparison.OrdinalIgnoreCase));
            if (samples >= 0 && samples + 1 < args.Length)
            {
                int at = Array.FindIndex(args, a => string.Equals(a, "--sample-time", StringComparison.OrdinalIgnoreCase));
                DateTime? time = null;
                if (at >= 0 && at + 1 < args.Length &&
                    DateTime.TryParse(args[at + 1], System.Globalization.CultureInfo.InvariantCulture,
                        System.Globalization.DateTimeStyles.AssumeUniversal | System.Globalization.DateTimeStyles.AdjustToUniversal, out var t))
                    time = t;
                try { Environment.ExitCode = Engine.DevTools.RenderSamples(args[samples + 1], time); }
                catch (Exception ex) { LogError(ex); Environment.ExitCode = 2; }
                return;
            }

            int shots = Array.FindIndex(args, a => string.Equals(a, "--ui-screenshots", StringComparison.OrdinalIgnoreCase));
            if (shots >= 0 && shots + 1 < args.Length)
            {
                try { Environment.ExitCode = UI.UiScreenshots.Run(args[shots + 1]); }
                catch (Exception ex) { LogError(ex); Console.Error.WriteLine(ex); Environment.ExitCode = 2; }
                return;
            }

            using (var mutex = new Mutex(true, MutexName, out bool firstInstance))
            {
                if (!firstInstance)
                {
                    // Already running. A background start has nothing to do; anything else is the user opening the
                    // app, so show its settings window.
                    if (background) return;
                    try
                    {
                        Native.AllowSetForegroundWindow(-1);
                        using (var show = EventWaitHandle.OpenExisting(ShowEventName)) show.Set();
                    }
                    catch (Exception) { }
                    return;
                }

                Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
                Application.ThreadException += (s, e) => LogError(e.Exception);
                AppDomain.CurrentDomain.UnhandledException += (s, e) => LogError(e.ExceptionObject as Exception);
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);

                using (var show = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName))
                using (var app = new TrayApp(background, show))
                {
                    Application.Run(app);
                }
                GC.KeepAlive(mutex);
            }
        }

        /// <summary>Errors go to a local file only (%LOCALAPPDATA%\SolScape\error.log). Nothing is ever sent anywhere.</summary>
        public static void LogError(Exception ex)
        {
            if (ex == null) return;
            try
            {
                Directory.CreateDirectory(Paths.LocalDir);
                string path = Paths.ErrorLog;
                if (File.Exists(path) && new FileInfo(path).Length > 256 * 1024) File.Delete(path);
                File.AppendAllText(path, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {ex}\r\n\r\n");
            }
            catch (Exception) { }
        }
    }
}
