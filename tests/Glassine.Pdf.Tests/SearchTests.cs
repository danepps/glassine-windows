using Glassine.Core;

namespace Glassine.Pdf.Tests;

public class SearchTests
{
    private static string[] Find(string text, string query, PdfSearchOptions? options = null) =>
        [.. new TextSearch(query, options ?? PdfSearchOptions.Default).Find(text).Select(range => range.In(text))];

    /// <summary>
    /// Each checked against what NSString finds with the Mac app's options. The
    /// Mac app takes ligatures apart before it asks, and so does PDFium: see
    /// <see cref="PartOfAWordWithALigatureIsFound"/>.
    /// </summary>
    [Theory]
    [InlineData("Café", "cafe", "Café")]
    [InlineData("cafe", "CAFÉ", "cafe")]
    [InlineData("na\u00EFve", "naive", "na\u00EFve")]
    [InlineData("re\u0301sume\u0301 now", "resume", "re\u0301sume\u0301")]
    [InlineData("o\uFB03ce", "office", "o\uFB03ce")]
    [InlineData("o\uFB03ce", "of", null)]
    [InlineData("o\uFB03ce", "ice", null)]
    [InlineData("\uFB00", "f", null)]
    [InlineData("Straße", "STRASSE", "Straße")]
    [InlineData("strasse", "straße", "strasse")]
    [InlineData("Søren", "soren", null)]
    [InlineData("İstanbul", "istanbul", "İstanbul")]
    [InlineData("x²", "x2", "x²")]
    [InlineData("H₂O", "h2o", "H₂O")]
    [InlineData("½", "1", null)]
    [InlineData("ΟΔΟΣ", "οδος", "ΟΔΟΣ")]
    [InlineData("ガ", "カ", null)]
    [InlineData("ёлка", "елка", "ёлка")]
    [InlineData("\u05E9\u05C1\u05DC\u05D5\u05DD", "\u05E9\u05DC\u05D5\u05DD", "\u05E9\u05C1\u05DC\u05D5\u05DD")]
    [InlineData("\u0623", "\u0627", null)]
    [InlineData("한국", "ㅎ", null)]
    [InlineData("well-known", "well known", null)]
    [InlineData("don\u2019t", "don't", null)]
    [InlineData("two\nlines", "two lines", null)]
    [InlineData("a\u00A0b", "a b", null)]
    [InlineData("\U0001D400\U0001F6A2x", "\U0001F6A2", "\U0001F6A2")]
    public void MatchesAsNSStringDoes(string text, string query, string? expected) =>
        Assert.Equal(expected is null ? [] : [expected], Find(text, query));

    [Fact]
    public void Options()
    {
        Assert.Equal(["Tide", "tide"], Find("Tide, tide", "tide"));
        Assert.Equal(["tide"], Find("Tide, tide", "tide", new() { IgnoreCase = false }));
        Assert.Equal(["cafe"], Find("café cafe", "cafe", new() { IgnoreDiacritics = false }));
        Assert.Equal(["two\nlines"], Find("two\nlines", "two lines", new() { AcrossLines = true }));
        Assert.Empty(Find("anything", ""));
        Assert.Equal(["aa", "aa"], Find("aaaaa", "aa"));
    }

    [Fact]
    public void ResultsComeInReadingOrderWithTheirPlaces()
    {
        using var document = Fixture.Open("almanac");
        var matches = document.Search("the").ToList();
        Assert.Equal(matches.OrderBy(match => match.PageIndex).ThenBy(match => match.Range.Location), matches);
        Assert.Equal([0, 1, 2], matches.Select(match => match.PageIndex).Distinct());
        var first = document.Search("harbour").First();
        Assert.Equal((0, "harbour"), (first.PageIndex, first.Text));
        Fixture.Near(document.Pages[0].Text.Bounds(first.Range), Assert.Single(first.Rects), 0.01);

        Assert.Equal(["café", "Café"], document.Search("CAFE").Select(match => match.Text));
    }

    [Fact]
    public void AMatchOverTwoLinesHasARectangleForEach()
    {
        using var document = Fixture.Open("almanac");
        const string words = "older than the lighthouse";
        Assert.Empty(document.Search(words));
        var match = Assert.Single(document.Search(words, new() { AcrossLines = true }));
        Assert.Equal("older than\nthe lighthouse", match.Text);
        Assert.Equal(2, match.Rects.Count);
        Assert.True(match.Rects[0].MinY > match.Rects[1].MinY);
        Assert.Equal(72, match.Rects[1].MinX, 0);
    }

    [Fact]
    public void ResultsArriveAPageAtATimeAndCanBeStopped()
    {
        using var document = Fixture.Open("labels");
        using var cancel = new CancellationTokenSource();
        var found = new List<string>();
        Assert.Throws<OperationCanceledException>(() =>
        {
            foreach (var match in document.Search("sheet", cancel: cancel.Token))
            {
                found.Add(match.Text);
                if (found.Count == 2) cancel.Cancel();
            }
        });
        Assert.Equal(["Sheet", "Sheet"], found);
    }

    [Fact]
    public void CancellationStopsBetweenMatchesOnTheSamePage()
    {
        using var document = Fixture.Open("almanac");
        using var cancel = new CancellationTokenSource();
        using var matches = document.Search("ferry", cancel: cancel.Token).GetEnumerator();
        Assert.True(matches.MoveNext());
        Assert.Equal(1, matches.Current.PageIndex); // all three are on this page
        cancel.Cancel();
        Assert.Throws<OperationCanceledException>(() => matches.MoveNext());
    }

    [Fact]
    public async Task SearchingInTheBackground()
    {
        using var document = Fixture.Open("almanac");
        var pages = new List<int>();
        int matches = 0;
        await foreach (var (page, found) in document.SearchAsync("piano"))
        {
            pages.Add(page);
            matches += found.Count;
        }
        Assert.Equal([0, 1, 2], pages);
        Assert.Equal(1, matches);

        using var cancel = new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
        {
            await foreach (var _ in document.SearchAsync("piano", cancel: cancel.Token)) cancel.Cancel();
        });
    }

    /// <summary>Files Glassine did not make say U+FB03; so may the query, pasted from one.</summary>
    [Fact]
    public void JoinedLettersAreFoundByTheirLetters()
    {
        using var document = Fixture.Open("scripts");
        foreach (var (query, word) in new[] { ("office", "office"), ("o\uFB03ce", "office"), ("offi", "offi"), ("coffee", "coffee") })
        {
            var match = Assert.Single(document.Search(query));
            Assert.Equal(word, match.Text);
            Assert.Equal(document.Pages[0].Text.Bounds(match.Range), Assert.Single(match.Rects));
        }
    }

    /// <summary>
    /// From PageTextSearchTests.swift, on a file that says U+FB00 to U+FB06. A
    /// match that begins or ends in a ligature marks the whole of it.
    /// </summary>
    [Theory]
    [InlineData("ficial", "official", 2)]
    [InlineData("of", "official", 0)]
    [InlineData("OFF", "offer", 0)]
    [InlineData("nish", "finish", 2)]
    [InlineData("inish", "finish", 1)]
    [InlineData("fles", "waffles", 3)]
    [InlineData("waf", "waffles", 0)]
    [InlineData("ight", "flight", 2)]
    [InlineData("light", "flight", 1)]
    [InlineData("as", "Fast", 1)]
    [InlineData("los", "lo\u017Ft", 0)]
    public void PartOfAWordWithALigatureIsFound(string query, string word, int offset)
    {
        using var document = Fixture.Open("ligatures");
        var text = document.Pages[0].Text;
        var place = new TextRange(text.Find(word).Location + offset, query.Length);
        var match = Assert.Single(document.Search(query), match => match.Range == place);
        Assert.Equal(text.Bounds(place), Assert.Single(match.Rects));
        for (int index = place.Location; index < place.End; index++) Assert.False(text.BoxAt(index).IsEmpty);
    }

    [Fact]
    public void AMatchThatBeginsInALigatureMarksTheWholeOfIt()
    {
        using var document = Fixture.Open("ligatures");
        var text = document.Pages[0].Text;
        var ligature = text.BoxAt(text.Find("official").Location + 1);
        Assert.Equal(ligature.MinX, Assert.Single(Assert.Single(document.Search("icial")).Rects).MinX);
        Assert.Equal(ligature.MaxX, Assert.Single(document.Search("of").First().Rects).MaxX);
    }

    [Fact]
    public void WordsWithADoubledItalicLetterAreFound()
    {
        using var document = Fixture.Open("overhang");
        var matches = document.Search("official").ToList();
        Assert.Equal(["official", "official"], matches.Select(match => match.Text));
        // The advances of all eight letters, at 12 points.
        Assert.All(matches, match => Assert.Equal(34.68, Assert.Single(match.Rects).Width, 0.01));
        Assert.Single(document.Search("off the cliff"));
        Assert.Single(document.Search("bold off"));
        Assert.Empty(document.Search("of icial"));
    }

    [Fact]
    public void ScansAndOtherScripts()
    {
        using var scan = Fixture.Open("scan");
        Assert.Equal([0, 2, 3, 4, 5], scan.Search("line 7 where").Select(match => match.PageIndex));
        using var scripts = Fixture.Open("scripts");
        Assert.Equal(["早晨", "静か", "לנמל", "\U0001F6A2"],
            new[] { "早晨", "静か", "לנמל", "\U0001F6A2" }.Select(query => Assert.Single(scripts.Search(query)).Text));
        Assert.Equal(2, scripts.Search("ete").Count());
    }
}
