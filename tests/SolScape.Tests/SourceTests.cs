using System;
using SolScape.Core;
using SolScape.Sources;
using Xunit;

namespace SolScape.Tests
{
    public class SourceTests
    {
        private static readonly DateTime Time = new DateTime(2026, 11, 20, 17, 10, 0, DateTimeKind.Utc);

        [Fact]
        public void Himawari_ParsesLatest()
        {
            var t = HimawariSource.ParseLatest("{\"date\":\"2026-11-20 17:10:00\",\"file\":\"PI_H09_20261120_1710_TRC_FLDK_R10_PGPFD.png\"}");
            Assert.Equal(Time, t);
            Assert.Equal(DateTimeKind.Utc, t.Kind);
        }

        [Fact]
        public void Himawari_RejectsGarbage()
        {
            Assert.Throws<SourceException>(() => HimawariSource.ParseLatest("<html>maintenance</html>"));
            Assert.Throws<SourceException>(() => HimawariSource.ParseLatest(null));
        }

        [Fact]
        public void Himawari_TileUrl()
        {
            Assert.Equal("https://himawari8.nict.go.jp/img/D531106/4d/550/2026/11/20/171000_3_1.png",
                HimawariSource.TileUrl(Time, 4, 3, 1));
        }

        [Fact]
        public void Eumetsat_ParsesLatest()
        {
            const string caps = "<Layer><Name>rgb_geocolour</Name><Dimension name=\"time\" default=\"2026-11-20T17:10:00Z\" units=\"ISO8601\" " +
                                "nearestValue=\"1\">2024-09-23T00:00:00.000Z/2026-11-20T17:10:00.000Z/PT10M</Dimension></Layer>";
            var t = EumetsatSource.ParseLatest(caps);
            Assert.Equal(Time, t);
            Assert.Equal(DateTimeKind.Utc, t.Kind);
            Assert.Throws<SourceException>(() => EumetsatSource.ParseLatest("<ServiceExceptionReport/>"));
        }

        [Fact]
        public void Eumetsat_MapUrl_WholeDisk()
        {
            var src = (EumetsatSource)ImageSource.EumetsatGeoColour;
            string url = src.MapUrl(Time, new RectD(0, 0, 1, 1), 550, 550, false);
            Assert.StartsWith("https://view.eumetsat.int/geoserver/wms?", url);
            Assert.Contains("layers=mtg_fd%3Argb_geocolour", url);
            Assert.Contains("crs=EPSG%3A900003", url);
            Assert.Contains("bbox=-5465000,-5465000,5465000,5465000", url);
            Assert.Contains("width=550&height=550", url);
            Assert.Contains("format=image%2Fjpeg", url);
            Assert.Contains("time=2026-11-20T17%3A10%3A00Z", url);
        }

        [Fact]
        public void Eumetsat_MapUrl_NorthWestQuadrant()
        {
            // Image rows go down, northings go up: the top-left quarter is west (negative x) and north (positive y).
            var src = (EumetsatSource)ImageSource.EumetsatTrueColour;
            string url = src.MapUrl(Time, new RectD(0, 0, 0.5, 0.5), 800, 800, true);
            Assert.Contains("layers=mtg_fd%3Argb_truecolour", url);
            Assert.Contains("bbox=-5465000,0,0,5465000", url);
            Assert.Contains("format=image%2Fpng", url);
        }

        [Fact]
        public void Keys_MatchScreenConfig()
        {
            var c = ScreenConfig.CreateDefault("m", "M");
            Assert.Same(ImageSource.Himawari, ImageSource.ForKey(c.SourceKey));
            c.Source = SourceIds.Eumetsat;
            Assert.Same(ImageSource.EumetsatGeoColour, ImageSource.ForKey(c.SourceKey));
            c.Style = StyleIds.TrueColour;
            Assert.Same(ImageSource.EumetsatTrueColour, ImageSource.ForKey(c.SourceKey));
            c.Source = SourceIds.Off;
            Assert.Null(ImageSource.ForKey(c.SourceKey));
        }

        [Theory]
        [InlineData("https://himawari8.nict.go.jp/img/D531106/latest.json", true)]
        [InlineData("https://view.eumetsat.int/geoserver/wms", true)]
        [InlineData("http://himawari8.nict.go.jp/img/D531106/latest.json", false)]   // not HTTPS
        [InlineData("https://himawari8.nict.go.jp:8443/x", false)]                     // odd port
        [InlineData("https://example.com/", false)]
        [InlineData("https://view.eumetsat.int.example.com/", false)]
        public void OnlyTheImageServers_OverHttps(string url, bool allowed)
        {
            Assert.Equal(allowed, SecureHttp.IsAllowed(new Uri(url)));
        }

        [Fact]
        public void DiskFractions_FrameBothSourcesAlike()
        {
            Assert.InRange(ImageSource.Himawari.DiskFraction, 0.99, 1.0);
            Assert.InRange(ImageSource.EumetsatGeoColour.DiskFraction, 0.99, 1.0);
        }
    }
}
