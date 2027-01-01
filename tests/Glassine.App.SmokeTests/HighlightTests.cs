using FlaUI.Core.WindowsAPI;
using Glassine.App.Automation;
using Glassine.Core;
using Glassine.Pdf;
using Screen = Glassine.App.Automation.Screen;

namespace Glassine.App.SmokeTests;

public class HighlightTests
{
    private const uint Yellow = 0xFFD400, Pink = 0xE56EEE;
    private const string Question = "Add your name to highlights and notes?", Add = "Add My Name", Decline = "Don\u2019t Add a Name";

    private static readonly string exe = Environment.GetEnvironmentVariable("GLASSINE_APP")
        ?? throw new InvalidOperationException("Set GLASSINE_APP to the path of Glassine.exe.");

    private readonly string folder = Directory.CreateTempSubdirectory("glassine-smoke-").FullName;
    private readonly Dictionary<string, string> settings;
    private readonly string document;

    public HighlightTests()
    {
        document = Path.Combine(folder, "wharf.pdf");
        SamplePdf.Write(document, 3);
        settings = new() { ["SETTINGS"] = Path.Combine(folder, "Kept", "settings.json") };
    }

    private void Settle(string stored) // as if the question had been answered before
    {
        Directory.CreateDirectory(Path.GetDirectoryName(settings["SETTINGS"])!);
        File.WriteAllText(settings["SETTINGS"], $$"""{ "annotationAuthor": "{{stored}}" }""");
    }

    private AppSession Open(string? other = null)
    {
        var app = new AppSession(exe, other ?? document, settings);
        app.WaitForText("PageReadout", text => text.StartsWith("Page 1 of "), "page 1");
        app.Settle();
        return app;
    }

    private static string Word(int line) => SamplePdf.Lines(3)[0][line].Split(' ')[0];

    /// <summary>Selects a line's first word and highlights it with the keys.</summary>
    private static void Highlight(AppSession app, int line)
    {
        var (x, y) = SamplePdf.LineStart(line);
        app.ClickPage(x + 8, y, times: 2);
        app.Press(VirtualKeyShort.KEY_H, VirtualKeyShort.CONTROL, VirtualKeyShort.SHIFT);
    }

    /// <summary>How much of the beginning of a line's first word is of a colour. The rest is letters.</summary>
    private static double Marked(AppSession app, int line, uint rgb)
    {
        app.Settle();
        using var picture = app.Capture();
        var (x, y) = SamplePdf.LineStart(line);
        return Screen.Share(picture, app.InPicture(x + 1, y - 4, 12, 8), rgb);
    }

    private static List<PdfHighlight> Read(string path)
    {
        using var pdf = PdfDocument.Open(path);
        return [.. pdf.ReadHighlights()];
    }

    /// <summary>Waits for the file to be as it should, since the app saves a moment after a change.</summary>
    private List<PdfHighlight> Saved(string what, Func<List<PdfHighlight>, bool> wanted)
    {
        List<PdfHighlight> found = [];
        AppSession.WaitFor(what, () =>
        {
            try { found = Read(document); }
            catch (IOException) { return null; }
            return wanted(found) ? found : null;
        }, TimeSpan.FromSeconds(10));
        return found;
    }

    [Fact]
    public void AHighlightWithAChosenNameIsInTheFile()
    {
        using (var app = Open())
        {
            Highlight(app, 4);
            Assert.NotNull(app.Named(Question));
            app.Fill("AuthorName", "Test Reader");
            app.Answer(Add);
            var saved = Assert.Single(Saved("the name in the file", found => found is [{ Annotation.Author: not null }]));
            Assert.Equal(("Test Reader", Word(4), HighlightColor.Yellow.Color), (saved.Annotation.Author, saved.Text, saved.Annotation.Color));

            // Not asked again, and seen at every size.
            Highlight(app, 6);
            Assert.Equal(["Test Reader", "Test Reader"], Saved("the second highlight", found => found.Count == 2).Select(found => found.Annotation.Author));
            Assert.False(app.Has(Question));
            foreach (var zoom in (VirtualKeyShort?[])[null, VirtualKeyShort.KEY_1, VirtualKeyShort.OEM_MINUS, VirtualKeyShort.KEY_0])
            {
                if (zoom is { } key) app.Press(key, VirtualKeyShort.CONTROL);
                app.Press(VirtualKeyShort.HOME);
                Assert.True(Marked(app, 4, Yellow) > 0.3, $"The highlight is not seen after {zoom}.");
                Assert.Equal(0, Marked(app, 5, Yellow));
            }
            Assert.Equal(0, app.Quit());
        }
        using var again = Open();
        Assert.True(Marked(again, 4, Yellow) > 0.3, "The highlight is not there when the file is opened again.");
        Highlight(again, 8);
        Assert.Equal("Test Reader", Saved("the third highlight", found => found.Count == 3)[2].Annotation.Author);
        Assert.False(again.Has(Question));
        again.Quit();
    }

    [Fact]
    public void WithNoNameChosenTheFileHasNone()
    {
        using (var app = Open())
        {
            Highlight(app, 4);
            app.Answer(Decline);
            Highlight(app, 6);
            Assert.All(Saved("both highlights", found => found.Count == 2), found => Assert.Null(found.Annotation.Author));
            app.Quit();
        }
        using var again = Open();
        Highlight(again, 8);
        Assert.All(Saved("the third highlight", found => found.Count == 3), found => Assert.Null(found.Annotation.Author));
        Assert.False(again.Has(Question));
        again.Quit();
        Assert.Contains("\"annotationAuthor\": \"\"", File.ReadAllText(settings["SETTINGS"]));
    }

    [Fact]
    public void DismissedTheQuestionWaitsForTheNextLaunch()
    {
        using (var app = Open())
        {
            Highlight(app, 4);
            app.Named(Question);
            app.Press(VirtualKeyShort.ESCAPE);
            AppSession.WaitFor("the question to go", () => app.Has(Question) ? null : app);
            Highlight(app, 6);
            Assert.All(Saved("both highlights", found => found.Count == 2), found => Assert.Null(found.Annotation.Author));
            Assert.False(app.Has(Question));
            app.Quit();
        }
        Assert.False(File.Exists(settings["SETTINGS"]));
        using var again = Open();
        Highlight(again, 8);
        Assert.NotNull(again.Named(Question));
        again.Answer(Decline);
        again.Quit();
    }

    [Fact]
    public void UndoesAndRedoesByKeysAndMenu()
    {
        Settle("");
        using var app = Open();
        Highlight(app, 4);
        Saved("the highlight", found => found.Count == 1);
        app.Press(VirtualKeyShort.KEY_Z, VirtualKeyShort.CONTROL);
        Saved("no highlight", found => found.Count == 0);
        Assert.Equal(0, Marked(app, 4, Yellow));
        app.Press(VirtualKeyShort.KEY_Y, VirtualKeyShort.CONTROL);
        Assert.True(Marked(app, 4, Yellow) > 0.3, "Ctrl+Y did not bring it back.");
        app.Choose("EditMenu", "Undo Highlight");
        Assert.Equal(0, Marked(app, 4, Yellow));
        app.Press(VirtualKeyShort.KEY_Z, VirtualKeyShort.CONTROL, VirtualKeyShort.SHIFT);
        Assert.True(Marked(app, 4, Yellow) > 0.3, "Ctrl+Shift+Z did not bring it back.");
        app.Quit(); // at once: what is not saved yet is saved on the way out
        Assert.Single(Read(document));
    }

    [Fact]
    public void ClosingAtOnceStillSaves()
    {
        Settle("");
        using var app = Open();
        Highlight(app, 4);
        app.Press(VirtualKeyShort.KEY_W, VirtualKeyShort.CONTROL);
        Assert.True(app.Process.WaitForExit(20_000), "Ctrl+W did not close the app.");
        Assert.Equal(0, app.Process.ExitCode);
        Assert.Single(Read(document));
    }

    [Fact]
    public void ChangesAHighlightFromItsMenuAndTheList()
    {
        Settle("");
        using var app = Open();
        Highlight(app, 4);
        Highlight(app, 20);
        var (x, y) = SamplePdf.LineStart(4);
        app.OpenPageMenu(x + 8, y);
        app.Pick("Highlight Color");
        app.Pick("Pink");
        Assert.True(Marked(app, 4, Pink) > 0.3, "It is not pink.");
        app.OpenPageMenu(x + 8, y);
        app.Pick("Add Note\u2026");
        app.Fill("HighlightNote", "Which wharf?");
        app.Answer("Done");
        var saved = Saved("the note", found => found.Count == 2 && found[0].Annotation.Contents.Length > 0)[0].Annotation;
        Assert.Equal(("Which wharf?", HighlightColor.Pink.Color), (saved.Contents, saved.Color));

        app.ShowHighlights();
        app.ClickOn("Contents"); // the pictures over the list
        AppSession.WaitFor("the list to go", () => app.Find("HighlightsStatus") is null ? app : null);
        app.ClickOn("Search Results");
        AppSession.WaitFor("the find field", () => app.Find("FindField"));
        app.ClickOn("Highlights");
        app.WaitForText("HighlightsStatus", text => text == "2 highlights", "the count");
        app.WaitForHighlightRows($"Page 1|{Word(4)}|Note: Which wharf?", $"Page 1|{Word(20)}");
        app.ClickPage(300, 400); // the keys were the tabs'
        app.Press(VirtualKeyShort.END);
        app.WaitForText("PageReadout", text => text == "Page 3 of 3", "the last page");
        app.ClickOn(Word(4)); // the line in the list
        app.WaitForText("PageReadout", text => text == "Page 1 of 3", "the page of the highlight");
        app.Press(VirtualKeyShort.DELETE);
        app.WaitForText("HighlightsStatus", text => text == "1 highlight", "one to be left");
        Assert.Equal(Word(20), Assert.Single(Saved("one highlight", found => found.Count == 1)).Text);
        app.Press(VirtualKeyShort.KEY_Z, VirtualKeyShort.CONTROL);
        app.WaitForText("HighlightsStatus", text => text == "2 highlights", "the deleted one back");
        Assert.Equal("Which wharf?", Saved("both", found => found.Count == 2)[0].Annotation.Contents);
        app.Quit();
    }

    [Fact]
    public void ReopeningAMultilineNoteKeepsAllItsLines()
    {
        Settle("");
        using var app = Open();
        Highlight(app, 4);
        var (x, y) = SamplePdf.LineStart(4);
        app.OpenPageMenu(x + 8, y);
        app.Pick("Add Note\u2026");
        app.Fill("HighlightNote", "First line");
        app.Press(VirtualKeyShort.ENTER);
        app.Type("Second line");
        app.Answer("Done");
        Saved("the whole note", found => found.Count == 1 && found[0].Annotation.Contents.Contains("Second line"));
        app.OpenPageMenu(x + 8, y);
        app.Pick("Edit Note\u2026");
        var note = AppSession.WaitFor("the reopened note", () => app.Find("HighlightNote"));
        Assert.Equal("First line\nSecond line", note.Patterns.Text.Pattern.DocumentRange.GetText(-1).ReplaceLineEndings("\n").TrimEnd());
        app.Answer("Cancel");
        Assert.Equal(0, app.Quit());
    }

    [Fact]
    public void ExportSelectedOmitsNotesOnUnselectedHighlights()
    {
        Settle("");
        using var app = Open();
        Highlight(app, 4);
        Highlight(app, 20);
        var (x, y) = SamplePdf.LineStart(20);
        app.OpenPageMenu(x + 8, y);
        app.Pick("Add Note\u2026");
        app.Fill("HighlightNote", "Private margin note");
        app.Answer("Done");
        app.ShowHighlights();
        app.WaitForHighlightRows($"Page 1|{Word(4)}", $"Page 1|{Word(20)}|Note: Private margin note");
        app.ClickOn(Word(4));
        app.Press(VirtualKeyShort.F10, VirtualKeyShort.SHIFT);
        app.Pick("Export Selected\u2026");
        string selected = Path.Combine(folder, "selected.md");
        app.SaveInPicker(selected);
        string markdown = AppSession.WaitForFile(selected);
        Assert.Contains("1 highlight, 0 notes.", markdown);
        Assert.Contains($"> {Word(4)}", markdown);
        Assert.DoesNotContain("Private margin note", markdown);
        Assert.Contains("Source: wharf.pdf", markdown);
        Assert.DoesNotContain(folder, markdown);

        app.ClickOn("Export all highlights and notes as Markdown");
        string all = Path.Combine(folder, "all.md");
        app.SaveInPicker(all);
        Assert.Contains("Private margin note", AppSession.WaitForFile(all));
        Assert.Equal(0, app.Quit());
    }

    /// <summary>On dark paper the marks go under the letters of a highlight, which stay as light as they are elsewhere.</summary>
    [Fact]
    public void OnDarkPaperTheLettersOfAHighlightAreOverTheMarks()
    {
        const uint tint = 0x735E00, selected = 0x465C64, found = 0x0A5C2C, ink = 0xE6E6E6; // yellow, on gray paper
        Settle("");
        using var app = Open();
        app.Choose("ViewMenu", "Gray Paper");
        Highlight(app, 4);
        Look("highlighted", tint);

        var (x, y) = SamplePdf.LineStart(4);
        app.ClickPage(x + 8, y, times: 2);
        Look("selected", selected);
        app.ClickPage(20, y); // in the margin
        Look("no longer selected", tint);

        app.Press(VirtualKeyShort.KEY_F, VirtualKeyShort.CONTROL);
        app.Fill("FindField", Word(4));
        app.WaitForText("FindCount", text => text.StartsWith("Match 1 of "), "the first match");
        Look("found", found);
        app.Quit();

        void Look(string state, uint ground)
        {
            // With the list of matches open the page is small, and more than half of this is letters and their edges.
            double share = Marked(app, 4, ground);
            Assert.True(share > 0.2, $"Only {share:P1} of the word is {ground:X6} when {state}.");
            using var picture = app.Capture();
            double letters = Screen.Share(picture, app.InPicture(SamplePdf.LineStart(4).X + 1, SamplePdf.LineStart(4).Y - 4, 12, 8), ink, 16);
            Assert.True(letters > 0.1, $"Only {letters:P1} is as light as letters are when {state}.");
        }
    }

    [Fact]
    public void RemovesAuthorNames()
    {
        using (var pdf = PdfDocument.Open(document))
        {
            foreach (var (page, author) in ((int, string)[])[(0, "Test Reader"), (2, "Second Reader")])
                pdf.Pages[page].AddMarkup(PdfAnnotationKind.Highlight, new TextRange(20, 30), HighlightColor.Green.Color, "A note", author);
            pdf.SaveToFile(document);
        }
        using var app = Open();
        app.Choose("EditMenu", "Remove Author Names from Annotations\u2026");
        app.Named("Remove the author name from 2 highlights and notes in this document?");
        app.Answer("Cancel");
        Assert.All(Read(document), found => Assert.NotNull(found.Annotation.Author));
        app.Choose("EditMenu", "Remove Author Names from Annotations\u2026");
        app.Answer("Remove Names");
        var left = Saved("the names to go", found => found.All(one => one.Annotation.Author is null));
        Assert.Equal(["A note", "A note"], left.Select(found => found.Annotation.Contents));
        Assert.DoesNotContain("Reader", System.Text.Encoding.Latin1.GetString(File.ReadAllBytes(document)));
        app.Press(VirtualKeyShort.KEY_Z, VirtualKeyShort.CONTROL);
        Saved("the names back", found => found.Select(one => one.Annotation.Author).SequenceEqual(["Test Reader", "Second Reader"]));
        app.Press(VirtualKeyShort.KEY_Y, VirtualKeyShort.CONTROL);
        Saved("the names gone again", found => found.All(one => one.Annotation.Author is null));
        app.Quit();
    }

    [Fact]
    public void TheNameIsASetting()
    {
        using var app = Open();
        app.Press(VirtualKeyShort.OEM_COMMA, VirtualKeyShort.CONTROL);
        app.Fill("SettingsAuthorName", "Test Reader");
        app.Answer("Close");
        Highlight(app, 4);
        Assert.Equal("Test Reader", Assert.Single(Saved("the highlight", found => found.Count == 1)).Annotation.Author);
        Assert.False(app.Has(Question));
        app.Choose("FileMenu", "Settings\u2026");
        Assert.Equal("Test Reader", app.Value("SettingsAuthorName"));
        app.Fill("SettingsAuthorName", " ");
        app.Answer("Close");
        Highlight(app, 6);
        Assert.Null(Saved("the second highlight", found => found.Count == 2)[1].Annotation.Author);
        app.Quit();
    }

    [Fact]
    public void AReadOnlyFileIsRefusedAndNothingIsLost()
    {
        Settle("");
        byte[] before = File.ReadAllBytes(document);
        File.SetAttributes(document, FileAttributes.ReadOnly);
        try
        {
            using var app = Open();
            Highlight(app, 4);
            app.Named("\u201Cwharf.pdf\u201D could not be saved.");
            app.Answer("OK");
            Assert.True(Marked(app, 4, Yellow) > 0.3, "The highlight has gone.");
            app.Press(VirtualKeyShort.KEY_W, VirtualKeyShort.CONTROL);
            app.Answer("Cancel");
            Assert.False(app.Process.HasExited);

            string other = Path.Combine(folder, "other.pdf");
            app.Press(VirtualKeyShort.KEY_W, VirtualKeyShort.CONTROL);
            app.ClickOn("Save As\u2026");
            app.SaveInPicker(other);
            Assert.True(app.Process.WaitForExit(20_000), "It did not close once it was saved elsewhere.");
            Assert.Single(Read(other));
            Assert.Equal(before, File.ReadAllBytes(document));
        }
        finally
        {
            File.SetAttributes(document, FileAttributes.Normal);
        }
    }

    [Fact]
    public void AFileChangedByAnotherProgramIsNotWrittenOverOnClosing()
    {
        Settle("");
        using var app = Open();
        byte[] theirs = [.. File.ReadAllBytes(document), .. "\n% theirs\n"u8];
        // Held, so that it cannot be read again before the tab is closed.
        using (var held = new FileStream(document, FileMode.Open, FileAccess.ReadWrite, FileShare.Read))
        {
            held.Write(theirs);
            held.Flush(flushToDisk: true);
            Highlight(app, 4);
            app.Press(VirtualKeyShort.KEY_W, VirtualKeyShort.CONTROL);
            app.Named("\u201Cwharf.pdf\u201D was changed by another program.");
            app.Answer("Cancel");
            Assert.True(Marked(app, 4, Yellow) > 0.3, "The highlight has gone.");
            app.Press(VirtualKeyShort.KEY_W, VirtualKeyShort.CONTROL);
            app.ClickOn("Don\u2019t Save"); // and the window is gone
            Assert.True(app.Process.WaitForExit(20_000), "It did not close.");
        }
        Assert.Equal(theirs, File.ReadAllBytes(document));
    }

    [Theory]
    [InlineData("signature-field.pdf", "Highlights are read-only in this PDF")]
    [InlineData("harbour.md", "Highlighting is available for PDF files")]
    public void WhatTakesNoHighlightsSaysSo(string name, string status)
    {
        string source = Path.Combine(AppContext.BaseDirectory, "Fixtures", name), copy = Path.Combine(folder, name);
        File.Copy(source, copy);
        using var app = Open(copy);
        app.Press(VirtualKeyShort.KEY_A, VirtualKeyShort.CONTROL);
        app.Press(VirtualKeyShort.KEY_H, VirtualKeyShort.CONTROL, VirtualKeyShort.SHIFT);
        app.ShowHighlights();
        app.WaitForText("HighlightsStatus", text => text == status, status);
        Assert.Empty(app.HighlightRows());
        Assert.False(app.Has(Question));
        app.Quit();
        Assert.Equal(File.ReadAllBytes(source), File.ReadAllBytes(copy));
    }
}
