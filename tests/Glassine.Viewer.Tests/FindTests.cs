using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using Glassine.Pdf;

namespace Glassine.Viewer.Tests;

public class FindTests
{
    /// <summary>A session whose interface thread is the test's own.</summary>
    private sealed class Desk : IDisposable
    {
        private readonly BlockingCollection<Action> posted = [];
        public FindSession Find { get; }
        public PdfDocument? Document { get; }
        public List<int> Shown { get; } = [];

        public Desk(PdfDocument document)
        {
            Document = document;
            Find = new(posted.Add);
            Find.Shown += hit => Shown.Add(hit.Index);
            Find.SetDocument(document);
        }

        public Desk(string name) : this(PdfDocument.Open(Fixture.Path(name))) { }

        /// <summary>Does what is posted until something is so.</summary>
        public void Until(Func<bool> so)
        {
            while (!so()) Assert.True(DoOne(), "Nothing more came.");
        }

        public void Finish() => Until(() => !Find.InProgress);

        public bool DoOne(int milliseconds = 20_000)
        {
            if (!posted.TryTake(out var work, milliseconds)) return false;
            work();
            return true;
        }

        public void Dispose()
        {
            Find.SetDocument(null);
            Document?.Dispose();
        }
    }

    /// <summary>As when a selection is searched for that a line ends in.</summary>
    [Fact]
    public void WordsOnTwoLinesAreFoundOnlyWhenAskedFor()
    {
        using var desk = new Desk("columns.pdf");
        const string words = "the consti- tution of";
        Assert.True(desk.Find.Search(words));
        desk.Finish();
        Assert.Empty(desk.Find.Hits);
        Assert.True(desk.Find.Search(words, acrossLines: true));
        desk.Finish();
        Assert.Equal("the consti-\ntution of", Assert.Single(desk.Find.Hits).Match.Text);
        Assert.False(desk.Find.Search(words)); // the find field telling that it has been given them
        desk.Find.SetDocument(desk.Document, again: true);
        desk.Finish();
        Assert.Single(desk.Find.Hits);
        Assert.True(desk.Find.Search("the consti-"));
    }

    [Fact]
    public void FindsCountsAndSteps()
    {
        using var desk = new Desk("almanac.pdf");
        var find = desk.Find;
        Assert.Equal(("", "", false), (find.Count, find.Status, find.CanStep));
        Assert.True(find.Search(" ferry "));
        Assert.Equal(("", "0 results \u00B7 Searching\u2026"), (find.Count, find.Status));
        desk.Finish();
        Assert.Equal(("Match 1 of 3", "3 results", true), (find.Count, find.Status, find.CanStep));
        Assert.Equal([0], desk.Shown); // the first is gone to by itself

        Assert.True(find.Step(1, "ferry"));
        Assert.Equal("Match 2 of 3", find.Count);
        find.Step(1, "ferry");
        find.Step(1, "ferry");
        Assert.Equal("Match 1 of 3", find.Count);
        find.Step(-1, "ferry");
        Assert.Equal("Match 3 of 3", find.Count);
        Assert.Equal([0, 1, 2, 0, 2], desk.Shown);

        Assert.False(find.Search("ferry")); // the same again does not start over
        Assert.Equal("Match 3 of 3", find.Count);
        Assert.Equal(3, find.MarkedOn(1).Count());
        Assert.Empty(find.MarkedOn(0));
    }

    [Fact]
    public void TheFirstHitArrivesBeforeTheRestOfItsPage()
    {
        using var desk = new Desk("almanac.pdf");
        desk.Find.Search("ferry");
        desk.Until(() => desk.Find.Hits.Count > 0);
        Assert.Equal(1, Assert.Single(desk.Find.Hits).Match.PageIndex);
        desk.Finish();
        Assert.Equal(3, desk.Find.MarkedOn(1).Count());
        Assert.Equal([0], desk.Shown);
    }

    [Fact]
    public void WhatIsNotThere()
    {
        using var desk = new Desk("almanac.pdf");
        desk.Find.Search("walrus");
        Assert.True(desk.Find.Step(1, "walrus")); // still looking
        desk.Finish();
        Assert.Equal(("No matches", "No matches"), (desk.Find.Count, desk.Find.Status));
        Assert.False(desk.Find.Step(1, "walrus"));
        Assert.True(desk.Find.Step(1, "ferry")); // new words are searched for
        desk.Finish();
        Assert.Equal("Match 1 of 3", desk.Find.Count);
    }

    [Fact]
    public void AccentsAndCapitalsDoNotMatter()
    {
        using var desk = new Desk("almanac.pdf");
        desk.Find.Search("cafe");
        desk.Finish();
        Assert.Equal(["caf\u00E9", "Caf\u00E9"], desk.Find.Hits.Select(hit => hit.Term));
    }

    [Fact]
    public void ANewSearchTakesOverFromTheLast()
    {
        using var desk = new Desk(LongPdf.Make(300));
        var find = desk.Find;
        int cleared = 0;
        find.Cleared += () => cleared++;
        find.Search("tide");
        desk.Until(() => find.Hits.Count > 0);
        Assert.True(find.InProgress);
        find.Search("sheet 7");
        Assert.Empty(find.Hits);
        desk.Finish();
        // What was still posted of the first search is dropped.
        while (desk.DoOne(200)) { }
        Assert.All(find.Hits, hit => Assert.Equal("Sheet 7", hit.Term));
        Assert.Equal(1 + 10, find.Hits.Count); // 7 and 70 to 79
        Assert.Equal(Enumerable.Range(0, 11), find.Hits.Select(hit => hit.Index));

        find.Start("");
        Assert.Equal(("", "", false, 3), (find.Count, find.Status, find.CanStep, cleared));
        Assert.Empty(find.MarkedOn(7));
    }

    [Fact]
    public void ResultsComeWhileItSearchesAndTheReaderCanStepAmongThem()
    {
        using var desk = new Desk(LongPdf.Make(300));
        var find = desk.Find;
        find.Search("tide");
        desk.Until(() => find.Hits.Count > 0);
        Assert.True(find.InProgress);
        Assert.EndsWith("\u2026", find.Count);
        find.Step(1, "tide");
        int at = find.Index;
        desk.Finish();
        Assert.Equal(at, find.Index); // later results do not move the reader
        Assert.Equal(600, find.Hits.Count);
    }

    [Fact]
    public void WithVeryManyOnlyTheCurrentOneIsMarked()
    {
        using var desk = new Desk(LongPdf.Make(300));
        desk.Find.Search("tide"); // twice a page
        desk.Finish();
        Assert.EndsWith("Only the selected match is highlighted", desk.Find.Status);
        desk.Find.Show(101);
        Assert.Same(desk.Find.Hits[101].Match, Assert.Single(desk.Find.MarkedOn(50)));
        Assert.Empty(desk.Find.MarkedOn(51));
    }

    [Fact]
    public void ADamagedPageIsPassedOver()
    {
        using var desk = new Desk(LongPdf.Make(5, damaged: 2));
        Assert.Equal(5, desk.Document!.PageCount);
        desk.Find.Search("sheet");
        desk.Finish();
        Assert.Equal([0, 1, 3, 4], desk.Find.Hits.Select(hit => hit.Match.PageIndex));

        // Nor does it stop a copy, or a press on it.
        using var document = new ViewerDocument(LongPdf.Make(5, damaged: 2), "damaged");
        Assert.Contains("Sheet 4", document.CopyText(new(0, 0, 4, null)));
        Assert.Null(new PageTexts(document.Pdf, _ => { }).Get(2).Text);
    }

    [Fact]
    public void RowsSayWhereAndWhatIsAround()
    {
        using var desk = new Desk("columns.pdf");
        desk.Find.Search("company");
        desk.Finish();
        var hit = desk.Find.Hits.Single();
        Assert.Equal("Page 1", hit.Page);
        Assert.Equal("\u2026whether the consti- tution of the ferry ", hit.Before);
        Assert.Equal("company", hit.Term);
        Assert.StartsWith(" allowed a second boat. The well- known", hit.After);
        Assert.EndsWith("\u2026", hit.After);
        Assert.Equal($"{hit.Page}. {hit.Before}{hit.Term}{hit.After}", hit.ToString());

        using var labels = new Desk("labels.pdf");
        labels.Find.Search("sheet");
        labels.Finish();
        Assert.Equal(["Page i \u00B7 PDF 1", "Page ii \u00B7 PDF 2", "Page iii \u00B7 PDF 3", "Page 1 \u00B7 PDF 4", "Page 2 \u00B7 PDF 5", "Page A-1 \u00B7 PDF 6", "Page A-2 \u00B7 PDF 7"],
            labels.Find.Hits.Select(found => found.Page));
        Assert.Equal(("", "Sheet", " 1"), (labels.Find.Hits[0].Before, labels.Find.Hits[0].Term, labels.Find.Hits[0].After));
    }

    [Fact]
    public void ClosingTheDocumentEndsTheSearch()
    {
        var desk = new Desk(LongPdf.Make(300));
        desk.Find.Search("tide");
        desk.Until(() => desk.Find.Hits.Count > 0);
        desk.Dispose();
        while (desk.DoOne(200)) { }
        Assert.Empty(desk.Find.Hits);
        Assert.False(desk.Find.InProgress);
    }

    [Fact]
    public void GoingToAMatchScrollsOnlyWhenItIsOutOfSight()
    {
        var window = new PixelRect(0, 1000, 800, 900);
        Assert.Equal((0, 1000), Scrolling.ToShow(new(100, 1400, 50, 20), window, 40));
        Assert.Equal((0, 2700), Scrolling.ToShow(new(100, 3000, 50, 20), window, 40));
        Assert.Equal((0, 710), Scrolling.ToShow(new(100, 1010, 50, 20), window, 40)); // too near the edge
        Assert.Equal((290, 1000), Scrolling.ToShow(new(1000, 1400, 50, 20), window, 40));
        Assert.Equal((960, 1000), Scrolling.ToShow(new(1000, 1400, 900, 20), window, 40)); // wider than the window: its beginning
        Assert.Equal((60, 1000), Scrolling.ToShow(new(100, 1400, 50, 20), window with { X = 90 }, 40));
    }

    [Fact]
    public void ADragOutsideTheWindowPullsHarderTheFurtherItIs()
    {
        Assert.Equal(0, Scrolling.Pull(0, 500));
        Assert.Equal(0, Scrolling.Pull(500, 500));
        Assert.True(Scrolling.Pull(-1, 500) < 0);
        Assert.True(Scrolling.Pull(-50, 500) < Scrolling.Pull(-10, 500));
        Assert.Equal(80, Scrolling.Pull(5000, 500));
    }

    [Fact]
    public void ADocumentTypesetAgainIsSearchedAgainWithoutMovingTheReader()
    {
        using var desk = new Desk("almanac.pdf");
        desk.Find.Search("ferry");
        desk.Finish();
        desk.Shown.Clear();
        desk.Find.SetDocument(desk.Document, again: true);
        desk.Finish();
        Assert.Equal("Match 1 of 3", desk.Find.Count);
        Assert.Empty(desk.Shown);
        desk.Find.Step(1, "ferry");
        Assert.Equal([1], desk.Shown);
        desk.Find.Search("tide");
        desk.Finish();
        Assert.Equal(0, desk.Shown[^1]); // a new search goes to its first again
    }

    [Fact]
    public void TheSidebarFollowsTheFinding()
    {
        using var document = Fixture.Open("almanac.pdf");
        var model = new ReaderModel();
        model.OpenFind();
        Assert.False(model.IsFinding); // nothing to find in
        model.Show(document);
        model.OpenFind();
        Assert.Equal((true, true, true), (model.IsFinding, model.IsSidebarOpen, model.ShowsResults));
        model.ShowOutline(document, []); // late, and empty: it does not take the results away
        Assert.True(model.IsSidebarOpen);
        model.DismissResults();
        Assert.Equal((true, false, true), (model.IsFinding, model.IsSidebarOpen, model.ShowsContents));
        model.ShowPane(SidebarPane.Contents);
        model.CloseFind();
        Assert.Equal((false, true), (model.IsFinding, model.IsSidebarOpen)); // the contents stay
        model.OpenFind();
        model.Show(document);
        Assert.Equal((false, true), (model.IsFinding, model.ShowsContents));
    }
}

/// <summary>A PDF of invented text, made in memory.</summary>
internal static class LongPdf
{
    /// <param name="damaged">A page whose object is missing.</param>
    public static PdfDocument Make(int pages, int damaged = -1)
    {
        var file = new StringBuilder("%PDF-1.4\n");
        List<int> offsets = [];
        void Add(string body)
        {
            offsets.Add(file.Length);
            file.Append(CultureInfo.InvariantCulture, $"{offsets.Count} 0 obj\n{body}\nendobj\n");
        }

        Add("<< /Type /Catalog /Pages 2 0 R >>");
        Add($"<< /Type /Pages /Count {pages} /Kids [{string.Join(' ', Enumerable.Range(0, pages).Select(page => $"{4 + 2 * page} 0 R"))}] >>");
        Add("<< /Type /Font /Subtype /Type1 /BaseFont /Times-Roman >>");
        for (int page = 0; page < pages; page++)
        {
            string content = $"BT /F 12 Tf 72 700 Td (Sheet {page}) Tj 0 -20 Td (The tide went out and the tide came in.) Tj ET";
            Add(page == damaged ? "null" : $"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Resources << /Font << /F 3 0 R >> >> /Contents {5 + 2 * page} 0 R >>");
            Add($"<< /Length {content.Length} >>\nstream\n{content}\nendstream");
        }
        int start = file.Length;
        file.Append(CultureInfo.InvariantCulture, $"xref\n0 {offsets.Count + 1}\n0000000000 65535 f \n");
        foreach (int offset in offsets) file.Append(CultureInfo.InvariantCulture, $"{offset:0000000000} 00000 n \n");
        file.Append(CultureInfo.InvariantCulture, $"trailer\n<< /Size {offsets.Count + 1} /Root 1 0 R >>\nstartxref\n{start}\n%%EOF\n");
        return PdfDocument.Open(Encoding.ASCII.GetBytes(file.ToString()));
    }
}
