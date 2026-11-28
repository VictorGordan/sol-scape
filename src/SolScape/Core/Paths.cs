using System;
using System.IO;

namespace SolScape.Core
{
    /// <summary>Where SolScape keeps its files. Nothing is written anywhere else.</summary>
    public static class Paths
    {
        /// <summary>%APPDATA%\SolScape: settings.json (roams with the user profile).</summary>
        public static string DataDir =>
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SolScape");

        /// <summary>%LOCALAPPDATA%\SolScape: rendered wallpapers, preview thumbnails, state and the error log.</summary>
        public static string LocalDir =>
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SolScape");

        public static string WallpaperDir => Path.Combine(LocalDir, "wallpapers");
        public static string CacheDir => Path.Combine(LocalDir, "cache");
        public static string StateFile => Path.Combine(LocalDir, "state.json");
        public static string ErrorLog => Path.Combine(LocalDir, "error.log");
    }
}
