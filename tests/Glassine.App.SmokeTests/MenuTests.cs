using System.Text;
using FlaUI.Core.WindowsAPI;
using Glassine.App.Automation;

namespace Glassine.App.SmokeTests;

/// <summary>The menus of the right button and the menu key, the ways of copying, and clearing the history.</summary>
public class MenuTests
{
    private const string Clear = "Clear History\u2026", Question = "Clear history?";

    private static readonly string exe = Environment.GetEnvironmentVariable("GLASSINE_APP")
        ?? throw new InvalidOperationException("Set GLASSINE_APP to the path of Glassine.exe.");

    // Two lines with a word broken over them.
    private const int Broken = 4;

    private readonly string folder = Directory.CreateTempSubdirectory("glassine-smoke-").FullName;
    private readonly string handover;
    private readonly Dictionary<string, string> settings;

    public MenuTests()
    {
        Directory.CreateDirectory(Path.Combine(folder, "Kept"));
        handover = Path.Combine(folder, "handover.txt");
        settings = new() { ["SETTINGS"] = Path.Combine(folder, "Kept", "settings.json"), ["HANDOVER"] = handover };
        File.WriteAllText(settings["SETTINGS"], """{ "annotationAuthor": "" }""");
    }

    private string HistoryPath => Path.Combine(folder, "Kept", "settings.history.json");

    private string Sample(string name, int pages)
    {
        string path = Path.Combine(folder, name);
        string[][] lines = SamplePdf.Lines(pages);
        lines[0][Broken] = "The ferry company asked at once whether the consti-";
        lines[0][Broken + 1] = "tution of the harbour board allowed it a second boat. ";
        SamplePdf.Write(path, lines);
        return path;
    }

    private AppSession Open(string document)
    {
        var app = new AppSession(exe, document, settings);
        app.WaitForText("PageReadout", text => text.StartsWith("Page 1 of "), "page 1");
        app.Settle();
        return app;
    }

    /// <summary>Has the app open another file, as by another launch.</summary>
    private void Hand(AppSession app, string document, params string[] tabs)
    {
        using var second = AppSession.Start(exe, document, settings);
        Assert.True(second.WaitForExit(20_000), "The second launch did not end.");
        app.WaitForTabs(tabs);
    }

    /// <summary>Selects both lines of the broken word.</summary>
    private static void SelectBroken(AppSession app)
    {
        var (x, y) = SamplePdf.LineStart(Broken);
        app.DragPage((x + 1, y), (x + 60, y + 14));
    }

    [Fact]
    public void TheMenuOfThePageLeavesTheSelectionAndCopiesItBothWays()
    {
        using var app = Open(Sample("wharf.pdf", 3));
        var (x, y) = SamplePdf.LineStart(Broken);
        app.OpenPageMenu(x + 8, y); // with nothing selected
        Assert.Equal(["(Highlight)", "(Copy)", "Select All"], app.MenuNow());
        app.DismissMenu();

        SelectBroken(app);
        app.OpenPageMenu(x + 40, y); // in the selection
        Assert.Equal(["Highlight", "Copy", "Copy Without Cleanup", "Use Selection for Find", "Select All"], app.MenuNow());
        string clean = AppSession.Copied(() => app.Pick("Copy"));
        Assert.Contains("whether the constitution of", clean);
        app.OpenPageMenu(x + 40, y + 14 * 6); // outside it
        string raw = AppSession.Copied(() => app.Pick("Copy Without Cleanup"));
        Assert.Contains("whether the consti-\ntution of", raw.ReplaceLineEndings("\n"));
        Assert.Equal(raw, AppSession.Copied(() => app.Press(VirtualKeyShort.KEY_C, VirtualKeyShort.CONTROL, VirtualKeyShort.SHIFT)));
        Assert.Equal(clean, app.Copy());

        app.OpenPageMenu(x + 40, y);
        app.Pick("Select All");
        Assert.Contains("Page 3", app.Copy());
        Assert.Equal(0, app.Quit());
    }

    [Fact]
    public void TheMenuKeysOpenItAtTheSelection()
    {
        using var app = Open(Sample("wharf.pdf", 3));
        var (x, y) = SamplePdf.LineStart(Broken);
        app.ClickPage(x + 30, y, times: 2);
        Point word = app.OnScreen(x + 20, y);
        foreach (var (key, with) in ((VirtualKeyShort, VirtualKeyShort[])[])[(VirtualKeyShort.F10, [VirtualKeyShort.SHIFT]), (VirtualKeyShort.APPS, [])])
        {
            app.Press(key, with);
            app.WaitForMenu();
            Assert.Contains("Use Selection for Find", app.MenuNow());
            var at = app.MenuCorner();
            Assert.True(Math.Abs(at.X - word.X) < 40 && at.Y - word.Y is > 0 and < 60, $"{key} opened the menu at {at}, and the word is at {word}.");
            app.DismissMenu();
        }
        Assert.Equal("ferry", app.Copy()); // the page has the keys again
        Assert.Equal(0, app.Quit());
    }

    [Fact]
    public void WhatIsSelectedIsFound()
    {
        using var app = Open(Sample("wharf.pdf", 3));
        app.OpenMenu("EditMenu");
        Assert.Contains("(Use Selection for Find)", app.MenuNow());
        Assert.Contains("(Copy Without Cleanup)", app.MenuNow());
        app.DismissMenu();

        var (x, y) = SamplePdf.LineStart(Broken);
        app.ClickPage(x + 30, y, times: 2);
        app.OpenMenu("EditMenu");
        Assert.Contains("Use Selection for Find", app.MenuNow());
        Assert.Contains("Copy Without Cleanup", app.MenuNow());
        app.DismissMenu();
        app.Press(VirtualKeyShort.KEY_E, VirtualKeyShort.CONTROL);
        app.WaitForText("FindCount", text => text == "Match 1 of 1", "the one 'ferry'");
        Assert.Equal("ferry", app.Value("FindField"));
        app.Press(VirtualKeyShort.DOWN); // the keys are still the page's
        app.WaitForText("PageReadout", text => text == "Page 2 of 3", "page 2");
        app.Press(VirtualKeyShort.HOME);
        app.WaitForText("PageReadout", text => text == "Page 1 of 3", "page 1");
        app.Settle();

        SelectBroken(app); // which no search as typed would find
        app.OpenPageMenu(x + 40, y);
        app.Pick("Use Selection for Find");
        AppSession.WaitFor("the words in the find field", () => app.Value("FindField")?.Contains("consti- tution") == true ? app : null, TimeSpan.FromSeconds(10));
        app.WaitForText("FindCount", text => text == "Match 1 of 1", "the two lines");
        Assert.Equal(0, app.Quit());
    }

    [Fact]
    public void ATabHasAMenu()
    {
        string first = Sample("first.pdf", 3), second = Sample("second.pdf", 3), third = Sample("third.pdf", 3);
        using var app = Open(first);
        app.OpenTabMenu("first.pdf");
        Assert.Equal(["Close", "(Close Others)", "Copy Path", "Show in File Explorer"], app.MenuNow());
        app.DismissMenu();
        Hand(app, second, "first.pdf", "second.pdf");
        Hand(app, third, "first.pdf", "second.pdf", "third.pdf");

        app.OpenTabMenu("second.pdf");
        Assert.Equal(second, AppSession.Copied(() => app.Pick("Copy Path")));
        app.OpenTabMenu("second.pdf");
        app.Pick("Show in File Explorer");
        Assert.Equal($"show {second}\n", AppSession.WaitForFile(handover, TimeSpan.FromSeconds(10)));
        Assert.Equal("third.pdf", app.FrontTab()); // the menu does not bring its tab forward

        app.OpenTabMenu("second.pdf");
        app.Pick("Close Others");
        app.WaitForTabs("second.pdf");
        Assert.Equal("second.pdf", app.FrontTab());
        app.Press(VirtualKeyShort.DOWN);
        app.WaitForText("PageReadout", text => text == "Page 2 of 3", "page 2");
        app.OpenTabMenu("second.pdf");
        app.Pick("Close");
        Assert.True(app.Process.WaitForExit(20_000), "Closing the last tab by its menu did not close the app.");
        Assert.Equal(0, app.Process.ExitCode);
    }

    [Fact]
    public void ARecentDocumentHasAMenu()
    {
        string first = Sample("first.pdf", 3), second = Sample("second.pdf", 3);
        using var app = Open(first);
        Hand(app, second, "first.pdf", "second.pdf");
        app.Press(VirtualKeyShort.KEY_T, VirtualKeyShort.CONTROL);
        AppSession.WaitFor("both files", () => app.RecentRows().Length == 2 ? app : null);
        app.OpenRecentMenu("first.pdf");
        Assert.Equal(["Open", "Remove from List", "Show in File Explorer"], app.MenuNow());
        app.Pick("Show in File Explorer");
        Assert.Equal($"show {first}\n", AppSession.WaitForFile(handover, TimeSpan.FromSeconds(10)));

        app.Press(VirtualKeyShort.F10, VirtualKeyShort.SHIFT); // of the row the last one chose
        app.WaitForMenu();
        app.Pick("Remove from List");
        AppSession.WaitFor("the first file to go", () => app.RecentRows() is [var left] && left.Contains("second.pdf") ? app : null);
        app.OpenRecentMenu("second.pdf");
        app.Pick("Open"); // it is open: its tab comes forward and this one goes
        app.WaitForTabs("first.pdf", "second.pdf");
        Assert.Equal("second.pdf", app.FrontTab());
        Assert.Equal(0, app.Quit());
    }

    [Fact]
    public void ClearingTheHistoryLeavesNoPathInTheFile()
    {
        string read = Sample("read.pdf", 3), open = Sample("open.pdf", 3);
        using var app = Open(read);
        app.Press(VirtualKeyShort.DOWN);
        app.WaitForText("PageReadout", text => text == "Page 2 of 3", "page 2");
        Hand(app, open, "read.pdf", "open.pdf");
        app.ClickTab("read.pdf");
        app.Press(VirtualKeyShort.KEY_W, VirtualKeyShort.CONTROL);
        app.WaitForTabs("open.pdf");
        app.Press(VirtualKeyShort.KEY_T, VirtualKeyShort.CONTROL);
        AppSession.WaitFor("both files", () => app.RecentRows().Length == 2 ? app : null);
        AppSession.WaitFor("both in the file", () => Has("read.pdf") && Has("open.pdf") ? app : null, TimeSpan.FromSeconds(10));

        // Enter is not enough.
        app.OpenMenu("FileMenu");
        app.Pick(Clear);
        app.Named(Question);
        app.Press(VirtualKeyShort.ENTER);
        AppSession.WaitFor("the question to go", () => app.Has(Question) ? null : app, TimeSpan.FromSeconds(10));
        Assert.Equal(2, app.RecentRows().Length);
        Assert.True(Has("read.pdf"));

        app.OpenMenu("FileMenu");
        app.Pick(Clear);
        app.Named(Question);
        app.Answer("Clear History");
        app.WaitForText("RecentsEmpty", text => text == "No recent documents", "the empty list");
        AppSession.WaitFor("the file without them", () => Has("read.pdf") || Has("open.pdf") || Has(Path.GetFileName(folder)) ? null : app, TimeSpan.FromSeconds(10));
        app.WaitForTabs("open.pdf", "Recents");
        Assert.True(File.Exists(read));

        // Also from the settings, which make way for the question.
        app.Press(VirtualKeyShort.OEM_COMMA, VirtualKeyShort.CONTROL);
        AppSession.WaitFor("the settings", () => app.Find("SettingsClearHistory"));
        app.Settle();
        app.Find("SettingsClearHistory")!.Patterns.Invoke.Pattern.Invoke(); // it can be out of sight, below
        app.Named(Question);
        app.Answer("Cancel");

        // What is still open is remembered as ever.
        app.ClickTab("open.pdf");
        app.Press(VirtualKeyShort.DOWN);
        app.WaitForText("PageReadout", text => text == "Page 2 of 3", "page 2");
        Assert.Equal(0, app.Quit());
        Assert.True(Has("open.pdf"));
        Assert.False(Has("read.pdf"));
        Assert.Equal(["settings.history.json", "settings.json"], Directory.GetFiles(Path.Combine(folder, "Kept")).Select(Path.GetFileName).Order());

        bool Has(string words) => Encoding.UTF8.GetString(Bytes()).Contains(words);

        byte[] Bytes()
        {
            byte[]? bytes = null;
            AppSession.WaitFor("the history's file", () =>
            {
                try { bytes = File.ReadAllBytes(HistoryPath); }
                catch (IOException) { return null; } // being written
                return app;
            }, TimeSpan.FromSeconds(10));
            return bytes!;
        }
    }
}
