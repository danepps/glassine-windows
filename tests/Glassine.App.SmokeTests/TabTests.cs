using System.Diagnostics;
using FlaUI.Core.Definitions;
using FlaUI.Core.WindowsAPI;
using Glassine.App.Automation;
using Glassine.Pdf;
using Screen = Glassine.App.Automation.Screen;

namespace Glassine.App.SmokeTests;

/// <summary>Tabs, the list of recent documents, places kept, settings and passwords.</summary>
public class TabTests
{
    private static readonly string exe = Environment.GetEnvironmentVariable("GLASSINE_APP")
        ?? throw new InvalidOperationException("Set GLASSINE_APP to the path of Glassine.exe.");

    private readonly string folder = Directory.CreateTempSubdirectory("glassine-smoke-").FullName;
    private readonly Dictionary<string, string> settings;

    public TabTests()
    {
        Directory.CreateDirectory(Path.Combine(folder, "Kept"));
        settings = new() { ["SETTINGS"] = Path.Combine(folder, "Kept", "settings.json") };
        File.WriteAllText(settings["SETTINGS"], """{ "annotationAuthor": "" }"""); // as if the question had been answered before
    }

    private string Sample(string name, int pages)
    {
        string path = Path.Combine(folder, name);
        SamplePdf.Write(path, pages);
        return path;
    }

    private static void Expect(AppSession app, string readout) => app.WaitForText("PageReadout", found => found == readout, $"'{readout}'");

    /// <summary>Launches the app once more, and waits for it to have handed over and gone.</summary>
    private void LaunchAgain(string? document, string? from = null)
    {
        using var second = AppSession.Start(exe, document, settings, from);
        Assert.True(second.WaitForExit(20_000), "The second launch did not end.");
        Assert.Equal(0, second.ExitCode);
    }

    [Fact]
    public void EachTabHasItsOwnPlaceZoomAndFinding()
    {
        string first = Sample("first.pdf", 12), second = Sample("second.pdf", 7);
        using var app = new AppSession(exe, first, settings);
        Expect(app, "Page 1 of 12");
        app.Press(VirtualKeyShort.KEY_O, VirtualKeyShort.CONTROL);
        app.SaveInPicker(second);
        Expect(app, "Page 1 of 7");
        app.WaitForTabs("first.pdf", "second.pdf");
        Assert.Equal("second.pdf", app.FrontTab());

        app.Press(VirtualKeyShort.KEY_1, VirtualKeyShort.CONTROL);
        app.WaitForText("ZoomReadout", text => text.StartsWith("100"), "actual size");
        app.Press(VirtualKeyShort.KEY_F, VirtualKeyShort.CONTROL);
        app.Type("lantern");
        string found = $"Match 1 of {SamplePdf.Count(7, "lantern")}";
        app.WaitForText("FindCount", text => text == found, found);

        app.Press(VirtualKeyShort.TAB, VirtualKeyShort.CONTROL); // round to the first
        Expect(app, "Page 1 of 12");
        Assert.Equal("first.pdf \u2013 Glassine", app.Window.Title);
        Assert.Null(app.Find("FindField"));
        Assert.False(app.Text("ZoomReadout").StartsWith("100"));
        app.Press(VirtualKeyShort.DOWN);
        app.Press(VirtualKeyShort.DOWN);
        Expect(app, "Page 3 of 12");
        app.Press(VirtualKeyShort.KEY_F, VirtualKeyShort.CONTROL);
        app.Type("anchor");
        app.WaitForText("FindCount", text => text == $"Match 1 of {SamplePdf.Count(12, "anchor")}", "the other search");

        app.Press(VirtualKeyShort.TAB, VirtualKeyShort.CONTROL, VirtualKeyShort.SHIFT);
        app.WaitForText("FindCount", text => text == found, found);
        Assert.Equal("lantern", app.Value("FindField"));
        Assert.StartsWith("100", app.Text("ZoomReadout"));

        app.Press(VirtualKeyShort.KEY_W, VirtualKeyShort.CONTROL);
        app.WaitForTabs("first.pdf");
        Assert.Equal("anchor", app.Value("FindField"));
        app.Press(VirtualKeyShort.KEY_W, VirtualKeyShort.CONTROL);
        Assert.True(app.Process.WaitForExit(20_000), "Ctrl+W on the last tab did not close the app.");
        Assert.Equal(0, app.Process.ExitCode);
    }

    [Fact]
    public void ClosingATabSavesItsHighlightAndUndoIsTheTabsOwn()
    {
        string first = Sample("first.pdf", 3), second = Sample("second.pdf", 3);
        using var app = new AppSession(exe, first, settings);
        Expect(app, "Page 1 of 3");
        app.Settle();
        Highlight();
        AppSession.WaitFor("the first file's highlight", () => Count(first) == 1 ? app : null, TimeSpan.FromSeconds(10));
        LaunchAgain(second);
        app.WaitForTabs("first.pdf", "second.pdf");
        Expect(app, "Page 1 of 3");
        app.Settle();
        Highlight();
        app.Press(VirtualKeyShort.KEY_W, VirtualKeyShort.CONTROL); // before the pause that saving waits for
        app.WaitForTabs("first.pdf");
        Assert.Equal(1, Count(second));

        app.Press(VirtualKeyShort.KEY_Z, VirtualKeyShort.CONTROL);
        AppSession.WaitFor("the undoing in the first file", () => Count(first) == 0 ? app : null, TimeSpan.FromSeconds(10));
        Assert.Equal(1, Count(second));
        Assert.Equal(0, app.Quit());

        void Highlight()
        {
            var (x, y) = SamplePdf.LineStart(4);
            app.ClickPage(x + 8, y, times: 2);
            app.Press(VirtualKeyShort.KEY_H, VirtualKeyShort.CONTROL, VirtualKeyShort.SHIFT);
        }

        static int Count(string path)
        {
            try
            {
                using var pdf = PdfDocument.Open(path);
                return pdf.ReadHighlights().Count();
            }
            catch (IOException) { return -1; } // being written
        }
    }

    [Fact]
    public void ASecondLaunchHandsItsFileToTheFirst()
    {
        string first = Sample("first.pdf", 12), second = Sample("second one.pdf", 7);
        Sample("third.pdf", 5);
        using var app = new AppSession(exe, first, settings);
        Expect(app, "Page 1 of 12");
        LaunchAgain(second);
        Expect(app, "Page 1 of 7");
        app.WaitForTabs("first.pdf", "second one.pdf");
        LaunchAgain("third.pdf", from: folder); // which the first app could not find by that name
        Expect(app, "Page 1 of 5");
        app.WaitForTabs("first.pdf", "second one.pdf", "third.pdf");
        LaunchAgain(first.ToUpperInvariant()); // open already
        Expect(app, "Page 1 of 12");
        LaunchAgain(null); // only comes forward
        app.WaitForTabs("first.pdf", "second one.pdf", "third.pdf");
        Assert.Equal(0, app.Quit());
    }

    /// <summary>The first app is held still, and then in turn ended or left so.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnAppThatDoesNotAnswerHoldsUpNoFile(bool ends)
    {
        var (outcome, seconds) = Handovers.WhileNotAnswering(exe, Sample("first.pdf", 12), Sample("second.pdf", 7), ends ? TimeSpan.FromSeconds(1) : null, settings);
        Assert.True(outcome == Outcome.Shown, $"{outcome} after {seconds:0.0} s.\n{AppSession.Errors()}");
    }

    [Fact]
    public void AFileOpenedAsTheWindowClosesIsNotLost()
    {
        string first = Sample("first.pdf", 12), second = Sample("second.pdf", 7);
        for (int after = -60; after <= 30; after += 6)
        {
            var (outcome, seconds) = Handovers.WhileClosing(exe, first, second, after, settings);
            Assert.True(outcome is Outcome.Shown or Outcome.ClosedWithTheWindow, $"{outcome} after {seconds:0.0} s, launched {after} ms after closing.\n{AppSession.Errors()}");
        }
    }

    [Fact]
    public void TabsAreDraggedIntoAnotherOrder()
    {
        using var app = new AppSession(exe, Sample("first.pdf", 12), settings);
        Expect(app, "Page 1 of 12");
        LaunchAgain(Sample("second.pdf", 7));
        Expect(app, "Page 1 of 7");
        app.WaitForTabs("first.pdf", "second.pdf");
        app.DragTab("second.pdf", over: "first.pdf");
        app.WaitForTabs("second.pdf", "first.pdf");
        Assert.Equal("second.pdf", app.FrontTab());
        Expect(app, "Page 1 of 7");
        app.ClickTab("first.pdf");
        Expect(app, "Page 1 of 12");
        app.Quit();
    }

    [Fact]
    public void FirstRunOpensAFileFromTheKeyboard()
    {
        string file = Sample("start.pdf", 4);
        using var app = new AppSession(exe, null, settings);
        app.WaitForText("RecentsEmpty", text => text == "No recent documents", "the empty list");
        AppSession.WaitFor("the Open file button to have the keys", () =>
            app.Find("OpenFile")?.Properties.HasKeyboardFocus.ValueOrDefault == true ? app : null);
        Assert.Null(app.Find("RecentsFilter"));
        app.Press(VirtualKeyShort.ENTER);
        app.SaveInPicker(file);
        Expect(app, "Page 1 of 4");
        app.WaitForTabs("start.pdf");
        Assert.Equal(0, app.Quit());
    }

    [Fact]
    public void RecentsListWhatWasOpenedAndOpenIt()
    {
        string first = Sample("first.pdf", 12), second = Sample("second.pdf", 7);
        using var app = new AppSession(exe, first, settings);
        Expect(app, "Page 1 of 12");
        app.Press(VirtualKeyShort.KEY_T, VirtualKeyShort.CONTROL);
        app.WaitForTabs("first.pdf", "Recents");
        AppSession.WaitFor("the first file in the list", () => app.RecentRows().Any(row => row.Contains("first.pdf")) ? app : null);
        string row = Assert.Single(app.RecentRows());
        Assert.Contains("p. 1 of 12", row);
        Assert.Contains("Today, ", row);
        app.ClickRecent("first.pdf", times: 2); // it is open: its tab comes forward and this one goes
        app.WaitForTabs("first.pdf");
        Expect(app, "Page 1 of 12");

        LaunchAgain(second);
        Expect(app, "Page 1 of 7");
        app.Press(VirtualKeyShort.KEY_W, VirtualKeyShort.CONTROL);
        app.WaitForTabs("first.pdf");
        app.Press(VirtualKeyShort.KEY_T, VirtualKeyShort.CONTROL);
        AppSession.WaitFor("both files, the last opened first", () => app.RecentRows() is [var one, var other] && one.Contains("second.pdf") && other.Contains("first.pdf") ? app : null);
        app.Press(VirtualKeyShort.KEY_F, VirtualKeyShort.CONTROL);
        app.Type("FIR");
        AppSession.WaitFor("the filtered list", () => app.RecentRows() is [var only] && only.Contains("first.pdf") ? app : null);
        app.Fill("RecentsFilter", "walrus");
        app.WaitForText("RecentsEmpty", text => text == "No matches", "'No matches'");
        app.ClickOn("Clear filter");
        AppSession.WaitFor("the whole list again", () => app.RecentRows().Length == 2 ? app : null);
        app.Fill("RecentsFilter", "second");
        app.Press(VirtualKeyShort.ENTER); // open directly from the filter, in the place of the list
        Expect(app, "Page 1 of 7");
        app.WaitForTabs("first.pdf", "second.pdf");
        Assert.Equal(0, app.Quit());

        // From the start, and by the keys.
        File.Move(first, first + ".gone");
        using var again = new AppSession(exe, null, settings);
        again.WaitForTabs("Recents");
        AppSession.WaitFor("the file that has gone", () => again.RecentRows().Any(found => found.Contains("first.pdf") && found.Contains("Not found")) ? again : null);
        again.ClickRecent("first.pdf", times: 2);
        again.Answer("OK"); // trying a missing file explains the problem and returns to the list
        again.WaitForTabs("Recents");
        again.ClickRecent("first.pdf");
        again.Press(VirtualKeyShort.DELETE);
        AppSession.WaitFor("it to leave the list", () => again.RecentRows() is [var left] && left.Contains("second.pdf") ? again : null);
        again.Press(VirtualKeyShort.ENTER);
        Expect(again, "Page 1 of 7");
        again.WaitForTabs("second.pdf");
        Assert.Equal(0, again.Quit());
    }

    [Fact]
    public void ADocumentOpensWhereItWasLeft()
    {
        string guide = Path.Combine(folder, "guide.pdf");
        SamplePdf.WriteGuide(guide);
        string zoom;
        using (var app = new AppSession(exe, guide, settings))
        {
            Expect(app, "Page 1 of 9");
            AppSession.WaitFor("the contents", () => app.OutlineItems().Length > 0 ? app : null);
            app.Press(VirtualKeyShort.F4); // away with them
            AppSession.WaitFor("the contents to go", () => app.OutlineItems().Length == 0 ? app : null);
            app.Press(VirtualKeyShort.KEY_1, VirtualKeyShort.CONTROL);
            app.Press(VirtualKeyShort.OEM_PLUS, VirtualKeyShort.CONTROL);
            app.WaitForText("ZoomReadout", text => text.StartsWith("110"), "a step in");
            zoom = app.Text("ZoomReadout");
            for (int page = 1; page < 5; page++) app.Press(VirtualKeyShort.DOWN);
            app.Wheel(-2);
            Expect(app, "Page 5 of 9");
            app.Settle();
            using var picture = app.Capture();
            picture.Save(Path.Combine(folder, "before.png"));
            Assert.Equal(0, app.Quit());
        }
        Assert.Contains("\"page\": 4", File.ReadAllText(Path.Combine(folder, "Kept", "settings.history.json"))); // from 0
        using var again = new AppSession(exe, guide, settings);
        Expect(again, "Page 5 of 9");
        Assert.Equal(zoom, again.Text("ZoomReadout"));
        again.Settle();
        Assert.Empty(again.OutlineItems());
        using (var before = new Bitmap(Path.Combine(folder, "before.png")))
        using (var after = again.Capture())
        {
            var pages = again.Find("Pages")!.BoundingRectangle;
            var frame = Screen.FrameOf(again.Window.Properties.NativeWindowHandle.Value);
            int different = 0, looked = 0;
            for (int y = pages.Y - frame.Y + 10; y < pages.Bottom - frame.Y - 10; y += 3)
                for (int x = pages.X - frame.X + 10; x < pages.Right - frame.X - 40; x += 3, looked++) // short of the scroll bar
                    if (Math.Abs(before.GetPixel(x, y).G - after.GetPixel(x, y).G) > 40) different++;
            Assert.True(different < looked / 200, $"The page is not where it was: {different} of {looked} points differ.");
        }
        again.Quit();
    }

    [Fact]
    public void AnotherLaunchBringsBackAMinimizedWindow()
    {
        using var app = new AppSession(exe, Sample("first.pdf", 3), settings);
        Expect(app, "Page 1 of 3");
        var state = app.Window.Patterns.Window.Pattern;
        state.SetWindowVisualState(WindowVisualState.Minimized);
        AppSession.WaitFor("the window to go", () => state.WindowVisualState.Value == WindowVisualState.Minimized ? app : null);
        LaunchAgain(Sample("second.pdf", 7));
        AppSession.WaitFor("the window to come back", () => state.WindowVisualState.Value == WindowVisualState.Normal ? app : null);
        Expect(app, "Page 1 of 7");
        Assert.Equal(0, app.Quit());
    }

    [Fact]
    public void TheWindowOpensAsItWasLeft()
    {
        string first = Sample("first.pdf", 3);
        var wanted = new Rectangle(130, 90, 903, 704);
        Rectangle least, set;
        using (var app = new AppSession(exe, first, settings))
        {
            Expect(app, "Page 1 of 3");
            Screen.Place(Handle(app), new(130, 90, 200, 200));
            app.Settle();
            least = Screen.WholeOf(Handle(app));
            Screen.Place(Handle(app), wanted);
            app.Settle();
            set = Screen.WholeOf(Handle(app));
            Assert.Equal(0, app.Quit());
        }
        string kept = File.ReadAllText(Path.Combine(folder, "Kept", "settings.history.json"));
        Assert.True(least == new Rectangle(130, 90, 480, 360) && set == wanted && kept.Contains("903"), $"At its least it was {least}, and then {set}. Kept was: {kept}");

        using (var app = new AppSession(exe, first, settings, moves: false))
        {
            Expect(app, "Page 1 of 3");
            Assert.Equal(wanted, Screen.WholeOf(Handle(app)));
            app.Window.Patterns.Window.Pattern.SetWindowVisualState(WindowVisualState.Maximized);
            app.Settle();
            Assert.Equal(0, app.Quit());
        }
        using var last = new AppSession(exe, first, settings, moves: false);
        Expect(last, "Page 1 of 3");
        Assert.Equal(WindowVisualState.Maximized, last.Window.Patterns.Window.Pattern.WindowVisualState.Value);
        last.Window.Patterns.Window.Pattern.SetWindowVisualState(WindowVisualState.Normal);
        last.Settle();
        Assert.Equal(wanted, Screen.WholeOf(Handle(last)));
        Assert.Equal(0, last.Quit());

        static nint Handle(AppSession app) => app.Window.Properties.NativeWindowHandle.Value;
    }

    [Fact]
    public void AProtectedPdfAsksForItsPassword()
    {
        const string password = "reader"; // of an invented file, and published with it
        string locked = Path.Combine(folder, "locked.pdf");
        File.Copy(Path.Combine(AppContext.BaseDirectory, "Fixtures", "locked.pdf"), locked);
        using var app = new AppSession(exe, Sample("first.pdf", 3), settings);
        Expect(app, "Page 1 of 3");
        LaunchAgain(locked);
        app.WaitForText("PasswordPrompt", text => text == "Please enter the password below.", "the question");
        Assert.True(app.Has("This document is password protected."));
        app.Press(VirtualKeyShort.ESCAPE); // no box, only the tab gone
        app.WaitForTabs("first.pdf");
        Expect(app, "Page 1 of 3");

        LaunchAgain(locked);
        app.WaitForText("PasswordPrompt", text => text == "Please enter the password below.", "the question again");
        app.Settle();
        app.Type("not it\n");
        app.WaitForText("PasswordPrompt", text => text == "Invalid Password", "'Invalid Password'");
        app.Settle();
        app.Type(password + "\n"); // the field is empty again and has the keys
        app.WaitForText("PageReadout", text => text.Contains("of 7"), "the first of seven pages");
        app.WaitForTabs("first.pdf", "locked.pdf");
        Assert.Equal(0, app.Quit());

        foreach (string kept in Directory.GetFiles(Path.Combine(folder, "Kept")))
            Assert.DoesNotContain(password, File.ReadAllText(kept));
        Assert.Contains("locked.pdf", File.ReadAllText(Path.Combine(folder, "Kept", "settings.history.json")));
    }

    [Fact]
    public void SettingsApplyAtOnceToOpenTabs()
    {
        using var app = new AppSession(exe, Sample("first.pdf", 12), settings);
        Expect(app, "Page 1 of 12");
        string report = Path.Combine(folder, "report.md");
        File.WriteAllText(report, string.Concat(Enumerable.Range(1, 9).Select(part => $"## Part {part}\n\n"
            + string.Concat(Enumerable.Range(1, 12).Select(at => $"Paragraph {at} of an invented report, long enough to be a line.\n\n")))));
        LaunchAgain(report);
        AppSession.WaitFor("the outline", () => app.OutlineItems().Length == 9 ? app : null);
        app.ClickOutline("Part 6");
        app.WaitForMark("Part 6");
        string pages = app.Text("PageReadout");

        app.Press(VirtualKeyShort.OEM_COMMA, VirtualKeyShort.CONTROL);
        AppSession.WaitFor("the settings", () => app.Find("SettingsAppearance"));
        app.Select("SettingsAppearance", "Dark");
        app.Select("SettingsMarkdownSize", "20 pt");
        app.Answer("Close");
        app.WaitForText("PageReadout", text => text.Length > 0 && text.Split(" of ")[^1] != pages.Split(" of ")[^1], $"another number of pages than in '{pages}'");
        app.WaitForMark("Part 6"); // the reader is where they were
        Assert.Equal(0, Margin());
        app.ClickTab("first.pdf");
        Expect(app, "Page 1 of 12");
        Assert.Equal(0, Margin());
        Assert.Equal(0, app.Quit());

        string kept = File.ReadAllText(settings["SETTINGS"]);
        Assert.Contains("\"dark\"", kept);
        Assert.Contains("20", kept);

        int Margin()
        {
            app.Settle();
            using var picture = app.Capture();
            return picture.GetPixel(picture.Width - 40, picture.Height / 2).R;
        }
    }
}
