using System.Diagnostics;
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
        var report = new List<string>();
        int empty = 0, forever = 0;
        for (int turn = 0; turn < 60; turn++)
        {
            app.ClickOn("Contents");
            AppSession.WaitFor("the list to go", () => app.Find("HighlightsStatus") is null ? app : null);
            app.ClickOn("Highlights");
            app.WaitForText("HighlightsStatus", text => text == "2 highlights", "the count");
            var clock = Stopwatch.StartNew();
            var seen = new List<string>();
            int last = -1;
            while (clock.ElapsedMilliseconds < 1500)
            {
                int rows = app.HighlightRows().Length;
                if (rows != last) seen.Add($"{rows} at {clock.ElapsedMilliseconds} ms");
                last = rows;
            }
            if (seen.Count > 1 || last != 2) report.Add($"{turn}: {string.Join(", ", seen)}");
            if (seen[0].StartsWith("0 ")) empty++;
            if (last != 2) forever++;
        }
        Assert.Fail($"EXPERIMENT empty at first {empty} of 60, wrong after 1.5 s {forever} of 60\n{string.Join('\n', report)}");
    }
}
