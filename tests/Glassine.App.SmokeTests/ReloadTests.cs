using FlaUI.Core.WindowsAPI;
using Glassine.App.Automation;
using Glassine.Core;
using Glassine.Pdf;
using Screen = Glassine.App.Automation.Screen;

namespace Glassine.App.SmokeTests;

/// <summary>Files that another program writes while they are open.</summary>
public class ReloadTests
{
    private static readonly string exe = Environment.GetEnvironmentVariable("GLASSINE_APP")
        ?? throw new InvalidOperationException("Set GLASSINE_APP to the path of Glassine.exe.");

    private readonly string folder = Directory.CreateTempSubdirectory("glassine-smoke-").FullName;
    private readonly Dictionary<string, string> settings;

    public ReloadTests()
    {
        Directory.CreateDirectory(Path.Combine(folder, "Kept"));
        settings = new() { ["SETTINGS"] = Path.Combine(folder, "Kept", "settings.json"), ["FOLLOW"] = Path.Combine(folder, "Kept", "follow.txt") };
        File.WriteAllText(settings["SETTINGS"], """{ "annotationAuthor": "" }"""); // as if the question had been answered before
    }

    private string In(string name) => Path.Combine(folder, name);

    private string Sample(string name, int pages)
    {
        SamplePdf.Write(In(name), pages);
        return In(name);
    }

    // What the app has written down of the files it follows.

    private string[] Log()
    {
        if (!File.Exists(settings["FOLLOW"])) return [];
        using var reader = new StreamReader(new FileStream(settings["FOLLOW"], FileMode.Open, FileAccess.Read, FileShare.ReadWrite));
        return reader.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries);
    }

    private int Count(string line) => Log().Count(found => found == line);

    private void WaitForLog(string line, int times = 1) =>
        AppSession.WaitFor($"'{line}' {times} times", () => Count(line) >= times ? this : null);

    /// <summary>Waits until so many tabs' files are followed.</summary>
    private void WaitForWatching(int files) =>
        AppSession.WaitFor($"{files} files to be watched", () => Log().LastOrDefault(line => line.StartsWith("watching ")) == $"watching {files}" ? this : null);

    private AppSession Open(string document, string readout)
    {
        var app = new AppSession(exe, document, settings);
        Expect(app, readout);
        WaitForWatching(1);
        return app;
    }

    private static void Expect(AppSession app, string readout) => app.WaitForText("PageReadout", found => found.StartsWith(readout), $"'{readout}'");

    /// <summary>A report in parts of a page or so, each with the word 'wharf' in it once.</summary>
    private static string Report(int parts = 9, int longer = 0, string title = "Part") => string.Concat(Enumerable.Range(1, parts).Select(part =>
        $"## {title} {part}\n\nAbout the wharf.\n\n" + string.Concat(Enumerable.Range(1, part == 2 ? 12 + longer : 12).Select(at => $"Paragraph {at} of an invented report, long enough to be a line.\n\n"))));

    [Fact]
    public void MarkdownWrittenInPlaceStaysAtItsHeadingAndIsSearchedAgain()
    {
        string report = In("report.md");
        File.WriteAllText(report, Report());
        using var app = Open(report, "Page 1 of ");
        AppSession.WaitFor("the outline", () => app.OutlineItems().Length == 9 ? app : null);
        app.ClickOutline("Part 6");
        app.WaitForMark("Part 6");
        string before = app.Text("PageReadout");

        File.WriteAllText(report, Report(parts: 10, longer: 90));
        AppSession.WaitFor("the new part in the outline", () => app.OutlineItems().Length == 10 ? app : null);
        app.WaitForMark("Part 6");
        AppSession.WaitFor("a later page of more", () => Pages(app.Text("PageReadout")) is var (page, all) && Pages(before) is var (oldPage, oldAll) && page > oldPage && all > oldAll ? app : null);

        app.Press(VirtualKeyShort.KEY_F, VirtualKeyShort.CONTROL);
        app.Type("wharf");
        app.WaitForText("FindCount", text => text == "Match 1 of 10", "ten matches");
        File.AppendAllText(report, "## Part 11\n\nThe last of the wharf.\n");
        app.WaitForText("FindCount", text => text == "Match 1 of 11", "eleven matches");
        Assert.Equal("wharf", app.Value("FindField"));
        Assert.Equal(2, Count("reloaded report.md"));
        Assert.Equal(0, app.Quit());

        static (int Page, int Of) Pages(string readout) =>
            readout.Split(' ') is ["Page", var page, "of", var of] ? (int.Parse(page), int.Parse(of)) : default;
    }

    [Fact]
    public void RepeatedChangesBelowTheWindowKeepTheSameReadingPosition()
    {
        string path = In("memo.md"), body = Report();
        File.WriteAllText(settings["SETTINGS"], """{ "annotationAuthor": "", "markdownLayout": "continuous" }""");
        File.WriteAllText(path, body);
        using var app = Open(path, "0%");
        AppSession.WaitFor("the outline", () => app.OutlineItems().Length == 9 ? app : null);
        app.ClickOutline("Part 4");
        app.WaitForMark("Part 4");
        double before = 0;
        AppSession.WaitFor("the saved position", () => (before = Top() ?? 0) > 0 ? app : null);

        for (int i = 1; i <= 8; i++)
        {
            File.WriteAllText(path, body + $"\n\nRevision {i}.");
            WaitForLog("reloaded memo.md", i);
        }
        Assert.Equal(0, app.Quit());
        Assert.InRange(Assert.NotNull(Top()), before - 1, before + 1);

        double? Top()
        {
            string history = Path.ChangeExtension(settings["SETTINGS"], ".history.json");
            using var json = System.Text.Json.JsonDocument.Parse(AppSession.WaitForFile(history));
            var root = json.RootElement;
            return root.TryGetProperty("positions", out var positions) && positions.TryGetProperty(path, out var kept)
                && kept.GetProperty("position").TryGetProperty("top", out var top) ? top.GetDouble() : null;
        }
    }

    [Fact]
    public void AnotherFilePutInItsPlaceIsReadAndANewDateAloneIsNot()
    {
        string report = In("report.md"), next = In("report.md.tmp");
        File.WriteAllText(report, Report(parts: 2));
        using var app = Open(report, "Page 1 of ");
        app.WaitForTitles("Part 1", "Part 2");

        File.WriteAllText(next, Report(parts: 3));
        File.Move(next, report, overwrite: true);
        app.WaitForTitles("Part 1", "Part 2", "Part 3");

        File.WriteAllText(next, Report(parts: 4));
        File.Replace(next, report, In("report.md.bak"));
        app.WaitForTitles("Part 1", "Part 2", "Part 3", "Part 4");
        Assert.Equal(2, Count("reloaded report.md"));

        int seen = Count("seen report.md");
        File.SetLastWriteTimeUtc(report, DateTime.UtcNow.AddMinutes(1));
        WaitForLog("seen report.md", seen + 1);
        File.Delete(report); // and only then made again, a while later
        WaitForLog("missing report.md");
        app.WaitForTitles("Part 1", "Part 2", "Part 3", "Part 4"); // what was open is still there
        File.WriteAllText(report, Report(parts: 2, title: "Chapter"));
        app.WaitForTitles("Chapter 1", "Chapter 2");
        Assert.Equal(3, Count("reloaded report.md"));
        Assert.Equal(0, app.Quit());
    }

    [Fact]
    public void ManyWritesOneAfterAnotherAreReadOnce()
    {
        string report = In("report.md");
        File.WriteAllText(report, Report(parts: 2));
        using var app = Open(report, "Page 1 of ");
        app.WaitForTitles("Part 1", "Part 2");

        // Held from the first to the last, as a slow program holds it, so that how fast this computer is does not matter.
        using (var stream = new FileStream(report, FileMode.Create, FileAccess.Write, FileShare.Read))
            foreach (string line in Report(parts: 5).Split('\n'))
            {
                stream.Write(System.Text.Encoding.UTF8.GetBytes(line + "\n"));
                stream.Flush(flushToDisk: true);
                Thread.Sleep(10);
            }
        app.WaitForTitles("Part 1", "Part 2", "Part 3", "Part 4", "Part 5");
        Assert.Equal(1, Count("reloaded report.md"));

        File.WriteAllText(report, Report(parts: 3)); // had another reading been on its way, it would come before this one
        app.WaitForTitles("Part 1", "Part 2", "Part 3");
        Assert.Equal(2, Count("reloaded report.md"));
        Assert.Equal(0, app.Quit());
    }

    [Fact]
    public void APdfMadeAgainStaysAtItsPageAndZoom()
    {
        string plan = Sample("plan.pdf", 12);
        using var app = Open(plan, "Page 1 of 12");
        app.Press(VirtualKeyShort.KEY_1, VirtualKeyShort.CONTROL);
        app.WaitForText("ZoomReadout", text => text.StartsWith("100"), "actual size");
        for (int page = 1; page < 5; page++) app.Press(VirtualKeyShort.DOWN);
        Expect(app, "Page 5 of 12");

        Sample("plan.pdf", 14);
        Expect(app, "Page 5 of 14");
        Assert.StartsWith("100", app.Text("ZoomReadout"));

        File.WriteAllBytes(plan, File.ReadAllBytes(plan)[..2000]); // half of a file, for a while
        int seen = Count("seen plan.pdf");
        WaitForLog("seen plan.pdf", seen + 2);
        Expect(app, "Page 5 of 14");
        Sample("plan.pdf", 3);
        Expect(app, "Page 3 of 3");
        Assert.Equal(2, Count("reloaded plan.pdf"));
        Assert.Equal(0, app.Quit());
    }

    [Fact]
    public void AWriteWithTheSameSizeAndTimeStillChecksTheContents()
    {
        string plan = Sample("plan.pdf", 3);
        File.AppendAllText(plan, "\n% first\n");
        var stamp = File.GetLastWriteTimeUtc(plan);
        using var app = Open(plan, "Page 1 of 3");
        byte[] bytes = File.ReadAllBytes(plan);
        "other\n"u8.CopyTo(bytes.AsSpan(^6));
        File.WriteAllBytes(plan, bytes);
        File.SetLastWriteTimeUtc(plan, stamp);
        WaitForLog("reloaded plan.pdf");
        Assert.Equal(0, app.Quit());
    }

    [Fact]
    public void ThePageIsNeverBareWhileItIsReplaced()
    {
        string plan = Sample("plan.pdf", 12);
        using var app = Open(plan, "Page 1 of 12");
        app.Settle();
        var (x, y) = SamplePdf.SwatchCentre(0); // at the same place in every version
        var band = app.InPicture(x - 100, y - 6, 200, 12);
        // Seen to begin with, so that another window over the app is not taken for a page that went.
        AppSession.WaitFor("the page to be in sight", () => Seen() > 0.95 ? app : null);
        for (int time = 1; time <= 4; time++)
        {
            int pages = 12 + time;
            Sample("plan.pdf", pages);
            bool replaced = false;
            AppSession.WaitFor($"{pages} pages", () =>
            {
                Look(pages);
                bool before = replaced;
                replaced = app.Text("PageReadout") == $"Page 1 of {pages}";
                return before ? app : null; // one look more than it takes
            });
            for (int look = 0; look < 10; look++) Look(pages);
        }
        Assert.Equal(0, app.Quit());

        double Seen()
        {
            using var picture = app.Capture();
            return Screen.Share(picture, band, SamplePdf.Swatches[0]);
        }

        void Look(int pages)
        {
            double seen = Seen();
            Assert.True(seen > 0.95, $"Only {seen:P0} of the page was there on the way to {pages} pages. In front: {Screen.InFront()}.");
        }
    }

    [Fact]
    public void OnlyTheTabWhoseFileChangedIsReadAgainAndNoWatcherStays()
    {
        string first = Sample("first.pdf", 12), second = Sample("second.pdf", 7);
        using var app = Open(first, "Page 1 of 12");
        for (int page = 1; page < 5; page++) app.Press(VirtualKeyShort.DOWN);
        Expect(app, "Page 5 of 12");
        using (var other = AppSession.Start(exe, second, settings)) Assert.True(other.WaitForExit(20_000), "The second launch did not end.");
        Expect(app, "Page 1 of 7");
        WaitForWatching(2);

        Sample("first.pdf", 14); // out of sight
        WaitForLog("reloaded first.pdf");
        Assert.Equal("Page 1 of 7", app.Text("PageReadout"));
        app.ClickTab("first.pdf");
        Expect(app, "Page 5 of 14");
        Assert.Equal((1, 0), (Count("reloaded first.pdf"), Count("reloaded second.pdf")));

        app.ClickTab("second.pdf");
        Expect(app, "Page 1 of 7");
        app.Press(VirtualKeyShort.KEY_W, VirtualKeyShort.CONTROL);
        app.WaitForTabs("first.pdf");
        WaitForWatching(1);
        Assert.Equal(0, app.Quit());
        Assert.Equal("watching 0", Log()[^1]);
    }

    [Fact]
    public void AProtectedPdfIsReadAgainWithoutAsking()
    {
        const string password = "reader"; // of an invented file, and published with it
        string locked = In("locked.pdf");
        File.Copy(Path.Combine(AppContext.BaseDirectory, "Fixtures", "locked.pdf"), locked);
        using var app = new AppSession(exe, locked, settings);
        app.WaitForText("PasswordPrompt", text => text.Length > 0, "the question");
        app.Settle();
        app.Type(password + "\n");
        app.WaitForText("PageReadout", text => text.Contains("of 7"), "the first of seven pages");
        WaitForWatching(1);
        string first = app.Text("PageReadout");
        app.Press(VirtualKeyShort.DOWN);
        app.WaitForText("PageReadout", text => text != first, "the second page");
        string second = app.Text("PageReadout");

        File.AppendAllText(locked, "\n% written again\n");
        WaitForLog("reloaded locked.pdf");
        Expect(app, second);
        Assert.Equal("", app.Text("PasswordPrompt"));
        Assert.Equal(0, app.Quit());
        Assert.All(Directory.GetFiles(Path.Combine(folder, "Kept")), kept => Assert.DoesNotContain(password, File.ReadAllText(kept)));
    }

    // Highlights

    private static string Word(int line) => SamplePdf.Lines(3)[0][line].Split(' ')[0];

    private static void Highlight(AppSession app, int line)
    {
        var (x, y) = SamplePdf.LineStart(line);
        app.ClickPage(x + 8, y, times: 2);
        app.Press(VirtualKeyShort.KEY_H, VirtualKeyShort.CONTROL, VirtualKeyShort.SHIFT);
    }

    /// <summary>Waits for the file to have so many highlights.</summary>
    private static void WaitForSaved(string path, int count) => AppSession.WaitFor($"{count} highlights in the file", () =>
    {
        try
        {
            using var pdf = PdfDocument.Open(path);
            return pdf.ReadHighlights().Count() == count ? path : null;
        }
        catch (IOException) { return null; } // being written
    }, TimeSpan.FromSeconds(10));

    [Fact]
    public void TheAppsOwnSaveIsNotReadAgain()
    {
        string plan = Sample("wharf.pdf", 3);
        using var app = Open(plan, "Page 1 of 3");
        app.Settle();
        for (int made = 1; made <= 2; made++)
        {
            int seen = Count("seen wharf.pdf");
            Highlight(app, 4 * made);
            WaitForSaved(plan, made);
            WaitForLog("seen wharf.pdf", seen + 2); // after the saving, and because Windows told of it
        }
        // Reading the file again would have ended the undoing.
        app.Press(VirtualKeyShort.KEY_Z, VirtualKeyShort.CONTROL);
        WaitForSaved(plan, 1);
        app.Press(VirtualKeyShort.KEY_Z, VirtualKeyShort.CONTROL);
        WaitForSaved(plan, 0);
        Assert.Equal(0, Count("reloaded wharf.pdf"));
        Assert.Equal(0, app.Quit());
    }

    [Fact]
    public void AFileSavedAsAnotherAndThenProtectedHidesItsHighlightsAndStaysThatFile()
    {
        string plan = Sample("wharf.pdf", 3), other = In("other.pdf");
        using var app = Open(plan, "Page 1 of 3");
        app.Settle();
        Highlight(app, 4);
        WaitForSaved(plan, 1);
        app.ShowHighlights();
        app.WaitForHighlightRows($"Page 1|{Word(4)}");
        app.Choose("FileMenu", "Save As\u2026");
        app.SaveInPicker(other);
        WaitForSaved(other, 1);
        app.WaitForTabs("other.pdf");
        app.Settle();

        File.Copy(Path.Combine(AppContext.BaseDirectory, "Fixtures", "locked.pdf"), other, overwrite: true);
        app.WaitForText("PasswordPrompt", text => text.Length > 0, "the question");
        Assert.Empty(app.HighlightRows());
        Assert.False(app.Has(Word(4)), "The highlight is still to be read.");
        app.Settle();
        app.Type("reader\n");
        app.WaitForText("PageReadout", text => text.Contains("of 7"), "the first of seven pages");
        app.WaitForTabs("other.pdf");
        Assert.Equal(0, app.Quit());
    }

    [Fact]
    public void AnotherRevisionCannotSilentlyRestoreAuthorNames()
    {
        string plan = Sample("wharf.pdf", 3);
        using (var pdf = PdfDocument.Open(plan))
        {
            pdf.Pages[0].AddMarkup(PdfAnnotationKind.Highlight, new TextRange(20, 30), HighlightColor.Green.Color, "A note", "Test Reader");
            pdf.SaveToFile(plan);
        }
        using var app = Open(plan, "Page 1 of 3");
        app.Settle();
        app.Choose("EditMenu", "Remove Author Names from Annotations\u2026");
        app.Named("Remove the author name from 1 highlight or note in this document?");
        using (var held = new FileStream(plan, FileMode.Append, FileAccess.Write, FileShare.None))
        {
            held.Write("\n% another revision\n"u8);
            held.Flush(flushToDisk: true);
            app.Answer("Remove Names");
        }
        app.Named("Your latest edits were not saved. The version on disk has replaced them.\n\nAuthor names you removed may still be in the PDF. Check them before sharing it.");
        app.Answer("OK");
        Assert.Equal(0, app.Quit());
        using var saved = PdfDocument.Open(plan);
        Assert.Equal("Test Reader", Assert.Single(saved.ReadHighlights()).Annotation.Author);
    }

    [Fact]
    public void AHighlightNotYetSavedIsOfferedWhenTheFileIsReplaced()
    {
        string plan = Sample("wharf.pdf", 3);
        byte[] theirs = File.ReadAllBytes(Sample("theirs.pdf", 5));
        using var app = Open(plan, "Page 1 of 3");
        app.Settle();
        // While they hold the file it can be neither read nor saved over, so this does not depend on who is faster.
        using (var held = new FileStream(plan, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            held.Write(theirs);
            held.Flush(flushToDisk: true);
            Highlight(app, 4);
        }
        app.Named("\u201Cwharf.pdf\u201D was changed by another program.");
        app.Press(VirtualKeyShort.ESCAPE);
        app.Named("Discard unsaved highlights and notes?");
        app.Press(VirtualKeyShort.ESCAPE);
        app.ClickOn("Save to File\u2026");
        app.NameInPicker();
        FlaUI.Core.Input.Keyboard.Type(VirtualKeyShort.ESCAPE);
        app.Named("Copy as Markdown");
        AppSession.WithoutClipboard(() =>
        {
            app.ClickOn("Copy as Markdown");
            app.Named("They could not be copied, because another program is using the clipboard.\n\nA highlight or note you had just made was not yet saved and is not in the new version.");
        });
        Assert.Contains($"> {Word(4)}", AppSession.Copied(() => app.Answer("Copy as Markdown")));
        Expect(app, "Page 1 of 5");
        Assert.Equal(theirs, File.ReadAllBytes(plan));

        Highlight(app, 6); // into the new version
        WaitForSaved(plan, 1);
        Assert.Equal(0, app.Quit());
        using var saved = PdfDocument.Open(plan);
        Assert.Equal(5, saved.PageCount);
    }

    [Fact]
    public void DiscardingEditsAfterALockedReplacementNeedsExplicitConfirmation()
    {
        string plan = Sample("wharf.pdf", 3);
        byte[] locked = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", "locked.pdf"));
        using var app = Open(plan, "Page 1 of 3");
        app.Settle();
        using (var held = new FileStream(plan, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            held.Write(locked);
            held.Flush(flushToDisk: true);
            Highlight(app, 4);
        }
        app.Answer("Discard\u2026");
        app.Named("Discard unsaved highlights and notes?");
        app.Press(VirtualKeyShort.ENTER); // the safe default returns to recovery
        app.Answer("Discard\u2026");
        app.Answer("Discard");
        app.WaitForText("PasswordPrompt", text => text.Length > 0, "the replacement's password prompt");
        Assert.Equal(0, app.Quit());
        Assert.Equal(locked, File.ReadAllBytes(plan));
    }
}
