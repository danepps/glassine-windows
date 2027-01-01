using FlaUI.Core.Input;
using FlaUI.Core.WindowsAPI;
using Glassine.App.Automation;
using Screen = Glassine.App.Automation.Screen;

[assembly: CollectionBehavior(DisableTestParallelization = true)] // there is one keyboard

namespace Glassine.App.SmokeTests;

public class SmokeTests
{
    private static readonly string exe = Environment.GetEnvironmentVariable("GLASSINE_APP")
        ?? throw new InvalidOperationException("Set GLASSINE_APP to the path of Glassine.exe.");

    private static string Sample(int pages)
    {
        string path = Path.Combine(Path.GetTempPath(), $"smoke-{pages}.pdf");
        SamplePdf.Write(path, pages);
        return path;
    }

    private static void Expect(AppSession app, string id, string text) => app.WaitForText(id, found => found == text, $"'{text}'");

    [Fact]
    public void AnEmptyWindowOpensAndQuits()
    {
        using var app = new AppSession(exe);
        Assert.Equal("Glassine", app.Window.Title);
        Assert.Equal("", app.Text("PageReadout"));
        Assert.Equal(0, app.Quit());
    }

    [Fact]
    public void TheWindowAndTheExeHaveTheIcon()
    {
        using var app = new AppSession(exe);
        nint window = app.Window.Properties.NativeWindowHandle.Value;
        using var small = Screen.IconOf(window, large: false);
        using var large = Screen.IconOf(window, large: true);
        using var program = Icon.ExtractAssociatedIcon(exe)?.ToBitmap();
        foreach (var picture in (Bitmap?[])[small, large, program])
        {
            Assert.NotNull(picture);
            Assert.True(Screen.Share(picture, new(0, 0, picture.Width, picture.Height), 0xEF470C) > 0.05, $"No red sheet in the icon of {picture.Width} pixels.");
            Assert.Equal(0, picture.GetPixel(0, 0).A);
        }
        app.Quit();
    }

    [Fact]
    public void APdfOpensPagesAndQuits()
    {
        using var app = new AppSession(exe, Sample(12));
        Expect(app, "PageReadout", "Page 1 of 12");
        Assert.Equal("smoke-12.pdf \u2013 Glassine", app.Window.Title);
        app.Press(VirtualKeyShort.DOWN);
        Expect(app, "PageReadout", "Page 2 of 12");
        app.Press(VirtualKeyShort.END);
        Expect(app, "PageReadout", "Page 12 of 12");
        app.Press(VirtualKeyShort.UP);
        Expect(app, "PageReadout", "Page 11 of 12");
        app.Press(VirtualKeyShort.UP, VirtualKeyShort.CONTROL);
        Expect(app, "PageReadout", "Page 1 of 12");
        app.Press(VirtualKeyShort.KEY_W, VirtualKeyShort.CONTROL);
        Assert.True(app.Process.WaitForExit(20_000), "Ctrl+W did not close the app.");
        Assert.Equal(0, app.Process.ExitCode);
        Assert.Empty(app.NewBrowsers()); // a PDF needs none
    }

    // Of the harness, not the app: Windows 11 opens the Start menu by itself on a new desktop.
    [Fact]
    public void AnOpenStartMenuDoesNotKeepTheKeysFromTheApp()
    {
        using var app = new AppSession(exe, Sample(12));
        Expect(app, "PageReadout", "Page 1 of 12");
        using (Keyboard.Pressing(VirtualKeyShort.CONTROL)) Keyboard.Type(VirtualKeyShort.ESCAPE);
        AppSession.WaitFor("the Start menu", () => Screen.StartIsInFront() ? app : null);
        app.Press(VirtualKeyShort.DOWN);
        Expect(app, "PageReadout", "Page 2 of 12");
        app.Quit();
    }

    [Fact]
    public void ZoomsByKeysAndWheel()
    {
        using var app = new AppSession(exe, Sample(12));
        Expect(app, "PageReadout", "Page 1 of 12");
        app.Press(VirtualKeyShort.KEY_1, VirtualKeyShort.CONTROL);
        app.WaitForText("ZoomReadout", text => text.StartsWith("100"), "actual size");
        app.Press(VirtualKeyShort.OEM_PLUS, VirtualKeyShort.CONTROL);
        app.WaitForText("ZoomReadout", text => text.StartsWith("110"), "a step in");
        app.Press(VirtualKeyShort.OEM_MINUS, VirtualKeyShort.CONTROL);
        app.Press(VirtualKeyShort.OEM_MINUS, VirtualKeyShort.CONTROL);
        app.WaitForText("ZoomReadout", text => text.StartsWith("90"), "two steps out");
        app.Wheel(1, control: true);
        app.WaitForText("ZoomReadout", text => text.StartsWith("99"), "a notch in");
        app.Wheel(-20);
        app.WaitForText("PageReadout", text => text != "Page 1 of 12", "the wheel to scroll");
        app.Quit();
    }

    [Fact]
    public void ChoosesPaperFromTheMenuTimeAfterTime()
    {
        using var app = new AppSession(exe, Sample(12));
        Expect(app, "PageReadout", "Page 1 of 12");
        foreach (var (item, red) in ((string, int)[])[("Black Paper", 0), ("Charcoal Paper", 28), ("Gray Paper", 43), ("Original Colors", 255)])
        {
            app.Choose("ViewMenu", item);
            app.Settle();
            using var picture = app.Capture();
            Assert.Equal(red, picture.GetPixel(picture.Width - 40, picture.Height / 2).R); // the page's right margin
        }
        app.Quit();
    }

    [Fact]
    public void KeysGoToThePageAfterAMenu()
    {
        using var app = new AppSession(exe, Sample(12));
        Expect(app, "PageReadout", "Page 1 of 12");
        app.Choose("ViewMenu", "Actual Size");
        app.Press(VirtualKeyShort.DOWN);
        Expect(app, "PageReadout", "Page 2 of 12");
        app.Quit();
    }

    private const uint Selected = 0xB3D7FF, Found = 0xB8EBC5, Amber = 0xFFA614;

    /// <summary>How much of the beginning of a line's first word is of a colour. The rest is letters.</summary>
    private static double Marked(AppSession app, int line, uint rgb)
    {
        app.Settle();
        using var picture = app.Capture();
        var (x, y) = SamplePdf.LineStart(line);
        return Screen.Share(picture, app.InPicture(x + 1, y - 4, 12, 8), rgb);
    }

    [Fact]
    public void SelectsAWordAndCopiesIt()
    {
        using var app = new AppSession(exe, Sample(3));
        Expect(app, "PageReadout", "Page 1 of 3");
        app.Settle();
        string[] lines = SamplePdf.Lines(3)[0];
        var (x, y) = SamplePdf.LineStart(4);
        app.PointAtPage(x + 8, y);
        Assert.True(Screen.PointerIsBeam(), "The pointer over text is not a beam.");
        app.PointAtPage(x - 40, y);
        Assert.False(Screen.PointerIsBeam(), "The pointer in the margin is a beam.");

        app.ClickPage(x + 8, y, times: 2);
        Assert.Equal(lines[4].Split(' ')[0], app.Copy());
        foreach (var zoom in (VirtualKeyShort?[])[null, VirtualKeyShort.KEY_1, VirtualKeyShort.OEM_MINUS, VirtualKeyShort.KEY_0])
        {
            if (zoom is { } key) app.Press(key, VirtualKeyShort.CONTROL);
            app.Press(VirtualKeyShort.HOME);
            Assert.True(Marked(app, 4, Selected) > 0.3, $"The word is not marked after {zoom}.");
            Assert.Equal(0, Marked(app, 3, Selected));
            Assert.Equal(0, Marked(app, 5, Selected));
        }

        app.ClickPage(x + 8, y, times: 3);
        Assert.Equal(lines[4].Trim(), AppSession.Copied(() => app.Choose("EditMenu", "Copy")));
        app.ClickPage(x + 8, y);
        Assert.Equal(0, Marked(app, 4, Selected));
        Assert.Equal("", app.Copy());
        app.Quit();
    }

    [Fact]
    public void DragsExtendsAndSelectsAll()
    {
        using var app = new AppSession(exe, Sample(3));
        Expect(app, "PageReadout", "Page 1 of 3");
        app.Settle();
        string[] lines = [.. SamplePdf.Lines(3)[0].Select(line => line.Trim())];
        // To the beginnings of lines: past the end of one, the end of a longer line next to it can be nearer, and is taken on the Mac too.
        app.DragPage(SamplePdf.LineStart(4), SamplePdf.LineStart(7));
        Assert.Equal(string.Join(' ', lines[4..7]), app.Copy().TrimEnd());
        app.ClickPage(SamplePdf.LineStart(9).X, SamplePdf.LineStart(9).Y, shift: true);
        Assert.Equal(string.Join(' ', lines[4..9]), app.Copy().TrimEnd());
        app.Press(VirtualKeyShort.KEY_A, VirtualKeyShort.CONTROL);
        string all = app.Copy();
        Assert.StartsWith("Page 1", all);
        Assert.EndsWith(SamplePdf.Lines(3)[2][^1].Trim(), all);
        app.Quit();
    }

    [Fact]
    public void ADictionaryDecidesAboutHyphens()
    {
        string path = Path.Combine(Path.GetTempPath(), "smoke-hyphens.pdf");
        SamplePdf.Write(path, [["The keeper of the harbour asked for a long and well-", "known song, and whether the consti-", "tution of the ferry allowed a second boat."]]);
        using var app = new AppSession(exe, path);
        Expect(app, "PageReadout", "Page 1 of 1");
        app.Settle();
        app.DragPage(SamplePdf.LineStart(0), (560, SamplePdf.LineStart(2).Y));
        Assert.Equal("The keeper of the harbour asked for a long and well-known song, and whether the constitution of the ferry allowed a second boat.", app.Copy());
        app.Quit();
    }

    /// <summary>The file says that ff, fi, fl, ffi and ffl are one character each. Both ways of copying give letters, and part of a word is found.</summary>
    [Fact]
    public void LigaturesAreCopiedAndFoundAsLetters()
    {
        string path = Path.Combine(Path.GetTempPath(), "smoke-ligatures.pdf");
        // The last line is the longer: past the end of a shorter one the drag would end on the line above, as in DragsExtendsAndSelectsAll.
        SamplePdf.Write(path, [["An o\uFB03cial o\uFB00er to \uFB01nish all of the wa\uFB04es before", "the last \uFB02ight leaves the harbour for the far side of the bay."]]);
        using var app = new AppSession(exe, path);
        Expect(app, "PageReadout", "Page 1 of 1");
        app.Settle();
        app.DragPage(SamplePdf.LineStart(0), (560, SamplePdf.LineStart(1).Y));
        Assert.Equal("An official offer to finish all of the waffles before the last flight leaves the harbour for the far side of the bay.", app.Copy());
        Assert.Equal("An official offer to finish all of the waffles before\nthe last flight leaves the harbour for the far side of the bay.",
            AppSession.Copied(() => app.Press(VirtualKeyShort.KEY_C, VirtualKeyShort.CONTROL, VirtualKeyShort.SHIFT)).ReplaceLineEndings("\n"));
        app.Press(VirtualKeyShort.KEY_F, VirtualKeyShort.CONTROL);
        app.Type("ficial");
        Expect(app, "FindCount", "Match 1 of 1");
        app.Quit();
    }

    [Fact]
    public void FindAndPageNavigationFitAtTheMinimumWindowWidth()
    {
        using var app = new AppSession(exe, Sample(12));
        Expect(app, "PageReadout", "Page 1 of 12");
        var handle = app.Window.Properties.NativeWindowHandle.Value;
        Screen.Place(handle, new(40, 20, 480, 680));
        app.Settle();
        app.Press(VirtualKeyShort.KEY_F, VirtualKeyShort.CONTROL);
        app.Type("lantern");
        Expect(app, "FindCount", $"Match 1 of {SamplePdf.Count(12, "lantern")}");
        app.Settle();
        var frame = Screen.WholeOf(handle);
        var field = app.Find("FindField")!.BoundingRectangle;
        var close = app.Named("Close Find").BoundingRectangle;
        var zoom = app.Find("ZoomReadout")!.BoundingRectangle;
        var page = app.Find("PageReadout")!.BoundingRectangle;
        Assert.True(field.Width >= 100 && field.Left >= frame.Left && close.Right <= frame.Right);
        Assert.True(page.Right <= zoom.Left && zoom.Right <= frame.Right && zoom.Bottom <= field.Top);
        app.Press(VirtualKeyShort.ESCAPE);
        app.Press(VirtualKeyShort.KEY_G, VirtualKeyShort.CONTROL);
        AppSession.WaitFor("the page field", () => app.Value("PageField") == "1" ? app : null);
        app.Type("3\n");
        Expect(app, "PageReadout", "Page 3 of 12");
        Assert.Equal(0, app.Quit());
    }

    [Fact]
    public void KeyboardUsersCanReachTheToolbarAndReadThePageText()
    {
        using var app = new AppSession(exe, Sample(12));
        Expect(app, "PageReadout", "Page 1 of 12");
        app.Settle();
        app.Press(VirtualKeyShort.F6);
        AppSession.WaitFor("the sidebar toggle to have focus", () => app.Find("SidebarToggle")?.Properties.HasKeyboardFocus.ValueOrDefault == true ? app : null);
        app.Press(VirtualKeyShort.F6, VirtualKeyShort.SHIFT);
        AppSession.WaitFor("focus to return to the document", () => app.Find("Pages")?.Properties.HasKeyboardFocus.ValueOrDefault == true ? app : null);
        app.Press(VirtualKeyShort.KEY_R, VirtualKeyShort.CONTROL, VirtualKeyShort.SHIFT);
        var page = AppSession.WaitFor("the page text dialog", () => app.Find("PageText"));
        AppSession.WaitFor("the read-only page to take focus", () => page.Properties.HasKeyboardFocus.ValueOrDefault == true ? page : null);
        string word = SamplePdf.Lines(12)[0][0].Split(' ')[0];
        // A multiline edit exposes TextPattern. ValuePattern is optional.
        Assert.Contains(word, page.Patterns.Text.Pattern.DocumentRange.GetText(-1));
        app.Press(VirtualKeyShort.KEY_A, VirtualKeyShort.CONTROL);
        Assert.Contains(word, app.Copy());
        app.Press(VirtualKeyShort.ESCAPE);
        AppSession.WaitFor("the text dialog to close", () => app.Find("PageText") is null ? app : null);
        Assert.Equal(0, app.Quit());
    }

    [Fact]
    public void TypedPhrasesCrossLineBreaks()
    {
        using var app = new AppSession(exe, Path.Combine(AppContext.BaseDirectory, "Fixtures", "almanac.pdf"));
        app.WaitForText("PageReadout", text => text.Length > 0, "the almanac");
        app.Press(VirtualKeyShort.KEY_F, VirtualKeyShort.CONTROL);
        app.Type("older than the lighthouse");
        Expect(app, "FindCount", "Match 1 of 1");
        Assert.Equal(0, app.Quit());
    }

    [Fact]
    public void FindsAndSteps()
    {
        using var app = new AppSession(exe, Sample(12));
        Expect(app, "PageReadout", "Page 1 of 12");
        int count = SamplePdf.Count(12, "lantern");
        app.Press(VirtualKeyShort.KEY_F, VirtualKeyShort.CONTROL);
        app.Type("lantern");
        Expect(app, "FindCount", $"Match 1 of {count}");
        Expect(app, "ResultsStatus", $"{count} results");
        app.Settle();
        using (var picture = app.Capture())
        {
            var page = app.InPicture(72, 150, 480, 250);
            Assert.True(Screen.Share(picture, page, Found) > 0.005, "No match is marked.");
            Assert.True(Screen.Share(picture, page, Amber) > 0.0001, "The current match has no outline.");
        }
        string[] rows = app.ResultRows();
        Assert.True(rows.Length > 1, "There are no rows.");
        Assert.StartsWith("Page 1|", rows[0]);
        Assert.Contains("lantern", rows[0]);

        app.Press(VirtualKeyShort.F3);
        Expect(app, "FindCount", $"Match 2 of {count}");
        app.Press(VirtualKeyShort.ENTER);
        Expect(app, "FindCount", $"Match 3 of {count}");
        app.Press(VirtualKeyShort.F3, VirtualKeyShort.SHIFT);
        app.Press(VirtualKeyShort.ENTER, VirtualKeyShort.SHIFT);
        Expect(app, "FindCount", $"Match 1 of {count}");
        app.Press(VirtualKeyShort.ENTER, VirtualKeyShort.SHIFT);
        Expect(app, "FindCount", $"Match {count} of {count}");
        app.WaitForText("PageReadout", text => text != "Page 1 of 12", "the page of the last match");

        app.Press(VirtualKeyShort.ESCAPE);
        AppSession.WaitFor("the find field to go", () => app.Find("FindField") is null ? app : null);
        app.Press(VirtualKeyShort.HOME); // the page has the keys again
        Expect(app, "PageReadout", "Page 1 of 12");
        app.Settle();
        using (var picture = app.Capture()) Assert.Equal(0, Screen.Share(picture, app.InPicture(72, 150, 480, 250), Found));
        app.Quit();
    }

    /// <summary>The keys as soon as the page is named, before the window has come to rest.</summary>
    [Fact]
    public void FindsAtOnceAfterStarting()
    {
        string document = Sample(12), wanted = $"Match 1 of {SamplePdf.Count(12, "lantern")}";
        for (int start = 0; start < 8; start++)
        {
            using var app = new AppSession(exe, document);
            Expect(app, "PageReadout", "Page 1 of 12");
            app.Press(VirtualKeyShort.KEY_F, VirtualKeyShort.CONTROL);
            app.Type("lantern");
            Expect(app, "FindCount", wanted);
            app.Quit();
        }
    }

    [Fact]
    public void FindsFromTheMenuAndANewQueryTakesOver()
    {
        using var app = new AppSession(exe, Sample(400));
        Expect(app, "PageReadout", "Page 1 of 400");
        app.Choose("EditMenu", "Find\u2026");
        app.Type("a");
        app.WaitForText("FindCount", text => text.Length > 0, "the search for one letter");
        app.Type("nchor");
        int count = SamplePdf.Count(400, "anchor");
        Expect(app, "FindCount", $"Match 1 of {count}");
        Expect(app, "ResultsStatus", $"{count} results\nOnly the selected match is highlighted");
        app.Press(VirtualKeyShort.KEY_A, VirtualKeyShort.CONTROL); // the field's, not the page's
        app.Type("walrus");
        Expect(app, "FindCount", "No matches");
        app.Quit();
    }

    [Fact]
    public void FindsAndCopiesInMarkdown()
    {
        using var app = new AppSession(exe, Path.Combine(AppContext.BaseDirectory, "Fixtures", "harbour.md"));
        app.WaitForText("PageReadout", text => text.StartsWith("Page 1 of "), "the first page");
        app.Press(VirtualKeyShort.KEY_F, VirtualKeyShort.CONTROL);
        app.Type("fish dock");
        Expect(app, "FindCount", "Match 1 of 3");
        app.Press(VirtualKeyShort.ESCAPE);
        app.Press(VirtualKeyShort.KEY_A, VirtualKeyShort.CONTROL);
        Assert.Contains("A lead line, dropped every ten metres and read by two people.", app.Copy());
        app.Quit();
    }

    [Fact]
    public void AFileThatIsNotAPdfSaysSo()
    {
        string path = Path.Combine(Path.GetTempPath(), "smoke-not-a.pdf");
        File.WriteAllText(path, "Not a PDF.");
        using var app = new AppSession(exe, path);
        Expect(app, "Message", "smoke-not-a.pdf could not be opened. It is not a PDF.");
        Assert.Equal(0, app.Quit());
    }

    [Fact]
    public void MarkdownOpensWithItsOutlineAndLeavesNoBrowser()
    {
        using var app = new AppSession(exe, Path.Combine(AppContext.BaseDirectory, "Fixtures", "harbour.md"));
        app.WaitForText("PageReadout", text => text.StartsWith("Page 1 of "), "the first page");
        AppSession.WaitFor("the outline", () => app.OutlineItems().Length == 7 ? app : null);
        Assert.NotEmpty(app.NewBrowsers());
        Assert.Equal(0, app.Quit());
        AppSession.WaitFor("the browser to go", () => app.NewBrowsers().Count == 0 ? app : null, TimeSpan.FromSeconds(10));
    }
}
