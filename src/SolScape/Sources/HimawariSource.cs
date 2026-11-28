using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using SolScape.Core;

namespace SolScape.Sources
{
    /// <summary>
    /// Himawari-9 (the successor of Himawari-8, at 140.7° E), true colour full disk, as published by NICT.
    /// The image is split into 550 px tiles at zoom levels 1, 2, 4, 8, 16 and 20 (550 to 11000 px). Product
    /// D531106 has no coastlines (NICT's viewer draws those as a separate layer, which is never requested).
    /// </summary>
    internal sealed class HimawariSource : ImageSource
    {
        public const string BaseUrl = "https://himawari8.nict.go.jp/img/D531106/";
        public const string LatestUrl = BaseUrl + "latest.json";

        public override string Key => SourceIds.Himawari;
        public override string Satellite => "Himawari-9";
        public override string Host => "himawari8.nict.go.jp";

        /// <summary>Measured: the disk spans ~99.5% of the image's width.</summary>
        public override double DiskFraction => 0.995;

        public override DateTime FetchLatest(SecureHttp http)
        {
            var bytes = http.Get(LatestUrl, null); // served as text/plain or application/json depending on the day
            return ParseLatest(Encoding.UTF8.GetString(bytes));
        }

        /// <summary>Reads <c>{"date":"2026-11-20 17:10:00", ...}</c> (UTC).</summary>
        public static DateTime ParseLatest(string json)
        {
            var m = Regex.Match(json ?? "", "\"date\"\\s*:\\s*\"(\\d{4}-\\d{2}-\\d{2} \\d{2}:\\d{2}:\\d{2})\"");
            if (!m.Success) throw new SourceException("himawari8.nict.go.jp sent an unexpected answer");
            return DateTime.ParseExact(m.Groups[1].Value, "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal);
        }

        public static string TileUrl(DateTime timeUtc, int level, int x, int y) =>
            string.Format(CultureInfo.InvariantCulture, "{0}{1}d/550/{2:yyyy}/{2:MM}/{2:dd}/{2:HHmmss}_{3}_{4}.png",
                BaseUrl, level, timeUtc, x, y);

        public override void Render(SecureHttp http, DateTime timeUtc, Graphics g, RectD square, Rectangle dest, RectD src, bool lossless)
        {
            int level = Framing.HimawariLevel(square.W);
            Framing.TileRange(src, level, out int x0, out int y0, out int x1, out int y1);

            var tiles = new List<(int x, int y)>();
            for (int ty = y0; ty <= y1; ty++)
                for (int tx = x0; tx <= x1; tx++)
                    tiles.Add((tx, ty));

            // Download a few tiles at a time over the session's connections, then decode and draw one by one so only
            // one decoded tile is in memory at any moment.
            var data = new byte[tiles.Count][];
            try
            {
                Parallel.For(0, tiles.Count, new ParallelOptions { MaxDegreeOfParallelism = 4 },
                    i => data[i] = http.Get(TileUrl(timeUtc, level, tiles[i].x, tiles[i].y), "image/"));
            }
            catch (AggregateException ex)
            {
                throw ex.InnerExceptions.FirstOrDefault(e => e is SourceException) ?? ex.InnerException;
            }

            var clip = g.Clip;
            g.SetClip(dest);
            try
            {
                for (int i = 0; i < tiles.Count; i++)
                {
                    var target = Framing.TileRect(square, level, tiles[i].x, tiles[i].y);
                    if (target.Width <= 0 || target.Height <= 0) continue;
                    WithImage(data[i], Framing.HimawariTile, Framing.HimawariTile,
                        img => DrawOpaque(g, img, target, new RectangleF(0, 0, Framing.HimawariTile, Framing.HimawariTile)));
                    data[i] = null;
                }
            }
            finally
            {
                g.Clip = clip;
                clip.Dispose();
            }
        }

        public override byte[] FetchThumbnail(SecureHttp http, DateTime timeUtc) =>
            CheckedThumbnail(http.Get(TileUrl(timeUtc, 1, 0, 0), "image/"), Framing.HimawariTile);
    }
}
