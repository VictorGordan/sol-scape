using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.Serialization;

namespace SolScape.Engine
{
    /// <summary>What a screen currently shows (so an unchanged image isn't downloaded again, even after a restart).</summary>
    [DataContract]
    internal sealed class AppliedRecord
    {
        [DataMember(Name = "monitor", Order = 0)] public string MonitorId;
        [DataMember(Name = "source", Order = 1)] public string SourceKey;
        [DataMember(Name = "time", Order = 2)] public string ImageTime;   // ISO 8601 UTC
        [DataMember(Name = "signature", Order = 3)] public string Signature;
        [DataMember(Name = "file", Order = 4)] public string File;
        [DataMember(Name = "appliedAt", Order = 5)] public string AppliedAt;

        public DateTime? ImageTimeUtc => Parse(ImageTime);
        public DateTime? AppliedAtUtc => Parse(AppliedAt);

        public static string Format(DateTime utc) => utc.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);

        private static DateTime? Parse(string s) =>
            DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var t)
                ? t : (DateTime?)null;

        public AppliedRecord Clone() => (AppliedRecord)MemberwiseClone();
    }

    /// <summary>The wallpaper a screen had before SolScape took over, restored when the screen is set to Off.</summary>
    [DataContract]
    internal sealed class OriginalRecord
    {
        [DataMember(Name = "monitor", Order = 0)] public string MonitorId;
        [DataMember(Name = "path", Order = 1)] public string Path;
    }

    /// <summary>%LOCALAPPDATA%\SolScape\state.json, owned by <see cref="WallpaperEngine"/>.</summary>
    [DataContract]
    internal sealed class EngineState
    {
        [DataMember(Name = "applied", Order = 0)] public List<AppliedRecord> Applied;
        [DataMember(Name = "originals", Order = 1)] public List<OriginalRecord> Originals;

        public void Normalize()
        {
            Applied = (Applied ?? new List<AppliedRecord>()).Where(a => a != null && !string.IsNullOrEmpty(a.MonitorId)).ToList();
            Originals = (Originals ?? new List<OriginalRecord>()).Where(o => o != null && !string.IsNullOrEmpty(o.MonitorId)).ToList();
        }

        public AppliedRecord FindApplied(string id) =>
            Applied.FirstOrDefault(a => string.Equals(a.MonitorId, id, StringComparison.OrdinalIgnoreCase));

        public void PutApplied(AppliedRecord r)
        {
            Applied.RemoveAll(a => string.Equals(a.MonitorId, r.MonitorId, StringComparison.OrdinalIgnoreCase));
            Applied.Add(r);
        }

        public void RemoveApplied(string id) =>
            Applied.RemoveAll(a => string.Equals(a.MonitorId, id, StringComparison.OrdinalIgnoreCase));

        public OriginalRecord FindOriginal(string id) =>
            Originals.FirstOrDefault(o => string.Equals(o.MonitorId, id, StringComparison.OrdinalIgnoreCase));
    }
}
