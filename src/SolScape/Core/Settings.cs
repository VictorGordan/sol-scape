using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;

namespace SolScape.Core
{
    public static class SourceIds
    {
        public const string Off = "off";
        public const string Himawari = "himawari";
        public const string Eumetsat = "eumetsat";
        /// <summary>The Sun in visible light (NASA SDO/HMI).</summary>
        public const string Sun = "sun";
        /// <summary>The Moon at this hour: a NASA render, not a photograph.</summary>
        public const string Moon = "moon";
        public static readonly string[] All = { Himawari, Eumetsat, Sun, Moon, Off };
    }

    /// <summary>EUMETSAT image styles (Himawari has one).</summary>
    public static class StyleIds
    {
        public const string GeoColour = "geocolour";
        public const string TrueColour = "truecolour";
        public static readonly string[] All = { GeoColour, TrueColour };
    }

    public static class PresetIds
    {
        public const string Whole = "whole";
        public const string Fill = "fill";
        public const string Horizon = "horizon";
        public const string Custom = "custom";
        public static readonly string[] All = { Whole, Fill, Horizon, Custom };
    }

    public static class ThemeIds
    {
        public const string Aegean = "aegean";
        public const string Olive = "olive";
        public const string Terracotta = "terracotta";
        public const string Bronze = "bronze";
        public const string Wine = "winedark"; // the theme's first name, kept so saved settings still match
        /// <summary>The theme of a fresh install, and of the exe's own icon (assets/icon/solscape.ico).</summary>
        public const string Default = Terracotta;
        public static readonly string[] All = { Terracotta, Aegean, Olive, Bronze, Wine };
    }

    /// <summary>What one screen shows and how the Earth is framed on it.</summary>
    [DataContract]
    public sealed class ScreenConfig
    {
        /// <summary>The monitor's device path (as Windows' per-monitor wallpaper API names it).</summary>
        [DataMember(Name = "id", Order = 0)] public string Id;
        /// <summary>Friendly name, remembered so a disconnected screen can still be recognised in the file.</summary>
        [DataMember(Name = "name", Order = 1)] public string Name;
        [DataMember(Name = "source", Order = 2)] public string Source;
        [DataMember(Name = "style", Order = 3)] public string Style;
        [DataMember(Name = "preset", Order = 4)] public string Preset;
        /// <summary>Custom framing: the Earth's diameter in % of the screen's height.</summary>
        [DataMember(Name = "size", Order = 5)] public double Size;
        /// <summary>Custom framing: the Earth's centre, moved right by this % of the screen's width.</summary>
        [DataMember(Name = "offsetX", Order = 6)] public double OffsetX;
        /// <summary>Custom framing: the Earth's centre, moved down by this % of the screen's height.</summary>
        [DataMember(Name = "offsetY", Order = 7)] public double OffsetY;
        /// <summary>Print the satellite and the image time in a corner of the wallpaper.</summary>
        [DataMember(Name = "caption", Order = 8)] public bool Caption;

        public static ScreenConfig CreateDefault(string id, string name) => new ScreenConfig
        {
            Id = id,
            Name = name,
            Source = SourceIds.Himawari,
            Style = StyleIds.GeoColour,
            Preset = PresetIds.Whole,
            Size = Framing.WholeEarthPercent,
        };

        public bool Enabled => Source != SourceIds.Off;

        /// <summary>Identifies the image feed: "himawari", "eumetsat-geocolour", "eumetsat-truecolour".</summary>
        public string SourceKey => Source == SourceIds.Eumetsat ? Source + "-" + Style : Source;

        public void Normalize()
        {
            if (Array.IndexOf(SourceIds.All, Source) < 0) Source = SourceIds.Himawari;
            if (Array.IndexOf(StyleIds.All, Style) < 0) Style = StyleIds.GeoColour;
            if (Array.IndexOf(PresetIds.All, Preset) < 0) Preset = PresetIds.Whole;
            if (double.IsNaN(Size) || Size <= 0) Size = Framing.WholeEarthPercent;
            Size = Clamp(Size, Framing.MinSize, Framing.MaxSize);
            OffsetX = Clamp(double.IsNaN(OffsetX) ? 0 : OffsetX, -Framing.MaxOffset, Framing.MaxOffset);
            OffsetY = Clamp(double.IsNaN(OffsetY) ? 0 : OffsetY, -Framing.MaxOffset, Framing.MaxOffset);
        }

        public ScreenConfig Clone() => (ScreenConfig)MemberwiseClone();

        /// <summary>Copies what is shown and how (not which screen it is).</summary>
        public void CopyLookFrom(ScreenConfig o)
        {
            Source = o.Source; Style = o.Style; Preset = o.Preset;
            Size = o.Size; OffsetX = o.OffsetX; OffsetY = o.OffsetY; Caption = o.Caption;
        }

        /// <summary>Everything that changes the rendered picture; equal signatures render identically.</summary>
        public string Signature
        {
            get
            {
                var c = CultureInfo.InvariantCulture;
                string framing = Preset == PresetIds.Custom
                    ? string.Format(c, "{0:0.###}/{1:0.###}/{2:0.###}", Size, OffsetX, OffsetY)
                    : Preset;
                return string.Join("|", SourceKey, framing, Caption ? "caption" : "plain");
            }
        }

        private static double Clamp(double v, double min, double max) => v < min ? min : v > max ? max : v;
    }

    /// <summary>User settings, stored as %APPDATA%\SolScape\settings.json.</summary>
    /// <remarks>
    /// The serializer doesn't run constructors, so every field's default must be its zero value (false, 0, null)
    /// or be filled in by <see cref="Normalize"/>.
    /// </remarks>
    [DataContract]
    public sealed class Settings
    {
        public const int DefaultInterval = 10;
        public static readonly int[] Intervals = { 10, 15, 20, 30, 60, 120, 180 };
        private const string Forever = "forever";

        [DataMember(Name = "version", Order = 0)] public int Version;
        [DataMember(Name = "theme", Order = 1)] public string ThemeId;
        /// <summary>How often to look for a newer image.</summary>
        [DataMember(Name = "intervalMinutes", Order = 2)] public int IntervalMinutes;
        [DataMember(Name = "updateInFullscreen", Order = 3)] public bool UpdateInFullscreen;
        [DataMember(Name = "updateOnBatterySaver", Order = 4)] public bool UpdateOnBatterySaver;
        /// <summary>EUMETSAT as PNG instead of JPEG (about ten times the data).</summary>
        [DataMember(Name = "losslessDownloads", Order = 5)] public bool LosslessDownloads;
        /// <summary>Leave Windows' wallpaper JPEG recompression (quality 85) alone instead of raising it to 100.</summary>
        [DataMember(Name = "letWindowsCompress", Order = 6)] public bool LetWindowsCompress;
        /// <summary>ISO 8601 UTC time, "forever", or null when not paused.</summary>
        [DataMember(Name = "pausedUntil", Order = 7)] public string PausedUntil;
        [DataMember(Name = "screens", Order = 8)] public List<ScreenConfig> Screens;

        /// <summary>True when there was no settings file yet (first start).</summary>
        public bool IsNew { get; private set; }

        public static string FilePath => Path.Combine(Paths.DataDir, "settings.json");

        public static Settings Load() => Load(FilePath);

        public static Settings Load(string path)
        {
            var s = Json.TryRead<Settings>(path);
            bool isNew = s == null && !File.Exists(path);
            s = s ?? new Settings();
            s.Normalize();
            s.IsNew = isNew;
            return s;
        }

        public void Save() => Json.Write(FilePath, this);

        public Settings Clone()
        {
            var copy = Json.Clone(this);
            copy.Normalize();
            return copy;
        }

        public void Normalize()
        {
            Version = 1;
            if (Array.IndexOf(ThemeIds.All, ThemeId) < 0) ThemeId = ThemeIds.Default;
            if (Array.IndexOf(Intervals, IntervalMinutes) < 0) IntervalMinutes = DefaultInterval;
            if (PausedUntil != null && PausedUntil != Forever && ParseTime(PausedUntil) == null) PausedUntil = null;

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            Screens = (Screens ?? new List<ScreenConfig>())
                .Where(c => c != null && !string.IsNullOrEmpty(c.Id) && seen.Add(c.Id))
                .ToList();
            foreach (var c in Screens) c.Normalize();
        }

        public ScreenConfig FindScreen(string id) =>
            Screens.FirstOrDefault(c => string.Equals(c.Id, id, StringComparison.OrdinalIgnoreCase));

        /// <summary>The screen's settings; a new screen gets the defaults (and is remembered).</summary>
        public ScreenConfig ScreenFor(string id, string name)
        {
            var c = FindScreen(id);
            if (c == null)
            {
                c = ScreenConfig.CreateDefault(id, name);
                Screens.Add(c);
            }
            else if (!string.IsNullOrEmpty(name))
            {
                c.Name = name;
            }
            return c;
        }

        /// <summary>Replaces the stored settings of <paramref name="c"/>'s screen with a copy of it.</summary>
        public void PutScreen(ScreenConfig c)
        {
            int i = Screens.FindIndex(x => string.Equals(x.Id, c.Id, StringComparison.OrdinalIgnoreCase));
            var copy = c.Clone();
            copy.Normalize();
            if (i >= 0) Screens[i] = copy; else Screens.Add(copy);
        }

        // ---------------- pause ----------------

        public bool IsPaused(DateTime nowUtc) => PausedUntil == Forever || (ParseTime(PausedUntil) is DateTime t && t > nowUtc);

        /// <summary>When a timed pause ends (UTC); null when not paused or paused until resumed.</summary>
        public DateTime? PauseEndsUtc => ParseTime(PausedUntil);

        public bool PausedForever => PausedUntil == Forever;

        public void Pause(TimeSpan? duration, DateTime nowUtc) =>
            PausedUntil = duration == null ? Forever : (nowUtc + duration.Value).ToString("o", CultureInfo.InvariantCulture);

        public void Resume() => PausedUntil = null;

        private static DateTime? ParseTime(string s)
        {
            if (string.IsNullOrEmpty(s) || s == Forever) return null;
            return DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var t)
                ? t
                : (DateTime?)null;
        }
    }
}
