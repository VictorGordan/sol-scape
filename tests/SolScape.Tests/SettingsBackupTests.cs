using System;
using System.IO;
using System.Linq;
using SolScape.Core;
using Xunit;

namespace SolScape.Tests
{
    /// <summary>Going back to an older version and coming back: the settings backup, and the handover after an update.</summary>
    public class SettingsBackupTests : IDisposable
    {
        private static readonly Version V100 = new Version(1, 0, 0), V110 = new Version(1, 1, 0);
        private readonly string _data = Path.Combine(Path.GetTempPath(), "solscape-backup-test-" + Guid.NewGuid().ToString("N"));

        public SettingsBackupTests() => Directory.CreateDirectory(_data);

        public void Dispose()
        {
            try { Directory.Delete(_data, true); } catch (IOException) { }
        }

        private string P(params string[] parts) => Path.Combine(new[] { _data }.Concat(parts).ToArray());
        private void Write(string text, params string[] parts)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(P(parts)));
            File.WriteAllText(P(parts), text);
        }

        [Fact]
        public void Filling_missing_keys_keeps_existing_and_unknown_keys()
        {
            Write("﻿{ \"interval\": 10, \"futureThing\": [1, 2] }", "a.json");   // with a BOM, like Notepad saves
            Write("{ \"interval\": 30, \"theme\": \"olive\", \"pausedUntil\": null, \"nested\": { \"x\": \"y\" } }", "b.json");
            Assert.Equal(3, Json.FillMissingKeys(P("a.json"), P("b.json")));
            var text = File.ReadAllText(P("a.json"));
            Assert.Contains("\"interval\": 10", text);
            Assert.Contains("futureThing", text);
            Assert.Contains("\"theme\": \"olive\"", text);
            Assert.Contains("\"pausedUntil\": null", text);
            Assert.Contains("\"x\": \"y\"", text);
            Assert.Equal(0, Json.FillMissingKeys(P("a.json"), P("b.json")));          // nothing left to add
            Assert.Equal(0, Json.FillMissingKeys(P("a.json"), P("missing.json")));
        }

        [Fact]
        public void Coming_back_restores_what_the_older_version_dropped_and_keeps_its_changes()
        {
            Write(@"{ ""interval"": 30, ""theme"": ""olive"", ""newerSetting"": true }", "settings.json");
            SettingsBackup.Create(_data, V110);

            // In 1.0.0: saved without the key it doesn't know, and the interval changed.
            Write(@"{ ""interval"": 10, ""theme"": ""olive"" }", "settings.json");

            // Still on the older version: the backup waits.
            Assert.Empty(SettingsBackup.RestoreDue(_data, V100));
            Assert.True(Directory.Exists(P("backups", "1.1.0")));

            // Back on 1.1.0 (or newer).
            Assert.Equal(new[] { V110 }, SettingsBackup.RestoreDue(_data, new Version(1, 1, 1)));
            var text = File.ReadAllText(P("settings.json"));
            Assert.Contains("\"interval\": 10", text);         // changed in 1.0.0: carried over
            Assert.Contains("\"newerSetting\": true", text);  // unknown to 1.0.0: restored
            Assert.False(Directory.Exists(P("backups")));     // used up
        }

        [Fact]
        public void The_real_settings_survive_a_backup_round_trip()
        {
            var s = Settings.Load(P("settings.json"));
            s.IntervalMinutes = 30;
            Json.Write(P("settings.json"), s);
            var before = File.ReadAllText(P("settings.json"));
            SettingsBackup.Create(_data, V110);
            SettingsBackup.RestoreDue(_data, V110);
            Assert.Equal(before, File.ReadAllText(P("settings.json")));
            Assert.Equal(30, Settings.Load(P("settings.json")).IntervalMinutes);
        }

        [Fact]
        public void Several_backups_merge_newest_first()
        {
            Write(@"{ ""a"": 5 }", "backups", "1.0.0", "settings.json");
            Write(@"{ ""a"": 9, ""b"": true }", "backups", "1.1.0", "settings.json");
            Write(@"{ ""a"": 2, ""c"": 1 }", "backups", "2.0.0", "settings.json");   // newer than us: kept
            Write(@"{ ""interval"": 10 }", "settings.json");
            Assert.Equal(new[] { V110, V100 }, SettingsBackup.RestoreDue(_data, V110));
            var text = File.ReadAllText(P("settings.json"));
            Assert.Contains("\"a\": 9", text);
            Assert.Contains("\"b\": true", text);
            Assert.DoesNotContain("\"c\"", text);
            Assert.True(Directory.Exists(P("backups", "2.0.0")));
        }

        [Fact]
        public void A_new_backup_of_the_same_version_replaces_the_old_one()
        {
            Write(@"{ ""interval"": 10 }", "settings.json");
            SettingsBackup.Create(_data, V110);
            Write(@"{ ""interval"": 20 }", "settings.json");
            SettingsBackup.Create(_data, V110);
            Assert.Contains("20", File.ReadAllText(P("backups", "1.1.0", "settings.json")));
        }

        [Fact]
        public void The_handover_is_read_once_and_only_while_fresh()
        {
            string path = P("update-handover.json");
            var now = new DateTime(2026, 11, 28, 12, 0, 0, DateTimeKind.Utc);
            Json.Write(path, new UpdateHandover { FromVersion = "1.0.0", SettingsPage = "General", WrittenUtc = now });

            var h = UpdateHandover.Take(path, now + TimeSpan.FromMinutes(1));
            Assert.Equal("1.0.0", h.FromVersion);
            Assert.Equal("General", h.SettingsPage);
            Assert.False(File.Exists(path));
            Assert.Null(UpdateHandover.Take(path, now));   // used up

            Json.Write(path, new UpdateHandover { FromVersion = "1.0.0", WrittenUtc = now });
            Assert.Null(UpdateHandover.Take(path, now + UpdateHandover.MaxAge + TimeSpan.FromMinutes(1)));
            Assert.False(File.Exists(path));               // a stale one is cleared too
        }
    }
}
