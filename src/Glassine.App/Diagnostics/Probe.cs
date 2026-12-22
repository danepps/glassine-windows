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

    /// <summary>A file to write errors to.</summary>
    public static string? ErrorPath { get; } = Read("ERRORS");

    /// <summary>Open a window with nothing in it, to see what the framework itself costs.</summary>
    public static bool BareWindow { get; } = Read("BARE_WINDOW") == "1";

    /// <summary>A file to write the results of a scripted scroll to. The app scrolls once the document is shown.</summary>
    public static string? ScrollPath { get; } = Read("SCROLL");

    /// <summary>Which drawing surface to use: <c>win2d</c>, or images.</summary>
    public static bool Win2DSurface { get; } = Read("SURFACE") == "win2d";

    /// <summary><c>mica</c>, <c>mica-alt</c>, <c>acrylic</c>, <c>clear</c> or <c>blurred</c> behind the window.</summary>
    public static string? Backdrop { get; } = Read("BACKDROP");

    /// <summary>How solid the pages are over the backdrop, 0 to 1.</summary>
    public static double DocumentOpacity { get; } =
        double.TryParse(Read("DOCUMENT_OPACITY"), CultureInfo.InvariantCulture, out double value) ? value : 1;
}
