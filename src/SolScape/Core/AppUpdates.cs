using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Security.Cryptography;
using System.Text;

namespace SolScape.Core
{
    /// <summary>
    /// latest.json, published with every GitHub release next to the installer and its signature
    /// (latest.json.sig). Written and signed by release.ps1.
    /// </summary>
    [DataContract]
    public sealed class UpdateManifest
    {
        [DataMember(Name = "version")] public string Version;
        [DataMember(Name = "url")] public string Url;          // the installer
        [DataMember(Name = "sha256")] public string Sha256;    // of the installer, hex
        [DataMember(Name = "size")] public long Size;           // of the installer, bytes
        [DataMember(Name = "notes")] public string Notes;      // shown in Settings › General
    }

    /// <summary>One entry of GitHub's release list (api.github.com/repos/…/releases); everything else is ignored.</summary>
    [DataContract]
    public sealed class ReleaseInfo
    {
        [DataMember(Name = "tag_name")] public string Tag;
        [DataMember(Name = "draft")] public bool Draft;
        [DataMember(Name = "prerelease")] public bool Prerelease;
    }

    /// <summary>
    /// Pure logic of updating the app itself (not the wallpapers): versions, the hosts it may download from, signature
    /// and hash checks. The network part is in Platform/AppUpdateClient.
    /// </summary>
    public static class AppUpdates
    {
        public const long MaxManifestBytes = 64 * 1024;
        public const long MaxSignatureBytes = 16 * 1024;
        public const long MaxInstallerBytes = 50L * 1024 * 1024;
        public const long MaxReleaseListBytes = 8L * 1024 * 1024;

        /// <summary>
        /// GitHub, where the releases are published. Release downloads redirect from github.com to its download hosts
        /// (each redirect is checked against this list too).
        /// </summary>
        public static readonly string[] AllowedHosts =
        {
            "github.com",
            "api.github.com",                       // the list of releases, for going back to an older version
            "objects.githubusercontent.com",        // release downloads
            "release-assets.githubusercontent.com", // release downloads
        };

        /// <summary>
        /// HTTPS on the default port to one of <see cref="AllowedHosts"/>. With <paramref name="allowLoopbackHttp"/>
        /// (the --update-url test feed), also plain http to this PC.
        /// </summary>
        public static bool IsAllowedUrl(Uri uri, bool allowLoopbackHttp)
        {
            if (uri == null || !uri.IsAbsoluteUri) return false;
            if (allowLoopbackHttp && uri.IsLoopback && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)) return true;
            return uri.Scheme == Uri.UriSchemeHttps && uri.IsDefaultPort && string.IsNullOrEmpty(uri.UserInfo) &&
                   Array.Exists(AllowedHosts, h => string.Equals(h, uri.Host, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>Published versions older than <paramref name="current"/>, newest first (drafts and pre-releases left out).</summary>
        public static List<Version> OlderVersions(IEnumerable<ReleaseInfo> releases, Version current) =>
            (releases ?? Enumerable.Empty<ReleaseInfo>())
                .Where(r => r != null && !r.Draft && !r.Prerelease)
                .Select(r => ParseVersion(r.Tag))
                .Where(v => v != null && IsNewer(v, current))
                .Distinct()
                .OrderByDescending(v => v)
                .ToList();

        public static List<ReleaseInfo> ParseReleases(byte[] data)
        {
            try { return data == null ? null : Json.Parse<List<ReleaseInfo>>(data); }
            catch (Exception) { return null; }
        }

        /// <summary>Parses "1.2", "1.2.3" or "v1.2.3" into a three-part version; null when it isn't one.</summary>
        public static Version ParseVersion(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return null;
            text = text.Trim();
            if (text.StartsWith("v", StringComparison.OrdinalIgnoreCase)) text = text.Substring(1);
            if (!System.Version.TryParse(text, out var v)) return null;
            return new Version(v.Major, v.Minor, Math.Max(0, v.Build));
        }

        public static bool IsNewer(Version current, Version offered) =>
            current != null && offered != null && Normalize(offered) > Normalize(current);

        private static Version Normalize(Version v) => new Version(v.Major, v.Minor, Math.Max(0, v.Build));

        /// <summary>RSA (PKCS#1 v1.5) over SHA-256. <paramref name="signatureBase64"/> is the content of latest.json.sig.</summary>
        public static bool VerifySignature(byte[] data, string signatureBase64, string publicKeyXml)
        {
            if (data == null || string.IsNullOrWhiteSpace(signatureBase64) || string.IsNullOrWhiteSpace(publicKeyXml)) return false;
            try
            {
                byte[] sig = Convert.FromBase64String(signatureBase64.Trim());
                using (var rsa = new RSACryptoServiceProvider())
                {
                    rsa.PersistKeyInCsp = false;
                    rsa.FromXmlString(publicKeyXml);
                    return rsa.VerifyData(data, sig, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
                }
            }
            catch (FormatException) { return false; }
            catch (CryptographicException) { return false; }
        }

        /// <summary>Checks a signed manifest's content. Returns null when it's usable, otherwise why not.</summary>
        public static string Validate(UpdateManifest m, bool allowLoopbackHttp)
        {
            if (m == null) return "The update information couldn't be read.";
            if (ParseVersion(m.Version) == null) return "The update has no valid version number.";
            if (!Uri.TryCreate(m.Url, UriKind.Absolute, out var url)) return "The update has no download link.";
            if (!IsAllowedUrl(url, allowLoopbackHttp)) return "The update's download link isn't a secure GitHub link.";
            if (string.IsNullOrWhiteSpace(m.Sha256) || m.Sha256.Trim().Length != 64) return "The update has no checksum.";
            if (m.Size <= 0 || m.Size > MaxInstallerBytes) return "The update has an unexpected size.";
            return null;
        }

        public static UpdateManifest ParseManifest(byte[] data)
        {
            try { return data == null ? null : Json.Parse<UpdateManifest>(data); }
            catch (Exception) { return null; }
        }

        public static string Sha256Hex(Stream s)
        {
            using (var sha = SHA256.Create())
            {
                var hash = sha.ComputeHash(s);
                var sb = new StringBuilder(hash.Length * 2);
                foreach (var b in hash) sb.Append(b.ToString("x2"));
                return sb.ToString();
            }
        }

        public static bool FileMatches(string path, string sha256Hex, long size)
        {
            try
            {
                var fi = new FileInfo(path);
                if (!fi.Exists || fi.Length != size) return false;
                using (var f = File.OpenRead(path))
                    return string.Equals(Sha256Hex(f), sha256Hex?.Trim(), StringComparison.OrdinalIgnoreCase);
            }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }
    }
}
