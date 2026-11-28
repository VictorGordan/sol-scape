using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using SolScape.Core;

namespace SolScape.Sources
{
    /// <summary>
    /// The Moon as it looks at this hour: a *render*, not a photograph. NASA's Scientific Visualization Studio
    /// publishes one frame per hour of the year ("Dial-a-Moon"), built from Lunar Reconnaissance Orbiter maps with the
    /// right phase, libration and apparent size. Frames are 16:9 TIFFs (1920/3840/5760 px wide) with the Moon centred;
    /// SolScape uses the centred square. Its size follows the real distance (about ±7% over a month).
    /// </summary>
    internal sealed class MoonSource : ImageSource
    {
        public const string ApiUrl = "https://svs.gsfc.nasa.gov/api/dialamoon/";

        /// <summary>Frame width and height for each size, smallest first.</summary>
        public static readonly (int W, int H)[] Frames = { (1920, 1080), (3840, 2160), (5760, 3240) };

        /// <summary>Measured: the Moon's diameter in pixels per arcsecond of apparent size, in a 1080 px tall frame.</summary>
        private const double PxPerArcsec1080 = 0.5193;
        /// <summary>Its mean apparent diameter (at 384,400 km).</summary>
        private const double MeanDiameterArcsec = 1865.4;

        private readonly object _lock = new object();
        private readonly Dictionary<DateTime, Frame> _frames = new Dictionary<DateTime, Frame>();

        /// <summary>Where the frames of one hour live: ".../frames/" and the frame number.</summary>
        public struct Frame
        {
            public string Base;
            public int Number;
        }

        public override string Key => SourceIds.Moon;
        public override string Satellite => "Moon · NASA SVS render";
        public override string Host => "svs.gsfc.nasa.gov";
        public override string Body => "Moon";

        /// <summary>At its mean distance; nearer or farther, it's drawn up to ~7% larger or smaller.</summary>
        public override double DiskFraction => MeanDiameterArcsec * PxPerArcsec1080 / 1080;

        /// <summary>The phase changes slowly, and the frames are hourly anyway.</summary>
        public override TimeSpan MinRefresh => TimeSpan.FromHours(2);

        /// <summary>This hour (UTC), after asking the API where its frame is.</summary>
        public override DateTime FetchLatest(SecureHttp http)
        {
            var now = DateTime.UtcNow;
            var hour = new DateTime(now.Year, now.Month, now.Day, now.Hour, 0, 0, DateTimeKind.Utc);
            var json = Encoding.UTF8.GetString(http.Get(ApiUrl + hour.ToString("yyyy-MM-dd'T'HH:mm", CultureInfo.InvariantCulture), null));
            var frame = ParseFrame(json);
            lock (_lock) _frames[hour] = frame;
            return hour;
        }

        /// <summary>
        /// Reads the 730 px frame's URL from the API's answer, e.g.
        /// http://svs.gsfc.nasa.gov/vis/a000000/a005500/a005587/frames/730x730_1x1_30p/moon.7773.jpg.
        /// </summary>
        public static Frame ParseFrame(string json)
        {
            var m = Regex.Match(json ?? "",
                "\"image\"\\s*:\\s*\\{[^}]*?\"url\"\\s*:\\s*\"https?://svs\\.gsfc\\.nasa\\.gov(/vis/[A-Za-z0-9/_]+/frames/)730x730_1x1_30p/moon\\.(\\d{1,6})\\.jpg\"");
            if (!m.Success) throw new SourceException("svs.gsfc.nasa.gov sent an unexpected answer");
            return new Frame
            {
                Base = "https://svs.gsfc.nasa.gov" + m.Groups[1].Value,
                Number = int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture),
            };
        }

        public static string FrameUrl(Frame f, int width, int height) =>
            string.Format(CultureInfo.InvariantCulture, "{0}{1}x{2}_16x9_30p/plain/moon.{3:0000}.tif", f.Base, width, height, f.Number);

        public static string ThumbnailUrl(Frame f) =>
            string.Format(CultureInfo.InvariantCulture, "{0}730x730_1x1_30p/moon.{1:0000}.jpg", f.Base, f.Number);

        /// <summary>The smallest frame whose centred square is at least as large as the square on screen.</summary>
        public static (int W, int H) FrameFor(double squareSidePx)
        {
            foreach (var f in Frames)
                if (f.H >= squareSidePx * 0.97) return f;
            return Frames[Frames.Length - 1];
        }

        private Frame FrameAt(DateTime hour)
        {
            lock (_lock)
                if (_frames.TryGetValue(hour, out var f)) return f;
            throw new SourceException("The Moon's frame wasn't looked up first");
        }

        public override void Render(SecureHttp http, DateTime timeUtc, Graphics g, RectD square, Rectangle dest, RectD src, bool lossless)
        {
            var size = FrameFor(square.W);
            var bytes = http.Get(FrameUrl(FrameAt(timeUtc), size.W, size.H), "image/");
            // The square is the frame's height, centred: the Moon sits in the middle of the 16:9 frame.
            WithImage(bytes, size.W, size.H, img => DrawSquareRegion(g, img, (size.W - size.H) / 2.0, 0, size.H, dest, src));
        }

        public override byte[] FetchThumbnail(SecureHttp http, DateTime timeUtc) =>
            CheckedThumbnail(http.Get(ThumbnailUrl(FrameAt(timeUtc)), "image/"), 730);
    }
}
