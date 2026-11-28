using System;
using System.IO;
using System.Text;
using SolScape.Core;
using Xunit;

namespace SolScape.Tests
{
    public class SettingsTests
    {
        [Fact]
        public void EmptyFile_GetsDefaults()
        {
            var s = Json.Parse<Settings>(Encoding.UTF8.GetBytes("{}"));
            s.Normalize();
            Assert.Equal(ThemeIds.Terracotta, s.ThemeId);
            Assert.Equal(Settings.DefaultInterval, s.IntervalMinutes);
            Assert.False(s.UpdateInFullscreen);
            Assert.False(s.LetWindowsCompress);
            Assert.Empty(s.Screens);
            Assert.False(s.IsPaused(DateTime.UtcNow));
        }

        [Fact]
        public void MissingFile_IsNew()
        {
            string path = Path.Combine(Path.GetTempPath(), "solscape-test-" + Guid.NewGuid().ToString("N") + ".json");
            var s = Settings.Load(path);
            Assert.True(s.IsNew);
            Assert.Equal(ThemeIds.Default, s.ThemeId);
        }

        [Fact]
        public void InvalidValues_AreRepaired()
        {
            var json = "{\"theme\":\"neon\",\"intervalMinutes\":7,\"pausedUntil\":\"soon\",\"screens\":[" +
                       "{\"id\":\"a\",\"source\":\"mars\",\"preset\":\"zoom\",\"size\":5000,\"offsetX\":-9999}," +
                       "{\"id\":\"A\",\"source\":\"himawari\"},null,{\"source\":\"himawari\"}]}";
            var s = Json.Parse<Settings>(Encoding.UTF8.GetBytes(json));
            s.Normalize();
            Assert.Equal(ThemeIds.Default, s.ThemeId);
            Assert.Equal(10, s.IntervalMinutes);
            Assert.Null(s.PausedUntil);
            var c = Assert.Single(s.Screens); // duplicate id (case-insensitive), null and id-less entries dropped
            Assert.Equal(SourceIds.Himawari, c.Source);
            Assert.Equal(PresetIds.Whole, c.Preset);
            Assert.Equal(Framing.MaxSize, c.Size);
            Assert.Equal(-Framing.MaxOffset, c.OffsetX);
            Assert.Equal(StyleIds.GeoColour, c.Style);
        }

        [Fact]
        public void RoundTrip_KeepsEverything()
        {
            var s = Json.Parse<Settings>(Encoding.UTF8.GetBytes("{}"));
            s.Normalize();
            s.ThemeId = ThemeIds.Olive;
            s.IntervalMinutes = 30;
            s.LosslessDownloads = true;
            var c = s.ScreenFor(@"\\?\DISPLAY#ABC#1", "DELL");
            c.Source = SourceIds.Eumetsat;
            c.Style = StyleIds.TrueColour;
            c.Preset = PresetIds.Custom;
            c.Size = 123.5;
            c.OffsetY = -20;
            c.Caption = true;

            var copy = s.Clone();
            Assert.Equal(ThemeIds.Olive, copy.ThemeId);
            Assert.Equal(30, copy.IntervalMinutes);
            Assert.True(copy.LosslessDownloads);
            var cc = copy.FindScreen(@"\\?\display#abc#1");
            Assert.NotNull(cc);
            Assert.Equal(c.Signature, cc.Signature);
            Assert.Equal("DELL", cc.Name);
            Assert.NotSame(c, cc);
        }

        [Fact]
        public void ScreenFor_AddsDefaultsOnce()
        {
            var s = Json.Parse<Settings>(Encoding.UTF8.GetBytes("{}"));
            s.Normalize();
            var a = s.ScreenFor("x", "One");
            var b = s.ScreenFor("X", "One renamed");
            Assert.Same(a, b);
            Assert.Single(s.Screens);
            Assert.Equal("One renamed", a.Name);
            Assert.Equal(SourceIds.Himawari, a.Source);
            Assert.Equal(PresetIds.Whole, a.Preset);
        }

        [Fact]
        public void Signature_ChangesWithTheLookOnly()
        {
            var a = ScreenConfig.CreateDefault("a", "A");
            var b = ScreenConfig.CreateDefault("b", "B");
            Assert.Equal(a.Signature, b.Signature);

            b.Size = 50; // ignored while a preset is in use
            Assert.Equal(a.Signature, b.Signature);

            b.Preset = PresetIds.Custom;
            Assert.NotEqual(a.Signature, b.Signature);

            a.CopyLookFrom(b);
            Assert.Equal(a.Signature, b.Signature);
            Assert.Equal("a", a.Id);

            var e = ScreenConfig.CreateDefault("e", "E");
            e.Source = SourceIds.Eumetsat;
            var f = e.Clone();
            f.Style = StyleIds.TrueColour;
            Assert.NotEqual(e.Signature, f.Signature);
            Assert.Equal("eumetsat-truecolour", f.SourceKey);
        }

        [Fact]
        public void Pause_ForAWhileAndForever()
        {
            var s = Json.Parse<Settings>(Encoding.UTF8.GetBytes("{}"));
            s.Normalize();
            var now = new DateTime(2026, 11, 20, 12, 0, 0, DateTimeKind.Utc);
            s.Pause(TimeSpan.FromHours(1), now);
            Assert.True(s.IsPaused(now.AddMinutes(59)));
            Assert.False(s.IsPaused(now.AddMinutes(61)));
            Assert.Equal(now.AddHours(1), s.PauseEndsUtc);

            var copy = s.Clone();
            Assert.Equal(now.AddHours(1), copy.PauseEndsUtc);

            s.Pause(null, now);
            Assert.True(s.PausedForever);
            Assert.True(s.IsPaused(now.AddYears(1)));
            Assert.Null(s.PauseEndsUtc);

            s.Resume();
            Assert.False(s.IsPaused(now));
        }
    }
}
