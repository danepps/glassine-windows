using System.Globalization;

namespace Glassine.App.Diagnostics;

/// <summary>
/// Switches for the measuring harness (tests/Glassine.App.Automation), read
/// from the environment. A reader never sets any.
/// </summary>
internal static class Probe
{
    private static string? Read(string name) => Environment.GetEnvironmentVariable("GLASSINE_" + name) is { Length: > 0 } value ? value : null;

    /// <summary>A file to write the launch's timings to.</summary>
    public static string? TimelinePath { get; } = Read("TIMELINE");

    /// <summary>A file to write every exception to, in place of the reader's log.</summary>
    public static string? ErrorPath { get; } = Read("ERRORS");

    /// <summary>The settings file to use in place of the reader's.</summary>
    public static string? SettingsPath { get; } = Read("SETTINGS");

    /// <summary>
    /// A file to write down what would be handed to Windows (web addresses, and
    /// files to show in File Explorer) in place of handing it over.
    /// </summary>
    public static string? HandoverPath { get; } = Read("HANDOVER");

    /// <summary>A file to write down what is seen of the files that are open: see <see cref="FollowLog"/>.</summary>
    public static string? FollowPath { get; } = Read("FOLLOW");

    /// <summary>A file to list what the window has taken from other launches in, as it opens it.</summary>
    public static string? TakenPath { get; } = Read("TAKEN");

    /// <summary>A file to write down how printing goes in.</summary>
    public static string? PrintPath { get; } = Read("PRINT");

    /// <summary>Adds a line to <see cref="PrintPath"/>, if there is one.</summary>
    public static void Printing(string what)
    {
        if (PrintPath is null) return;
        lock (typeof(Probe)) File.AppendAllText(PrintPath, $"{DateTime.Now:HH:mm:ss.fff} {what}\n");
    }

    /// <summary>Open a window with nothing in it, to see what the framework itself costs.</summary>
    public static bool BareWindow { get; } = Read("BARE_WINDOW") == "1";

    /// <summary>A file to write the results of a scripted scroll to. The app scrolls once the document is shown.</summary>
    public static string? ScrollPath { get; } = Read("SCROLL");

    /// <summary><c>mica</c>, <c>mica-alt</c>, <c>acrylic</c>, <c>clear</c> or <c>blurred</c> behind the window.</summary>
    public static string? Backdrop { get; } = Read("BACKDROP");

    /// <summary>How solid the pages are over the backdrop, 0 to 1.</summary>
    public static double DocumentOpacity { get; } =
        double.TryParse(Read("DOCUMENT_OPACITY"), CultureInfo.InvariantCulture, out double value) ? value : 1;
}
