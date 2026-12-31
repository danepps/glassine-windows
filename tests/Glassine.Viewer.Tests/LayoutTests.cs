using Glassine.Pdf;

namespace Glassine.Viewer.Tests;

public class LayoutTests
{
    private static readonly (double, double)[] letters = [.. Enumerable.Repeat((612.0, 792.0), 5)];

    [Fact]
    public void PagesAreStackedAndCentredOnWholePixels()
    {
        var layout = new PageLayout([(612, 792), (792, 612), (100.3, 50.7)], 1.25, 1200.6, 10);
        Assert.Equal(1200, layout.Width);
        Assert.Equal(new PixelRect(217, 10, 765, 990), layout[0]);
        Assert.Equal(new PixelRect(105, 1010, 990, 765), layout[1]);
        Assert.Equal(new PixelRect(537, 1785, 125, 63), layout[2]);
        Assert.Equal(1858, layout.Height);
    }

    [Fact]
    public void AWidePageMakesTheColumnWiderThanTheWindow()
    {
        var layout = new PageLayout(letters, 2, 800, 10);
        Assert.Equal(1244, layout.Width);
        Assert.Equal(10, layout[0].X);
    }

    /// <summary>The layout and the tiles must agree on a page's size, or the last row of tiles is cut short.</summary>
    [Fact]
    public void PageSizesAreTheRenderersOwn()
    {
        foreach (string name in (string[])["almanac.pdf", "rotated.pdf", "cropped.pdf"])
        {
            using var pdf = PdfDocument.Open(Fixture.Path(name));
            var sizes = pdf.ReadPageSizes();
            foreach (double scale in (double[])[0.37, 1, 4 / 3.0, 1.9999, 2.5])
                for (int page = 0; page < sizes.Length; page++)
                    Assert.Equal(pdf.Pages[page].PixelSize(scale), PageLayout.PageSize(sizes[page], scale));
        }
    }

    [Fact]
    public void FindsPagesByHeight()
    {
        var layout = new PageLayout(letters, 1, 700, 10); // tops at 10, 812, 1614, 2416, 3218
        Assert.Equal(0, layout.PageAt(-5));
        Assert.Equal(0, layout.PageAt(811));
        Assert.Equal(1, layout.PageAt(812));
        Assert.Equal(4, layout.PageAt(99999));
        Assert.Equal((0, 1), layout.PagesBetween(0, 812));
        Assert.Equal((0, 2), layout.PagesBetween(0, 813));
        Assert.Equal((1, 1), layout.PagesBetween(802, 812)); // the gap alone
        Assert.Equal((4, 5), layout.PagesBetween(3300, 9000));
        Assert.Equal((5, 5), layout.PagesBetween(4015, 9000));
    }

    [Fact]
    public void TheCurrentPageIsTheOneWithMostOfTheWindow()
    {
        var layout = new PageLayout(letters, 1, 700, 10);
        Assert.Equal(0, layout.CurrentPage(0, 600));
        Assert.Equal(0, layout.CurrentPage(500, 600));
        Assert.Equal(1, layout.CurrentPage(520, 600));
        Assert.Equal(0, layout.CurrentPage(0, 1624)); // both whole: the earlier
        Assert.Equal(4, layout.CurrentPage(3400, 600));
        Assert.Equal(1, layout.CurrentPage(1604.5, 5)); // in the gap: the page above
    }

    [Theory]
    [InlineData(1.5)]
    [InlineData(0.4)]
    public void AnAnchorSurvivesAChangeOfZoom(double scale)
    {
        var before = new PageLayout(letters, 1, 700, 10);
        var after = new PageLayout(letters, scale, 700, 10);
        var anchor = before.AnchorAt(350, 1614 + 396);
        Assert.Equal(2, anchor.Page);
        var (x, y) = after.PointAt(anchor);
        Assert.Equal(after[2].Y + after[2].Height / 2, y, 6);
        Assert.Equal(after[2].X + after[2].Width / 2, x, 0);
    }

    /// <summary>The scroller's offset is as it was when the display's scale changes: it is to be read by the scale the layout was made for.</summary>
    [Theory]
    [InlineData(1, 1.5)]
    [InlineData(1.5, 1)]
    [InlineData(1.25, 2)]
    public void AnotherDisplayScaleKeepsThePlace(double from, double to)
    {
        (double, double)[] pages = [.. Enumerable.Repeat((612.0, 792.0), 100)];
        double zoom = ZoomLevels.FitWidth(pages, 1000, 12);
        PageLayout before = PageLayout.For(pages, zoom, from, 1000, 12), after = PageLayout.For(pages, zoom, to, 1000, 12);
        double offset = (before[39].Y + before[39].Height / 4) / from;
        var anchor = before.AnchorAtOffset(0, offset);
        Assert.Equal(39, anchor.Page);
        Assert.Equal(0.25, anchor.Y, 6);
        double again = after.PointAt(anchor).Y / after.Density;
        Assert.Equal(anchor with { X = 0 }, after.AnchorAtOffset(0, again) with { X = 0, Y = anchor.Y });
        Assert.InRange(again, offset - 40, offset + 40); // each page is rounded to whole pixels
    }

    [Fact]
    public void AnEmptyDocumentHasNoPlaces()
    {
        var layout = new PageLayout([], 1, 700, 10);
        Assert.Equal(0, layout.Height);
        Assert.Equal((0, 0), layout.PagesBetween(0, 100));
        Assert.Equal(0, layout.CurrentPage(0, 100));
        Assert.Equal((0, 0), layout.PointAt(layout.AnchorAt(5, 5)));
        Assert.Equal(0, Scrolling.Target(ScrollCommand.NextPage, layout, 0, 100, 24));
    }

    [Theory]
    [InlineData(ScrollCommand.NextPage, 0, 802)]
    [InlineData(ScrollCommand.NextPage, 1000, 1604)]
    [InlineData(ScrollCommand.PreviousPage, 1604, 802)]
    [InlineData(ScrollCommand.PreviousPage, 0, 0)]
    [InlineData(ScrollCommand.NextPage, 3420, 3420)]
    [InlineData(ScrollCommand.LastPage, 0, 3208)]
    [InlineData(ScrollCommand.FirstPage, 2000, 0)]
    [InlineData(ScrollCommand.WindowDown, 100, 676)]
    [InlineData(ScrollCommand.WindowUp, 100, 0)]
    public void PagingKeys(ScrollCommand command, double from, double to) =>
        Assert.Equal(to, Scrolling.Target(command, new PageLayout(letters, 1, 700, 10), from, 600, 24)); // ends at 3420

    /// <summary>The Mac's rule for a continuous Markdown page.</summary>
    [Fact]
    public void OneTallPageMovesByWindows()
    {
        var layout = new PageLayout([(612, 5000)], 1, 700, 10);
        Assert.Equal(576, Scrolling.Target(ScrollCommand.NextPage, layout, 0, 600, 24));
        Assert.Equal(424, Scrolling.Target(ScrollCommand.PreviousPage, layout, 1000, 600, 24));
        Assert.Equal(4420, Scrolling.Target(ScrollCommand.LastPage, layout, 0, 600, 24));
    }

    [Fact]
    public void ZoomSteps()
    {
        Assert.Equal(1.1, ZoomLevels.In(1));
        Assert.Equal(1.1, ZoomLevels.In(1.001));
        Assert.Equal(0.9, ZoomLevels.Out(1));
        Assert.Equal(1, ZoomLevels.In(0.93));
        Assert.Equal(8, ZoomLevels.In(8));
        Assert.Equal(0.1, ZoomLevels.Out(0.1));
        foreach (double step in ZoomLevels.Steps.Skip(1).SkipLast(1)) Assert.Equal(step, ZoomLevels.Out(ZoomLevels.In(step)));
        Assert.Equal(1.1, ZoomLevels.ByWheel(1, 120), 9);
        Assert.Equal(1, ZoomLevels.ByWheel(ZoomLevels.ByWheel(1, 40), -40), 9);
        Assert.Equal(8, ZoomLevels.ByWheel(7.9, 1200));
    }

    [Fact]
    public void FitWidthFillsTheWindowWithTheWidestPage()
    {
        double zoom = ZoomLevels.FitWidth([(612, 792), (792, 612)], 1080, 12);
        Assert.Equal(1056, 792 * ZoomLevels.ActualSize * zoom, 6);
        Assert.Equal(1, ZoomLevels.FitWidth([], 1080, 12));
        Assert.Equal(1, ZoomLevels.FitWidth(letters, 0, 12));
    }
}
