using Glassine.Core;
using Glassine.Pdf;

namespace Glassine.Viewer.Tests;

internal static class Fixture
{
    public static string Path(string name) => System.IO.Path.Combine(AppContext.BaseDirectory, "Fixtures", name);
    public static ViewerDocument Open(string name) => new(PdfDocument.Open(Path(name)), name);
}

public class DocumentTests
{
    /// <summary>The tiles of a page, put together, are the page drawn at once, and what is past its edge is clear.</summary>
    [Fact]
    public void TilesMakeUpThePage()
    {
        using var document = Fixture.Open("almanac.pdf");
        var look = new TileLook(1.5, null);
        var page = document.Pdf.Pages[0];
        var (width, height) = page.PixelSize(look.Scale);
        byte[] whole = page.Render(new(0, 0, width, height), look.Scale), tile = new byte[TilePlan.TileBytes];
        for (int row = 0; row * TilePlan.TileSize < height; row++)
            for (int column = 0; column * TilePlan.TileSize < width; column++)
            {
                Array.Fill(tile, (byte)77);
                document.Draw(new(0, column, row, look), tile);
                for (int y = 0; y < TilePlan.TileSize; y += 3)
                    for (int x = 0; x < TilePlan.TileSize; x += 3)
                    {
                        int pageX = column * TilePlan.TileSize + x, pageY = row * TilePlan.TileSize + y;
                        uint expected = pageX < width && pageY < height ? BitConverter.ToUInt32(whole, 4 * (pageY * width + pageX)) : 0;
                        Assert.Equal(expected, BitConverter.ToUInt32(tile, 4 * (y * TilePlan.TileSize + x)));
                    }
            }
    }

    [Fact]
    public void ADarkTileHasDarkPaper()
    {
        using var document = Fixture.Open("almanac.pdf");
        byte[] tile = new byte[TilePlan.TileBytes];
        document.Draw(new(0, 0, 0, new(1, DarkPaper.Charcoal)), tile);
        Assert.Equal([28, 28, 28, 255], tile[..4]);
        Assert.Equal(0x1C1C1Cu, ViewerDocument.PaperColor(DarkPaper.Charcoal));
        Assert.Equal(0xFFFFFFu, ViewerDocument.PaperColor(null));
    }

    [Fact]
    public void TheOutlineIsFlattenedWithPlacesFromTheTop()
    {
        using var document = Fixture.Open("almanac.pdf");
        Assert.NotEmpty(document.Outline);
        Assert.Contains(document.Outline, row => row.Level > 1);
        Assert.Contains(document.Outline, row => row is { Page: not null, Top: >= 0 });
        Assert.All(document.Outline, row => Assert.True(row.Top is null || row.Top <= document.PageSizes[row.Page!.Value].Height));
    }

    [Fact]
    public void TheModelReadsAsTheMacDoes()
    {
        var model = new ReaderModel();
        List<string?> changes = [];
        model.PropertyChanged += (_, e) => changes.Add(e.PropertyName);
        Assert.Equal(("Glassine", "", ""), (model.WindowTitle, model.Readout, model.ZoomText));

        using var document = Fixture.Open("labels.pdf");
        model.Opening("labels.pdf");
        Assert.Equal("Opening labels.pdf\u2026", model.Message);
        model.Show(document);
        Assert.Equal(("labels.pdf \u2013 Glassine", "i (1 of 7)", ""), (model.WindowTitle, model.Readout, model.Message));
        model.PageChanged(3);
        Assert.Equal("1 (4 of 7)", model.Readout);
        Assert.Contains(nameof(ReaderModel.Readout), changes);

        model.ShowOutline(document, [new(1, "Tides", 2, null)]);
        Assert.True(model.IsSidebarOpen);
        using var other = Fixture.Open("almanac.pdf");
        model.ShowOutline(other, []); // late news of a document already replaced
        Assert.Single(model.Outline.Visible);
    }
}
