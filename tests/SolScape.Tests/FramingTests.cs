using System;
using System.Drawing;
using SolScape.Core;
using Xunit;

namespace SolScape.Tests
{
    public class FramingTests
    {
        private static ScreenConfig Config(string preset, double size = 90, double ox = 0, double oy = 0) =>
            new ScreenConfig { Id = "m", Source = SourceIds.Himawari, Style = StyleIds.GeoColour, Preset = preset, Size = size, OffsetX = ox, OffsetY = oy };

        [Fact]
        public void WholeEarth_IsCentredAndFitsTheShorterSide()
        {
            var p = Framing.Resolve(Config(PresetIds.Whole), 2560, 1440);
            Assert.Equal(1280, p.CenterX, 6);
            Assert.Equal(720, p.CenterY, 6);
            Assert.Equal(0.9 * 1440, p.Diameter, 6);

            var portrait = Framing.Resolve(Config(PresetIds.Whole), 1080, 1920);
            Assert.Equal(0.9 * 1080, portrait.Diameter, 6);
        }

        [Fact]
        public void Fill_SpansTheLongerSide()
        {
            Assert.Equal(3840, Framing.Resolve(Config(PresetIds.Fill), 3840, 2160).Diameter, 6);
            Assert.Equal(1920, Framing.Resolve(Config(PresetIds.Fill), 1080, 1920).Diameter, 6);
        }

        [Fact]
        public void Horizon_PutsTheTopOfTheEarthAt60PercentOfTheHeight()
        {
            var p = Framing.Resolve(Config(PresetIds.Horizon), 1920, 1080);
            Assert.Equal(2.5 * 1920, p.Diameter, 6);
            Assert.Equal(0.6 * 1080, p.CenterY - p.Diameter / 2, 6);
            Assert.Equal(960, p.CenterX, 6);
        }

        [Fact]
        public void Custom_UsesPercentagesOfTheScreen()
        {
            var p = Framing.Resolve(Config(PresetIds.Custom, size: 50, ox: 25, oy: -10), 2000, 1000);
            Assert.Equal(500, p.Diameter, 6);
            Assert.Equal(1000 + 500, p.CenterX, 6);
            Assert.Equal(500 - 100, p.CenterY, 6);
        }

        [Fact]
        public void PresetValues_ReproduceThePresetAsCustom()
        {
            foreach (var preset in new[] { PresetIds.Whole, PresetIds.Fill, PresetIds.Horizon })
            {
                Framing.PresetValues(preset, 3440, 1440, out double size, out double ox, out double oy);
                var a = Framing.Resolve(Config(preset), 3440, 1440);
                var b = Framing.Resolve(Config(PresetIds.Custom, size, ox, oy), 3440, 1440);
                Assert.Equal(a.Diameter, b.Diameter, 6);
                Assert.Equal(a.CenterX, b.CenterX, 6);
                Assert.Equal(a.CenterY, b.CenterY, 6);
            }
        }

        [Fact]
        public void Square_IsLargerThanTheDiskByTheDiskFraction()
        {
            var sq = Framing.Square(new Placement { Diameter = 995, CenterX = 500, CenterY = 400 }, 0.995);
            Assert.Equal(1000, sq.W, 6);
            Assert.Equal(1000, sq.H, 6);
            Assert.Equal(0, sq.X, 6);
            Assert.Equal(-100, sq.Y, 6);
        }

        [Fact]
        public void Visible_ClipsToTheScreenAndMapsBackToTheSource()
        {
            // A 2000 px square centred on a 1000×500 screen: only its middle is visible.
            var sq = new RectD(-500, -750, 2000, 2000);
            Assert.True(Framing.Visible(sq, 1000, 500, out var dest, out var src));
            Assert.Equal(new Rectangle(0, 0, 1000, 500), dest);
            Assert.Equal(0.25, src.X, 9);
            Assert.Equal(0.375, src.Y, 9);
            Assert.Equal(0.5, src.W, 9);
            Assert.Equal(0.25, src.H, 9);
        }

        [Fact]
        public void Visible_WholeSquareOnScreen()
        {
            var sq = new RectD(100, 50, 400, 400);
            Assert.True(Framing.Visible(sq, 1000, 500, out var dest, out var src));
            Assert.Equal(new Rectangle(100, 50, 400, 400), dest);
            Assert.Equal(0, src.X, 9);
            Assert.Equal(1, src.W, 9);
        }

        [Fact]
        public void Visible_FalseWhenOffScreen()
        {
            Assert.False(Framing.Visible(new RectD(1200, 0, 300, 300), 1000, 500, out _, out _));
            Assert.False(Framing.Visible(new RectD(0, -400, 300, 300), 1000, 500, out _, out _));
        }

        [Theory]
        [InlineData(100, 1)]
        [InlineData(550, 1)]
        [InlineData(560, 1)]       // within 3%: no need for 4× the tiles
        [InlineData(600, 2)]
        [InlineData(1296, 4)]      // a 1440p "whole Earth"
        [InlineData(2170, 4)]
        [InlineData(3859, 8)]      // a 4K "fill"
        [InlineData(9000, 16)]
        [InlineData(9500, 20)]
        [InlineData(50000, 20)]
        public void HimawariLevel_IsTheSmallestThatIsLargeEnough(double side, int level)
        {
            Assert.Equal(level, Framing.HimawariLevel(side));
        }

        [Fact]
        public void TileRange_CoversJustTheRegion()
        {
            Framing.TileRange(new RectD(0.25, 0.375, 0.5, 0.25), 4, out int x0, out int y0, out int x1, out int y1);
            Assert.Equal((1, 1, 2, 2), (x0, y0, x1, y1));

            Framing.TileRange(new RectD(0, 0, 1, 1), 8, out x0, out y0, out x1, out y1);
            Assert.Equal((0, 0, 7, 7), (x0, y0, x1, y1));

            // Rounding just past an edge doesn't pull in a whole extra row of tiles.
            Framing.TileRange(new RectD(-0.0001, 0.5, 1.0002, 0.5000001), 2, out x0, out y0, out x1, out y1);
            Assert.Equal((0, 1, 1, 1), (x0, y0, x1, y1));
        }

        [Fact]
        public void TileRects_MeetWithoutGapsOrOverlaps()
        {
            var sq = new RectD(-123.4, 17.7, 2345.6, 2345.6);
            for (int i = 0; i < 7; i++)
            {
                var a = Framing.TileRect(sq, 8, i, 3);
                var b = Framing.TileRect(sq, 8, i + 1, 3);
                Assert.Equal(a.Right, b.Left);
                var c = Framing.TileRect(sq, 8, 3, i);
                var d = Framing.TileRect(sq, 8, 3, i + 1);
                Assert.Equal(c.Bottom, d.Top);
            }
        }
    }
}
