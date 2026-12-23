using System.Diagnostics;
using FlaUI.Core.Definitions;
using FlaUI.Core.WindowsAPI;
using Glassine.App.Automation;

namespace Glassine.App.SmokeTests;

/// <summary>Temporary: how long the list of highlights is empty after it is shown.</summary>
public class ListExperiment
{
    [Fact]
    public void Measure()
    {
        string folder = Directory.CreateTempSubdirectory("glassine-list-").FullName, document = Path.Combine(folder, "wharf.pdf"), kept = Path.Combine(folder, "settings.json");
        SamplePdf.Write(document, 3);
        File.WriteAllText(kept, """{ "annotationAuthor": "" }""");
        using var app = new AppSession(Environment.GetEnvironmentVariable("GLASSINE_APP")!, document, new Dictionary<string, string> { ["SETTINGS"] = kept });
        app.WaitForText("PageReadout", text => text.StartsWith("Page 1 of "), "page 1");
        app.Settle();
        foreach (int line in (int[])[4, 20])
        {
            var (x, y) = SamplePdf.LineStart(line);
            app.ClickPage(x + 8, y, times: 2);
            app.Press(VirtualKeyShort.KEY_H, VirtualKeyShort.CONTROL, VirtualKeyShort.SHIFT);
        }
        app.ShowHighlights();
        var states = new Dictionary<string, int>();
        var report = new List<string>();
        int bad = 0, forever = 0;
        const int turns = 100;
        for (int turn = 0; turn < turns; turn++)
        {
            app.ClickOn("Contents");
            AppSession.WaitFor("the list to go", () => app.Find("HighlightsStatus") is null ? app : null);
            app.ClickOn("Search Results");
            AppSession.WaitFor("the find field", () => app.Find("FindField"));
            app.ClickOn("Highlights");
            var clock = Stopwatch.StartNew();
            var seen = new List<string>();
            string last = "";
            while (clock.ElapsedMilliseconds < 700)
            {
                // The status first, as the test does.
                string status = app.Text("HighlightsStatus");
                var list = app.Find("Highlights");
                string state = $"'{status}' {(list is null ? "no list" : $"{list.FindAllDescendants(by => by.ByControlType(ControlType.ListItem)).Length} rows")}";
                if (state != last) seen.Add($"{state} at {clock.ElapsedMilliseconds}");
                last = state;
            }
            string path = string.Join(" > ", seen);
            if (seen.Any(one => one.StartsWith("'2 highlights'") && !one.Contains(" 2 rows")))
            {
                bad++;
                report.Add($"{turn}: {path}");
            }
            if (last != "'2 highlights' 2 rows") forever++;
            string shape = string.Join(" > ", seen.Select(one => one[..one.LastIndexOf(" at ")]));
            states[shape] = states.GetValueOrDefault(shape) + 1;
        }
        Assert.Fail($"EXPERIMENT status without its rows {bad} of {turns}, wrong at the end {forever} of {turns}\n"
            + string.Join('\n', states.Select(pair => $"{pair.Value}: {pair.Key}")) + "\n" + string.Join('\n', report));
    }
}
