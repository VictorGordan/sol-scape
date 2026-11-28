using System;
using System.Drawing;
using System.Globalization;
using SolScape.Core;

namespace SolScape.Sources
{
    /// <summary>
    /// The Sun in visible light: NASA's Solar Dynamics Observatory, HMI "Quick-Look Continuum" (the photosphere with
    /// its sunspots), published every ~15 minutes as square JPEGs of 512 to 4096 px. The disk is centred and spans
    /// 3854 of 4096 px; the caption NASA prints below it is masked away (<see cref="MaskOutsideDisk"/>).
    /// </summary>
    internal sealed class SdoSource : ImageSource
    {
        public const string BaseUrl = "https://sdo.gsfc.nasa.gov/assets/img/latest/";
        public static readonly int[] Sizes = { 512, 1024, 2048, 4096 };

        public override string Key => SourceIds.Sun;
        public override string Satellite => "SDO · HMI";
        public override string Host => "sdo.gsfc.nasa.gov";
        public override string Body => "Sun";

        /// <summary>Measured: 3854 of 4096 px.</summary>
        public override double DiskFraction => 3854.0 / 4096.0;

        /// <summary>Sunspots drift by about half a degree an hour: no need to fetch every 15-minute image.</summary>
        public override TimeSpan MinRefresh => TimeSpan.FromHours(1);

        public override bool MaskOutsideDisk => true;

        public static string ImageUrl(int size) =>
            BaseUrl + "latest_" + size.ToString(CultureInfo.InvariantCulture) + "_HMIIC.jpg";

        /// <summary>The smallest published size at least as large as the square on screen.</summary>
        public static int SizeFor(double squareSidePx)
        {
            foreach (int s in Sizes)
                if (s >= squareSidePx * 0.97) return s;
            return Sizes[Sizes.Length - 1];
        }

        /// <summary>The "latest" images are replaced in place; their Last-Modified time is the image's (HEAD only).</summary>
        public override DateTime FetchLatest(SecureHttp http)
        {
            var t = http.LastModified(ImageUrl(1024));
            return new DateTime(t.Year, t.Month, t.Day, t.Hour, t.Minute, 0, DateTimeKind.Utc);
        }

        public override void Render(SecureHttp http, DateTime timeUtc, Graphics g, RectD square, Rectangle dest, RectD src, bool lossless)
        {
            int size = SizeFor(square.W);
            var bytes = http.Get(ImageUrl(size), "image/");
            WithImage(bytes, size, size, img => DrawSquareRegion(g, img, 0, 0, size, dest, src));
        }

        public override byte[] FetchThumbnail(SecureHttp http, DateTime timeUtc) =>
            CheckedThumbnail(http.Get(ImageUrl(512), "image/"), 512);
    }
}
