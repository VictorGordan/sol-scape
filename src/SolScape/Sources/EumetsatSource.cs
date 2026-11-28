using System;
using System.Drawing;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using SolScape.Core;

namespace SolScape.Sources
{
    /// <summary>
    /// EUMETSAT's Earth View imagery: Meteosat-12 (MTG-I1, at 0°) full disk from EUMETView's map server.
    /// GeoColour is what the Earth View streams show (true colour by day, infrared and city lights at night);
    /// True colour is daylight only.
    ///
    /// The server reprojects into the satellite's own view (EUMETView's EPSG:900003, "+proj=geos +h=35785831
    /// +lon_0=0") and renders any region at any size, so exactly the visible part is requested at exactly the
    /// screen's resolution.
    /// </summary>
    internal sealed class EumetsatSource : ImageSource
    {
        public const string BaseUrl = "https://view.eumetsat.int/geoserver/";
        private const string Workspace = "mtg_fd";
        public const string Crs = "EPSG:900003";

        /// <summary>Half the side of the square, in projected metres. The Earth's limb is at ~5,436 km.</summary>
        public const double HalfExtent = 5465000;

        /// <summary>The server's limit per side.</summary>
        public const int MaxSide = 8192;

        private readonly string _style, _layer;

        public EumetsatSource(string style)
        {
            _style = style;
            _layer = style == StyleIds.TrueColour ? "rgb_truecolour" : "rgb_geocolour";
        }

        public override string Key => SourceIds.Eumetsat + "-" + _style;
        public override string Satellite => "Meteosat-12";
        public override string Host => "view.eumetsat.int";
        public override double DiskFraction => 5436000 / HalfExtent;

        /// <summary>The layer's own capabilities document (~1.6 KB compressed), which names the newest time.</summary>
        public string CapabilitiesUrl =>
            $"{BaseUrl}{Workspace}/{_layer}/ows?service=WMS&version=1.3.0&request=GetCapabilities";

        public override DateTime FetchLatest(SecureHttp http)
        {
            var bytes = http.Get(CapabilitiesUrl, null);
            return ParseLatest(Encoding.UTF8.GetString(bytes));
        }

        /// <summary>Reads the default (= newest) time of the WMS time dimension.</summary>
        public static DateTime ParseLatest(string capabilities)
        {
            var m = Regex.Match(capabilities ?? "", "<Dimension[^>]*\\bname=\"time\"[^>]*\\bdefault=\"([^\"]+)\"");
            if (!m.Success) m = Regex.Match(capabilities ?? "", "<Dimension[^>]*\\bdefault=\"([^\"]+)\"[^>]*\\bname=\"time\"");
            if (!m.Success || !DateTime.TryParse(m.Groups[1].Value, CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var t))
                throw new SourceException("view.eumetsat.int sent an unexpected answer");
            return t;
        }

        /// <summary>A GetMap request for region <paramref name="src"/> (0..1 of the square) at width×height pixels.</summary>
        public string MapUrl(DateTime timeUtc, RectD src, int width, int height, bool png)
        {
            var c = CultureInfo.InvariantCulture;
            double span = 2 * HalfExtent;
            double minX = -HalfExtent + src.X * span;
            double maxX = -HalfExtent + src.Right * span;
            double maxY = HalfExtent - src.Y * span;      // image rows go down, northings go up
            double minY = HalfExtent - src.Bottom * span;
            return BaseUrl + "wms?service=WMS&version=1.3.0&request=GetMap" +
                   "&layers=" + Uri.EscapeDataString(Workspace + ":" + _layer) +
                   "&styles=" +
                   "&format=" + Uri.EscapeDataString(png ? "image/png" : "image/jpeg") +
                   "&crs=" + Uri.EscapeDataString(Crs) +
                   "&bbox=" + string.Format(c, "{0:0},{1:0},{2:0},{3:0}", minX, minY, maxX, maxY) +
                   "&width=" + width.ToString(c) + "&height=" + height.ToString(c) +
                   "&time=" + Uri.EscapeDataString(timeUtc.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", c));
        }

        public override void Render(SecureHttp http, DateTime timeUtc, Graphics g, RectD square, Rectangle dest, RectD src, bool lossless)
        {
            // Exactly the screen's pixels, unless that's beyond the server's limit (then it's scaled up locally).
            double k = Math.Min(1.0, (double)MaxSide / Math.Max(dest.Width, dest.Height));
            int w = Math.Max(1, (int)Math.Round(dest.Width * k));
            int h = Math.Max(1, (int)Math.Round(dest.Height * k));
            var bytes = http.Get(MapUrl(timeUtc, src, w, h, lossless), "image/");
            WithImage(bytes, w, h, img => DrawOpaque(g, img, dest, new RectangleF(0, 0, w, h)));
        }

        public override byte[] FetchThumbnail(SecureHttp http, DateTime timeUtc) =>
            CheckedThumbnail(http.Get(MapUrl(timeUtc, new RectD(0, 0, 1, 1), 550, 550, false), "image/"), 550);
    }
}
