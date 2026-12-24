using System.Globalization;
using System.Text;
using FlaUI.Core.WindowsAPI;
using Glassine.App.Automation;
using Glassine.Pdf;
using Screen = Glassine.App.Automation.Screen;

// measure <exe> <label> <folder>   times launches
// limits  <exe> <folder>           checks what measure does with launches that take too long
// scroll  <exe> <label> <folder>   the scripted scroll, three times
// shots   <exe> <folder>           photographs of the app at work
// highlights <exe> <folder>        those of highlights alone
// links   <exe> <folder>           those of links, the contents and going to a page
// memo    <exe> <folder>           the Markdown ones alone
// colours <exe> <folder>           those of every highlight colour on dark paper
// tabs    <exe> <folder>           those of tabs, recent documents, settings and the password
// about   <exe> <folder>           that of About
// trial   <exe> <folder>           sees that the app opens a PDF and Markdown, and fails if it does not
// handovers <exe> <times> <folder>  launches while another window closes or does not answer, and what became of each
// standard <program> <arguments>  runs a program without administrator rights
// backdrops <exe> <folder>         photographs of it over a patterned background
CultureInfo.DefaultThreadCurrentCulture = CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
System.Windows.Forms.Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
if (args[0] == "standard") return StandardUser.Run(args[1], args[2..]);
string command = args[0], exe = Path.GetFullPath(args[1]), folder = Path.GetFullPath(args[^1]);
Directory.CreateDirectory(folder);
string sample = Path.Combine(Path.GetTempPath(), "sample-200.pdf"), memo = Path.Combine(AppContext.BaseDirectory, "Fixtures", "harbour.md");
SamplePdf.Write(sample, 200);

switch (command)
{
    case "measure": Measure(args[2]); break;
    case "limits": return Limits() ? 0 : 1;
    case "scroll": Scroll(args[2]); break;
    case "shots": Shots(); break;
    case "highlights": Highlights(); break;
    case "links": Links(); break;
    case "memo": Memo(); break;
    case "tabs": Tabs(); break;
    case "colours": Colours(); break;
    case "about": About(); break;
    case "printprobe": PrintProbe(); break;
    case "notepad": NotepadProbe(); break;
    case "trial": Trial(); break;
    case "backdrops": Backdrops(); break;
    case "handovers": return HandOver(int.Parse(args[2])) ? 0 : 1;
    default: throw new ArgumentException(command);
}
return 0;

void Measure(string label)
{
    using var cloth = new Backcloth(pattern: false);
    var table = new StringBuilder();
    foreach (var (name, document, settings) in ((string, string?, Dictionary<string, string>)[])
        [("bare window", null, new() { ["BARE_WINDOW"] = "1" }), ("empty app", null, []), ("page 1 of 200", sample, [])])
        table.Append(Rows(label, name, document, settings, () => Launches.Limit, Launches.Limit,
            late => Console.WriteLine($"::warning title=A launch left out of the timings::{late.Replace("%", "%25")}")));
    File.WriteAllText(Path.Combine(folder, $"launch-{label}.md"), Head() + table);
    Console.WriteLine(Head() + table);
}

string Head() => "| build | window | launch | seen: window | seen: page | main | app | window | activated | opened | first frame | page shown |\n|---|---|---|--:|--:|--:|--:|--:|--:|--:|--:|--:|\n";

// The first launch and the cold ones wait for the disk, which on a shared
// machine can stand still for longer than the limit. Such a launch gets a row
// that says what it was doing, and no time. A warm one has no such excuse.
string Rows(string label, string name, string? document, Dictionary<string, string> settings, Func<TimeSpan> diskLimit, TimeSpan warmLimit, Action<string> warn)
{
    var rows = new StringBuilder();
    List<string> late = [];
    Launches.Launch? FromDisk(string kind)
    {
        var limit = diskLimit();
        try { return Launches.Time(exe, document, settings, limit); }
        catch (Launches.LateException e)
        {
            string what = $"{kind}, over {limit.TotalSeconds} s";
            late.Add($"| {label} | {name} | {what}: {e.State.Replace('|', '/')} | {Row([])}");
            warn($"{label}, {name}, {what}: {e.State}. {e.Errors.ReplaceLineEndings(" ")}");
            return null;
        }
    }
    void Add(string kind, List<Launches.Launch> launches)
    {
        if (launches.Count > 0) rows.AppendLine($"| {label} | {name} | {kind} | {Row(launches)}");
        foreach (string row in late) rows.AppendLine(row);
        late.Clear();
    }

    Add("first", [.. new[] { FromDisk("first") }.OfType<Launches.Launch>()]);
    var cold = Enumerable.Range(0, 4).Select(_ => Launches.DropFileCache() ? FromDisk("cold") : null).OfType<Launches.Launch>().ToList();
    Add($"cold, median of {cold.Count}{(late.Count > 0 ? $", {late.Count} left out" : "")}", cold);
    Launches.Time(exe, document, settings, Launches.Limit); // fills the cache again; not counted
    var warm = Enumerable.Range(0, 10).Select(_ => Launches.Time(exe, document, settings, warmLimit)).ToList();
    Add($"warm, median of {warm.Count}", warm);
    return rows.ToString();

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

// Whether launches over the limit are treated as they should be. The limit is
// one that no launch can keep, so that this needs no slow machine.
bool Limits()
{
    using var cloth = new Backcloth(pattern: false);
    var brief = TimeSpan.FromMilliseconds(50);
    Dictionary<string, string> bare = new() { ["BARE_WINDOW"] = "1" };
    bool good = true;
    void Check(string what, bool holds)
    {
        good &= holds;
        Console.WriteLine($"{(holds ? "ok" : "WRONG")}: {what}");
    }

    List<string> warnings = [];
    Queue<TimeSpan> limits = new([brief, brief, Launches.Limit, brief, Launches.Limit]); // the first launch and four cold ones
    string rows = Rows("check", "bare window", null, bare, limits.Dequeue, Launches.Limit, warnings.Add);
    Console.WriteLine(Head() + rows);
    string[] lines = rows.Split('\n', StringSplitOptions.RemoveEmptyEntries);
    Check("a first launch over the limit has a row", lines.Count(line => line.Contains("| first, over 0.05 s: ")) == 1);
    Check("cold launches over the limit have a row each", lines.Count(line => line.Contains("| cold, over 0.05 s: ")) == 2);
    Check("the median says how many it leaves out", lines.Count(line => line.Contains("| cold, median of 2, 2 left out | ")) == 1);
    Check("each has a warning", warnings.Count == 3);
    Check("the warm launches are timed after them", lines.Count(line => line.Contains("| warm, median of 10 | ")) == 1);

    bool failed = false;
    try { Rows("check", "bare window", null, bare, () => Launches.Limit, brief, warnings.Add); }
    catch (Launches.LateException e)
    {
        failed = true;
        Console.WriteLine(e.Message);
    }
    Check("a warm launch over the limit fails", failed);
    return good;
}

// Whether every file came to be shown.
bool HandOver(int times)
{
    string first = Path.Combine(folder, "first.pdf"), second = Path.Combine(folder, "second.pdf");
    SamplePdf.Write(first, 3);
    SamplePdf.Write(second, 5);
    Dictionary<string, string> Settings() => new() { ["SETTINGS"] = Path.Combine(folder, $"{Guid.NewGuid():N}", "settings.json") };
    bool good = true;
    void Report(string what, IEnumerable<(Outcome Outcome, double Seconds)> trials)
    {
        var all = trials.ToList();
        good &= all.All(trial => trial.Outcome is Outcome.Shown or Outcome.ClosedWithTheWindow);
        Console.WriteLine($"{what}: {all.Count} launches, {string.Join(", ", all.CountBy(trial => trial.Outcome).Select(count => $"{count.Value} {count.Key}"))}, slowest shown {all.Where(trial => trial.Outcome == Outcome.Shown).Select(trial => trial.Seconds).DefaultIfEmpty().Max():0.0} s");
    }

    // From well before the window is asked to close to when it has gone.
    for (int after = -90; after <= 90; after += 10)
        Report($"closing, launched at {after} ms", Enumerable.Range(0, times).Select(time => Handovers.WhileClosing(exe, first, second, after + time % 10, Settings())));
    Report("not answering", Enumerable.Range(0, Math.Min(times, 5)).Select(_ => Handovers.WhileNotAnswering(exe, first, second, null, Settings())));
    Report("not answering, then ended", Enumerable.Range(0, Math.Min(times, 5)).Select(_ => Handovers.WhileNotAnswering(exe, first, second, TimeSpan.FromSeconds(1), Settings())));
    return good;
}

void Scroll(string label)
{
    for (int time = 0; time < 3; time++)
    {
        string result = Path.Combine(folder, $"scroll-{label}.json");
        string partial = Path.Combine(Path.GetTempPath(), $"scroll-{Guid.NewGuid():N}.json");
        using var app = new AppSession(exe, sample, new Dictionary<string, string> { ["SCROLL"] = partial });
        string text = AppSession.WaitForFile(partial);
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

// The lowest strip of the screen: the app's icon as Windows shows it.
void SaveTaskbar()
{
    var screen = System.Windows.Forms.Screen.PrimaryScreen!.Bounds;
    using var picture = Screen.Capture(new(screen.Left, screen.Bottom - 60, screen.Width, 60));
    picture.Save(Path.Combine(folder, "01-taskbar.png"));
}

void Shots()
{
    Try("empty", () => { using var app = new AppSession(exe); Save(app, "01-empty"); SaveTaskbar(); app.Quit(); });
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
    Marks();
    Highlights();
    Links();
    Memo();
    Tabs();
    Colours();
    About();
}

// Every highlight colour on every dark paper, by itself, and then with each found and partly selected.
void Colours()
{
    string marked = Path.Combine(Path.GetTempPath(), "sample-colours.pdf");
    string[][] lines = SamplePdf.Lines(1);
    for (int line = 0; line < 20; line++) lines[0][line] = "The harbour board met on the first Monday, and the beacon was lit again at dusk. ";
    SamplePdf.Write(marked, lines);
    using (var pdf = PdfDocument.Open(marked))
    {
        var printed = pdf.Pages[0].Text.Lines;
        foreach (var (index, color) in HighlightColor.All.Index())
        {
            int first = 3 + 4 * index; // after the heading
            pdf.Pages[0].AddMarkup(PdfAnnotationKind.Highlight, new(printed[first].Range.Location, printed[first + 1].Range.End - printed[first].Range.Location), color.Color);
        }
        pdf.SaveToFile(marked);
    }
    Try("colours", () =>
    {
        using var app = new AppSession(exe, marked);
        app.WaitForText("PageReadout", text => text == "Page 1 of 1", "page 1");
        foreach (string paper in (string[])["Black Paper", "Charcoal Paper", "Gray Paper"])
        {
            string name = "70-colours-" + paper.Split(' ')[0].ToLowerInvariant();
            app.Choose("ViewMenu", paper);
            app.PointAtPage(20, 400);
            Save(app, name);
            app.Press(VirtualKeyShort.KEY_F, VirtualKeyShort.CONTROL);
            app.Fill("FindField", "beacon");
            app.WaitForText("FindCount", text => text == "Match 1 of 20", "the first match");
            for (int step = 0; step < 16; step++)
            {
                if (step is 2 or 6 or 10 or 14)
                {
                    // The reader is at the first line of a colour. Its second is selected, down to the middle of the next colour.
                    app.DragPage((72 + 60, SamplePdf.LineStart(step + 1).Y), (72 + 160, SamplePdf.LineStart(step + 4).Y));
                    Save(app, $"{name}-at-{step}");
                }
                app.Press(VirtualKeyShort.F3);
            }
            app.Press(VirtualKeyShort.KEY_F, VirtualKeyShort.CONTROL);
            app.Press(VirtualKeyShort.ESCAPE);
        }
        Console.WriteLine($"exit code {app.Quit()}");
    });
}

void About() => Try("about", () =>
{
    using var app = new AppSession(exe, sample);
    app.WaitForText("PageReadout", text => text == "Page 1 of 200", "page 1");
    app.ShowAbout();
    Save(app, "60-about");
    app.Answer("Close");
    app.Quit();
});

// Nothing here is caught: a build that fails this is not for a tester.
void Trial()
{
    foreach (var (name, document) in ((string, string)[])[("pdf", sample), ("markdown", memo)])
    {
        using var app = new AppSession(exe, document);
        app.WaitForText("PageReadout", text => text.StartsWith("Page 1 of "), "page 1");
        if (document == memo) AppSession.WaitFor("the outline", () => app.OutlineItems().Length > 0 ? app : null);
        // In the page's margin, where it does nothing: a click closes the Start menu, which Windows 11 opens over a desktop that is new.
        app.Settle(); // the sidebar may still be opening, and then the click is on that
        app.ClickPage(20, 100);
        Save(app, "trial-" + name);
        // The readout is there before the page is. Its letters are what shows that the page has been drawn.
        using var picture = app.Capture();
        var pages = app.Find("Pages")!.BoundingRectangle;
        var frame = Screen.FrameOf(app.Window.Properties.NativeWindowHandle.Value);
        double ink = Screen.Share(picture, new(pages.X - frame.X, pages.Y - frame.Y, pages.Width, pages.Height), 0x202020, 48);
        Console.WriteLine($"{name}: {ink:P2} of the page is ink");
        if (ink < 0.002) throw new InvalidOperationException($"No page of the {name} is to be seen.");
        Console.WriteLine(app.ShowAbout());
        app.Answer("Close");
        if (app.Quit() is not 0 and var code) throw new InvalidOperationException($"It ended with code 0x{code:X8}.");
    }
}

// Tabs, the list of recent documents, the settings and the password.
void Tabs()
{
    string place = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "Harbour papers")).FullName;
    var settings = new Dictionary<string, string> { ["SETTINGS"] = Path.Combine(place, "Kept", $"{Guid.NewGuid():N}.json") };
    string tides = Path.Combine(place, "Tide tables.pdf"), wharf = Path.Combine(place, "Wharf survey.pdf"), locked = Path.Combine(place, "Locked ledger.pdf"), report = Path.Combine(place, "Harbour memo.md");
    SamplePdf.Write(tides, 12);
    SamplePdf.Write(wharf, 7);
    File.Copy(Path.Combine(AppContext.BaseDirectory, "Fixtures", "locked.pdf"), locked, overwrite: true);
    File.Copy(memo, report, overwrite: true);
    void Hand(string file)
    {
        using var second = AppSession.Start(exe, file, settings);
        second.WaitForExit(20_000);
    }

    Try("tabs", () =>
    {
        using var app = new AppSession(exe, null, settings);
        app.WaitForText("RecentsEmpty", text => text.Length > 0, "the empty list");
        Save(app, "50-recents-empty");
        Hand(tides);
        app.WaitForText("PageReadout", text => text == "Page 1 of 12", "page 1");
        Hand(wharf);
        app.WaitForText("PageReadout", text => text == "Page 1 of 7", "page 1");
        app.Press(VirtualKeyShort.DOWN);
        Hand(report);
        AppSession.WaitFor("the outline", () => app.OutlineItems().Length > 0 ? app : null);
        app.ClickTab("Wharf survey.pdf");
        Save(app, "51-tabs");
        app.Press(VirtualKeyShort.KEY_T, VirtualKeyShort.CONTROL);
        AppSession.WaitFor("the list", () => app.RecentRows().Length == 3 ? app : null);
        Save(app, "52-recents");
        app.OpenRecentMenu("Tide tables.pdf");
        Save(app, "52a-recents-menu");
        app.DismissMenu();
        app.OpenTabMenu("Harbour memo.md");
        Save(app, "52b-tab-menu");
        app.DismissMenu();
        app.OpenMenu("FileMenu");
        Save(app, "52c-file-menu");
        app.Pick("Clear History\u2026");
        app.Named("Clear history?");
        Save(app, "52d-clear-history");
        app.Answer("Cancel");
        app.ClickTab("Wharf survey.pdf");
        app.Choose("ViewMenu", "Black Paper");
        Save(app, "53-tabs-black");
        app.ClickTab("Recents");
        Save(app, "54-recents-dark");
        app.Press(VirtualKeyShort.OEM_COMMA, VirtualKeyShort.CONTROL);
        AppSession.WaitFor("the settings", () => app.Find("SettingsAppearance"));
        Save(app, "55-settings-dark");
        app.Answer("Close");
        Hand(locked);
        app.WaitForText("PasswordPrompt", text => text.Length > 0, "the question");
        Save(app, "56-password-dark");
        app.Type("not it\n");
        app.WaitForText("PasswordPrompt", text => text.StartsWith("Invalid"), "the second question");
        app.Press(VirtualKeyShort.ESCAPE);
        app.Choose("ViewMenu", "Original Colors");
        Hand(locked);
        app.WaitForText("PasswordPrompt", text => text.Length > 0, "the question");
        app.Type("not it\n");
        app.WaitForText("PasswordPrompt", text => text.StartsWith("Invalid"), "the second question");
        Save(app, "57-password-wrong");
        app.Type("reader\n");
        app.WaitForText("PageReadout", text => text.Contains("of 7"), "the pages");
        Save(app, "58-unlocked");
        app.Press(VirtualKeyShort.OEM_COMMA, VirtualKeyShort.CONTROL);
        AppSession.WaitFor("the settings", () => app.Find("SettingsAppearance"));
        Save(app, "59-settings");
        app.Answer("Close");
        Console.WriteLine($"exit code {app.Quit()}");
    });
}

// Links, the contents of a PDF, and going to a page. Nothing is handed to Windows.
void Links()
{
    string guide = Path.Combine(Path.GetTempPath(), "sample-guide.pdf");
    SamplePdf.WriteGuide(guide);
    var settings = new Dictionary<string, string> { ["HANDOVER"] = Path.Combine(Path.GetTempPath(), "sample-handover.txt") };
    Try("links", () =>
    {
        using var app = new AppSession(exe, guide, settings);
        app.WaitForText("PageReadout", text => text == "Page 1 of 9", "page 1");
        AppSession.WaitFor("the contents", () => app.OutlineItems().Length > 0 ? app : null);
        Save(app, "31-contents");
        app.PointAtPage(80, SamplePdf.LineStart(SamplePdf.WebLine).Y);
        Thread.Sleep(1200);
        Save(app, "32-pointer-on-a-link");
        app.ClickPage(80, SamplePdf.LineStart(SamplePdf.InnerLine).Y);
        Save(app, "33-followed");
        app.Press(VirtualKeyShort.LEFT, VirtualKeyShort.ALT);
        Save(app, "34-back");
        app.ClickPage(80, SamplePdf.LineStart(SamplePdf.AppLine).Y);
        app.Named("Open this link?");
        Save(app, "35-open-this-link");
        app.Answer("Cancel");
        foreach (var (line, name) in ((int, string)[])[(SamplePdf.ServerLine, "server"), (SamplePdf.SettingsLine, "settings"), (SamplePdf.ShortcutLine, "shortcut")])
        {
            app.ClickPage(80, SamplePdf.LineStart(line).Y);
            app.Named("This link was not opened.");
            Save(app, "36-refused-" + name);
            app.Answer("OK");
        }
        app.OpenPageMenu(80, SamplePdf.LineStart(SamplePdf.WebLine).Y);
        Save(app, "37-menu-of-a-link");
        app.Press(VirtualKeyShort.ESCAPE);
        app.Press(VirtualKeyShort.KEY_G, VirtualKeyShort.CONTROL);
        Save(app, "38-go-to-page");
        app.Press(VirtualKeyShort.ESCAPE);
        app.ClickOn("Collapse Arrivals");
        app.ClickOutline("Boats");
        Save(app, "39-contents-collapsed");
        app.Choose("ViewMenu", "Charcoal Paper");
        app.Press(VirtualKeyShort.HOME);
        app.PointAtPage(80, SamplePdf.LineStart(SamplePdf.InnerLine).Y);
        Thread.Sleep(1200);
        Save(app, "40-charcoal");
        Console.WriteLine($"exit code {app.Quit()}");
    });
    Try("no headings", () =>
    {
        string plain = Path.Combine(Path.GetTempPath(), "sample-plain.pdf");
        SamplePdf.Write(plain, 3);
        using var app = new AppSession(exe, plain);
        app.WaitForText("PageReadout", text => text == "Page 1 of 3", "page 1");
        app.Press(VirtualKeyShort.F4);
        Save(app, "41-no-headings");
        app.Quit();
    });
}

// Highlights, and the dialogs that go with them. No name of the machine's is to be in a picture.
void Highlights()
{
    string few = Path.Combine(Path.GetTempPath(), "sample-notes.pdf");
    SamplePdf.Write(few, 3);
    Try("highlights", () =>
    {
        using var app = new AppSession(exe, few);
        app.WaitForText("PageReadout", text => text == "Page 1 of 3", "page 1");
        app.Settle();
        var (x, y) = SamplePdf.LineStart(2);
        app.DragPage((x + 60, y), (x + 250, y + 42));
        app.Press(VirtualKeyShort.KEY_H, VirtualKeyShort.CONTROL, VirtualKeyShort.SHIFT);
        app.Named("Add My Name");
        app.Fill("AuthorName", "Test Reader");
        Save(app, "20-author-question");
        app.Answer("Add My Name");
        Save(app, "21-highlight");
        foreach (var (line, color) in ((int, string)[])[(8, "Green"), (10, "Blue"), (12, "Pink")])
        {
            app.ClickPage(x + 8, SamplePdf.LineStart(line).Y, times: 3);
            app.OpenPageMenu(x + 8, SamplePdf.LineStart(line).Y);
            if (line == 8) Save(app, "22-menu-of-a-selection");
            app.Pick("Highlight");
            if (line == 8) Save(app, "23-colours");
            app.Pick(color);
        }
        app.ClickPage(x + 8, SamplePdf.LineStart(14).Y, times: 2);
        app.OpenMenu("EditMenu");
        Save(app, "23a-edit-menu");
        app.DismissMenu();
        app.Press(VirtualKeyShort.F10, VirtualKeyShort.SHIFT);
        app.WaitForMenu();
        Save(app, "23b-menu-by-the-keys");
        app.DismissMenu();
        app.OpenPageMenu(x + 8, SamplePdf.LineStart(10).Y);
        Save(app, "24-menu-of-a-highlight");
        app.Pick("Add Note\u2026");
        app.Fill("HighlightNote", "Ask which wharf this was.");
        Save(app, "25-note");
        app.Answer("Done");
        app.ShowHighlights();
        app.HighlightRows();
        app.ClickOn("Note: Ask which wharf this was.");
        Save(app, "26-list");
        foreach (string paper in (string[])["Black Paper", "Charcoal Paper", "Gray Paper"])
        {
            app.Choose("ViewMenu", paper);
            Save(app, "27-highlights-" + paper.ToLowerInvariant().Replace(' ', '-'));
        }
        app.Choose("ViewMenu", "Original Colors");
        for (int step = 0; step < 3; step++) app.Press(VirtualKeyShort.OEM_PLUS, VirtualKeyShort.CONTROL);
        Save(app, "28-highlights-zoomed");
        app.Choose("EditMenu", "Remove Author Names from Annotations\u2026");
        app.Named("Remove Names");
        Save(app, "29-remove-names");
        app.Answer("Cancel");
        app.Press(VirtualKeyShort.OEM_COMMA, VirtualKeyShort.CONTROL);
        AppSession.WaitFor("the setting", () => app.Find("SettingsAuthorName"));
        Save(app, "30-settings");
        app.Answer("Close");
        Console.WriteLine($"exit code {app.Quit()}");
    });
}

// Selected and found text, at several zooms and on dark paper.
void Marks()
{
    string few = Path.Combine(Path.GetTempPath(), "sample-3.pdf");
    SamplePdf.Write(few, 3);
    Try("marks", () =>
    {
        using var app = new AppSession(exe, few);
        app.WaitForText("PageReadout", text => text == "Page 1 of 3", "page 1");
        app.Settle();
        var (x, y) = SamplePdf.LineStart(2);
        app.ClickPage(x + 8, y, times: 2);
        Save(app, "11-word");
        app.DragPage((x + 60, y), (x + 250, y + 42));
        Save(app, "12-drag");
        app.Press(VirtualKeyShort.KEY_1, VirtualKeyShort.CONTROL);
        Save(app, "13-drag-actual-size");
        app.Choose("ViewMenu", "Charcoal Paper");
        Save(app, "14-drag-charcoal");
        app.Press(VirtualKeyShort.KEY_0, VirtualKeyShort.CONTROL);
        app.Press(VirtualKeyShort.KEY_F, VirtualKeyShort.CONTROL);
        app.Type("lantern");
        app.WaitForText("FindCount", text => text.StartsWith("Match 1 of"), "the first match");
        Save(app, "15-find-charcoal");
        app.Choose("ViewMenu", "Original Colors");
        app.Press(VirtualKeyShort.F3);
        app.Press(VirtualKeyShort.F3);
        Save(app, "16-find");
        for (int step = 0; step < 4; step++) app.Press(VirtualKeyShort.OEM_PLUS, VirtualKeyShort.CONTROL);
        app.Press(VirtualKeyShort.F3);
        Save(app, "17-find-zoomed");
        Console.WriteLine($"exit code {app.Quit()}");
    });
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
        app.Press(VirtualKeyShort.HOME);
        app.Press(VirtualKeyShort.KEY_F, VirtualKeyShort.CONTROL);
        app.Type("fish dock");
        app.WaitForText("FindCount", text => text.StartsWith("Match 1 of"), "the first match");
        Save(app, "10-markdown-find");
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

void PrintProbe()
{
    foreach (var (label, document) in ((string, string)[])[("pdf", sample), ("memo", memo)])
        Try(label, () =>
        {
            string trace = Path.Combine(folder, $"{label}-trace.txt");
            using var app = new AppSession(exe, document, new Dictionary<string, string> { ["PRINT"] = trace });
            app.WaitForText("PageReadout", text => text.StartsWith("Page 1 of"), "page 1");
            app.OpenMenu("FileMenu");
            Save(app, $"{label}-menu");
            app.DismissMenu();
            app.Press(VirtualKeyShort.KEY_P, VirtualKeyShort.CONTROL);
            for (int look = 0; look < 4; look++)
            {
                Thread.Sleep(3000);
                Console.WriteLine($"in front: {Screen.InFront()}");
                using (var all = Screen.Capture(System.Windows.Forms.Screen.PrimaryScreen!.Bounds)) all.Save(Path.Combine(folder, $"{label}-print-{look}.png"));
            }
            Console.WriteLine(File.Exists(trace) ? File.ReadAllText(trace) : "no trace");
            Console.WriteLine("running: " + string.Join(", ", System.Diagnostics.Process.GetProcesses().Select(p => p.ProcessName).Where(n => n.Contains("Print", StringComparison.OrdinalIgnoreCase) || n.Contains("RuntimeBroker") || n.Contains("spool"))));
            using var automation = new FlaUI.UIA3.UIA3Automation();
            foreach (var window in automation.GetDesktop().FindAllChildren())
            {
                Console.WriteLine($"== {window.Properties.Name.ValueOrDefault} | {window.Properties.ClassName.ValueOrDefault} | {window.Properties.ProcessId.ValueOrDefault}");
                if (window.Properties.Name.ValueOrDefault?.Contains("Print") == true) Dump(window, 1);
            }
            foreach (var part in app.Window.FindAllDescendants()) if (part.Properties.ProcessId.ValueOrDefault != app.Process.Id) Line(part, 1);
            app.Press(VirtualKeyShort.ESCAPE);
            Thread.Sleep(3000);
            Console.WriteLine(AppSession.Errors());
            Save(app, $"{label}-after");
            Console.WriteLine($"exit code {app.Quit()}");
        });
    void Line(FlaUI.Core.AutomationElements.AutomationElement e, int depth) => Console.WriteLine($"{new string(' ', 2 * depth)}{e.Properties.ControlType.ValueOrDefault} '{e.Properties.Name.ValueOrDefault}' #{e.Properties.AutomationId.ValueOrDefault} .{e.Properties.ClassName.ValueOrDefault} {e.Patterns.Value.PatternOrDefault?.Value.ValueOrDefault} {e.Properties.BoundingRectangle.ValueOrDefault}");
    void Dump(FlaUI.Core.AutomationElements.AutomationElement e, int depth)
    {
        Line(e, depth);
        foreach (var child in e.FindAllChildren()) Dump(child, depth + 1);
    }
}

void NotepadProbe()
{
    string text = Path.Combine(folder, "tides.txt");
    File.WriteAllText(text, "High water at six.");
    System.Diagnostics.Process.Start("notepad.exe", text);
    Thread.Sleep(8000);
    Console.WriteLine($"in front: {Screen.InFront()}");
    FlaUI.Core.Input.Keyboard.TypeSimultaneously(VirtualKeyShort.CONTROL, VirtualKeyShort.KEY_P);
    Thread.Sleep(8000);
    Console.WriteLine($"in front: {Screen.InFront()}");
    using (var all = Screen.Capture(System.Windows.Forms.Screen.PrimaryScreen!.Bounds)) all.Save(Path.Combine(folder, "notepad-print.png"));
    using var automation = new FlaUI.UIA3.UIA3Automation();
    foreach (var window in automation.GetDesktop().FindAllChildren())
        Console.WriteLine($"== {window.Properties.Name.ValueOrDefault} | {window.Properties.ClassName.ValueOrDefault} | {window.Properties.ProcessId.ValueOrDefault}");
}
