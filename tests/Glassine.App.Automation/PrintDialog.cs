using System.Diagnostics;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using FlaUI.Core.Input;
using FlaUI.Core.WindowsAPI;

namespace Glassine.App.Automation;

/// <summary>
/// Windows' own print dialog, which is a program apart. It is shown only for an app that runs
/// without administrator rights: see <see cref="StandardUser"/>.
/// </summary>
public sealed class PrintDialog
{
    private readonly FlaUI.UIA3.UIA3Automation automation = new();
    private readonly string title;
    private readonly AutomationElement frame;

    /// <summary>Waits for the dialog, and for it to know how many pages there are.</summary>
    public PrintDialog(AppSession app, string document)
    {
        title = document + " - Print";
        try
        {
            frame = AppSession.WaitFor("the print dialog", Frame);
        }
        catch (TimeoutException error)
        {
            throw new TimeoutException($"{error.Message}\nWindows: {string.Join(", ", automation.GetDesktop().FindAllChildren().Select(window =>
                $"'{window.Properties.Name.ValueOrDefault}' ({window.Properties.ClassName.ValueOrDefault})"))}. Print dialogs running: {Process.GetProcessesByName("PrintDialog").Length}.");
        }
        AppSession.WaitFor("the number of pages", () => Find("TotalPageNumber") is { Name.Length: > 0 } ? this : null);
        App = app;
    }

    private AppSession App { get; }

    private AutomationElement? Frame() => automation.GetDesktop().FindFirstChild(by => by.ByClassName("ApplicationFrameWindow").And(by.ByName(title)));

    public AutomationElement? Find(string id) => frame.FindFirstDescendant(by => by.ByAutomationId(id));

    private AutomationElement Wait(string id) => AppSession.WaitFor(id, () => Find(id));

    public int PageCount => int.Parse(Wait("TotalPageNumber").Name);

    /// <summary>Picks from one of its lists.</summary>
    public void Choose(string list, string item)
    {
        var box = Wait(list);
        box.Patterns.ScrollItem.PatternOrDefault?.ScrollIntoView();
        box.Patterns.ExpandCollapse.Pattern.Expand();
        string[] seen = [];
        AutomationElement? found = null;
        try
        {
            AppSession.WaitFor($"{item} in {list}", () =>
            {
                var items = automation.GetDesktop().FindAllDescendants(by => by.ByControlType(ControlType.ListItem));
                seen = [.. items.Select(Words)];
                return found = items.FirstOrDefault(entry => Words(entry).StartsWith(item, StringComparison.Ordinal));
            });
        }
        catch (TimeoutException error)
        {
            throw new TimeoutException($"{error.Message}\nThere were: {string.Join(", ", seen)}.");
        }
        found!.Patterns.SelectionItem.Pattern.Select();
        if (box.Patterns.ExpandCollapse.Pattern.ExpandCollapseState.Value != ExpandCollapseState.Collapsed) box.Patterns.ExpandCollapse.Pattern.Collapse();
        FlaUI.Core.Input.Wait.UntilInputIsProcessed();

        // Some versions of Windows name the item, and some only the text in it.
        static string Words(AutomationElement entry) => entry.Properties.Name.ValueOrDefault?.Trim() is { Length: > 0 } name ? name
            : entry.FindFirstDescendant(by => by.ByControlType(ControlType.Text))?.Properties.Name.ValueOrDefault?.Trim() ?? "";
    }

    /// <summary>Types which pages to print, once a range of them has been chosen.</summary>
    public void TypeRange(string pages)
    {
        var field = AppSession.WaitFor("a field for the pages", () => frame.FindFirstDescendant(by => by.ByControlType(ControlType.Edit)));
        field.Focus();
        AppSession.WaitFor("the keys to go to the field", () => field.Properties.HasKeyboardFocus.ValueOrDefault ? this : null);
        Keyboard.Type(pages);
        AppSession.WaitFor(pages, () => field.Patterns.Value.Pattern.Value.ValueOrDefault == pages ? this : null);
        Keyboard.Type(VirtualKeyShort.TAB);
        FlaUI.Core.Input.Wait.UntilInputIsProcessed();
    }

    /// <summary>Waits until the page is to be seen: until something on its white is not.</summary>
    /// <returns>How long that took, in milliseconds.</returns>
    public double WaitForPreview()
    {
        var clock = Stopwatch.StartNew();
        AppSession.WaitFor("the page in the print dialog", () =>
        {
            using var picture = Screen.Capture(Wait("PreviewImage").BoundingRectangle);
            int dark = 0;
            for (int y = 10; y < picture.Height - 10; y += 2)
                for (int x = 10; x < picture.Width - 10; x += 2)
                    if (picture.GetPixel(x, y).GetBrightness() < 0.6) dark++;
            return dark > 100 ? this : null;
        });
        return clock.Elapsed.TotalMilliseconds;
    }

    public System.Drawing.Bitmap CaptureWith(AppSession app) => Screen.Capture(System.Drawing.Rectangle.Union(app.Window.BoundingRectangle, frame.BoundingRectangle));

    public void Print()
    {
        var button = Wait("PrintButton");
        AppSession.WaitFor("the Print button", () => button.IsEnabled ? this : null);
        button.Patterns.Invoke.Pattern.Invoke();
        WaitUntilGone();
    }

    /// <summary>Presses Escape in it.</summary>
    public void Escape()
    {
        AppSession.WaitFor("the keys to go to the print dialog", () => automation.FocusedElement()?.Properties.ProcessId.ValueOrDefault is { } id && id != App.Process.Id && id != Environment.ProcessId ? this : null);
        Keyboard.Type(VirtualKeyShort.ESCAPE);
        WaitUntilGone();
    }

    public void WaitUntilGone() => AppSession.WaitFor("the print dialog to go", () => Frame() is null ? this : null);
}
