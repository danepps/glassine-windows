using FlaUI.Core.WindowsAPI;
using Glassine.App.Automation;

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
