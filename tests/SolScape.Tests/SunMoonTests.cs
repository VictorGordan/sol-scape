using System;
using SolScape.Core;
using SolScape.Sources;
using Xunit;

namespace SolScape.Tests
{
    public class SunMoonTests
    {
        private const string DialAMoon =
            "{\"image\": {\"id\": 1175543, \"url\": \"http://svs.gsfc.nasa.gov/vis/a000000/a005500/a005587/frames/730x730_1x1_30p/moon.7773.jpg\", " +
            "\"filename\": \"moon.7773.jpg\", \"width\": 730, \"height\": 730}, \"image_highres\": {\"url\": " +
            "\"http://svs.gsfc.nasa.gov/vis/a000000/a005500/a005587/frames/5760x3240_16x9_30p/fancy/comp.7773.tif\"}, " +
            "\"time\": \"2026-11-20T20:00\", \"phase\": 81.73, \"diameter\": 1892.1}";

        [Fact]
        public void Moon_ParsesTheFrame_AndUsesHttps()
        {
            var f = MoonSource.ParseFrame(DialAMoon);
            Assert.Equal(7773, f.Number);
            Assert.Equal("https://svs.gsfc.nasa.gov/vis/a000000/a005500/a005587/frames/", f.Base);
            Assert.Equal("https://svs.gsfc.nasa.gov/vis/a000000/a005500/a005587/frames/3840x2160_16x9_30p/plain/moon.7773.tif",
                MoonSource.FrameUrl(f, 3840, 2160));
            Assert.Equal("https://svs.gsfc.nasa.gov/vis/a000000/a005500/a005587/frames/730x730_1x1_30p/moon.7773.jpg",
                MoonSource.ThumbnailUrl(f));
        }

        [Fact]
        public void Moon_RejectsAnswersPointingElsewhere()
        {
            Assert.Throws<SourceException>(() => MoonSource.ParseFrame("{\"error\": \"no such time\"}"));
            Assert.Throws<SourceException>(() => MoonSource.ParseFrame(
                DialAMoon.Replace("svs.gsfc.nasa.gov/vis", "example.com/vis")));
        }

        [Theory]
        [InlineData(500, 1080)]
        [InlineData(1100, 1080)]   // within 3%: close enough
        [InlineData(1150, 2160)]
        [InlineData(2160, 2160)]
        [InlineData(2500, 3240)]
        [InlineData(9000, 3240)]
        public void Moon_PicksTheSmallestSharpEnoughFrame(double side, int height)
        {
            Assert.Equal(height, MoonSource.FrameFor(side).H);
        }

        [Theory]
        [InlineData(400, 512)]
        [InlineData(1000, 1024)]
        [InlineData(2100, 2048)]   // within 3%
        [InlineData(2300, 4096)]
        [InlineData(8000, 4096)]
        public void Sun_PicksTheSmallestSharpEnoughSize(double side, int size)
        {
            Assert.Equal(size, SdoSource.SizeFor(side));
        }

        [Fact]
        public void Sun_ImageUrl()
        {
            Assert.Equal("https://sdo.gsfc.nasa.gov/assets/img/latest/latest_2048_HMIIC.jpg", SdoSource.ImageUrl(2048));
        }

        [Fact]
        public void HttpDate_IsUtc()
        {
            var t = SecureHttp.ParseHttpDate("Fri, 20 Nov 2026 20:10:05 GMT");
            Assert.Equal(new DateTime(2026, 11, 20, 20, 10, 5, DateTimeKind.Utc), t);
            Assert.Equal(DateTimeKind.Utc, t.Value.Kind);
            Assert.Null(SecureHttp.ParseHttpDate("yesterday"));
            Assert.Null(SecureHttp.ParseHttpDate(null));
        }

        [Theory]
        [InlineData("https://sdo.gsfc.nasa.gov/assets/img/latest/latest_1024_HMIIC.jpg", true)]
        [InlineData("https://svs.gsfc.nasa.gov/api/dialamoon/2026-11-20T20:00", true)]
        [InlineData("http://svs.gsfc.nasa.gov/vis/a/frames/730x730_1x1_30p/moon.0001.jpg", false)] // the API's own links are http
        [InlineData("https://nasa.gov/", false)]
        [InlineData("https://gsfc.nasa.gov/", false)]
        public void NewHosts_OverHttpsOnly(string url, bool allowed)
        {
            Assert.Equal(allowed, SecureHttp.IsAllowed(new Uri(url)));
        }

        [Fact]
        public void Keys_Bodies_AndRefreshLimits()
        {
            var c = ScreenConfig.CreateDefault("m", "M");
            c.Source = SourceIds.Sun;
            Assert.Same(ImageSource.Sun, ImageSource.ForKey(c.SourceKey));
            c.Source = SourceIds.Moon;
            Assert.Same(ImageSource.Moon, ImageSource.ForKey(c.SourceKey));

            Assert.Equal("Sun", ImageSource.Sun.Body);
            Assert.Equal("Moon", ImageSource.Moon.Body);
            Assert.Equal("Earth", ImageSource.Himawari.Body);
            Assert.True(ImageSource.Sun.MaskOutsideDisk);
            Assert.False(ImageSource.Moon.MaskOutsideDisk);
            Assert.Equal(TimeSpan.Zero, ImageSource.Himawari.MinRefresh);
            Assert.Equal(TimeSpan.FromHours(1), ImageSource.Sun.MinRefresh);
            Assert.Equal(TimeSpan.FromHours(2), ImageSource.Moon.MinRefresh);
            Assert.InRange(ImageSource.Sun.DiskFraction, 0.93, 0.95);
            Assert.InRange(ImageSource.Moon.DiskFraction, 0.88, 0.91);
        }

        [Fact]
        public void Settings_KeepTheNewSources()
        {
            var c = ScreenConfig.CreateDefault("m", "M");
            c.Source = SourceIds.Moon;
            c.Normalize();
            Assert.Equal(SourceIds.Moon, c.Source);
            c.Source = SourceIds.Sun;
            c.Normalize();
            Assert.Equal(SourceIds.Sun, c.Source);
        }
    }
}
