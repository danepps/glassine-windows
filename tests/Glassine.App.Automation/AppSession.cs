using System.Diagnostics;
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

    public AppSession(string exe, string? document = null, IReadOnlyDictionary<string, string>? settings = null)
    {
        Process = Start(exe, document, settings);
        Window = WaitFor("the window", () => FindWindow());
        Window.Move(40, 20); // so that all of it is on the screen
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
    public static Process Start(string exe, string? document, IReadOnlyDictionary<string, string>? settings)
    {
        var start = new ProcessStartInfo(exe) { UseShellExecute = false };
        if (document is not null) start.ArgumentList.Add(document);
        start.Environment["GLASSINE_ERRORS"] = Path.Combine(Path.GetTempPath(), "glassine-errors.txt");
        File.Delete(start.Environment["GLASSINE_ERRORS"]!);
        foreach (var (name, value) in settings ?? new Dictionary<string, string>()) start.Environment["GLASSINE_" + name] = value;
        return Process.Start(start)!;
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
        throw new TimeoutException($"Waited too long for {what()}.\n{Errors()}");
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
        WaitFor(() => $"{what} (found '{Text(automationId)}', message '{Text("Message")}')", () => wanted(Text(automationId)) ? this : null);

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
        // With the mouse: asking by accessibility leaves the menu open. On GitHub's
        // machines the first click in any menu but the first is lost, whatever the
        // item and however long the wait. Not explained; look for it on a real PC.
        for (int click = 1; ; click++)
        {
            Click(entry);
            Thread.Sleep(500);
            if (Window.FindFirstDescendant(by => by.ByName(item)) is null) return;
            if (click == 2) throw new InvalidOperationException($"'{item}' did not answer to two clicks.");
            Console.WriteLine($"'{item}' did not answer to the first click.");
        }
    }

    /// <summary>Goes to the element, stops there as a hand would, and clicks. A press that comes with the move can be lost.</summary>
    private static void Click(AutomationElement element)
    {
        var bounds = element.BoundingRectangle;
        Mouse.Position = new(bounds.X + bounds.Width / 2 - 3, bounds.Y + bounds.Height / 2);
        Thread.Sleep(100);
        Mouse.MoveBy(3, 0);
        Thread.Sleep(200);
        Mouse.Click();
    }

    public void Press(VirtualKeyShort key, params VirtualKeyShort[] with)
    {
        Window.SetForeground();
        using (Keyboard.Pressing(with)) Keyboard.Press(key);
        Wait.UntilInputIsProcessed();
    }

    /// <summary>Turns the wheel over the middle of the pages.</summary>
    public void Wheel(double notches, bool control = false)
    {
        var frame = Screen.FrameOf(Window.Properties.NativeWindowHandle.Value);
        Mouse.Position = new(frame.X + frame.Width * 2 / 3, frame.Y + frame.Height / 2);
        VirtualKeyShort[] with = control ? [VirtualKeyShort.CONTROL] : [];
        Wait.UntilInputIsProcessed();
        using (Keyboard.Pressing(with))
        {
            Mouse.Scroll(notches);
            Thread.Sleep(150); // XAML looks at the keys when it gets to the wheel, not as they were when it turned
        }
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
