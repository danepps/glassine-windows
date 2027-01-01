using FlaUI.Core.WindowsAPI;
using Glassine.App.Automation;
using Screen = Glassine.App.Automation.Screen;

namespace Glassine.App.SmokeTests;

/// <summary>Links, the contents, back and forward, and going to a page. What would go to Windows goes to a file instead.</summary>
public class LinkTests
{
    private const string Refused = "This link was not opened.", Question = "Open this link?";

    private static readonly string exe = Environment.GetEnvironmentVariable("GLASSINE_APP")
        ?? throw new InvalidOperationException("Set GLASSINE_APP to the path of Glassine.exe.");

    private readonly string folder = Directory.CreateTempSubdirectory("glassine-smoke-").FullName;
    private readonly string guide, handover;

    public LinkTests()
    {
        guide = Path.Combine(folder, "guide.pdf");
        handover = Path.Combine(folder, "handover.txt");
        SamplePdf.WriteGuide(guide);
    }

    private AppSession Open(string? document = null)
    {
        var app = new AppSession(exe, document ?? guide, new Dictionary<string, string> { ["HANDOVER"] = handover });
        app.WaitForText("PageReadout", text => text.StartsWith("Page 1 of "), "page 1");
        AppSession.WaitFor("the contents", () => app.OutlineItems().Length > 0 ? app : null);
        app.Settle();
        return app;
    }

    private static void Expect(AppSession app, string readout) => app.WaitForText("PageReadout", found => found == readout, $"'{readout}'");

    private static void ClickLine(AppSession app, int line) => app.ClickPage(80, SamplePdf.LineStart(line).Y);

    private string[] HandedOver() => File.Exists(handover) ? File.ReadAllLines(handover) : [];

    private void WaitForHandover(params string[] expected)
    {
        try { AppSession.WaitFor("the handover", () => HandedOver().Length >= expected.Length ? this : null, TimeSpan.FromSeconds(10)); }
        catch (TimeoutException) { } // the comparison says more
        Assert.Equal(expected, HandedOver());
    }

    /// <summary>The blue band at the head of the page is at the very top of the window, with neither margin nor gap above it.</summary>
    private static void AssertAtBand(AppSession app)
    {
        Assert.True(Screen.Near(app.ColorAtTop(3), 0x0066CC, 4), $"The place is not at the top of the window: {app.ColorAtTop(3)}.");
    }

    [Fact]
    public void FollowsAnInternalLinkAndComesBack()
    {
        using var app = Open();
        app.PointAtPage(80, SamplePdf.LineStart(SamplePdf.InnerLine).Y);
        Assert.True(Screen.PointerIsHand(), "The pointer over a link is not a hand.");
        app.PointAtPage(80, SamplePdf.LineStart(SamplePdf.InnerLine + 1).Y);
        Assert.True(Screen.PointerIsBeam(), "The pointer over text is not a beam.");

        ClickLine(app, SamplePdf.InnerLine);
        Expect(app, "Page 3 of 9");
        AssertAtBand(app);
        app.Press(VirtualKeyShort.LEFT, VirtualKeyShort.ALT);
        Expect(app, "Page 1 of 9");
        app.Press(VirtualKeyShort.RIGHT, VirtualKeyShort.ALT);
        Expect(app, "Page 3 of 9");
        AssertAtBand(app);
        app.PressSideButton(forward: false);
        Expect(app, "Page 1 of 9");
        app.PressSideButton(forward: true);
        Expect(app, "Page 3 of 9");
        app.Choose("GoMenu", "Back");
        Expect(app, "Page 1 of 9");
        app.Choose("GoMenu", "Last Page");
        Expect(app, "Page 9 of 9");
        app.Choose("GoMenu", "Back");
        Expect(app, "Page 1 of 9");
        Assert.Equal("", app.Copy()); // nothing was selected on the way
        Assert.Equal(0, app.Quit());
    }

    [Fact]
    public void AWebLinkGoesToWindowsAndADragFromItDoesNot()
    {
        using var app = Open();
        var (x, y) = SamplePdf.LineStart(SamplePdf.WebLine);
        app.DragPage((x + 8, y), (x + 300, y + 60));
        Assert.Equal("", app.Copy());
        Assert.Empty(HandedOver());
        app.ClickPage(x + 8, y, times: 2); // once
        WaitForHandover("open https://example.com/tides?table=2");
        Assert.Equal("", app.Copy());

        // One that is only printed is followed too, and is text to drag over and to click twice.
        var (left, line) = SamplePdf.LineStart(SamplePdf.PrintedLine);
        app.PointAtPage(left + 8, line);
        Assert.True(Screen.PointerIsHand(), "The pointer over a printed address is not a hand.");
        app.DragPage((left + 1, line), (left + 170, line));
        Assert.StartsWith("https://example.com/printed is", app.Copy());
        ClickLine(app, SamplePdf.PrintedLine);
        WaitForHandover("open https://example.com/tides?table=2", "open https://example.com/printed");

        app.OpenPageMenu(x + 8, y);
        Assert.Equal("https://example.com/tides?table=2", AppSession.Copied(() => app.Pick("Copy Link")));
        app.OpenPageMenu(x + 8, y);
        app.Pick("Open Link");
        WaitForHandover("open https://example.com/tides?table=2", "open https://example.com/printed", "open https://example.com/tides?table=2");
        app.Quit();
    }

    [Fact]
    public void AnotherAppsLinkAsksFirst()
    {
        using var app = Open();
        ClickLine(app, SamplePdf.AppLine);
        app.Named(Question);
        Assert.Equal("example-app:open?item=4", app.Text("LinkAddress"));
        app.Answer("Cancel");
        ClickLine(app, SamplePdf.AppLine);
        app.Named(Question);
        app.Press(VirtualKeyShort.ENTER); // is Cancel
        AppSession.WaitFor("the question to go", () => app.Has(Question) ? null : app);
        Assert.Empty(HandedOver());
        ClickLine(app, SamplePdf.AppLine);
        app.Answer("Open");
        WaitForHandover("open example-app:open?item=4");
        app.Quit();
    }

    [Fact]
    public void WhatIsRefusedSaysSo()
    {
        using var app = Open();
        foreach (var (line, address) in ((int, string)[])[(SamplePdf.ServerLine, "file://server.invalid/share/memo.md"), (SamplePdf.SettingsLine, "ms-settings:privacy"), (SamplePdf.ShortcutLine, "memo.lnk")])
        {
            ClickLine(app, line);
            app.Named(Refused);
            Assert.Equal(address, app.Text("LinkAddress"));
            if (line == SamplePdf.ServerLine) app.Press(VirtualKeyShort.ENTER);
            else app.Answer("OK");
            AppSession.WaitFor("the refusal to go", () => app.Has(Refused) ? null : app);
        }
        Assert.Empty(HandedOver());
        Expect(app, "Page 1 of 9");
        app.Quit();
    }

    [Fact]
    public void AProgramIsShownAndNotRun()
    {
        string program = Path.Combine(folder, "setup.exe");
        using var app = Open();
        ClickLine(app, SamplePdf.ProgramLine);
        app.Named("\u201Csetup.exe\u201D could not be shown."); // it is not there yet
        app.Answer("OK");
        File.WriteAllText(program, "Not a program.");
        ClickLine(app, SamplePdf.ProgramLine);
        WaitForHandover($"show {program}");
        app.Quit();
    }

    [Fact]
    public void OpensLinkedMarkdownInANewTab()
    {
        string filler = string.Concat(Enumerable.Range(1, 60).Select(at => $"Paragraph {at} of the invented memo, long enough to be a line.\n\n"));
        File.WriteAllText(Path.Combine(folder, "second.md"), $"[To the end](#later)\n\n{filler}## Later\n\n[A third memo](third%20memo.markdown#last)\n\n{filler}");
        File.WriteAllText(Path.Combine(folder, "third memo.markdown"), $"# Third\n\n{filler}## Last\n\nEnd.\n");
        using var app = Open();
        ClickLine(app, SamplePdf.MissingLine);
        app.Named("\u201Cmissing.md\u201D could not be opened.");
        app.Answer("OK");
        Expect(app, "Page 1 of 9"); // and what was open still is
        app.WaitForTabs("guide.pdf");

        ClickLine(app, SamplePdf.MemoLine);
        AppSession.WaitFor("the second memo", () => app.Window.Title.StartsWith("second.md") ? app : null);
        app.WaitForText("PageReadout", text => text.StartsWith("Page 1 of "), "its first page, whatever heading the link names, as on the Mac");
        AppSession.WaitFor("its contents", () => app.OutlineTitles() is ["Later"] ? app : null);
        app.ClickTopLink();
        app.WaitForMark("Later");
        app.WaitForText("PageReadout", text => !text.StartsWith("Page 1 of "), "the page of the heading");
        app.Press(VirtualKeyShort.LEFT, VirtualKeyShort.ALT);
        app.WaitForText("PageReadout", text => text.StartsWith("Page 1 of "), "the first page again");
        app.Press(VirtualKeyShort.RIGHT, VirtualKeyShort.ALT);
        app.WaitForMark("Later");

        app.ClickTopLink();
        AppSession.WaitFor("the third memo", () => app.Window.Title.StartsWith("third memo.markdown") ? app : null);
        app.WaitForText("PageReadout", text => text.StartsWith("Page 1 of "), "its first page");
        app.WaitForTabs("guide.pdf", "second.md", "third memo.markdown");

        // Each is as it was left, and the same link again goes to the tab there is.
        app.ClickTab("second.md");
        app.WaitForMark("Later");
        app.ClickTab("guide.pdf");
        Expect(app, "Page 1 of 9");
        app.Settle();
        ClickLine(app, SamplePdf.MemoLine);
        app.WaitForMark("Later");
        app.WaitForTabs("guide.pdf", "second.md", "third memo.markdown");
        app.Quit();
    }

    [Fact]
    public void ThePdfsOutlineIsATree()
    {
        using var app = Open();
        string[] all = ["Arrivals", "Morning", "First bell", "Evening", "Boats", "Ferries", "Closing"];
        Assert.Equal(all, app.OutlineTitles());
        app.ClickOutline("Morning");
        Expect(app, "Page 2 of 9");
        AssertAtBand(app);
        app.WaitForMark("Morning");
        app.ClickOutline("First bell");
        app.WaitForMark("First bell");
        app.Press(VirtualKeyShort.LEFT, VirtualKeyShort.ALT);
        app.WaitForMark("Morning");

        app.Settle();
        app.ClickOn("Collapse Morning");
        app.WaitForTitles("Arrivals", "Morning", "Evening", "Boats", "Ferries", "Closing");
        app.Settle();
        app.ClickOn("Collapse Arrivals");
        app.WaitForTitles("Arrivals", "Boats", "Ferries", "Closing");
        app.WaitForMark("Arrivals"); // what is in sight of where the reader is
        Expect(app, "Page 2 of 9"); // which has not moved
        app.Settle();
        app.ClickOn("Expand Arrivals");
        app.WaitForTitles("Arrivals", "Morning", "Evening", "Boats", "Ferries", "Closing");

        // The mark follows the page, and the arrows open, close and move.
        app.ClickPage(300, 400);
        app.Press(VirtualKeyShort.HOME);
        app.WaitForMark(""); // the top of the page is above where Arrivals begins
        for (int page = 1; page < 5; page++) app.Press(VirtualKeyShort.DOWN);
        Expect(app, "Page 5 of 9");
        app.Wheel(-2);
        app.WaitForMark("Boats");
        app.ClickOutline("Ferries");
        Expect(app, "Page 6 of 9");
        app.Press(VirtualKeyShort.LEFT);
        app.WaitForMark("Boats");
        Expect(app, "Page 5 of 9");
        app.Press(VirtualKeyShort.LEFT);
        app.WaitForTitles("Arrivals", "Morning", "Evening", "Boats", "Closing");
        app.Press(VirtualKeyShort.RIGHT);
        app.WaitForTitles("Arrivals", "Morning", "Evening", "Boats", "Ferries", "Closing");
        app.Quit();
    }

    [Fact]
    public void APdfWithNoOutlineSaysSo()
    {
        string plain = Path.Combine(folder, "plain.pdf");
        SamplePdf.Write(plain, 3);
        using var app = new AppSession(exe, plain);
        Expect(app, "Page 1 of 3");
        app.Settle();
        app.Press(VirtualKeyShort.F4);
        app.WaitForText("NoHeadings", text => text == "No headings", "the empty contents");
        app.ClickOn("Search Document");
        app.Type("lantern");
        app.WaitForText("FindCount", text => text.StartsWith("Match 1 of "), "the search");
        app.Quit();
    }

    [Fact]
    public void GoesToAPage()
    {
        using var app = Open();
        app.Press(VirtualKeyShort.KEY_G, VirtualKeyShort.CONTROL);
        AppSession.WaitFor("the field", () => app.Value("PageField") == "1" ? app : null);
        app.Type("5\n");
        Expect(app, "Page 5 of 9");
        app.Press(VirtualKeyShort.DOWN); // the page has the keys again
        Expect(app, "Page 6 of 9");
        app.Choose("GoMenu", "Go to Page\u2026");
        app.Type("99\n");
        app.WaitForText("PageHint", text => text.Contains('9'), "the available page range");
        Assert.Equal("99", app.Value("PageField"));
        app.Type("9\n");
        Expect(app, "Page 9 of 9");
        app.Press(VirtualKeyShort.KEY_G, VirtualKeyShort.CONTROL);
        app.Type("2");
        app.Press(VirtualKeyShort.ESCAPE);
        Expect(app, "Page 9 of 9");
        app.Press(VirtualKeyShort.LEFT, VirtualKeyShort.ALT);
        Expect(app, "Page 6 of 9");
        app.Quit();
    }
}
