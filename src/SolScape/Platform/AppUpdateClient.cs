using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Cache;
using System.Reflection;
using System.Text;
using System.Threading;
using SolScape.Core;

namespace SolScape.Platform
{
    /// <summary>
    /// Updating SolScape itself, the only network code besides Sources/SecureHttp. It runs solely when the user presses
    /// "Check for a new version" / "Install" or opens the version list: it downloads latest.json + its signature from
    /// the project's GitHub releases (or the list of releases from GitHub's API) and, if asked, the installer.
    /// <list type="bullet">
    /// <item>HTTPS only, TLS 1.2 or newer, normal certificate validation (never overridden);</item>
    /// <item>only GitHub's hosts (<see cref="AppUpdates.AllowedHosts"/>): redirects are followed by hand, each one
    /// checked against that list;</item>
    /// <item>no kept-alive connections, no cookies, no caching; a generic user agent; nothing about the user or the PC is sent.</item>
    /// </list>
    /// </summary>
    internal static class AppUpdateClient
    {
        private const string Placeholder = "OWNER/sol-scape";
        private const int TimeoutMs = 15000;
        private const int MaxRedirects = 5;

        static AppUpdateClient()
        {
            // As in SecureHttp: TLS 1.2 and 1.3 only (1.3 where Windows supports it).
            try { ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12 | SecurityProtocolType.Tls13; }
            catch (NotSupportedException) { ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12; }
        }

        /// <summary>Set by the developer flag --update-url (testing against a local server).</summary>
        public static string FeedOverride { get; set; }

        public static Version CurrentVersion
        {
            get
            {
                var v = typeof(AppUpdateClient).Assembly.GetName().Version;
                return new Version(v.Major, v.Minor, Math.Max(0, v.Build));
            }
        }

        /// <summary>"owner/repo" baked in at build time (csproj UpdateRepo); null when this build has none.</summary>
        public static string Repo
        {
            get
            {
                var repo = typeof(AppUpdateClient).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
                    .FirstOrDefault(a => a.Key == "UpdateRepo")?.Value;
                return string.IsNullOrWhiteSpace(repo) || repo == Placeholder ? null : repo.Trim();
            }
        }

        public static bool IsConfigured => FeedOverride != null || Repo != null;

        private static bool Testing => FeedOverride != null;

        private static string ManifestUrl => FeedOverride ??
            $"https://github.com/{Repo}/releases/latest/download/latest.json";

        /// <summary>Going back needs the real GitHub releases (not a --update-url test feed).</summary>
        public static bool CanGoBack => Repo != null && !Testing;

        /// <summary>Downloads and verifies latest.json. Throws <see cref="UpdateException"/> with a readable message.</summary>
        public static UpdateManifest FetchManifest(CancellationToken ct)
        {
            if (!IsConfigured) throw new UpdateException("Updates aren't set up in this build.");
            return FetchManifest(ManifestUrl, "No release has been published yet.", ct);
        }

        /// <summary>
        /// The signed latest.json published with release v<paramref name="version"/>, for going back to it. Its signature
        /// and its version must match, like for an update.
        /// </summary>
        public static UpdateManifest FetchManifest(Version version, CancellationToken ct)
        {
            if (!CanGoBack) throw new UpdateException("Going back to older versions isn't available in this build.");
            var m = FetchManifest($"https://github.com/{Repo}/releases/download/v{version}/latest.json",
                $"Version {version} can't be installed from here.", ct);
            if (AppUpdates.ParseVersion(m.Version) != version)
                throw new UpdateException($"The files published for {version} are for another version, so they were ignored.");
            return m;
        }

        /// <summary>The published releases (GitHub's API; only tags and flags are read).</summary>
        public static List<ReleaseInfo> ListReleases(CancellationToken ct)
        {
            if (!CanGoBack) throw new UpdateException("Going back to older versions isn't available in this build.");
            byte[] data = Get($"https://api.github.com/repos/{Repo}/releases?per_page=100", AppUpdates.MaxReleaseListBytes, null, ct,
                accept: "application/vnd.github+json", notFound: "No release has been published yet.");
            return AppUpdates.ParseReleases(data) ?? throw new UpdateException("GitHub's list of versions couldn't be read.");
        }

        private static UpdateManifest FetchManifest(string url, string notFound, CancellationToken ct)
        {
            byte[] manifest = Get(url, AppUpdates.MaxManifestBytes, null, ct, notFound: notFound);
            byte[] sig = Get(url + ".sig", AppUpdates.MaxSignatureBytes, null, ct, notFound: notFound);

            if (!AppUpdates.VerifySignature(manifest, Encoding.ASCII.GetString(sig), ReleaseKey.PublicKeyXml))
                throw new UpdateException("The update information isn't signed by SolScape's release key, so it was ignored.");

            var m = AppUpdates.ParseManifest(manifest);
            string problem = AppUpdates.Validate(m, Testing);
            if (problem != null) throw new UpdateException(problem);
            return m;
        }

        /// <summary>Downloads the installer into %TEMP% and checks its size and SHA-256 against the signed manifest.</summary>
        public static string DownloadInstaller(UpdateManifest m, Action<int> progress, CancellationToken ct)
        {
            string dir = Path.Combine(Path.GetTempPath(), "SolScape-update");
            Directory.CreateDirectory(dir);
            foreach (var old in Directory.GetFiles(dir, "*.exe")) TryDelete(old);
            string path = Path.Combine(dir, "SolScape-Setup-" + AppUpdates.ParseVersion(m.Version) + ".exe");

            try
            {
                using (var file = File.Create(path))
                    Get(m.Url, m.Size, file, ct, progress);
            }
            catch (Exception)
            {
                TryDelete(path);
                throw;
            }

            if (!AppUpdates.FileMatches(path, m.Sha256, m.Size))
            {
                TryDelete(path);
                throw new UpdateException("The download didn't match the published checksum, so it wasn't installed.");
            }
            return path;
        }

        /// <summary>GET with a size cap, following redirects only to allowed hosts. Returns the bytes, or streams them into <paramref name="sink"/>.</summary>
        private static byte[] Get(string url, long maxBytes, Stream sink, CancellationToken ct, Action<int> progress = null,
            string accept = null, string notFound = "No release has been published yet.")
        {
            try
            {
                using (var resp = Send(new Uri(url), accept, ct))
                using (var body = resp.GetResponseStream())
                {
                    long expected = resp.ContentLength > 0 ? resp.ContentLength : maxBytes;
                    if (resp.ContentLength > maxBytes) throw new UpdateException("The download is larger than expected.");
                    var buffer = new MemoryStream();
                    var target = sink ?? buffer;
                    var chunk = new byte[81920];
                    long total = 0;
                    int lastPct = -1, n;
                    while ((n = body.Read(chunk, 0, chunk.Length)) > 0)
                    {
                        ct.ThrowIfCancellationRequested();
                        total += n;
                        if (total > maxBytes) throw new UpdateException("The download is larger than expected.");
                        target.Write(chunk, 0, n);
                        int pct = (int)(total * 100 / Math.Max(1, expected));
                        if (progress != null && pct != lastPct) { lastPct = pct; progress(Math.Min(100, pct)); }
                    }
                    return sink == null ? buffer.ToArray() : null;
                }
            }
            catch (WebException ex) when (ct.IsCancellationRequested)
            {
                throw new OperationCanceledException("Cancelled.", ex, ct);
            }
            catch (WebException ex)
            {
                if (ex.Response is HttpWebResponse r)
                {
                    var code = r.StatusCode;
                    r.Dispose();
                    if (code == HttpStatusCode.NotFound) throw new UpdateException(notFound);
                    if (code == HttpStatusCode.Forbidden || (int)code == 429)
                        throw new UpdateException("GitHub asked to be asked less often. Try again in an hour.");
                    throw new UpdateException($"GitHub answered {(int)code}. Try again later.");
                }
                throw new UpdateException("Couldn't reach GitHub. Check your connection and try again.");
            }
            catch (IOException) when (ct.IsCancellationRequested)
            {
                throw new OperationCanceledException("Cancelled.", ct);
            }
            catch (IOException)
            {
                throw new UpdateException("The download was interrupted. Try again.");
            }
        }

        /// <summary>A 200 response from an allowed host. Redirects are followed by hand so each target is checked first.</summary>
        private static HttpWebResponse Send(Uri uri, string accept, CancellationToken ct)
        {
            for (int hop = 0; ; hop++)
            {
                if (!AppUpdates.IsAllowedUrl(uri, Testing))
                    throw new UpdateException("The update was offered from a server SolScape doesn't trust, so it was ignored.");
                ct.ThrowIfCancellationRequested();

                var req = (HttpWebRequest)WebRequest.Create(uri);
                req.Method = "GET";
                req.UserAgent = "SolScape/" + CurrentVersion;
                if (accept != null) req.Accept = accept;
                req.AllowAutoRedirect = false;
                req.KeepAlive = false;
                req.Timeout = TimeoutMs;
                req.ReadWriteTimeout = TimeoutMs;
                req.AutomaticDecompression = DecompressionMethods.None;
                req.CachePolicy = new RequestCachePolicy(RequestCacheLevel.NoCacheNoStore);
                req.CookieContainer = null;

                HttpWebResponse resp;
                using (ct.Register(() => req.Abort()))
                    resp = (HttpWebResponse)req.GetResponse();

                int code = (int)resp.StatusCode;
                if (code == 200) return resp;
                string location = resp.Headers[HttpResponseHeader.Location];
                resp.Dispose();
                if (code != 301 && code != 302 && code != 303 && code != 307 && code != 308)
                    throw new UpdateException($"GitHub answered {code}. Try again later.");
                if (hop >= MaxRedirects || string.IsNullOrEmpty(location) || !Uri.TryCreate(uri, location, out var next))
                    throw new UpdateException("GitHub sent the download somewhere unexpected, so it was ignored.");
                uri = next;
            }
        }

        private static void TryDelete(string path)
        {
            try { File.Delete(path); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    internal sealed class UpdateException : Exception
    {
        public UpdateException(string message) : base(message) { }
    }
}
