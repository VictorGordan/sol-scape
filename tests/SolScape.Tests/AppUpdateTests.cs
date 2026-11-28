using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using SolScape.Core;
using Xunit;

namespace SolScape.Tests
{
    /// <summary>Updating SolScape itself: versions, allowed hosts, the signed manifest and the downloaded installer.</summary>
    public class AppUpdateTests
    {
        private static readonly byte[] Manifest = Encoding.UTF8.GetBytes(
            "{ \"version\": \"1.1.0\", \"url\": \"https://github.com/o/r/releases/download/v1.1.0/SolScape-Setup.exe\", " +
            "\"sha256\": \"" + new string('a', 64) + "\", \"size\": 1234, \"notes\": \"New stuff\" }");

        private static (string publicXml, string signature) Sign(byte[] data)
        {
            using (var rsa = new RSACryptoServiceProvider(2048) { PersistKeyInCsp = false })
            {
                var sig = rsa.SignData(data, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
                return (rsa.ToXmlString(false), Convert.ToBase64String(sig));
            }
        }

        [Theory]
        [InlineData("1.0.0", "1.0.1", true)]
        [InlineData("1.2.0", "1.10.0", true)]
        [InlineData("1.2.0", "v2.0", true)]
        [InlineData("1.2.0", "1.2.0", false)]
        [InlineData("1.2.0", "1.1.9", false)]
        [InlineData("1.2.0", "nonsense", false)]
        public void Newer_versions_are_detected(string current, string offered, bool expected)
        {
            Assert.Equal(expected, AppUpdates.IsNewer(AppUpdates.ParseVersion(current), AppUpdates.ParseVersion(offered)));
        }

        [Theory]
        [InlineData("https://github.com/o/r/releases/latest/download/latest.json", false, true)]
        [InlineData("https://api.github.com/repos/o/r/releases", false, true)]
        [InlineData("https://objects.githubusercontent.com/github-production-release-asset/1", false, true)]
        [InlineData("https://release-assets.githubusercontent.com/github-production-release-asset/1", false, true)]
        [InlineData("https://GitHub.com/o/r", false, true)]
        [InlineData("http://github.com/o/r", false, false)]              // not HTTPS
        [InlineData("https://github.com:8443/o/r", false, false)]        // another port
        [InlineData("https://user@github.com/o/r", false, false)]
        [InlineData("https://github.com.example.com/o/r", false, false)]
        [InlineData("https://evilgithub.com/o/r", false, false)]
        [InlineData("https://raw.githubusercontent.com/o/r/main/x", false, false)]
        [InlineData("http://127.0.0.1:8765/latest.json", false, false)]  // loopback only for --update-url tests
        [InlineData("http://127.0.0.1:8765/latest.json", true, true)]
        [InlineData("http://localhost:8765/latest.json", true, true)]
        [InlineData("http://192.168.1.10:8765/latest.json", true, false)]
        [InlineData("ftp://github.com/o/r", true, false)]
        public void Only_GitHub_over_HTTPS_is_allowed(string url, bool testing, bool expected)
        {
            Assert.Equal(expected, AppUpdates.IsAllowedUrl(new Uri(url), testing));
        }

        [Fact]
        public void A_correctly_signed_manifest_verifies_and_parses()
        {
            var (key, sig) = Sign(Manifest);
            Assert.True(AppUpdates.VerifySignature(Manifest, sig, key));
            var m = AppUpdates.ParseManifest(Manifest);
            Assert.Equal("1.1.0", m.Version);
            Assert.Equal(1234, m.Size);
            Assert.Equal("New stuff", m.Notes);
            Assert.Null(AppUpdates.Validate(m, allowLoopbackHttp: false));
        }

        [Fact]
        public void A_tampered_manifest_is_rejected()
        {
            var (key, sig) = Sign(Manifest);
            var tampered = (byte[])Manifest.Clone();
            tampered[20] ^= 1;
            Assert.False(AppUpdates.VerifySignature(tampered, sig, key));
        }

        [Fact]
        public void A_signature_from_another_key_is_rejected()
        {
            var (_, sig) = Sign(Manifest);
            var (otherKey, _) = Sign(Manifest);
            Assert.False(AppUpdates.VerifySignature(Manifest, sig, otherKey));
            Assert.False(AppUpdates.VerifySignature(Manifest, "not base64!", otherKey));
            Assert.False(AppUpdates.VerifySignature(Manifest, "", otherKey));
        }

        [Fact]
        public void The_compiled_in_release_key_is_a_public_key()
        {
            using (var rsa = new RSACryptoServiceProvider { PersistKeyInCsp = false })
            {
                rsa.FromXmlString(Platform.ReleaseKey.PublicKeyXml);
                Assert.True(rsa.PublicOnly);
                Assert.True(rsa.KeySize >= 3072);
            }
        }

        [Fact]
        public void Insecure_or_incomplete_manifests_are_rejected()
        {
            var m = AppUpdates.ParseManifest(Manifest);
            m.Url = "http://example.com/setup.exe";
            Assert.NotNull(AppUpdates.Validate(m, false));
            Assert.NotNull(AppUpdates.Validate(m, true));     // http only for localhost testing
            m.Url = "https://example.com/setup.exe";
            Assert.NotNull(AppUpdates.Validate(m, false));    // HTTPS, but not GitHub
            m.Url = "http://127.0.0.1:8000/setup.exe";
            Assert.NotNull(AppUpdates.Validate(m, false));
            Assert.Null(AppUpdates.Validate(m, true));

            m = AppUpdates.ParseManifest(Manifest);
            m.Sha256 = "abc";
            Assert.NotNull(AppUpdates.Validate(m, false));
            m = AppUpdates.ParseManifest(Manifest);
            m.Size = AppUpdates.MaxInstallerBytes + 1;
            Assert.NotNull(AppUpdates.Validate(m, false));
            m = AppUpdates.ParseManifest(Manifest);
            m.Version = "latest";
            Assert.NotNull(AppUpdates.Validate(m, false));
            Assert.NotNull(AppUpdates.Validate(null, false));
            Assert.Null(AppUpdates.ParseManifest(Encoding.UTF8.GetBytes("<html>")));
        }

        [Fact]
        public void Downloaded_file_must_match_hash_and_size()
        {
            string path = Path.Combine(Path.GetTempPath(), "solscape_hash_test_" + Guid.NewGuid().ToString("N") + ".bin");
            File.WriteAllBytes(path, Encoding.UTF8.GetBytes("hello"));
            try
            {
                const string helloSha = "2cf24dba5fb0a30e26e83b2ac5b9e29e1b161e5c1fa7425e73043362938b9824";
                Assert.True(AppUpdates.FileMatches(path, helloSha.ToUpperInvariant(), 5));
                Assert.False(AppUpdates.FileMatches(path, helloSha, 6));
                Assert.False(AppUpdates.FileMatches(path, new string('0', 64), 5));
                Assert.False(AppUpdates.FileMatches(path + ".missing", helloSha, 5));
            }
            finally { File.Delete(path); }
        }

        [Fact]
        public void The_version_list_holds_published_older_versions_newest_first()
        {
            // Trimmed from api.github.com/repos/…/releases: unknown fields (nested ones too) are ignored.
            var json = Encoding.UTF8.GetBytes(@"[
              { ""tag_name"": ""v1.4.0"", ""draft"": false, ""prerelease"": false, ""assets"": [ { ""name"": ""latest.json"", ""size"": 300 } ] },
              { ""tag_name"": ""v1.3.0"", ""draft"": false, ""prerelease"": false, ""author"": { ""id"": 123456789 } },
              { ""tag_name"": ""v1.2.1"", ""draft"": false, ""prerelease"": false, ""body"": ""First \/ release"" },
              { ""tag_name"": ""v1.2.9"", ""draft"": true, ""prerelease"": false },
              { ""tag_name"": ""v1.2.8"", ""draft"": false, ""prerelease"": true },
              { ""tag_name"": ""nightly"", ""draft"": false, ""prerelease"": false },
              { ""tag_name"": ""v1.2.2"", ""draft"": false, ""prerelease"": false, ""id"": 2600000000 }
            ]");
            var releases = AppUpdates.ParseReleases(json);
            Assert.NotNull(releases);
            var older = AppUpdates.OlderVersions(releases, new Version(1, 3, 0));
            Assert.Equal(new[] { new Version(1, 2, 2), new Version(1, 2, 1) }, older);
            Assert.Null(AppUpdates.ParseReleases(Encoding.UTF8.GetBytes("{ not json")));
        }
    }
}
