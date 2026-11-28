using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Cache;
using System.Reflection;

namespace SolScape.Sources
{
    /// <summary>
    /// The only network code in SolScape. One instance is one short "session" of downloads:
    /// <list type="bullet">
    /// <item>HTTPS only, TLS 1.2 or newer, normal certificate validation (never overridden);</item>
    /// <item>only the satellite image servers below; redirects are refused rather than followed;</item>
    /// <item>connections are kept open just for the session's requests and closed when it's disposed;</item>
    /// <item>a generic user agent, no cookies, no caching; nothing about the user or the PC is sent.</item>
    /// </list>
    /// </summary>
    internal sealed class SecureHttp : IDisposable
    {
        public static readonly string[] AllowedHosts =
        {
            "himawari8.nict.go.jp",   // Himawari-9 (NICT)
            "view.eumetsat.int",      // Meteosat-12 (EUMETView)
            "sdo.gsfc.nasa.gov",      // the Sun (NASA SDO)
            "svs.gsfc.nasa.gov",      // the Moon (NASA Scientific Visualization Studio render)
        };
        private const long MaxBytes = 96L * 1024 * 1024;
        private const int TimeoutMs = 45000;

        private readonly string _group = "solscape-" + Guid.NewGuid().ToString("N");
        private readonly HashSet<ServicePoint> _points = new HashSet<ServicePoint>();
        private readonly object _lock = new object();
        private bool _disposed;

        public static readonly string UserAgent =
            "SolScape/" + (Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "1.0");

        static SecureHttp()
        {
            // TLS 1.2 and 1.3 only (1.3 where Windows supports it); SSL 3, TLS 1.0 and 1.1 are never offered.
            try { ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12 | SecurityProtocolType.Tls13; }
            catch (NotSupportedException) { ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12; }
            ServicePointManager.Expect100Continue = false;
        }

        /// <summary>Downloads <paramref name="url"/>; the response's content type must start with <paramref name="contentType"/>.</summary>
        public byte[] Get(string url, string contentType)
        {
            var uri = new Uri(url);
            using (var resp = Send(uri, "GET"))
            {
                string type = resp.ContentType ?? "";
                if (contentType != null && !type.StartsWith(contentType, StringComparison.OrdinalIgnoreCase))
                    throw new SourceException($"{uri.Host} sent {(type.Length > 0 ? type : "something unexpected")} instead of {contentType}");
                if (resp.ContentLength > MaxBytes) throw new SourceException($"{uri.Host} sent too much data");

                using (var stream = resp.GetResponseStream())
                using (var ms = new MemoryStream(resp.ContentLength > 0 ? (int)resp.ContentLength : 64 * 1024))
                {
                    var buffer = new byte[81920];
                    int n;
                    while ((n = stream.Read(buffer, 0, buffer.Length)) > 0)
                    {
                        if (ms.Length + n > MaxBytes) throw new SourceException($"{uri.Host} sent too much data");
                        ms.Write(buffer, 0, n);
                    }
                    return ms.ToArray();
                }
            }
        }

        /// <summary>When <paramref name="url"/> last changed (UTC), from a HEAD request: nothing is downloaded.</summary>
        public DateTime LastModified(string url)
        {
            var uri = new Uri(url);
            using (var resp = Send(uri, "HEAD"))
                return ParseHttpDate(resp.Headers["Last-Modified"]) ??
                       throw new SourceException($"{uri.Host} didn't say when the image changed");
        }

        /// <summary>An HTTP date ("Fri, 20 Nov 2026 20:10:05 GMT") as UTC; null if missing or malformed.</summary>
        public static DateTime? ParseHttpDate(string value) =>
            DateTime.TryParseExact(value ?? "", "r", System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.AssumeUniversal | System.Globalization.DateTimeStyles.AdjustToUniversal, out var t)
                ? t : (DateTime?)null;

        private HttpWebResponse Send(Uri uri, string method)
        {
            if (_disposed) throw new ObjectDisposedException(nameof(SecureHttp));
            CheckAllowed(uri);

            var req = (HttpWebRequest)WebRequest.Create(uri);
            req.Method = method;
            req.AllowAutoRedirect = false;
            req.KeepAlive = true;                 // reused within this session only, see Dispose
            req.ConnectionGroupName = _group;
            req.UserAgent = UserAgent;
            req.Timeout = TimeoutMs;
            req.ReadWriteTimeout = TimeoutMs;
            req.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
            req.CachePolicy = new RequestCachePolicy(RequestCacheLevel.NoCacheNoStore);
            req.CookieContainer = null;
            req.ServicePoint.ConnectionLimit = 4;
            req.ServicePoint.MaxIdleTime = 15000; // belt and braces: idle connections go away on their own too
            lock (_lock) _points.Add(req.ServicePoint);

            HttpWebResponse resp;
            try
            {
                resp = (HttpWebResponse)req.GetResponse();
            }
            catch (WebException ex) when (ex.Response is HttpWebResponse r)
            {
                int code = (int)r.StatusCode;
                r.Dispose();
                throw new SourceException($"{uri.Host} answered {code}", ex, notFound: code == 404);
            }
            catch (WebException ex)
            {
                throw new SourceException($"Couldn't reach {uri.Host} ({ex.Status})", ex);
            }

            if (resp.StatusCode != HttpStatusCode.OK || !IsAllowed(resp.ResponseUri))
            {
                int code = (int)resp.StatusCode;
                resp.Dispose();
                throw new SourceException($"{uri.Host} answered {code}");
            }
            return resp;
        }

        public static bool IsAllowed(Uri uri) =>
            uri != null && uri.Scheme == Uri.UriSchemeHttps && uri.IsDefaultPort &&
            Array.Exists(AllowedHosts, h => string.Equals(h, uri.Host, StringComparison.OrdinalIgnoreCase));

        private static void CheckAllowed(Uri uri)
        {
            if (!IsAllowed(uri)) throw new SourceException("Refused to connect to " + (uri?.GetLeftPart(UriPartial.Authority) ?? "?"));
        }

        /// <summary>Closes this session's connections: SolScape stays offline until the next update.</summary>
        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            lock (_lock)
            {
                foreach (var sp in _points)
                    try { sp.CloseConnectionGroup(_group); } catch (Exception) { }
                _points.Clear();
            }
        }
    }

    /// <summary>A download or decoding problem, with a message that can be shown to the user as is.</summary>
    internal sealed class SourceException : Exception
    {
        public bool NotFound { get; }

        public SourceException(string message, Exception inner = null, bool notFound = false) : base(message, inner)
        {
            NotFound = notFound;
        }
    }
}
