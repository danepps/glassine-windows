using System.Text.RegularExpressions;
using Glassine.App.Automation;

namespace Glassine.App.SmokeTests;

/// <summary>About, and the log it leads to.</summary>
public class AboutTests
{
    private const string Shown = @"%LOCALAPPDATA%\Glassine\errors.log", NoLog = "There is no log yet: no error has been recorded.";

    private static readonly string exe = Environment.GetEnvironmentVariable("GLASSINE_APP")
        ?? throw new InvalidOperationException("Set GLASSINE_APP to the path of Glassine.exe.");

    private readonly string folder = Directory.CreateTempSubdirectory("glassine-smoke-").FullName;

    /// <summary>Without the harness's log, so that the app keeps the reader's.</summary>
    private AppSession Open(string? handover = null)
    {
        var app = new AppSession(exe, null, new Dictionary<string, string> { ["ERRORS"] = "", ["HANDOVER"] = handover ?? "" });
        app.WaitForText("RecentsEmpty", text => text.Length > 0, "the empty list");
        app.ShowAbout();
        return app;
    }

    [Fact]
    public void AboutSaysWhichBuildItIsAndCopiesIt()
    {
        using var app = Open();
        string text = app.Text("AboutBuild");
        Assert.Matches(@"^Glassine \d+\.\d+\.\d+\n(Commit [0-9a-f]{7}|Local build)\nBuilt \d{4}-\d\d-\d\d$", text);
        // What the workflow gave the build, when it is the workflow that runs this.
        if (Environment.GetEnvironmentVariable("GlassineCommit") is { Length: > 0 } commit) Assert.Contains($"\nCommit {commit[..7]}\n", text);
        Assert.Equal(Shown, app.Text("AboutLog"));
        Assert.Equal(text, AppSession.Copied(() => app.ClickOn("Copy Details")).ReplaceLineEndings("\n"));
        app.Named("Copied");
        app.Answer("Close");
        Assert.Equal(0, app.Quit());
    }

    [Fact]
    public void AnErrorThatEndsTheAppIsInTheLogThatAboutShows()
    {
        // The reader's own log, put back as it was afterwards.
        string log = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Glassine", "errors.log"), handover = Path.Combine(folder, "handover.txt");
        string? before = File.Exists(log) ? File.ReadAllText(log) : null;
        if (before is not null) File.Delete(log); // without the log its folder may not be there either
        try
        {
            using (var app = Open())
            {
                Assert.True(app.Has(NoLog), "About does not say that there is no log.");
                app.Answer("Close");
                app.Quit();
            }
            Assert.False(File.Exists(log), "There is a log although nothing went wrong.");

            // It cannot write its timings into a folder that is not there, and nothing catches that.
            using (var failing = AppSession.Start(exe, null, new Dictionary<string, string> { ["ERRORS"] = "", ["TIMELINE"] = Path.Combine(folder, "missing", "timeline.json") }))
            {
                Assert.True(failing.WaitForExit(30_000), "The error did not end the app.");
                Assert.NotEqual(0, failing.ExitCode);
            }
            string written = File.ReadAllText(log);
            Assert.Contains("UNHANDLED", written);
            Assert.Contains(nameof(DirectoryNotFoundException), written);
            Assert.True(Regex.IsMatch(written, @"^\d{4}-\d\d-\d\d .+, Glassine \d+\.\d+\.\d+, "), "The log does not say which build it is from.");

            using (var app = Open(handover))
            {
                Assert.False(app.Has(NoLog), "About says that there is no log.");
                app.ClickOn("Show in File Explorer");
                Assert.Equal($"show {log}\n", AppSession.WaitForFile(handover));
                app.Answer("Close");
                Assert.Equal(0, app.Quit());
            }
        }
        finally
        {
            if (before is not null) File.WriteAllText(log, before);
            else if (File.Exists(log)) File.Delete(log);
        }
    }
}
