using Glassine.Core;

namespace Glassine.Pdf.Tests;

public class RenderingTests
{
    private static readonly PdfRenderOptions Plain = new() { Annotations = false };

    [Fact]
    public void ARectangleIsDrawnWhereItsPageSpaceSaysOnRotatedPages()
    {
        using var document = Fixture.Open("rotated");
        foreach (var page in document.Pages)
        {
            var image = Image.Of(page);
            Assert.Equal((230, 51, 51), image.At(page.Geometry.ToDisplay(new PdfPoint(40, 35))));
            Assert.Equal((255, 255, 255), image.At(page.Geometry.ToDisplay(new PdfPoint(40, 55))));
            Assert.Equal((255, 255, 255), image.At(page.Geometry.ToDisplay(new PdfPoint(70, 35))));
        }
    }

    [Fact]
    public void AndOnCroppedPages()
    {
        using var document = Fixture.Open("cropped");
        foreach (var page in document.Pages)
        {
            var image = Image.Of(page);
            Assert.Equal(((int)page.Geometry.DisplayWidth, (int)page.Geometry.DisplayHeight), (image.Width, image.Height));
            Assert.Equal((0, 0, 255), image.At(page.Geometry.ToDisplay(new PdfPoint(110, 155))));
            Assert.Equal((255, 255, 255), image.At(page.Geometry.ToDisplay(new PdfPoint(130, 155))));
        }
    }

    [Theory]
    [InlineData("columns", 0, 1.5)]
    [InlineData("rotated", 1, 2)]
    [InlineData("cropped", 1, 2)]
    [InlineData("almanac", 1, 1.25)]
    public void TilesMeetWithoutASeam(string name, int index, double scale)
    {
        using var document = Fixture.Open(name);
        var page = document.Pages[index];
        var whole = Image.Of(page, scale);
        const int side = 256;
        var joined = new byte[whole.Pixels.Length];
        for (int y = 0; y < whole.Height; y += side)
        for (int x = 0; x < whole.Width; x += side)
        {
            var tile = new PdfTile(x, y, Math.Min(side, whole.Width - x), Math.Min(side, whole.Height - y));
            page.Render(tile, scale, joined.AsSpan(4 * (y * whole.Width + x)), 4 * whole.Width);
        }
        Assert.Equal(0, whole.Differences(whole with { Pixels = joined }));
    }

    [Fact]
    public void ATileForARegionShowsThatRegion()
    {
        using var document = Fixture.Open("rotated");
        foreach (var page in document.Pages)
        {
            var tile = page.TileFor(new PdfRect(20, 30, 40, 10), 2);
            var image = new Image(page.Render(tile, 2), tile.Width, tile.Height);
            Assert.Equal(80 * 20, image.Width * image.Height);
            Assert.All([(1, 1), (image.Width - 2, image.Height - 2)], at => Assert.Equal((230, 51, 51), image[at.Item1, at.Item2]));
        }
    }

    [Fact]
    public void AnnotationsAndFormFieldsAreDrawnOnlyWhenAskedFor()
    {
        using var document = Fixture.Open("almanac");
        // The highlight and square of page 2, the field and tick box of page 3.
        foreach (var (index, area) in new[] { (1, new PdfRect(72, 666, 98, 14)), (1, new PdfRect(295, 195, 110, 60)),
                                              (2, new PdfRect(72, 200, 150, 18)), (2, new PdfRect(72, 170, 14, 14)) })
        {
            var page = document.Pages[index];
            var tile = page.TileFor(area, 2);
            Image with = new(page.Render(tile, 2), tile.Width, tile.Height), without = new(page.Render(tile, 2, Plain), tile.Width, tile.Height);
            Assert.True(with.Differences(without) > 20, $"page {index + 1}, {area}");
        }
    }

    [Fact]
    public void RowsKeepToTheirStrideAndPixelsAreOpaque()
    {
        using var document = Fixture.Open("columns");
        const int width = 50, height = 40, stride = 4 * width + 12;
        var pixels = new byte[stride * height];
        Array.Fill(pixels, (byte)0x7B);
        document.Pages[0].Render(new(140, 180, width, height), 2, pixels, stride);
        for (int y = 0; y < height; y++)
        {
            var row = pixels.AsSpan(y * stride, stride);
            Assert.True(row[(4 * width)..].IndexOfAnyExcept((byte)0x7B) < 0);
            for (int x = 0; x < width; x++) Assert.Equal(255, row[4 * x + 3]);
        }
    }

    [Fact]
    public void ABufferTooSmallIsRefused()
    {
        using var document = Fixture.Open("columns");
        Assert.Throws<ArgumentException>(() => document.Pages[0].Render(new(0, 0, 10, 10), 1, new byte[399], 40));
        Assert.Throws<ArgumentOutOfRangeException>(() => document.Pages[0].Render(new(0, 0, 10, 10), 1, new byte[400], 39));
    }

    [Fact]
    public async Task SeveralThreadsAtOnce()
    {
        using var document = Fixture.Open("almanac");
        using var other = Fixture.Open("scan");
        var expected = document.Pages.Select(page => Image.Of(page)).ToArray();
        string text = document.Pages[0].Text.Text;
        await Parallel.ForEachAsync(Enumerable.Range(0, 200), new ParallelOptions { MaxDegreeOfParallelism = 8 }, (turn, _) =>
        {
            switch (turn % 5)
            {
                case 0: Assert.Equal(expected[turn % 3].Pixels, Image.Of(document.Pages[turn % 3]).Pixels); break;
                case 1: Assert.Equal(text, document.Pages[0].Text.Text); break;
                case 2: Assert.NotEmpty(document.Search("the")); break;
                case 3: Assert.True(other.Pages[turn % 6].Render(new(0, 0, 100, 100), 1).Length > 0); break;
                case 4:
                    using (var brief = Fixture.Open("labels")) Assert.Equal("Sheet 2", brief.Pages[1].Text.Text);
                    break;
            }
            return ValueTask.CompletedTask;
        });
    }
}

internal static class ImageProbes
{
    public static (byte R, byte G, byte B) At(this Image image, PdfPoint display) => image[(int)display.X, (int)display.Y];
}
