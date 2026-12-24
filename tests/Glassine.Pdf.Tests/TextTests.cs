using Glassine.Core;
using Granularity = Glassine.Core.PageTextMap.Granularity;

namespace Glassine.Pdf.Tests;

public class TextTests
{
    [Fact]
    public void LinesInReadingOrderDownOneColumnAndThenTheNext()
    {
        using var document = Fixture.Open("columns");
        var text = document.Pages[0].Text;
        Assert.Equal(["The harbour board met on the first", "Monday to consider whether the consti-",
            "tution of the ferry company allowed a", "second boat. The well-", "known objections were read aloud, and",
            "the chair asked for calm.", "Nothing was decided. The minutes were", "sent to the printer, who lost them, and",
            "the matter was taken up again the fol-", "lowing spring by a new board."], text.Lines.Select(line => line.Text));
        Assert.Equal(string.Join('\n', text.Lines.Select(line => line.Text)), text.Text);
        Assert.Equal(72, text.Lines[0].Bounds.MinX, 0);
        Assert.Equal(320, text.Lines[6].Bounds.MinX, 0);
        Assert.False(text.IsScan);
        Assert.True(text.HasText);
    }

    [Theory]
    [InlineData("almanac")]
    [InlineData("columns")]
    [InlineData("addresses")]
    [InlineData("scan")]
    [InlineData("scripts")]
    [InlineData("rotated")]
    [InlineData("overhang")]
    [InlineData("ligatures")]
    public void EveryIndexHasABoxExceptLineBreaks(string name)
    {
        using var document = Fixture.Open(name);
        foreach (var page in document.Pages)
        {
            var text = page.Text;
            for (int index = 0; index < text.Text.Length; index++)
            {
                if (text.Text[index] == '\n') Assert.True(text.BoxAt(index).IsNull);
                else if (text.Text[index] != ' ') Assert.False(text.BoxAt(index).IsEmpty, $"{name} page {page.Index + 1}, {index}");
            }
        }
    }

    [Fact]
    public void ScriptsAndCharactersOutsideTheBasicPlane()
    {
        using var document = Fixture.Open("scripts");
        var text = document.Pages[0].Text;
        string[] lines = [.. text.Lines.Select(line => line.Text.Normalize())];
        // Right-to-left lines come out in the order they are read. (PDFKit gives these two reversed and in pieces.)
        Assert.Equal(["港口在早晨很安静", "みなとの朝は静かです", "שלום לנמל", "مرحبا بالميناء"], lines[..4]);
        Assert.Equal("\U0001D400\U0001D401 maths \U0001F6A2 ship", lines[4]);
        // PDFium takes ligatures apart.
        Assert.Equal("été été coffee office straße", lines[5]);

        int ship = text.Find("\U0001F6A2").Location;
        Assert.Equal(text.BoxAt(ship), text.BoxAt(ship + 1));
        Assert.Equal(20, text.BoxAt(ship).Width, 0);
        Assert.Equal(ship, text.CharacterAt(text.BoxAt(ship).Center()));
        // A letter after the pairs is still where its own index says.
        Fixture.Near(new PdfRect(212, 576, 10, 20), text.BoxAt(text.Find("ship").Location), 1);
    }

    /// <summary>PDFium reads the first line as 'An of icial of er': see <see cref="DroppedLetters"/>.</summary>
    [Fact]
    public void ALetterWiderThanItsAdvanceIsNotLostWhenItIsDoubled()
    {
        using var document = Fixture.Open("overhang");
        var text = document.Pages[0].Text;
        Assert.Equal(["An official offer", "off the cliff", "pfff said she", "bold off", "official in a form"], text.Lines.Select(line => line.Text));

        // The letter put back stands an advance after the one before it: 0.278 em of 12 points.
        int first = text.Find("official").Location + 1;
        PdfRect one = text.BoxAt(first), two = text.BoxAt(first + 1);
        Fixture.Near(new PdfRect(one.X + 3.336, one.Y, one.Width, one.Height), two, 0.01);
        int third = text.Find("pfff").Location + 3;
        Assert.Equal(text.BoxAt(third - 2).X + 2 * 3.336, text.BoxAt(third).X, 0.01);
        int inForm = text.Find("official in").Location + 1;
        Assert.Equal(text.BoxAt(inForm).X + 3.336, text.BoxAt(inForm + 1).X, 0.01);
    }

    [Fact]
    public void TextOutsideTheCropBoxIsLeftOut()
    {
        using var document = Fixture.Open("cropped");
        foreach (var page in document.Pages)
        {
            Assert.Equal("Inside the crop box", page.Text.Text);
            Fixture.Near(new PdfRect(150, 397.5, 101.4, 13.4), page.Text.Lines[0].Bounds, 1);
        }
    }

    [Fact]
    public void TurnedPagesAreSelectedLikeUprightOnes()
    {
        using var document = Fixture.Open("rotated");
        foreach (var page in document.Pages)
        {
            var text = page.Text;
            Assert.Equal(["Turned by " + page.Geometry.Rotation + " degrees", "the second line reads on", "and the third ends here"],
                text.Lines.Select(line => line.Text));

            // Shown upright, whichever way the page is turned: lines go down the display.
            double[] tops = [.. text.Lines.Select(line => page.Geometry.ToDisplay(line.Bounds).MinY)];
            Assert.Equal(tops.Order(), tops);

            var second = text.BoxAt(text.Find("second").Location + 2).Center();
            Assert.Equal("second", text.TextIn(text.Select(second, second, Granularity.Word)!.Value));
            Assert.Equal("the second line reads on", text.TextIn(text.Select(second, second, Granularity.Line)!.Value));
            var third = text.BoxAt(text.Find("third").Location + 2).Center();
            Assert.Equal("second line reads on\nand the third", text.TextIn(text.Select(second, third, Granularity.Word)!.Value));
            Assert.True(text.IsOverText(second));
            Assert.Equal(text.Find("second").Location + 2, text.CharacterAt(second));
        }
    }

    [Fact]
    public void LinesInARangeAreCutToIt()
    {
        using var document = Fixture.Open("columns");
        var text = document.Pages[0].Text;
        var range = text.Find("whether the consti-\ntution of ");
        var lines = text.LinesIn(range);
        Assert.Equal(["whether the consti-", "tution of"], lines.Select(line => line.Text));
        Assert.True(lines[0].Bounds.MinX > 150);
        Assert.Equal(72, lines[1].Bounds.MinX, 0);
    }

    // Copying. From CopyCleanupTests.swift, pdfSelectionIsCleanedUp.

    [Fact]
    public void APdfSelectionIsCleanedUp()
    {
        using var document = Fixture.Open("columns");
        var all = new TextRange(0, document.Pages[1].Text.Text.Length);
        Assert.Equal("The text of the constitution says otherwise.", document.CopyText([new(1, all)]));
    }

    [Fact]
    public void CopyingAcrossColumnsAndPages()
    {
        using var document = Fixture.Open("columns");
        string copied = document.CopyText(document.Pages.Select(page => new PdfTextSpan(page.Index, new(0, page.Text.Text.Length))));
        Assert.Contains("whether the constitution of the ferry", copied);
        Assert.Contains("again the following spring", copied);
        Assert.Contains("well-known objections", document.CopyText([new(0, new(0, document.Pages[0].Text.Text.Length))], word => word is "known" or "well"));
        Assert.DoesNotContain("consti-", copied);
    }

    /// <summary>
    /// PDFium takes them apart as it reads, so the text as it is on the page
    /// has letters too. The Mac's has the ligatures themselves there, and "st"
    /// for the long s when it is copied.
    /// </summary>
    [Fact]
    public void LigaturesAreCopiedAsLetters()
    {
        using var document = Fixture.Open("ligatures");
        var text = document.Pages[0].Text;
        Assert.Equal(["An official offer to finish the waffles on the effi-", "cient flight.", "Fast to the pier.", "The lo\u017Ft bell."],
            text.Lines.Select(line => line.Text));
        Assert.Equal("An official offer to finish the waffles on the efficient flight.\nFast to the pier.\nThe lo\u017Ft bell.",
            document.CopyText([new(0, new(0, text.Text.Length))], word => word == "efficient"));
    }

    [Fact]
    public void TextUnderRectangles()
    {
        using var document = Fixture.Open("columns");
        var text = document.Pages[0].Text;
        var range = text.Find("whether the consti-\ntution of");
        var (words, start) = text.TextUnder(text.LinesIn(range).Select(line => line.Bounds));
        Assert.Equal("whether the consti- tution of", words);
        Assert.Equal(range.Location, start);
        Assert.Equal(("", null), text.TextUnder([new PdfRect(0, 0, 50, 50)]));
    }
}

/// <summary>From ScanPageTests in the Mac app's PageTextMapTests.swift.</summary>
public class ScanPageTests
{
    private static readonly string[] Lines = [.. Enumerable.Range(0, 20).Select(n => $"Line {n} where scholars argue the point.")];

    /// <summary>The picture tagged as a figure, as at JSTOR; drawn over real text; and cut into strips.</summary>
    public static TheoryData<int> Scans => [0, 2, 4];

    private static PdfPageText Page(int index)
    {
        using var document = Fixture.Open("scan");
        return document.Pages[index].Text;
    }

    [Theory, MemberData(nameof(Scans))]
    public void TheScanIsOneTextBearingGraphic(int index)
    {
        var page = Page(index);
        Assert.True(page.IsScan);
        var graphic = Assert.Single(page.Map.Graphics);
        Assert.True(graphic.IsTextBearing);
        Fixture.Near(new PdfRect(0, 0, 612, 792), page.ScanArea);
        Assert.StartsWith("\uFFFC\nLine 0 where", page.Text);
        Assert.Equal(Lines, page.Lines.Select(line => line.Text));
    }

    [Theory, MemberData(nameof(Scans))]
    public void WordLineAndCharacterSelection(int index)
    {
        var page = Page(index);
        int line3 = page.Find("Line 3 ").Location;
        var scholars = page.Find("scholars", line3);
        var point = page.Bounds(scholars).Center();
        Assert.Equal("scholars", page.TextIn(page.Select(point, point, Granularity.Word)!.Value));
        Assert.Equal(Lines[3], page.TextIn(page.Select(point, point, Granularity.Line)!.Value));

        var argue = page.Find("argue", line3 + 50);
        PdfRect from = page.BoxAt(scholars.Location), to = page.BoxAt(argue.End - 1);
        var dragged = page.Select(new(from.MinX + 1, from.MidY), new(to.MaxX - 1, to.MidY), Granularity.Character);
        Assert.Equal("scholars argue the point.\nLine 4 where scholars argue", page.TextIn(dragged!.Value));
    }

    [Theory, MemberData(nameof(Scans))]
    public void EdgeSelectionsLeaveTheScanOut(int index)
    {
        var page = Page(index);
        var line18 = page.Find("Line 18 ");
        var point = page.Bounds(new(line18.Location, 4)).Center();
        Assert.Equal(Lines[18] + "\n" + Lines[19], page.TextIn(page.SelectToEnd(point, Granularity.Word)!.Value));
        string fromTop = page.TextIn(page.SelectFromStart(point, Granularity.Line)!.Value);
        Assert.StartsWith("Line 0 where", fromTop);
        Assert.EndsWith(Lines[18], fromTop);
        Assert.DoesNotContain('\uFFFC', fromTop);
    }

    [Theory, MemberData(nameof(Scans))]
    public void TheCharacterUnderAPointIsTheTexts(int index)
    {
        var page = Page(index);
        var scholars = page.Find("scholars", page.Find("Line 2 ").Location);
        Assert.Equal(scholars.Location + 2, page.CharacterAt(page.BoxAt(scholars.Location + 2).Center()));
        Assert.Null(page.CharacterAt(new(10, 10)));
    }

    /// <summary>
    /// Page 4 is text with a small picture, page 6 text on a background that
    /// fills the page: neither is a scan.
    /// </summary>
    [Theory, InlineData(3), InlineData(5)]
    public void AnOrdinaryPageIsNotAScan(int index)
    {
        var page = Page(index);
        Assert.False(page.IsScan);
        Assert.Empty(page.Map.Graphics);
        Assert.DoesNotContain('\uFFFC', page.Text);
        Assert.True(page.HasText);
    }

    [Fact]
    public void AScanWithoutRecognisedTextHasNothingToSelect()
    {
        var page = Page(1);
        Assert.True(page.IsScan);
        Assert.False(page.HasText);
        Assert.Empty(page.Lines);
        Assert.Equal("", page.Text);
        Assert.False(page.IsOverText(new(300, 400)));
        Assert.Null(page.CharacterAt(new(300, 400)));
    }

    [Fact]
    public void CopyingDropsThePicture()
    {
        using var document = Fixture.Open("scan");
        string copied = document.CopyText([new(0, new(0, document.Pages[0].Text.Text.Length))]);
        Assert.StartsWith("Line 0 where", copied);
        Assert.DoesNotContain('\uFFFC', copied);
    }
}

/// <summary>From TextLinkGeometryTests in the Mac app's TextLinkTests.swift.</summary>
public class TextLinkGeometryTests
{
    private const string EndingInSlash =
        "https://example.org/2026/11/09/the-reverse-lighthouse-scenario-keepers-may-only-need-to-wait-rather-than-paint-it/";
    private const string Long = "https://www.example.com/news/harbour/article/final-2026-ferry-timetable-results-islands-"
        + "clinch-6-sailings-with-the-new-pier-what-they-can--and-cant--do-next-184618858.html";

    private static PdfPageText Page()
    {
        using var document = Fixture.Open("addresses");
        return document.Pages[0].Text;
    }

    /// <summary>The range of an address the page has broken over lines.</summary>
    private static TextRange Find(PdfPageText page, string address)
    {
        int start = page.Find(address[..30]).Location, at = start;
        foreach (char c in address)
        {
            if (page.Text[at] == '\n') at++;
            Assert.Equal(c, page.Text[at++]);
        }
        return new(start, at - start);
    }

    [Theory, InlineData(EndingInSlash, 2), InlineData(Long, 3)]
    public void AWrappedAddressIsJoinedWholeFromEveryLine(string address, int lineCount)
    {
        var page = Page();
        var lines = page.LinesIn(Find(page, address));
        Assert.Equal(lineCount, lines.Count);
        foreach (var line in lines)
        foreach (int index in new[] { line.Range.Location, line.Range.Location + line.Range.Length / 2, line.Range.End - 1 })
            Assert.Equal(address, page.AddressAt(page.BoxAt(index).Center()));
    }

    [Fact]
    public void WithoutTheGeometryItRunsOnIntoTheNextParagraph()
    {
        var page = Page();
        int index = Find(page, EndingInSlash).Location + 5;
        Assert.Equal(EndingInSlash + "Marquee", TextLinks.Url(page.Text, index));
        Assert.Equal(EndingInSlash, page.AddressAt(index));
    }

    [Fact]
    public void NoEvidenceNoRefusal()
    {
        var page = Page();
        var address = Find(page, EndingInSlash);
        int lastRun = page.Text.LastIndexOf('\n', address.End - 1) + 1;
        TextRange previous = new(lastRun, address.End - lastRun), next = page.Find("Marquee");
        Assert.False(page.LineWrapped(previous, next));
        Assert.True(page.LineWrapped(previous, next, [.. page.LineBoxes().Take(2)]));
    }

    [Fact]
    public void OrdinaryTextIsNotALink()
    {
        var page = Page();
        Assert.Null(page.AddressAt(page.Find("Closing").Location));
        Assert.Null(page.AddressAt(new PdfPoint(5, 5)));
    }
}
