using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace SolScape.Core
{
    /// <summary>
    /// Going back to an older version: an optional copy of settings.json, kept in
    /// %APPDATA%\SolScape\backups\&lt;version it was made by&gt;\. Older versions drop the settings they don't know when
    /// they save. Once a version at least as new as the backup runs, it puts those back; everything the older version
    /// kept, including changes made there, stays as it is. Then the backup is deleted.
    /// </summary>
    public static class SettingsBackup
    {
        public const string SettingsFile = "settings.json";

        public static string Root(string dataDir) => Path.Combine(dataDir, "backups");

        /// <summary>Copies settings.json into backups\&lt;version&gt;\ (replacing an older backup of that version).</summary>
        public static void Create(string dataDir, Version version)
        {
            string dir = Path.Combine(Root(dataDir), version.ToString());
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
            Directory.CreateDirectory(dir);
            string settings = Path.Combine(dataDir, SettingsFile);
            if (File.Exists(settings)) File.Copy(settings, Path.Combine(dir, SettingsFile));
        }

        /// <summary>
        /// Merges every backup made by <paramref name="current"/> or an older version back in, newest first, and
        /// deletes it. Backups of newer versions are kept for when that version comes back. Returns the merged versions.
        /// </summary>
        public static List<Version> RestoreDue(string dataDir, Version current)
        {
            var merged = new List<Version>();
            string root = Root(dataDir);
            if (current == null || !Directory.Exists(root)) return merged;

            var due = Directory.GetDirectories(root)
                .Select(d => (Dir: d, Version: AppUpdates.ParseVersion(Path.GetFileName(d))))
                .Where(b => b.Version != null && !AppUpdates.IsNewer(current, b.Version))
                .OrderByDescending(b => b.Version)
                .ToList();
            foreach (var (dir, version) in due)
            {
                string from = Path.Combine(dir, SettingsFile);
                string target = Path.Combine(dataDir, SettingsFile);
                if (File.Exists(from))
                {
                    if (!File.Exists(target)) File.Copy(from, target);
                    else Json.FillMissingKeys(target, from);
                }
                Directory.Delete(dir, true);
                merged.Add(version);
            }
            if (Directory.GetFileSystemEntries(root).Length == 0) Directory.Delete(root);
            return merged;
        }
    }
}
