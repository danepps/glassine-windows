using Glassine.Core;
using Glassine.Pdf;

namespace Glassine.Viewer.Tests;

public class LinkTests
{
    private static readonly PageLink link = new(new(new PdfDestination(2), null), false), printed = new(new(null, "https://example.com/"), true);

    private static PageContent Read(ViewerDocument document, int page) => new PageTexts(document.Pdf, _ => { }).Get(page);

    [Fact]
    public void FindsWhatIsUnderAPoint()
    {
        using var document = Fixture.Open("almanac.pdf");
        var page = Read(document, 0);
        var web = page.LinkAt(new(100, 645));
        Assert.Equal(new PageLink(new(null, "https://example.org/tides?table=2"), false), web);
        Assert.Equal("https://example.org/tides?table=2", web!.Hint);
        Assert.Contains(page.Links, link => page.LinkAt(new(link.Bounds.MidX, link.Bounds.MidY))!.Hint == "Go to page 3");
        Assert.Null(page.LinkAt(new(5, 5)));
    }

    [Fact]
    public void FindsAPrintedAddress()
    {
        using var document = Fixture.Open("addresses.pdf");
        var found = Enumerable.Range(0, document.PageSizes.Count).SelectMany(at =>
        {
            var page = Read(document, at);
            return page.Text!.Lines.Where(line => line.Text.Contains("http")).Select(line =>
            {
                var box = page.Text.BoxAt(line.Range.Location + line.Text.IndexOf("http", StringComparison.Ordinal));
                return page.LinkAt(new(box.MidX, box.MidY));
            });
        }).OfType<PageLink>().ToList();
        Assert.NotEmpty(found);
        Assert.All(found, link => Assert.True(link is { IsPrinted: true, Target.Address: not null }));
    }

    [Fact]
    public void AClickOnALinkFollowsItAndADragDoesNothing()
    {
        var press = new LinkPress(4, 4);
        Assert.Equal(LinkPressResult.Hold, press.Press(link, 1, false, 10, 10));
        Assert.Equal(LinkPressResult.Hold, press.Move(90, 90));
        Assert.Null(press.Release(null)); // let go beside it
        press.Press(link, 1, false, 10, 10);
        press.Move(60, 10);
        Assert.Equal(link, press.Release(link)); // moved, but let go on it
        Assert.False(press.IsHeld);
        press.Press(link, 2, false, 10, 10);
        Assert.Null(press.Release(link)); // the first click of the two did it
        press.Press(link, 1, true, 10, 10);
        Assert.Equal(link, press.Release(link));
        press.Press(link, 1, false, 10, 10);
        Assert.Null(press.Release(link with { Target = new(new PdfDestination(3), null) }));
        press.Press(link, 1, false, 10, 10);
        press.Cancel();
        Assert.Null(press.Release(link));
        Assert.Equal(LinkPressResult.Select, press.Press(null, 1, false, 10, 10));
        Assert.Null(press.Release(null));
    }

    [Fact]
    public void APrintedAddressIsTextToo()
    {
        var press = new LinkPress(4, 4);
        Assert.Equal(LinkPressResult.Hold, press.Press(printed, 1, false, 10, 10));
        Assert.Equal(LinkPressResult.Hold, press.Move(13, 12));
        Assert.Equal(printed, press.Release(printed));
        press.Press(printed, 1, false, 10, 10);
        Assert.Equal(LinkPressResult.Select, press.Move(15, 10));
        Assert.Null(press.Release(printed));
        Assert.Equal(LinkPressResult.Select, press.Press(printed, 2, false, 10, 10)); // a word
        Assert.Equal(LinkPressResult.Select, press.Press(printed, 1, true, 10, 10)); // the selection's new end
    }

    [Fact]
    public void AnAddressHidesNothing()
    {
        Assert.Equal("app:a%E2%80%AEfdp.exe%0A%C2%A0 b\u00E9\u6F6E", LinkWords.Visible("app:a\u202Efdp.exe\n\u00A0 b\u00E9\u6F6E"));
        Assert.Equal("", LinkWords.Visible(""));
        Assert.Equal(4, new[] { LinkRefusal.Network, LinkRefusal.NotAFile, LinkRefusal.Scheme, LinkRefusal.Shortcut }.Select(LinkWords.Reason).Distinct().Count());
    }

    // Places

    [Fact]
    public void ADestinationIsAPlaceOnThePageAsShown()
    {
        using var document = Fixture.Open("almanac.pdf");
        double height = document.PageSizes[2].Height;
        Assert.Equal((2, height - 700, 72), ViewerDocument.PlaceOf(document.Pdf, new(2, 72, 700)));
        Assert.Equal((2, null, null), ViewerDocument.PlaceOf(document.Pdf, new(2)));
        Assert.Equal((2, height - 700, null), ViewerDocument.PlaceOf(document.Pdf, new(2, null, 700)));
        Assert.Equal((2, 0, null), ViewerDocument.PlaceOf(document.Pdf, new(2, null, 5000)));
        Assert.Equal((2, null, 0), ViewerDocument.PlaceOf(document.Pdf, new(2, -9, null)));
    }

    [Fact]
    public void OnAPageOnItsSideTheWaysAreExchanged()
    {
        using var document = Fixture.Open("rotated.pdf");
        int page = Enumerable.Range(0, document.PageSizes.Count).First(at => document.Pdf.Pages[at].Geometry.Rotation == 90);
        var box = document.Pdf.Pages[page].Geometry.Box;
        Assert.Equal((page, 30, null), ViewerDocument.PlaceOf(document.Pdf, new(page, box.MinX + 30, null)));
        Assert.Equal((page, null, 40), ViewerDocument.PlaceOf(document.Pdf, new(page, null, box.MinY + 40)));
    }

    [Fact]
    public void TheReaderIsAtTheTopOfTheWindow()
    {
        var layout = new PageLayout([(100, 200), (100, 200)], 2, 400, 12); // pages from 12 to 412 and from 424
        Assert.Equal((0, 0), layout.PlaceAt(0));
        Assert.Equal((0, 50), layout.PlaceAt(112));
        Assert.Equal((0, 199.5), layout.PlaceAt(411));
        Assert.Equal((1, 0), layout.PlaceAt(Scrolling.PageTop(layout, 1)));
        Assert.Equal((1, 1), layout.PlaceAt(426));
        Assert.Equal((0, 0), new PageLayout([], 2, 400, 12).PlaceAt(10));
    }

    [Fact]
    public void BackAndForward()
    {
        PageAnchor a = new(0, 0, 0.1), b = new(3, 0, 0.2), c = new(5, 0, 0.3), d = new(7, 0, 0);
        var history = new NavigationHistory();
        Assert.Null(history.Back(a));
        history.Left(a);
        history.Left(b);
        Assert.Equal((true, false), (history.CanGoBack, history.CanGoForward));
        Assert.Equal(b, history.Back(c)); // scrolled to c since
        Assert.Equal(a, history.Back(b));
        Assert.Equal((false, true), (history.CanGoBack, history.CanGoForward));
        Assert.Null(history.Back(a));
        Assert.Equal(b, history.Forward(a));
        Assert.Equal(c, history.Forward(b));
        Assert.Null(history.Forward(c));
        history.Back(c);
        history.Left(d); // a new way on
        Assert.False(history.CanGoForward);
        Assert.Equal(d, history.Back(b));
        history.Clear();
        Assert.False(history.CanGoBack || history.CanGoForward);
    }

    // The outline

    private static OutlineTree Tree(params (int Level, string Title, int? Page, double? Top)[] rows) =>
        new([.. rows.Select(row => new OutlineRow(row.Level, row.Title, row.Page, row.Top))]);

    private static string Seen(OutlineTree tree) => string.Join(' ', tree.Visible.Select(entry => new string('.', entry.Depth) + entry.Title));

    [Fact]
    public void ATreeIsOpenAtFirstAndClosesAndOpens()
    {
        var tree = Tree((1, "A", 0, 0), (2, "B", 0, 9), (3, "C", 1, 0), (2, "D", 1, 5), (1, "E", 2, 0));
        Assert.Equal("A .B ..C .D E", Seen(tree));
        OutlineEntry a = tree.Visible[0], b = tree.Visible[1], c = tree.Visible[2], e = tree.Visible[4];
        Assert.Equal([true, true, false, false, false], tree.Visible.Select(entry => entry.HasChildren));

        b.Toggle();
        Assert.Equal("A .B .D E", Seen(tree));
        a.Toggle();
        Assert.Equal("A E", Seen(tree));
        a.Toggle();
        Assert.Equal("A .B .D E", Seen(tree)); // B as it was left
        a.Toggle();
        tree.Expand(b); // out of sight
        a.Toggle();
        Assert.Equal("A .B ..C .D E", Seen(tree));
        e.Toggle();
        Assert.Equal("A .B ..C .D E", Seen(tree));

        Assert.Same(b, tree.Left(c));
        Assert.Same(b, tree.Left(b));
        Assert.False(b.IsExpanded);
        Assert.Same(a, tree.Left(b));
        Assert.Same(b, tree.Right(b));
        Assert.Same(c, tree.Right(b));
        Assert.Same(c, tree.Right(c));
        Assert.Same(e, tree.Left(e));
    }

    [Fact]
    public void SkippedLevelsNestAsOnTheMac()
    {
        Assert.Equal("A .B C .D .E ..F", Seen(Tree((3, "A", 0, 0), (4, "B", 0, 0), (1, "C", 0, 0), (3, "D", 0, 0), (2, "E", 0, 0), (6, "F", 0, 0))));
        Assert.True(Tree().IsEmpty);
        Assert.Equal(-1, Tree().IndexAt(0, 0));
    }

    /// <summary>The Mac's OutlineSync tests.</summary>
    [Fact]
    public void TheEntryTheReaderIsIn()
    {
        var tree = Tree((1, "One", 0, 12), (2, "One.a", 0, 392), (2, "One.b", 1, 12), (1, "Two", 2, 12));
        Assert.Equal([-1, 0, 0, 1, 1, 1, 2, 3, 3], new (int, double)[] {(0, 0), (0, 12), (0, 391), (0, 392), (0, 700), (1, 11), (1, 12), (2, 12), (9, 0) }
            .Select(at => tree.IndexAt(at.Item1, at.Item2)));
        tree.Visible[0].Toggle(); // a closed chapter answers for what is in it
        Assert.Equal(0, tree.IndexAt(1, 100));
        Assert.Equal(1, tree.IndexAt(2, 100));

        var figures = Tree((1, "Ch1", 0, 0), (1, "Ch2", 3, 0), (1, "Ch3", 6, 0), (1, "Figures", 1, 0), (2, "Fig 1", 1, 0), (2, "Fig 2", 4, 392), (1, "Online", null, null), (1, "Top", 8, null));
        string At(int page, double top) => figures.Visible[figures.IndexAt(page, top)].Title;
        Assert.Equal(["Ch3", "Ch3", "Fig 2", "Fig 2", "Ch2", "Ch2", "Fig 1", "Fig 1", "Ch1", "Top"],
            (string[])[At(7, 700), At(6, 0), At(4, 500), At(5, 500), At(4, 300), At(3, 0), At(1, 0), At(2, 700), At(0, 700), At(8, 0)]);
    }

    [Fact]
    public void AFilesOwnOutlineAndTheLackOfOne()
    {
        var model = new ReaderModel();
        using (var document = Fixture.Open("almanac.pdf"))
        {
            model.Show(document);
            Assert.False(model.HasNoHeadings); // not known yet
            model.ShowOutline(document, document.Outline);
            Assert.Equal(5, model.Outline.Visible.Count); // what the file has closed is open too
            Assert.Equal([0, 1, 2, 0, 0], model.Outline.Visible.Select(entry => entry.Depth));
            Assert.Null(model.Outline.Visible[4].Row.Page); // it leads to the web, and as on the Mac nowhere
            Assert.False(model.HasNoHeadings);
        }
        using var bare = Fixture.Open("columns.pdf");
        model.Show(bare);
        model.ShowOutline(bare, bare.Outline);
        Assert.True(model.HasNoHeadings && model.Outline.IsEmpty && !model.IsSidebarOpen);
    }

    // Go to Page

    [Fact]
    public void GoesToThePageThatIsTyped()
    {
        using var document = Fixture.Open("almanac.pdf");
        var field = new PageField(document, 1);
        Assert.Equal(("2", $"1\u2013{document.PageSizes.Count}"), (field.Text, field.Placeholder));
        Assert.True(field.TryTarget("1", out var first));
        Assert.Equal(0, first);
        Assert.True(field.TryTarget("2", out var unchanged));
        Assert.Null(unchanged);
        Assert.True(field.TryTarget(" 3 ", out var third));
        Assert.Equal(2, third);
        foreach (string invalid in (string[])["99", "-4", "", "x", "2.5", "99999999999"])
            Assert.False(field.TryTarget(invalid, out _));
    }

    [Theory]
    [InlineData("60%", 60)]
    [InlineData(" 100 % ", 100)]
    [InlineData("0", 0)]
    [InlineData("-1", null)]
    [InlineData("101", null)]
    [InlineData("60%%", null)]
    [InlineData("x", null)]
    public void ContinuousJumpValidatesPercentages(string input, int? wanted)
    {
        Assert.Equal(wanted.HasValue, PageField.TryPercent(input, out int percent));
        if (wanted is not null) Assert.Equal(wanted, percent);
    }

    [Fact]
    public void GoesToThePageWithALabel()
    {
        using var document = Fixture.Open("labels.pdf");
        var labels = document.Pdf.PageLabels;
        var field = new PageField(document, 0);
        Assert.Equal(("i", $"label or 1\u2013{labels.Count}"), (field.Text, field.Placeholder));
        Assert.True(field.TryTarget("i", out var same));
        Assert.Null(same);
        Assert.True(field.TryTarget("1", out var labelled));
        Assert.Equal(labels.Index().First(page => page.Item == "1").Index, labelled);
        Assert.Equal("1", labels[3]);
    }

    [Fact]
    public void TheDocumentKnowsWhereItIs()
    {
        using var memo = new ViewerDocument(PdfDocument.Open(Fixture.Path("columns.pdf")), "Memo.md", [], path: "/x/Memo.md");
        Assert.Equal(("/x/Memo.md", null), (memo.Path, memo.File));
        using var file = new ViewerDocument(PdfDocument.Open(Fixture.Path("columns.pdf")), "columns.pdf", file: new("/x/columns.pdf", null));
        Assert.Equal("/x/columns.pdf", file.Path);
    }
}
