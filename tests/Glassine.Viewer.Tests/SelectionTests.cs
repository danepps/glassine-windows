using Glassine.Core;
using Glassine.Pdf;

namespace Glassine.Viewer.Tests;

public class SelectionTests
{
    /// <summary>A selector on a document, and the points on its lines.</summary>
    private sealed class Reader(string name) : IDisposable
    {
        public ViewerDocument Document { get; } = Fixture.Open(name);
        public TextSelector Selector => field ??= new(Document.PageSizes.Count, page => Document.Pdf.Pages[page].Text);

        /// <summary>The left or right edge of the first letters that read so, in the middle of their height.</summary>
        public PagePoint At(int page, string words, bool after = false)
        {
            var text = Document.Pdf.Pages[page].Text;
            int start = text.Text.IndexOf(words, StringComparison.Ordinal);
            Assert.True(start >= 0, words);
            var box = text.BoxAt(after ? start + words.Length - 1 : start);
            return new(page, new(after ? box.MaxX - 0.1 : box.MinX + 0.1, box.MidY));
        }

        public string? Copied => Selector.Selection is { } selection ? Document.CopyText(selection) : null;

        public void Dispose() => Document.Dispose();
    }

    [Fact]
    public void AClickSelectsNothingAndTwoAWordAndThreeALine()
    {
        using var reader = new Reader("columns.pdf");
        var place = reader.At(0, "harbour");
        reader.Selector.Press(place, 1, extend: false);
        Assert.Null(reader.Selector.Selection);
        reader.Selector.Press(place, 2, extend: false);
        Assert.Equal("harbour", reader.Copied);
        reader.Selector.Press(place, 3, extend: false);
        Assert.Equal("The harbour board met on the first", reader.Copied);
        reader.Selector.Press(place, 1, extend: false);
        Assert.Null(reader.Selector.Selection);
    }

    [Theory, InlineData(20, 704), InlineData(300, 704)]
    public void TwoClicksBesideTheTextSelectNothing(double x, double y)
    {
        using var reader = new Reader("columns.pdf");
        reader.Selector.Press(new(0, new(x, y)), 2, extend: false);
        Assert.Null(reader.Selector.Selection);
        reader.Selector.Press(new(0, new(x, y)), 3, extend: false);
        Assert.Null(reader.Selector.Selection);
    }

    /// <summary>Each page of the file is turned another way, and reads upright as shown.</summary>
    [Theory, InlineData(0), InlineData(1), InlineData(2), InlineData(3)]
    public void TurnedPages(int page)
    {
        using var reader = new Reader("rotated.pdf");
        reader.Selector.Press(reader.At(page, "second"), 2, extend: false);
        Assert.Equal("second", reader.Copied);
        reader.Selector.Press(reader.At(page, "second"), 3, extend: false);
        Assert.Equal("the second line reads on", reader.Copied);
    }

    [Fact]
    public void TextIsAlsoCopiedAsItIsOnThePage()
    {
        using var reader = new Reader("columns.pdf");
        reader.Selector.Press(reader.At(0, "whether"), 1, extend: false);
        reader.Selector.Drag(reader.At(0, "ferry", after: true));
        Assert.Equal("whether the constitution of the ferry", reader.Copied);
        var selection = reader.Selector.Selection!;
        Assert.Equal("whether the consti-\ntution of the ferry", reader.Document.RawText(selection));
        Assert.Equal(("whether the consti- tution of the ferry", true), reader.Document.WordsToFind(selection));

        reader.Selector.Press(reader.At(0, "harbour"), 2, extend: false);
        Assert.Equal(("harbour", false), reader.Document.WordsToFind(reader.Selector.Selection!));
        reader.Selector.SelectAll();
        Assert.InRange(reader.Document.WordsToFind(reader.Selector.Selection!).Words.Length, 150, 200);
    }

    [Fact]
    public void ADragForwardsOrBackwardsIsCopiedAsFlowingText()
    {
        using var reader = new Reader("columns.pdf");
        PagePoint from = reader.At(0, "Monday"), to = reader.At(0, "boat.", after: true);
        const string words = "Monday to consider whether the constitution of the ferry company allowed a second boat.";
        reader.Selector.Press(from, 1, extend: false);
        reader.Selector.Drag(to);
        Assert.Equal(words, reader.Copied);
        reader.Selector.Press(to, 1, extend: false);
        reader.Selector.Drag(from);
        Assert.Equal(words, reader.Copied);
        reader.Selector.Drag(to); // back to where it began
        Assert.Null(reader.Selector.Selection);
    }

    [Fact]
    public void ADictionaryKeepsTheHyphensThatBelong()
    {
        using var reader = new Reader("columns.pdf");
        reader.Selector.Press(reader.At(0, "well-"), 1, extend: false);
        reader.Selector.Drag(reader.At(0, "known", after: true));
        Assert.Equal("well-known", reader.Document.CopyText(reader.Selector.Selection!, word => word is "well" or "known" or "well-known"));
    }

    [Fact]
    public void ADragAfterTwoClicksGoesByWords()
    {
        using var reader = new Reader("columns.pdf");
        reader.Selector.Press(reader.At(0, "arbour"), 2, extend: false);
        reader.Selector.Drag(reader.At(0, "met on"));
        Assert.Equal("harbour board met", reader.Copied);
        reader.Selector.Drag(reader.At(0, "The harbour"));
        Assert.Equal("The harbour", reader.Copied);
    }

    [Fact]
    public void ShiftMovesTheEndAndKeepsTheBeginning()
    {
        using var reader = new Reader("columns.pdf");
        reader.Selector.Press(reader.At(0, "board"), 1, extend: false);
        reader.Selector.Press(reader.At(0, "first", after: true), 1, extend: true);
        Assert.Equal("board met on the first", reader.Copied);
        reader.Selector.Press(reader.At(0, "met", after: true), 1, extend: true);
        Assert.Equal("board met", reader.Copied);
        reader.Selector.Press(reader.At(0, "The harbour"), 1, extend: true);
        Assert.Equal("The harbour", reader.Copied);

        reader.Selector.Clear();
        reader.Selector.Press(reader.At(0, "met"), 1, extend: true); // nothing to extend: an ordinary click
        Assert.Null(reader.Selector.Selection);
    }

    [Fact]
    public void ADragOverSeveralPages()
    {
        using var reader = new Reader("labels.pdf");
        reader.Selector.Press(reader.At(4, "5"), 1, extend: false);
        reader.Selector.Drag(reader.At(2, "Sheet"));
        Assert.Equal((2, 0, 4, 6), (reader.Selector.Selection!.FirstPage, reader.Selector.Selection.Start, reader.Selector.Selection.LastPage, reader.Selector.Selection.End));
        string copied = reader.Copied!;
        Assert.Contains("Sheet 3", copied);
        Assert.Contains("Sheet 4", copied);
        Assert.DoesNotContain("Sheet 5", copied);
    }

    [Fact]
    public void SelectingAllReadsNoPage()
    {
        using var document = Fixture.Open("labels.pdf");
        var selector = new TextSelector(document.PageSizes.Count, _ => throw new InvalidOperationException("It read a page."));
        selector.SelectAll();
        Assert.Equal(new TextSelection(0, 0, 6, null), selector.Selection);
        string copied = document.CopyText(selector.Selection!);
        Assert.All(Enumerable.Range(1, 7), sheet => Assert.Contains($"Sheet {sheet}", copied));
    }

    [Fact]
    public void ShiftAfterSelectingAllCutsItShort()
    {
        using var reader = new Reader("labels.pdf");
        reader.Selector.SelectAll();
        reader.Selector.Press(reader.At(0, "Sheet", after: true), 1, extend: true);
        Assert.Equal("Sheet", reader.Copied);
    }

    [Fact]
    public void TheWordsOfAScanWithoutItsPicture()
    {
        using var reader = new Reader("scan.pdf");
        reader.Selector.Press(reader.At(0, "scholars"), 2, extend: false);
        Assert.Equal("scholars", reader.Copied);
        reader.Selector.Press(new(1, new(300, 400)), 2, extend: false); // a picture alone
        Assert.Null(reader.Selector.Selection);
        reader.Selector.SelectAll();
        Assert.DoesNotContain('\uFFFC', reader.Copied!);
    }

    [Fact]
    public void RangesByPage()
    {
        var selection = new TextSelection(2, 5, 4, 7);
        Assert.Null(selection.RangeOn(1, 10));
        Assert.Equal(new TextRange(5, 5), selection.RangeOn(2, 10));
        Assert.Equal(new TextRange(0, 10), selection.RangeOn(3, 10));
        Assert.Equal(new TextRange(0, 7), selection.RangeOn(4, 10));
        Assert.Null(selection.RangeOn(5, 10));
        Assert.Null(selection.RangeOn(3, 0));
        Assert.Null(new TextSelection(0, int.MaxValue, 1, 0).RangeOn(0, 10));
    }

    [Fact]
    public void ClicksAreCountedToThree()
    {
        var clicks = new ClickCounter(TimeSpan.FromMilliseconds(500), 4, 4);
        int Press(int milliseconds, double x) => clicks.Press(TimeSpan.FromMilliseconds(milliseconds), x, 0);
        Assert.Equal([1, 2, 3, 3], [Press(0, 10), Press(400, 12), Press(800, 11), Press(1200, 11)]);
        Assert.Equal(1, Press(1300, 20));
        Assert.Equal(1, Press(1900, 20));
        Assert.Equal(2, Press(2000, 20));
    }

    /// <summary>Points and rectangles go to the layout and back, whichever way the page is turned and wherever its crop box is.</summary>
    [Theory, InlineData("rotated.pdf"), InlineData("cropped.pdf")]
    public void PlacesOnPagesAndInTheLayoutAgree(string name)
    {
        using var document = Fixture.Open(name);
        var layout = new PageLayout(document.PageSizes, 1.7, 1500, 20);
        for (int page = 0; page < layout.PageCount; page++)
        {
            var geometry = document.Pdf.Pages[page].Geometry;
            var line = document.Pdf.Pages[page].Text.Lines[0].Bounds;
            var placed = layout.RectOf(page, geometry, line);
            Assert.False(placed.Intersect(layout[page]).IsEmpty);
            if (name == "rotated.pdf") Assert.True(placed.Width > placed.Height); // it reads across as shown
            var middle = layout.PointAt(page, geometry, placed.X + placed.Width / 2, placed.Y + placed.Height / 2);
            Assert.InRange(middle.Point.X, line.MidX - 1, line.MidX + 1);
            Assert.InRange(middle.Point.Y, line.MidY - 1, line.MidY + 1);
        }
    }

    [Fact]
    public void SelectAllMarksOnlyLinesNearTheWindowAsItMovesOnOnePage()
    {
        using var document = Fixture.Open("columns.pdf");
        var layout = new PageLayout(document.PageSizes, 2, 1500, 20);
        var page = document.Pdf.Pages[0];
        var text = page.Text;
        var all = new TextRange(0, text.Text.Length);
        foreach (var line in new[] { text.Lines[0], text.Lines[^1] })
        {
            var rect = layout.RectOf(0, page.Geometry, line.Bounds);
            var middle = new PixelRect(rect.X + rect.Width / 2, rect.Y + rect.Height / 2, 1, 1);
            Assert.Equal(rect, Assert.Single(layout.SelectionIn(text, page.Geometry, all, middle)));
        }
        Assert.Empty(layout.SelectionIn(text, page.Geometry, all, layout[1]));
    }

    [Fact]
    public void LinesSetCloseDoNotOverlap()
    {
        var parted = PagePlaces.Parted([new(0, 0, 100, 14), new(0, 12, 80, 14), new(200, 12, 50, 14), new(0, 40, 90, 14)]);
        Assert.Equal([new(0, 0, 100, 13), new(0, 13, 80, 13), new(200, 12, 50, 14), new(0, 40, 90, 14)], parted);
    }

    [Fact]
    public async Task TextArrivesWithoutWaiting()
    {
        using var document = Fixture.Open("labels.pdf");
        var arrived = new TaskCompletionSource<int>();
        var texts = new PageTexts(document.Pdf, page => arrived.TrySetResult(page)) { Capacity = 2 };
        Assert.Null(texts.Ready(3));
        Assert.Equal(3, await arrived.Task.WaitAsync(TimeSpan.FromSeconds(20)));
        Assert.Equal("Sheet 4", texts.Ready(3)!.Text!.Text);
        texts.Get(4);
        texts.Get(3);
        texts.Get(5); // the one unused longest, page 4, goes
        Assert.NotNull(texts.Ready(3));
        Assert.Null(texts.Ready(4));
    }

    /// <summary>The marks lie over the letters, which must stay easy to read: 4.5 to 1, as the accessibility rules have it.</summary>
    [Theory, InlineData(null), InlineData(DarkPaper.Black), InlineData(DarkPaper.Charcoal), InlineData(DarkPaper.Gray)]
    public void LettersCanBeReadUnderTheMarks(DarkPaper? paper)
    {
        uint blank = ViewerDocument.PaperColor(paper), ink = paper is { } dark ? new DarkPixels(dark).Apply(0) : 0;
        var colors = MarkColors.On(paper);
        foreach (var veil in (Veil[])[colors.Selection, colors.Match])
        {
            double marked = Light(blank, veil), letters = Light(ink, veil);
            Assert.True(Contrast(marked, letters) >= 4.5, $"{veil}: {Contrast(marked, letters)}");
            Assert.True(Contrast(marked, Light(blank, default)) >= 1.2, $"{veil} hardly shows");
        }

        static double Contrast(double a, double b) => (Math.Max(a, b) + 0.05) / (Math.Min(a, b) + 0.05);

        static double Light(uint under, Veil veil)
        {
            double Channel(int shift, byte over) =>
                DarkPaperLevels.LinearLight(((under >> shift & 255) * (255 - veil.Alpha) + over * veil.Alpha) / 255.0 / 255);
            return 0.2126 * Channel(16, veil.Red) + 0.7152 * Channel(8, veil.Green) + 0.0722 * Channel(0, veil.Blue);
        }
    }
}
