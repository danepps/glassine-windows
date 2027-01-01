using System.Diagnostics;
using System.Runtime.InteropServices;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using FlaUI.Core.Input;
using FlaUI.Core.WindowsAPI;
using FlaUI.UIA3;

namespace Glassine.App.Automation;

/// <summary>The app, running, driven as a person would drive it: by its accessibility tree, the keyboard and the mouse.</summary>
public sealed class AppSession : IDisposable
{
    public static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);

    private readonly UIA3Automation automation = new();
    private readonly HashSet<int> browsersBefore = Browsers();

    public Process Process { get; }
    public Window Window { get; }

    /// <param name="asStandardUser">Without the administrator rights of the test: see <see cref="StandardUser"/>.</param>
    /// <param name="moves">Puts the window where all of it is sure to be on the screen.</param>
    public AppSession(string exe, string? document = null, IReadOnlyDictionary<string, string>? settings = null, bool asStandardUser = false, bool moves = true)
    {
        Process = Start(exe, document, settings, asStandardUser: asStandardUser);
        Window = WaitFor("the window", () => FindWindow());
        if (moves) Window.Move(40, 20); // so that all of it is on the screen
        ToFront();
    }

    /// <summary>Puts the window in front, for keys to go to it. A new desktop of Windows 11 opens its Start menu by itself, which stays over any window until it is closed.</summary>
    private void ToFront()
    {
        Window.SetForeground();
        if (!Screen.StartIsInFront()) return;
        Keyboard.Type(VirtualKeyShort.ESCAPE);
        WaitFor("the Start menu to close", () => Screen.StartIsInFront() ? null : this);
        Window.SetForeground();
    }

    private Window? FindWindow()
    {
        if (Process.HasExited) throw new InvalidOperationException($"The app ended with code 0x{Process.ExitCode:X8} before showing a window.\n{Errors()}");
        Process.Refresh();
        return Process.MainWindowHandle is var handle and not 0 ? automation.FromHandle(handle).AsWindow() : null;
    }

    /// <summary>Starts the app and does not wait for it.</summary>
    /// <param name="settings">For Probe.cs in the app; names without their GLASSINE_ prefix.</param>
    /// <param name="folder">The folder it is started in.</param>
    public static Process Start(string exe, string? document, IReadOnlyDictionary<string, string>? settings, string? folder = null, bool asStandardUser = false)
    {
        var start = new ProcessStartInfo(exe) { UseShellExecute = false, WorkingDirectory = folder ?? "" };
        if (document is not null) start.ArgumentList.Add(document);
        start.Environment["GLASSINE_ERRORS"] = Path.Combine(Path.GetTempPath(), "glassine-errors.txt");
        File.Delete(start.Environment["GLASSINE_ERRORS"]!);
        // New each time, unless a test brings its own.
        start.Environment["GLASSINE_SETTINGS"] = Path.Combine(Path.GetTempPath(), $"glassine-settings-{Guid.NewGuid():N}.json");
        foreach (var (name, value) in settings ?? new Dictionary<string, string>()) start.Environment["GLASSINE_" + name] = value;
        return asStandardUser ? StandardUser.Start(exe, start.ArgumentList, start.Environment) : Process.Start(start)!;
    }

    /// <summary>What the app last started wrote of its errors.</summary>
    public static string Errors()
    {
        string path = Path.Combine(Path.GetTempPath(), "glassine-errors.txt");
        return File.Exists(path) ? File.ReadAllText(path) : "It recorded no errors.";
    }

    public static T WaitFor<T>(string what, Func<T?> look, TimeSpan? limit = null) where T : class => WaitFor(() => what, look, limit);

    private static T WaitFor<T>(Func<string> what, Func<T?> look, TimeSpan? limit = null) where T : class
    {
        var clock = Stopwatch.StartNew();
        while (clock.Elapsed < (limit ?? Patience))
        {
            if (look() is { } found) return found;
            Thread.Sleep(50);
        }
        throw new TimeoutException($"Waited too long for {what()}. In front: {Screen.InFront()}.\n{Errors()}");
    }

    /// <summary>Waits for a file the app writes. It can exist and still be held, by the app or by a virus scanner.</summary>
    public static string WaitForFile(string path, TimeSpan? limit = null) => WaitFor(path, () =>
    {
        try { return File.Exists(path) ? File.ReadAllText(path) : null; }
        catch (IOException) { return null; }
    }, limit);

    public AutomationElement? Find(string automationId) => Window.FindFirstDescendant(by => by.ByAutomationId(automationId));

    /// <summary>What a piece of text in the window says; empty when it is not there.</summary>
    public string Text(string automationId) => Find(automationId)?.Properties.Name.ValueOrDefault ?? "";

    public void WaitForText(string automationId, Func<string, bool> wanted, string what) =>
        WaitFor(() => $"{what} (found '{Text(automationId)}', message '{Text("Message")}', {Keys()})", () => wanted(Text(automationId)) ? this : null);

    /// <summary>Where typing goes, for when it did not go where it should.</summary>
    private string Keys()
    {
        string field = Find("FindField") is { } found ? $"find field '{found.Patterns.Value.PatternOrDefault?.Value.ValueOrDefault}'" : "no find field";
        try
        {
            var focused = automation.FocusedElement();
            return $"{field}, keys to {focused?.Properties.ControlType.ValueOrDefault} '{focused?.Properties.AutomationId.ValueOrDefault}' of process {(focused?.Properties.ProcessId.ValueOrDefault == Process.Id ? "the app" : "another")}";
        }
        catch (Exception e) when (e is COMException or TimeoutException) { return $"{field}, focus unknown"; }
    }

    /// <summary>Waits until two looks at the window a little apart are the same.</summary>
    public void Settle()
    {
        Bitmap? last = null;
        for (int look = 0; look < 40; look++)
        {
            Thread.Sleep(250);
            var now = Capture();
            bool same = last is not null && Same(last, now);
            last?.Dispose();
            last = now;
            if (same) break;
        }
        last?.Dispose();
    }

    private static bool Same(Bitmap a, Bitmap b)
    {
        if (a.Size != b.Size) return false;
        for (int y = 0; y < a.Height; y += 7)
            for (int x = 0; x < a.Width; x += 5)
                if (a.GetPixel(x, y) != b.GetPixel(x, y)) return false;
        return true;
    }

    public Bitmap Capture() => Screen.Capture(Screen.FrameOf(Window.Properties.NativeWindowHandle.Value));

    /// <summary>Chooses an item from a menu, by the words on it.</summary>
    public void Choose(string menuId, string item)
    {
        var menu = WaitFor(menuId, () => Find(menuId));
        Click(menu);
        var entry = WaitFor($"the menu item {item}", () => Window.FindFirstDescendant(by => by.ByName(item)), TimeSpan.FromSeconds(10));
        Thread.Sleep(500); // for the menu to finish opening
        // With the mouse: asking by accessibility leaves the menu open.
        Click(entry);
        Thread.Sleep(500);
        if (Window.FindFirstDescendant(by => by.ByName(item)) is not null) throw new InvalidOperationException($"'{item}' did not answer to a click.");
    }

    /// <summary>Waits for something with these words on it, and clicks it.</summary>
    public void ClickOn(string name) => Click(Named(name));

    /// <summary>Clicks an item of a menu that is open.</summary>
    public void Pick(string item)
    {
        var found = WaitFor($"the menu item {item}", () => Window.FindFirstDescendant(by => by.ByName(item).And(by.ByControlType(ControlType.MenuItem))), TimeSpan.FromSeconds(10));
        Thread.Sleep(500); // for the menu to finish opening
        Click(found);
        Thread.Sleep(300);
    }

    public AutomationElement Named(string name)
    {
        var found = WaitFor($"'{name}'", () => Window.FindFirstDescendant(by => by.ByName(name)));
        Thread.Sleep(500); // for what it is in to finish opening
        return found;
    }

    public bool Has(string name) => Window.FindFirstDescendant(by => by.ByName(name)) is not null;

    /// <summary>Answers a dialog, and waits for it to go.</summary>
    public void Answer(string button)
    {
        // By what XAML calls its three buttons: the window itself has a 'Close' too.
        AutomationElement? Look() => ((string[])["PrimaryButton", "SecondaryButton", "CloseButton"])
            .Select(id => Window.FindFirstDescendant(by => by.ByAutomationId(id).And(by.ByName(button)))).FirstOrDefault(found => found is not null);
        var there = WaitFor($"the button '{button}'", Look);
        Thread.Sleep(500); // for the dialog to finish opening
        Click(there);
        WaitFor($"the dialog to go after '{button}'", () => Look() is null ? this : null, TimeSpan.FromSeconds(10));
        Thread.Sleep(300);
    }

    /// <summary>Puts text in a field in place of what it has.</summary>
    public void Fill(string automationId, string text)
    {
        Click(WaitFor(automationId, () => Find(automationId)));
        Press(VirtualKeyShort.KEY_A, VirtualKeyShort.CONTROL);
        Type(text);
        WaitFor($"{automationId} to have the text", () => Value(automationId) == text ? this : null, TimeSpan.FromSeconds(10));
    }

    public string? Value(string automationId) => Find(automationId)?.Patterns.Value.PatternOrDefault?.Value.ValueOrDefault;

    /// <summary>Opens the menu of a place on the page.</summary>
    public void OpenPageMenu(double x, double y)
    {
        PointAtPage(x, y);
        Mouse.Click(MouseButton.Right);
        Thread.Sleep(500);
    }

    /// <summary>Opens one of the window's menus and leaves it open.</summary>
    public void OpenMenu(string menuId)
    {
        Click(WaitFor(menuId, () => Find(menuId)));
        WaitForMenu();
    }

    /// <summary>Opens the menu of a tab.</summary>
    public void OpenTabMenu(string title)
    {
        Settle(); // they make room for each other
        Click(TabNamed(title), MouseButton.Right);
        WaitForMenu();
    }

    /// <summary>Opens the menu of a recent document.</summary>
    public void OpenRecentMenu(string name)
    {
        Click(RecentNamed(name), MouseButton.Right);
        WaitForMenu();
    }

    /// <summary>Waits for a menu to be open, whichever it is.</summary>
    public void WaitForMenu()
    {
        WaitFor("a menu", () => ItemsOfMenu().Length > 0 ? this : null, TimeSpan.FromSeconds(10));
        Thread.Sleep(500); // for it to finish opening
    }

    /// <summary>The items of the menu that is open, from the top, those that cannot be chosen in brackets.</summary>
    public string[] MenuNow() => [.. ItemsOfMenu().Select(item => item.IsEnabled ? item.Name : $"({item.Name})")];

    /// <summary>Where on the screen the menu that is open begins.</summary>
    public Point MenuCorner() => ItemsOfMenu()[0].BoundingRectangle.Location;

    /// <summary>Sends the open menu away.</summary>
    public void DismissMenu()
    {
        Press(VirtualKeyShort.ESCAPE);
        WaitFor("the menu to go", () => ItemsOfMenu().Length == 0 ? this : null, TimeSpan.FromSeconds(10));
        Thread.Sleep(300);
    }

    // The names along the menu bar are menu items too, but of a class of their own.
    private AutomationElement[] ItemsOfMenu() => [.. Window.FindAllDescendants(by => by.ByControlType(ControlType.MenuItem))
        .Where(item => item.Properties.ClassName.ValueOrDefault is { } name && name.Contains("MenuFlyout")).OrderBy(item => item.BoundingRectangle.Y)];

    /// <summary>Shows the sidebar's list of highlights, by the menu.</summary>
    public void ShowHighlights()
    {
        Click(WaitFor("ViewMenu", () => Find("ViewMenu")));
        Pick("Highlights");
        WaitFor("the highlights", () => Find("HighlightsStatus"));
        Thread.Sleep(500);
    }

    /// <summary>Opens About, by the menu, and gives what it says of the build. Its heading has the words of the menu item, so <see cref="Choose"/> would think the menu still open.</summary>
    public string ShowAbout()
    {
        Click(WaitFor("HelpMenu", () => Find("HelpMenu")));
        Pick("About Glassine");
        WaitForText("AboutBuild", text => text.Length > 0, "the build");
        return Text("AboutBuild");
    }

    /// <summary>The titles of the tabs, from the left.</summary>
    public string[] Tabs() => [.. TabItems().Select(tab => tab.Properties.Name.ValueOrDefault ?? "")];

    private AutomationElement[] TabItems() => [.. Window.FindAllDescendants(by => by.ByControlType(ControlType.TabItem)).OrderBy(tab => tab.BoundingRectangle.X)];

    /// <summary>The title of the tab in front.</summary>
    public string FrontTab() => TabItems().FirstOrDefault(tab => tab.Patterns.SelectionItem.PatternOrDefault?.IsSelected.ValueOrDefault == true)?.Properties.Name.ValueOrDefault ?? "";

    public void WaitForTabs(params string[] titles) =>
        WaitFor(() => $"the tabs to be {string.Join(", ", titles)} (found {string.Join(", ", Tabs())})", () => Tabs().SequenceEqual(titles) ? this : null, TimeSpan.FromSeconds(15));

    public void ClickTab(string title)
    {
        Settle(); // they make room for each other
        Click(TabNamed(title));
    }

    private AutomationElement TabNamed(string title) => WaitFor($"the tab {title}", () => TabItems().FirstOrDefault(tab => tab.Properties.Name.ValueOrDefault == title));

    /// <summary>Drags a tab over another as a hand does.</summary>
    public void DragTab(string title, string over)
    {
        Settle();
        Rectangle Bounds(string name) => TabItems().First(tab => tab.Properties.Name.ValueOrDefault == name).BoundingRectangle;
        Rectangle from = Bounds(title), to = Bounds(over);
        Drag(new(from.X + from.Width / 3, from.Y + from.Height / 2), new(to.X + (to.X > from.X ? to.Width * 3 / 4 : to.Width / 4), to.Y + to.Height / 2), 20, hold: 500);
        Thread.Sleep(500);
    }

    /// <summary>Chooses from a list that drops down.</summary>
    public void Select(string automationId, string item)
    {
        var choice = WaitFor(automationId, () => Find(automationId));
        choice.Focus(); // scroll settings below the fold into view before opening the popup
        WaitFor("the setting to be visible", () => choice.IsOffscreen ? null : choice);
        Click(choice);
        var found = WaitFor($"{item} in the list", () => Window.FindFirstDescendant(by => by.ByName(item).And(by.ByControlType(ControlType.ListItem))), TimeSpan.FromSeconds(10));
        found.Patterns.ScrollItem.PatternOrDefault?.ScrollIntoView(); // the last of a long list are out of sight
        Thread.Sleep(500); // for the list to finish opening
        Click(found);
        WaitFor($"{item} to be chosen", () => Find(automationId)?.Patterns.Selection.PatternOrDefault?.Selection.ValueOrDefault is [var chosen] && chosen.Name == item ? this : null, TimeSpan.FromSeconds(10));
    }

    /// <summary>The words of each recent document.</summary>
    public string[] RecentRows() => RowsOf("Recents");

    private AutomationElement RecentNamed(string name) => WaitFor($"{name} among the recent documents",
        () => Find("Recents")?.FindFirstDescendant(by => by.ByName(name).And(by.ByControlType(ControlType.Text))));

    /// <summary>Clicks the row of a recent document, so many times in a row.</summary>
    public void ClickRecent(string name, int times = 1)
    {
        Click(RecentNamed(name));
        for (int click = 1; click < times; click++)
        {
            Thread.Sleep(50);
            Mouse.Down();
            Thread.Sleep(30);
            Mouse.Up();
        }
    }

    private AutomationElement? Dialog() => Window.FindFirstDescendant(by => by.ByClassName("#32770"))
        ?? automation.GetDesktop().FindFirstChild(by => by.ByProcessId(Process.Id).And(by.ByClassName("#32770")));

    /// <summary>Types a path into Windows' own dialog for a file, which opens with the keys in the name.</summary>
    public void SaveInPicker(string path)
    {
        WaitFor("the file dialog", Dialog);
        Thread.Sleep(1500);
        Keyboard.Type(path);
        Wait.UntilInputIsProcessed();
        Keyboard.Type(VirtualKeyShort.ENTER);
    }

    /// <summary>The file name that Windows' dialog for saving suggests, once it is there.</summary>
    public string NameInPicker() => WaitFor("a name in the file dialog", () => Dialog()?.FindFirstDescendant(by => by.ByControlType(ControlType.ComboBox).And(by.ByAutomationId("FileNameControlHost")))
        ?.FindFirstDescendant(by => by.ByControlType(ControlType.Edit))?.Patterns.Value.PatternOrDefault?.Value.ValueOrDefault is { Length: > 0 } name ? name : null);

    /// <summary>Tells Windows' dialog to go on, when it asks whether to replace the file there is.</summary>
    public void ReplaceInPicker()
    {
        var yes = WaitFor("the question whether to replace it", () => Dialog()?.FindFirstDescendant(by => by.ByControlType(ControlType.Button).And(by.ByAutomationId("CommandButton_6"))));
        Thread.Sleep(500);
        Click(yes);
    }

    /// <summary>The words of each line of the list of highlights.</summary>
    public string[] HighlightRows() => RowsOf("Highlights");

    /// <summary>Waits for the list of highlights to have these lines. XAML makes them a frame after the count over them.</summary>
    public void WaitForHighlightRows(params string[] wanted)
    {
        string[] found = [];
        WaitFor(() => $"the highlights {string.Join(" / ", wanted)} (found {string.Join(" / ", found)})", () =>
        {
            found = [.. HighlightRows().Select(row => row.TrimEnd('|'))];
            return found.SequenceEqual(wanted) ? found : null;
        }, TimeSpan.FromSeconds(10));
    }

    // Places on the first page, which must be scrolled to its top and 612 points wide.

    private (double Scale, double Left, double Top) FirstPage()
    {
        var pages = Find("Pages")!.BoundingRectangle;
        double shown = double.Parse(Text("ZoomReadout").TrimEnd('%', ' ')) / 100 * 96 / 72, fitted = (pages.Width - 24) / 612.0;
        double scale = Math.Abs(shown - fitted) < 0.01 ? fitted : shown; // the readout is in whole percents
        return (scale, pages.X + Math.Max(12, (pages.Width - 612 * scale) / 2), pages.Y + 12);
    }

    /// <summary>Where a point of the page is on the screen.</summary>
    /// <param name="x">Points from the page's left.</param>
    /// <param name="y">Points from the page's top.</param>
    public Point OnScreen(double x, double y)
    {
        var (scale, left, top) = FirstPage();
        return new((int)Math.Round(left + x * scale), (int)Math.Round(top + y * scale));
    }

    /// <summary>A part of the page, as it is in what <see cref="Capture"/> gives.</summary>
    public Rectangle InPicture(double x, double y, double width, double height)
    {
        var frame = Screen.FrameOf(Window.Properties.NativeWindowHandle.Value);
        Point from = OnScreen(x, y), to = OnScreen(x + width, y + height);
        return Rectangle.FromLTRB(from.X - frame.X, from.Y - frame.Y, to.X - frame.X, to.Y - frame.Y);
    }

    /// <summary>Clicks on the page, so many times in a row.</summary>
    public void ClickPage(double x, double y, int times = 1, bool shift = false)
    {
        var at = OnScreen(x, y);
        Screen.MovePointer(new Point(at.X - 3, at.Y));
        Thread.Sleep(600); // longer than a double click, so that the last one does not count
        Screen.MovePointer(at);
        Thread.Sleep(100);
        VirtualKeyShort[] with = shift ? [VirtualKeyShort.SHIFT] : [];
        using (Keyboard.Pressing(with))
        {
            for (int click = 0; click < times; click++)
            {
                Mouse.Down();
                Thread.Sleep(30);
                Mouse.Up();
                Thread.Sleep(50);
            }
            Thread.Sleep(150);
        }
    }

    /// <summary>Drags over the page as a hand does, by way of points between.</summary>
    public void DragPage((double X, double Y) from, (double X, double Y) to)
    {
        Point start = OnScreen(from.X, from.Y), end = OnScreen(to.X, to.Y);
        Drag(start, end, 10);
    }

    /// <param name="hold">Milliseconds to stay at the end before letting go. Windows takes a moment to begin moving a thing, and one let go sooner stays where it was.</param>
    private static void Drag(Point start, Point end, int steps, int hold = 0)
    {
        Thread.Sleep(600);
        Screen.MovePointer(new Point(start.X - 3, start.Y)); // as in Click
        Thread.Sleep(100);
        Screen.MovePointer(start);
        Thread.Sleep(200);
        Mouse.Down();
        for (int step = 1; step <= steps; step++)
        {
            Screen.MovePointer(new Point(start.X + (end.X - start.X) * step / steps, start.Y + (end.Y - start.Y) * step / steps));
            Thread.Sleep(30);
        }
        Thread.Sleep(hold);
        Mouse.Up();
        Thread.Sleep(150);
    }

    public void PointAtPage(double x, double y)
    {
        var at = OnScreen(x, y);
        Screen.MovePointer(new Point(at.X - 5, at.Y));
        Thread.Sleep(100);
        Screen.MovePointer(at);
        Thread.Sleep(300);
    }

    public void Type(string text)
    {
        ToFront();
        Keyboard.Type(text);
        Wait.UntilInputIsProcessed();
    }

    /// <summary>Copies with the keys, once, and gives what is then on the clipboard.</summary>
    public string Copy() => Copied(() => Press(VirtualKeyShort.KEY_C, VirtualKeyShort.CONTROL));

    /// <summary>What some way of copying puts on the clipboard; empty when it puts nothing there.</summary>
    public static string Copied(Action copy)
    {
        OnClipboard(System.Windows.Forms.Clipboard.Clear);
        copy();
        string text = "";
        for (int look = 0; look < 60 && text.Length == 0; look++)
        {
            Thread.Sleep(50);
            OnClipboard(() => text = System.Windows.Forms.Clipboard.GetText());
        }
        return text;
    }

    /// <summary>Does something while no program can use the clipboard.</summary>
    public static void WithoutClipboard(Action work)
    {
        if (!Handovers.OpenClipboard(0)) throw new InvalidOperationException("Another program has the clipboard.");
        try { work(); }
        finally { Handovers.CloseClipboard(); }
    }

    /// <summary>The clipboard answers only to a thread of the old kind.</summary>
    private static void OnClipboard(Action work)
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try { work(); }
            catch (Exception e) { error = e; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (error is not null) throw new InvalidOperationException("The clipboard failed.", error);
    }

    public string[] ResultRows() => RowsOf("Results");

    private string[] RowsOf(string list) => [.. (Find(list)?.FindAllDescendants(by => by.ByControlType(ControlType.ListItem)) ?? [])
        .Select(row => string.Join('|', row.FindAllDescendants(by => by.ByControlType(ControlType.Text)).Select(text => text.Properties.Name.ValueOrDefault)))];

    /// <summary>Goes to the element, stops there as a hand would, and clicks. A press that comes with the move can be lost.</summary>
    private static void Click(AutomationElement element, MouseButton button = MouseButton.Left)
    {
        var bounds = element.BoundingRectangle;
        Screen.MovePointer(new Point(bounds.X + bounds.Width / 2 - 3, bounds.Y + bounds.Height / 2));
        Thread.Sleep(100);
        Screen.MovePointer(new Point(bounds.X + bounds.Width / 2, bounds.Y + bounds.Height / 2));
        Thread.Sleep(200);
        Mouse.Click(button);
    }

    public void Press(VirtualKeyShort key, params VirtualKeyShort[] with)
    {
        ToFront();
        using (Keyboard.Pressing(with)) Keyboard.Type(key); // Press alone never lets go, and a button waits for that
        Wait.UntilInputIsProcessed();
    }

    /// <summary>Turns the wheel over the middle of the pages.</summary>
    public void Wheel(double notches, bool control = false)
    {
        var frame = Screen.FrameOf(Window.Properties.NativeWindowHandle.Value);
        Screen.MovePointer(new Point(frame.X + frame.Width * 2 / 3, frame.Y + frame.Height / 2));
        VirtualKeyShort[] with = control ? [VirtualKeyShort.CONTROL] : [];
        Wait.UntilInputIsProcessed();
        using (Keyboard.Pressing(with))
        {
            Mouse.Scroll(notches);
            Thread.Sleep(150); // XAML looks at the keys when it gets to the wheel, not as they were when it turned
        }
    }

    /// <summary>The titles in the sidebar's contents, those in sight.</summary>
    public string[] OutlineTitles() => [.. OutlineItems().Select(TitleOf)];

    /// <summary>The one marked as where the reader is; empty when none is.</summary>
    public string OutlineMark() => OutlineItems().FirstOrDefault(item => item.Patterns.SelectionItem.PatternOrDefault?.IsSelected.ValueOrDefault == true) is { } item ? TitleOf(item) : "";

    private static string TitleOf(AutomationElement item) =>
        item.FindAllDescendants(by => by.ByControlType(ControlType.Text)).Select(text => text.Properties.Name.ValueOrDefault ?? "").LastOrDefault(text => text.Length > 1) ?? "";

    /// <summary>Waits first for the rows to stop moving, as they do for a moment after one is closed or opened.</summary>
    public void ClickOutline(string title)
    {
        Settle();
        Click(WaitFor($"'{title}' in the contents", () => OutlineItems().FirstOrDefault(item => TitleOf(item) == title)));
    }

    public void WaitForTitles(params string[] titles) =>
        WaitFor(() => $"the contents to be {string.Join(", ", titles)} (found {string.Join(", ", OutlineTitles())})", () => OutlineTitles().SequenceEqual(titles) ? this : null, TimeSpan.FromSeconds(10));

    public void WaitForMark(string title) => WaitFor(() => $"'{title}' to be marked in the contents (found '{OutlineMark()}')", () => OutlineMark() == title ? this : null, TimeSpan.FromSeconds(10));

    /// <summary>The colour at the top of the pages, in the middle, a little below the window's edge.</summary>
    public Color ColorAtTop(int below = 6)
    {
        Settle();
        using var picture = Capture();
        var frame = Screen.FrameOf(Window.Properties.NativeWindowHandle.Value);
        var pages = Find("Pages")!.BoundingRectangle;
        return picture.GetPixel(pages.X - frame.X + pages.Width / 2, pages.Y - frame.Y + below);
    }

    /// <summary>Clicks the topmost link in sight, found by its colour, in a typeset document where nothing else is blue.</summary>
    public void ClickTopLink()
    {
        Settle();
        var frame = Screen.FrameOf(Window.Properties.NativeWindowHandle.Value);
        var pages = Find("Pages")!.BoundingRectangle;
        Screen.MovePointer(new Point(pages.X + 4, pages.Y + 4)); // off whatever it is over
        Thread.Sleep(300);
        using var picture = Capture();
        List<Point> blue = [];
        int? top = null;
        for (int y = pages.Y - frame.Y; y < pages.Bottom - frame.Y && (top is null || y < top + 12); y++)
            for (int x = pages.X - frame.X; x < pages.Right - frame.X - 20; x++)
                if (picture.GetPixel(x, y) is var color && color.B - color.R > 100)
                {
                    top ??= y;
                    blue.Add(new(x, y));
                }
        if (blue.Count == 0) throw new InvalidOperationException("No link is in sight.");
        blue.Sort((a, b) => a.X.CompareTo(b.X));
        var at = new Point(frame.X + blue[blue.Count / 2].X, frame.Y + top!.Value + 5);
        Screen.MovePointer(new Point(at.X - 3, at.Y));
        Thread.Sleep(600);
        Screen.MovePointer(at);
        Thread.Sleep(200);
        Mouse.Click();
        Thread.Sleep(200);
    }

    /// <summary>Presses one of the mouse's two side buttons over the page.</summary>
    public void PressSideButton(bool forward)
    {
        Mouse.Click(forward ? MouseButton.XButton2 : MouseButton.XButton1);
        Wait.UntilInputIsProcessed();
    }

    public AutomationElement[] OutlineItems() => Find("Outline")?.FindAllDescendants(by => by.ByControlType(ControlType.ListItem)) ?? [];

    /// <summary>The browser processes that have appeared since the app was started.</summary>
    public IReadOnlyCollection<int> NewBrowsers() => [.. Browsers().Except(browsersBefore)];

    private static HashSet<int> Browsers() => [.. Process.GetProcessesByName("msedgewebview2").Select(process => process.Id)];

    /// <summary>Closes the window as its close button does, and gives the exit code.</summary>
    public int Quit()
    {
        Window.Patterns.Window.Pattern.Close();
        if (!Process.WaitForExit(20_000)) throw new TimeoutException("The app did not end after its window closed.");
        return Process.ExitCode;
    }

    public void Dispose()
    {
        if (!Process.HasExited) Process.Kill(entireProcessTree: true);
        automation.Dispose();
    }
}
