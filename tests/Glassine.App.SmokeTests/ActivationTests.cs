using FlaUI.Core.WindowsAPI;
using Glassine.App.Automation;

namespace Glassine.App.SmokeTests;

public class ActivationTests
{
    private static readonly string exe = Environment.GetEnvironmentVariable("GLASSINE_APP")
        ?? throw new InvalidOperationException("Set GLASSINE_APP to the path of Glassine.exe.");

    [Fact]
    public void GlassineLinksOpenDocumentsOnFirstAndLaterLaunches()
    {
        string folder = Directory.CreateTempSubdirectory("glassine-smoke-").FullName;
        string first = Path.Combine(folder, "Café #1.pdf"), second = Path.Combine(folder, "Second memo.pdf");
        SamplePdf.Write(first, 3);
        SamplePdf.Write(second, 7);
        var settings = new Dictionary<string, string> { ["SETTINGS"] = Path.Combine(folder, "settings.json"), ["HANDOVER"] = Path.Combine(folder, "handover.txt") };
        using var app = new AppSession(exe, Address(first), settings);
        app.WaitForText("PageReadout", text => text == "Page 1 of 3", "the first document");
        Launch(Address(second));
        app.WaitForText("PageReadout", text => text == "Page 1 of 7", "the second document");
        Launch("glassine:///C:/Papers/program.exe");
        Launch(Address(first));
        app.WaitForText("PageReadout", text => text == "Page 1 of 3", "the original tab");
        app.WaitForTabs("Café #1.pdf", "Second memo.pdf");
        Launch(Address(Path.Combine(folder, "missing.pdf")));
        app.Named("The file is not there.");
        app.Answer("OK");
        app.WaitForTabs("Café #1.pdf", "Second memo.pdf");
        Assert.False(File.Exists(settings["HANDOVER"]));
        Assert.Equal(0, app.Quit());

        static string Address(string path) => "glassine://open?path=" + Uri.EscapeDataString(path);

        void Launch(string address)
        {
            using var other = AppSession.Start(exe, address, settings);
            Assert.True(other.WaitForExit(20_000), "The second launch did not end.");
            Assert.Equal(0, other.ExitCode);
        }
    }

    [Fact]
    public void DefaultAppsOpensOnlyAtTheReadersRequest()
    {
        string handover = Path.Combine(Directory.CreateTempSubdirectory("glassine-smoke-").FullName, "handover.txt");
        using var app = new AppSession(exe, null, new Dictionary<string, string> { ["HANDOVER"] = handover });
        app.WaitForTabs("Recents");
        app.Press(VirtualKeyShort.OEM_COMMA, VirtualKeyShort.CONTROL);
        var defaults = AppSession.WaitFor("the default apps button", () => app.Find("SettingsDefaultApps"));
        Assert.False(File.Exists(handover));
        defaults.Patterns.Invoke.Pattern.Invoke();
        Assert.Equal("open ms-settings:defaultapps\n", AppSession.WaitForFile(handover));
        app.Answer("Close");
        Assert.Equal(0, app.Quit());
    }
}
