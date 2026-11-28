using System;
using System.IO;
using System.Runtime.Serialization;

namespace SolScape.Core
{
    /// <summary>
    /// Written just before SolScape runs a downloaded installer, read once by the copy that setup starts: which version
    /// it came from (to say "Updated from … to …") and whether the settings window was open (to open it again).
    /// The wallpapers need nothing handed over: state.json already survives restarts.
    /// </summary>
    [DataContract]
    public sealed class UpdateHandover
    {
        /// <summary>Older than this, it's left over from an update that never finished: ignored.</summary>
        public static readonly TimeSpan MaxAge = TimeSpan.FromMinutes(10);

        [DataMember(Name = "fromVersion", Order = 0)] public string FromVersion;
        [DataMember(Name = "settingsPage", Order = 1)] public string SettingsPage;   // null: the window was closed
        [DataMember(Name = "writtenUtc", Order = 2)] public DateTime WrittenUtc;

        public static string FilePath => Path.Combine(Paths.LocalDir, "update-handover.json");

        public void Write() => Json.Write(FilePath, this);

        /// <summary>Reads and deletes the handover; null when there is none, or it's stale or unreadable.</summary>
        public static UpdateHandover Take(DateTime nowUtc) => Take(FilePath, nowUtc);

        public static UpdateHandover Take(string path, DateTime nowUtc)
        {
            var h = Json.TryRead<UpdateHandover>(path);
            Discard(path);
            if (h == null || nowUtc - h.WrittenUtc > MaxAge || h.WrittenUtc > nowUtc + TimeSpan.FromMinutes(1)) return null;
            return h;
        }

        public static void Discard() => Discard(FilePath);

        private static void Discard(string path)
        {
            try { File.Delete(path); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }
}
