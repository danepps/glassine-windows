using System.Globalization;
using System.Text;
using FlaUI.Core.WindowsAPI;
using Glassine.App.Automation;
using Screen = Glassine.App.Automation.Screen;

// measure <exe> <label> <folder>   times launches
// scroll  <exe> <label> <folder>   the scripted scroll, three times
// shots   <exe> <folder>           photographs of the app at work
// memo    <exe> <folder>           the Markdown ones alone
// backdrops <exe> <folder>         photographs of it over a patterned background
CultureInfo.DefaultThreadCurrentCulture = CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
System.Windows.Forms.Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
string command = args[0], exe = Path.GetFullPath(args[1]), folder = Path.GetFullPath(args[^1]);
Directory.CreateDirectory(folder);
string sample = Path.Combine(Path.GetTempPath(), "sample-200.pdf"), memo = Path.Combine(AppContext.BaseDirectory, "Fixtures", "harbour.md");
SamplePdf.Write(sample, 200);

switch (command)
{
    case "measure": Measure(args[2]); break;
    case "scroll": Scroll(args[2]); break;
    case "shots": Shots(); break;
    case "memo": Memo(); break;
    case "menus": Menus(); break;
    case "backdrops": Backdrops(); break;
    default: throw new ArgumentException(command);
}
return 0;

void Measure(string label)
{
    using var cloth = new Backcloth(pattern: false);
    var table = new StringBuilder();
    foreach (var (name, document, settings) in ((string, string?, Dictionary<string, string>)[])
        [("bare window", null, new() { ["BARE_WINDOW"] = "1" }), ("empty app", null, []), ("page 1 of 200", sample, [])])
    {
        var first = Launches.Time(exe, document, settings);
        var cold = Enumerable.Range(0, 4).Select(_ => Launches.DropFileCache() ? Launches.Time(exe, document, settings) : null).OfType<Launches.Launch>().ToList();
        Launches.Time(exe, document, settings); // fills the cache again; not counted
        var warm = Enumerable.Range(0, 10).Select(_ => Launches.Time(exe, document, settings)).ToList();
        table.AppendLine($"| {label} | {name} | first | {Row([first])}");
        if (cold.Count > 0) table.AppendLine($"| {label} | {name} | cold, median of {cold.Count} | {Row(cold)}");
        table.AppendLine($"| {label} | {name} | warm, median of {warm.Count} | {Row(warm)}");
    }
    string head = "| build | window | launch | seen: window | seen: page | main | app | window | activated | opened | first frame | page shown |\n|---|---|---|--:|--:|--:|--:|--:|--:|--:|--:|--:|\n";
    File.WriteAllText(Path.Combine(folder, $"launch-{label}.md"), head + table);
    Console.WriteLine(head + table);

    static string Row(List<Launches.Launch> launches)
    {
        string Mark(string name) => Median(launches.Select(launch => launch.Marks.TryGetValue(name, out double time) ? time : (double?)null));
        return string.Join(" | ", (string[])[Median(launches.Select(l => (double?)l.WindowSeen)), Median(launches.Select(l => l.PageSeen)),
            .. ((string[])["main", "app", "window", "activated", "opened", "first frame", "page shown"]).Select(Mark)]) + " |";
    }

    static string Median(IEnumerable<double?> times)
    {
        double[] sorted = [.. times.OfType<double>().Order()];
        return sorted.Length == 0 ? "" : ((sorted[(sorted.Length - 1) / 2] + sorted[sorted.Length / 2]) / 2).ToString("0");
    }
}

void Scroll(string label)
{
    for (int time = 0; time < 3; time++)
    {
        string result = Path.Combine(folder, $"scroll-{label}.json");
        string partial = Path.Combine(Path.GetTempPath(), $"scroll-{Guid.NewGuid():N}.json");
        using var app = new AppSession(exe, sample, new Dictionary<string, string> { ["SCROLL"] = partial });
        AppSession.WaitFor("the scroll", () => File.Exists(partial) && new FileInfo(partial).Length > 0 ? partial : null);
        Thread.Sleep(300);
        string text = File.ReadAllText(partial);
        File.AppendAllText(result, text + "\n");
        Console.WriteLine($"{label} {text}");
        app.Quit();
    }
}

void Save(AppSession app, string name)
{
    app.Settle();
    using var picture = app.Capture();
    picture.Save(Path.Combine(folder, name + ".png"));
    Console.WriteLine($"{name}: '{app.Text("PageReadout")}' '{app.Text("ZoomReadout")}'");
}

void Try(string what, Action work)
{
    try { work(); }
    catch (Exception e) { Console.WriteLine($"FAILED {what}: {e}"); }
}

void Shots()
{
    Try("empty", () => { using var app = new AppSession(exe); Save(app, "01-empty"); app.Quit(); });
    Try("pdf", () =>
    {
        using var app = new AppSession(exe, sample);
        app.WaitForText("PageReadout", text => text == "Page 1 of 200", "page 1");
        Save(app, "02-page");
        app.Wheel(4, control: true);
        Save(app, "03-wheel-zoomed");
        app.Press(VirtualKeyShort.KEY_0, VirtualKeyShort.CONTROL);
        app.Press(VirtualKeyShort.OEM_PLUS, VirtualKeyShort.CONTROL);
        app.Press(VirtualKeyShort.OEM_PLUS, VirtualKeyShort.CONTROL);
        Save(app, "04-keys-zoomed");
        app.Press(VirtualKeyShort.KEY_0, VirtualKeyShort.CONTROL);
        for (int page = 0; page < 5; page++) app.Press(VirtualKeyShort.DOWN);
        Save(app, "05-page-6");
        app.Press(VirtualKeyShort.END);
        Save(app, "06-last-page");
        app.Press(VirtualKeyShort.HOME);
        app.Settle();
        foreach (string paper in (string[])["Black Paper", "Charcoal Paper", "Gray Paper", "Original Colors"])
            Try(paper, () =>
            {
                app.Choose("ViewMenu", paper);
                Save(app, "07-" + paper.ToLowerInvariant().Replace(' ', '-'));
                ReportSwatches(app, paper);
            });
        Console.WriteLine($"exit code {app.Quit()}");
    });
    Memo();
}

void Menus()
{
    string[] papers = ["Black Paper", "Charcoal Paper", "Gray Paper", "Original Colors"];
    foreach (var (how, items) in ((string, string[])[])[("", ["Zoom In", "Zoom In", "Zoom Out"]), ("", ["Sidebar", "Sidebar", "Sidebar"]),
        ("", ["Original Colors", "Original Colors", "Original Colors"]), ("", papers), ("notheme", papers), ("deferred", papers), ("late", papers)])
    {
        using var app = new AppSession(exe, sample, new Dictionary<string, string> { ["MENU"] = how });
        app.WaitForText("PageReadout", text => text == "Page 1 of 200", "page 1");
        foreach (string item in items)
        {
            string result = "answered";
            try { app.Choose("ViewMenu", item); }
            catch (Exception e) { result = e.Message.Split('\n')[0]; app.Press(VirtualKeyShort.ESCAPE); app.Press(VirtualKeyShort.ESCAPE); Thread.Sleep(500); }
            Console.WriteLine($"MENU [{how}] {item}: {result}");
        }
    }
}

void Memo()
{
    Try("markdown", () =>
    {
        using var app = new AppSession(exe, memo);
        app.WaitForText("PageReadout", text => text.StartsWith("Page 1 of"), "the memo");
        AppSession.WaitFor("the outline", () => app.OutlineItems().Length > 0 ? app : null);
        Save(app, "08-markdown");
        Console.WriteLine("outline: " + string.Join(" / ", app.OutlineItems().Select(item => item.Properties.Name.ValueOrDefault)));
        Console.WriteLine($"browsers: {app.NewBrowsers().Count}");
        var target = app.OutlineItems().First(item => item.FindFirstDescendant(by => by.ByName("Recommendations")) is not null || item.Properties.Name.ValueOrDefault == "Recommendations");
        target.Patterns.Invoke.Pattern.Invoke();
        Save(app, "09-markdown-jumped");
        int code = app.Quit();
        Console.WriteLine($"exit code {code}, browsers left: {app.NewBrowsers().Count}");
    });
}

// The colours on screen, for comparing with the Mac's.
void ReportSwatches(AppSession app, string paper)
{
    using var picture = app.Capture();
    var pages = app.Find("Pages")!.BoundingRectangle;
    var frame = Screen.FrameOf(app.Window.Properties.NativeWindowHandle.Value);
    double density = double.Parse(app.Text("ZoomReadout").TrimEnd('%', ' ')) / 100 * 96 / 72;
    double left = pages.X - frame.X + (pages.Width - 612 * density) / 2, top = pages.Y - frame.Y + 12;
    var colours = Enumerable.Range(0, SamplePdf.Swatches.Length).Select(index =>
    {
        var (x, down) = SamplePdf.SwatchCentre(index);
        var pixel = picture.GetPixel((int)(left + x * density), (int)(top + down * density));
        return $"{SamplePdf.Swatches[index]:X6}->{pixel.R:X2}{pixel.G:X2}{pixel.B:X2}";
    });
    var blank = picture.GetPixel((int)(left + 20 * density), (int)(top + 400 * density));
    Console.WriteLine($"swatches {paper}: paper FFFFFF->{blank.R:X2}{blank.G:X2}{blank.B:X2} {string.Join(' ', colours)}");
}

void Backdrops()
{
    using var cloth = new Backcloth(pattern: true);
    foreach (string backdrop in (string[])["mica", "mica-alt", "acrylic", "clear", "blurred"])
        foreach (string opacity in (string[])["1", "0.7"])
            Try(backdrop, () =>
            {
                using var app = new AppSession(exe, sample, new Dictionary<string, string> { ["BACKDROP"] = backdrop, ["DOCUMENT_OPACITY"] = opacity });
                app.WaitForText("PageReadout", text => text.Length > 0, "page 1");
                Save(app, $"10-{backdrop}-{opacity}");
                Console.WriteLine(AppSession.Errors());
                app.Quit();
            });
}
