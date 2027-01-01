using System.Globalization;
using Glassine.Core;
using Glassine.Pdf;

namespace Glassine.Viewer.Tests;

public sealed class HistoryTests : IDisposable
{
    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 3, 5, 12, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    }

    private readonly DirectoryInfo folder = Directory.CreateTempSubdirectory("glassine-history-");
    private readonly Clock clock = new();

    public void Dispose() => folder.Delete(recursive: true);

    private string File_ => Path.Combine(folder.FullName, "Glassine", "settings.history.json");

    private ReadingHistory Open() => new(File_, clock);

    [Fact]
    public void ItLiesBesideTheSettings() =>
        Assert.Equal(File_, ReadingHistory.PathFor(Path.Combine(folder.FullName, "Glassine", "settings.json")));

    [Fact]
    public void TheLastOpenedComesFirstAndOnce()
    {
        var history = Open();
        Assert.Empty(history.Recents);
        Assert.True(history.Save());
        Assert.False(File.Exists(File_)); // there was nothing to write
        history.Opened("/papers/tides.pdf", 12);
        clock.Now += TimeSpan.FromHours(1);
        history.Opened("/papers/memo.md", null);
        clock.Now += TimeSpan.FromHours(1);
        history.Opened("/PAPERS/Tides.pdf", 13);
        Assert.Equal([("/PAPERS/Tides.pdf", 13), ("/papers/memo.md", (int?)null)], history.Recents.Select(entry => (entry.Path, entry.Pages)));
        Assert.True(history.Save());
        Assert.Equal(history.Recents, Open().Recents);
        history.Forget("/papers/tides.PDF");
        Assert.Equal("/papers/memo.md", Assert.Single(history.Recents).Path);
    }

    [Fact]
    public void ClearedItKeepsNothingOfWhatWasThere()
    {
        var before = Open();
        before.Opened("/papers/tides.pdf", 12);
        before.Remember("/papers/tides.pdf", new(3));
        before.Remember("/papers/memo.md", new(2)); // which is not in the list
        before.Save();
        string Kept() => File.ReadAllText(File_);
        Assert.Contains("tides.pdf", Kept());

        var history = Open(); // nothing of it has been read yet
        history.Clear();
        Assert.Empty(history.Recents);
        Assert.Null(history.PositionIn("/papers/tides.pdf"));
        Assert.True(history.Save());
        Assert.DoesNotContain("papers", Kept());
        Assert.Equal(File_, Assert.Single(Directory.GetFiles(Path.GetDirectoryName(File_)!))); // no copy is left beside it
        Assert.Empty(Open().Recents);
        Assert.Null(Open().PositionIn("/papers/memo.md"));

        // What is read afterwards is kept as ever.
        history.Remember("/papers/open.pdf", new(1));
        history.Save();
        Assert.Contains("open.pdf", Kept());
        Assert.DoesNotContain("tides", Kept());
    }

    [Fact]
    public void ClearingWritesOverADamagedFile()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(File_)!);
        File.WriteAllText(File_, "{ \"recents\": [ \"/papers/tides.pdf\"");
        var history = Open();
        history.Clear();
        Assert.True(history.Save());
        Assert.DoesNotContain("tides", File.ReadAllText(File_));
    }

    [Fact]
    public void OnlySoManyAreKept()
    {
        var history = Open();
        for (int index = 0; index < ReadingHistory.MostPositions + 5; index++)
        {
            clock.Now += TimeSpan.FromSeconds(1);
            history.Opened($"/papers/{index}.pdf", 1);
            history.Remember($"/papers/{index}.pdf", new(index));
        }
        Assert.Equal(ReadingHistory.MostRecents, history.Recents.Count);
        Assert.Null(history.PositionIn("/papers/4.pdf"));
        Assert.Equal(5, history.PositionIn("/papers/5.pdf")!.Page);
        history.Remember("/papers/5.pdf", new(1)); // now the latest
        clock.Now += TimeSpan.FromSeconds(1);
        history.Remember("/papers/new.pdf", new(2));
        Assert.Equal(1, history.PositionIn("/papers/5.pdf")!.Page);
        Assert.Null(history.PositionIn("/papers/6.pdf"));
    }

    [Fact]
    public void APlaceIsKeptWholeAndWithoutRegardToCase()
    {
        var place = new ReadingPosition(3, 120.5, 40, 1.25, false);
        var history = Open();
        history.Remember("/papers/tides.pdf", place);
        history.Remember("/papers/memo.md", new(2));
        history.Save();
        var again = Open();
        Assert.Equal(place, again.PositionIn("/Papers/Tides.PDF"));
        Assert.Equal(new(2), again.PositionIn("/papers/memo.md"));
        Assert.Null(again.PositionIn("/papers/other.pdf"));
    }

    [Fact]
    public void ADamagedEntryCostsOnlyItself()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(File_)!);
        File.WriteAllText(File_, """
            { "recents": [ 7, { "path": "/a.pdf" }, { "path": null, "opened": "2026-03-01T10:00:00+00:00" }, { "path": "/b.pdf", "opened": "2026-03-01T10:00:00+00:00", "pages": 4 } ],
              "positions": { "/a.pdf": "no", "/b.pdf": { "position": { "page": 3 }, "at": "2026-03-01T10:00:00+00:00" }, "/c.pdf": { "position": { "page": -1 }, "at": "2026-03-01T10:00:00+00:00" } } }
            """);
        var history = Open();
        Assert.Equal("/b.pdf", Assert.Single(history.Recents).Path);
        Assert.Equal(3, history.PositionIn("/b.pdf")!.Page);
        Assert.Null(history.PositionIn("/a.pdf"));
        Assert.Null(history.PositionIn("/c.pdf"));
        File.WriteAllText(File_, "{ damaged");
        Assert.Empty(Open().Recents);
    }

    [Fact]
    public void WhatCannotBeWrittenIsTriedAgain()
    {
        string blocked = Path.Combine(folder.FullName, "blocked");
        File.WriteAllText(blocked, "");
        var history = new ReadingHistory(Path.Combine(blocked, "history.json"), clock);
        history.Opened("/a.pdf", 1);
        Assert.False(history.Save());
        File.Delete(blocked);
        Assert.True(history.Save());
        Assert.True(File.Exists(Path.Combine(blocked, "history.json")));
    }

    /// <summary>As a virus scanner can hold it for a moment.</summary>
    [Fact]
    public void AFileThatCannotBeReadNowLosesNothing()
    {
        var before = Open();
        before.Opened("/a.pdf", 1);
        before.Opened("/b.pdf", 2);
        before.Remember("/a.pdf", new(7));
        before.Remember("/b.pdf", new(3));
        before.Window = new(10, 20, 700, 500, true);
        before.Save();

        var history = Open();
        using (new FileStream(File_, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Assert.Empty(history.Recents);
            history.Opened("/c.pdf", 3);
            history.Remember("/b.pdf", new(4));
            history.Forget("/a.pdf");
            Assert.False(history.Save());
        }
        Assert.True(history.Save());
        foreach (var known in (ReadingHistory[])[history, Open()])
        {
            Assert.Equal(["/c.pdf", "/b.pdf"], known.Recents.Select(entry => entry.Path));
            Assert.Equal(7, known.PositionIn("/a.pdf")!.Page);
            Assert.Equal(4, known.PositionIn("/b.pdf")!.Page);
            Assert.Equal(new(10, 20, 700, 500, true), known.Window);
        }
    }

    [Fact]
    public void ClearingKeepsTheWindow()
    {
        var history = Open();
        history.Opened("/a.pdf", 1);
        history.Window = new(10, 20, 700, 500);
        history.Save();
        history = Open();
        history.Clear();
        history.Save();
        Assert.Empty(Open().Recents);
        Assert.Equal(new(10, 20, 700, 500), Open().Window);
        File.WriteAllText(File_, """{ "recents": [ { "path": "/b.pdf", "opened": "2026-03-01T10:00:00+00:00" } ], "window": "no" }""");
        Assert.Null(Open().Window);
        Assert.Single(Open().Recents);
    }

    [Fact]
    public void TheListSaysWhereAndHowFar()
    {
        string home = Path.Combine(folder.FullName, "home"), papers = Path.Combine(home, "Papers");
        Directory.CreateDirectory(papers);
        string there = Path.Combine(papers, "tides.pdf");
        File.WriteAllText(there, "");
        var history = Open();
        history.Opened(there, 9);
        history.Opened(Path.Combine(papers, "gone.pdf"), 9);
        history.Remember(there, new(2));
        var rows = Recents.Rows(history, home, clock.Now.LocalDateTime);
        Assert.Equal([("gone.pdf", "Not found", true), ("tides.pdf", $"~{Path.DirectorySeparatorChar}Papers  \u00B7  p. 3 of 9", false)],
            rows.Select(row => (row.Name, row.Detail, row.IsMissing)));

        var memo = new RecentDocument(Path.Combine(home, "memo.md"), clock.Now, null);
        Assert.Equal("~", Recents.Detail(memo, null, home));
        Assert.Equal("~  \u00B7  p. 5", Recents.Detail(memo, new(4), home));
        string other = home + "work";
        Assert.Equal(other, Recents.Detail(memo with { Path = Path.Combine(other, "memo.md") }, null, home)); // not in the reader's folder
    }

    [Fact]
    public void TheFilterGoesByNameAlone()
    {
        RecentRow Row(string path) => new(path, Path.GetFileName(path), "", "", false);
        List<RecentRow> rows = [Row("/lantern/notes.pdf"), Row("/papers/Lantern - Bibliography.pdf"), Row("/papers/lantern lecture.md")];
        Assert.Equal(["Lantern - Bibliography.pdf", "lantern lecture.md"], Recents.Filter(rows, "lanT").Select(row => row.Name));
        Assert.Single(Recents.Filter(rows, "  NOTES "));
        Assert.Equal(3, Recents.Filter(rows, "   ").Count);
        Assert.Empty(Recents.Filter(rows, "nothing here"));
    }

    [Theory]
    [InlineData("en-US", "2026-03-05 00:01", "Today, 12:01 AM")]
    [InlineData("en-US", "2026-03-04 23:59", "Yesterday")]
    [InlineData("en-US", "2026-03-04 00:00", "Yesterday")]
    [InlineData("en-US", "2026-03-03 12:00", "Mar 3")]
    [InlineData("en-US", "2025-11-20 12:00", "Nov 20, 2025")]
    [InlineData("en-GB", "2026-02-03 12:00", "3 Feb")]
    [InlineData("en-GB", "2025-11-20 12:00", "20 Nov 2025")]
    public void DatesAreAsShortAsTheyCanBe(string culture, string date, string expected)
    {
        var now = new DateTime(2026, 3, 5, 12, 0, 0);
        string text = Recents.DateText(DateTime.Parse(date, CultureInfo.InvariantCulture), now, CultureInfo.GetCultureInfo(culture));
        Assert.Equal(expected, text.Replace('\u202F', ' '));
    }

    // Places

    private static readonly (double, double)[] letter = [.. Enumerable.Repeat((612.0, 792.0), 5)];

    [Theory]
    [InlineData(1.0, 700.0)]
    [InlineData(2.0, 700.0)] // wider than the window
    public void APlaceComesBackInAWindowOfAnotherSize(double scale, double width)
    {
        var layout = new PageLayout(letter, scale, width, 12);
        PixelRect Window(double y) => new(layout.Width > width ? 150 : 0, y, width, 500);
        var (page, top, left) = layout.SpotAt(Window(layout[2].Y + 100 * scale));
        Assert.Equal((2, 100.0), (page, top!.Value), new Near());
        Assert.Equal(layout.Width > width, left is not null);
        var other = new PageLayout(letter, scale * 1.5, width, 12);
        var (x, y) = other.PointAt(page, top, left);
        Assert.Equal(other[2].Y + 150 * scale, y, 6);
        if (left is { } across) Assert.Equal(other[2].X + across * other.Scale, x, 6);

        // The gap over a page is no distance on it, and is as wide at any size.
        Assert.Equal((0, null), (layout.SpotAt(Window(0)).Page, layout.SpotAt(Window(0)).Top));
        Assert.Equal(0, other.PointAt(0, null, null).Y);
        Assert.Equal((3, null), (layout.SpotAt(Window(layout[3].Y - 5)).Page, layout.SpotAt(Window(layout[3].Y - 5)).Top));
        Assert.Equal(0, layout.SpotAt(Window(layout[3].Y)).Top); // a jump to the very top of a page leaves no gap
    }

    private sealed class Near : IEqualityComparer<(int, double)>
    {
        public bool Equals((int, double) a, (int, double) b) => a.Item1 == b.Item1 && Math.Abs(a.Item2 - b.Item2) < 1e-6;
        public int GetHashCode((int, double) of) => of.Item1;
    }

    [Fact]
    public void RoundingSelectsTheHeadingWithoutChangingTheDistanceOnReload()
    {
        List<OutlineRow> outline = [new(1, "First", 0, 10), new(1, "Second", 0, 100.1)];
        var atHeading = ReadingAnchor.At(0, 100, outline, letter, selectionTop: 101);
        Assert.Equal(new ReadingAnchor(1, "Second", 0), atHeading);

        double top = 150;
        for (int i = 0; i < 30; i++)
        {
            var anchor = ReadingAnchor.At(0, top, outline, letter, selectionTop: top + 1);
            top = Assert.NotNull(anchor!.In(outline, letter)).Top;
        }
        Assert.Equal(150, top, 6);
    }

    [Fact]
    public void HeadingsFindThePlaceAfterTypesettingAgain()
    {
        List<OutlineRow> before = [new(1, "Notes", 0, 300), new(1, "Rule", 1, 100), new(1, "Notes", 3, 50)];
        Assert.Null(ReadingAnchor.At(0, 200, before, letter));
        var inRule = ReadingAnchor.At(2, 58, before, letter);
        Assert.Equal(new(1, "Rule", 750), inRule);
        Assert.Equal((2, 58.0), inRule!.In(before, letter)); // nothing has changed

        // One long page.
        (double, double)[] roll = [(612, 4000)];
        List<OutlineRow> rolled = [new(1, "Notes", 0, 300), new(1, "Rule", 0, 800), new(1, "Notes", 0, 2300)];
        Assert.Equal((0, 1550.0), inRule.In(rolled, roll));
        // A shorter section does not send the reader into the next.
        Assert.Equal((0, 976.0), inRule.In([new(1, "Notes", 0, 300), new(1, "Rule", 0, 800), new(1, "Notes", 0, 1000)], roll));
        // Of two alike the nearer is meant, and a heading that has gone is not guessed at.
        var second = ReadingAnchor.At(3, 60, before, letter);
        Assert.Equal((0, 2310.0), second!.In([rolled[0], rolled[2]], roll));
        Assert.Null(second.In([new(1, "Other", 0, 10)], roll));
    }

    [Fact]
    public void ATrimmedCacheKeepsWhatItIsTold()
    {
        var cache = new TileCache<string>(8);
        TileKey Key(int column) => new(0, column, 0, new(1, null));
        for (int column = 0; column < 4; column++) cache.Add(Key(column), $"{column}");
        cache.Trim(key => key.Column is 1 or 2);
        Assert.Equal(2, cache.Count);
        cache.Capacity = 2;
        Assert.Equal("1", cache.Recycle(_ => false)); // still the oldest first
    }

    // Settings

    [Fact]
    public void TheDefaultsAreTheMacs()
    {
        var settings = new AppSettings();
        Assert.Equal((Appearance.System, DarkPaper.Black, true), (settings.ChosenAppearance, settings.ChosenPaper, settings.InvertsPages));
        Assert.Equal(new("manuscript", 11, false), settings.Markdown);
        Assert.Null(settings.PaperInUse(systemIsDark: false));
        Assert.Equal(DarkPaper.Black, settings.PaperInUse(systemIsDark: true));
        var odd = new AppSettings { Appearance = "sepia", DarkPaper = "", MarkdownStyle = "comic", MarkdownFontSize = 17, MarkdownLayout = "scroll" };
        Assert.Equal((Appearance.System, DarkPaper.Black, MarkdownLook.Default), (odd.ChosenAppearance, odd.ChosenPaper, odd.Markdown));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void APaperChosenFromTheMenuIsSeenAtOnceAndCanBeLeft(bool systemIsDark)
    {
        var settings = new AppSettings { InvertInDarkMode = false };
        foreach (var paper in (DarkPaper?[])[DarkPaper.Charcoal, null, DarkPaper.Gray, DarkPaper.Black, null, null])
        {
            settings = settings.Showing(paper, systemIsDark);
            Assert.Equal(paper, settings.PaperInUse(systemIsDark));
            Assert.Equal(systemIsDark, settings.IsDark(systemIsDark));
            Assert.Equal(Appearance.System, settings.ChosenAppearance);
        }
    }

    [Theory]
    [InlineData(Appearance.Light, false)]
    [InlineData(Appearance.Light, true)]
    [InlineData(Appearance.Dark, false)]
    [InlineData(Appearance.Dark, true)]
    public void ChangingPaperNeverChangesAnExplicitWindowTheme(Appearance appearance, bool systemIsDark)
    {
        var paper = new AppSettings().With(appearance).Showing(DarkPaper.Gray, systemIsDark);
        Assert.Equal(DarkPaper.Gray, paper.PaperInUse(systemIsDark));
        Assert.Equal(appearance, paper.ChosenAppearance);
        Assert.Equal(appearance, paper.Showing(null, systemIsDark).ChosenAppearance);
        Assert.Null(paper.Showing(null, systemIsDark).PaperInUse(systemIsDark));
        Assert.Null(paper.WithInversion(false).PaperInUse(systemIsDark));
        Assert.Null(paper.With(Appearance.Light).PaperInUse(systemIsDark));
    }

    [Fact]
    public void ChoicesAreKeptInWordsAndTold()
    {
        string path = Path.Combine(folder.FullName, "settings.json");
        var store = new SettingsStore(path);
        int told = 0;
        store.Changed += () => told++;
        store.Update(settings => settings.With(Appearance.Dark).With(DarkPaper.Gray).With(new MarkdownLook("ink", 14, true)));
        store.Update(settings => settings.With(Appearance.Dark)); // no change
        Assert.Equal(1, told);
        string text = File.ReadAllText(path);
        foreach (string word in (string[])["\"dark\"", "\"gray\"", "\"ink\"", "14", "\"continuous\""]) Assert.Contains(word, text);
        Assert.Equal(new("ink", 14, true), new SettingsStore(path).Current.Markdown);
    }

    // The model

    [Fact]
    public void AKeptSidebarIsNotOpenedByTheOutline()
    {
        using var document = new ViewerDocument(PdfDocument.Open(Fixture.Path("almanac.pdf")), "almanac.pdf");
        var model = new ReaderModel();
        model.Show(document, sidebar: false);
        model.ShowOutline(document, [new(1, "Tides", 2, null)]);
        Assert.False(model.IsSidebarOpen);
        Assert.False(model.SidebarToKeep);
        model.OpenFind();
        Assert.Null(model.SidebarToKeep); // open for the results alone

        model.Show(document);
        Assert.Null(model.SidebarToKeep); // not known yet
        model.ShowOutline(document, [new(1, "Tides", 2, null)]);
        Assert.True(model.SidebarToKeep);
    }

    [Fact]
    public void FindBorrowsTheSidebarAndRespectsAnExplicitSwitch()
    {
        using var document = Fixture.Open("almanac.pdf");
        var model = new ReaderModel();
        model.Show(document, sidebar: false);
        model.OpenFind();
        model.CloseFind();
        Assert.False(model.IsSidebarOpen);
        model.ShowPane(SidebarPane.Highlights);
        model.OpenFind();
        model.OpenFind();
        model.CloseFind();
        Assert.True(model.IsSidebarOpen && model.ShowsHighlights);
        model.OpenFind(openResults: false);
        Assert.True(model.ShowsResults && !model.IsSidebarOpen);
        model.ShowPane(SidebarPane.Contents);
        model.CloseFind();
        Assert.True(model.ShowsContents && model.IsSidebarOpen);
    }

    [Fact]
    public void TypesetAgainTheRestStaysAsItIs()
    {
        using var document = Fixture.Open("almanac.pdf");
        using var again = Fixture.Open("almanac.pdf");
        var model = new ReaderModel();
        model.Show(document);
        model.OpenFind();
        model.ShowAgain(again);
        model.ShowOutline(again, [new(1, "Tides", 2, null)]);
        Assert.Equal((true, true, true), (model.IsFinding, model.IsSidebarOpen, model.ShowsResults));
        Assert.Single(model.Outline.Visible);
    }

    [Fact]
    public void AskingForAPasswordUsesTheMacsWords()
    {
        var model = new ReaderModel();
        model.Opening("locked.pdf");
        model.AskPassword(wasWrong: false);
        Assert.Equal((true, "Please enter the password below.", ""), (model.IsLocked, model.PasswordPrompt, model.Message));
        model.Opening("locked.pdf");
        Assert.Equal("", model.Message);
        model.AskPassword(wasWrong: true);
        Assert.Equal((true, "Invalid Password"), (model.IsLocked, model.PasswordPrompt));
        using var document = new ViewerDocument(PdfDocument.Open(Fixture.Path("locked.pdf"), "reader"), "locked.pdf", file: new(Fixture.Path("locked.pdf"), null));
        model.Show(document);
        Assert.False(model.IsLocked);
        Assert.False(document.Highlights.CanEdit); // as on the Mac, whatever the password allows
    }
}
