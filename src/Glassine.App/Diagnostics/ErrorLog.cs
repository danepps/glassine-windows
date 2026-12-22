using Microsoft.UI.Xaml;

namespace Glassine.App.Diagnostics;

/// <summary>
/// Writes every exception to a file when the harness asks. An error inside XAML
/// otherwise ends the process with a code and no message.
/// </summary>
internal static class ErrorLog
{
    private static readonly Lock gate = new();
    [ThreadStatic] private static bool writing;

    public static void Start()
    {
        if (Probe.ErrorPath is null) return;
        AppDomain.CurrentDomain.FirstChanceException += (_, e) => Write("thrown", e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Write("UNHANDLED", e.ExceptionObject);
    }

    public static void Watch(Application app)
    {
        if (Probe.ErrorPath is not null) app.UnhandledException += (_, e) => Write("UNHANDLED IN XAML", $"{e.Message}\n{e.Exception}");
    }

    public static void Note(string text)
    {
        if (Probe.ErrorPath is not null) lock (gate) File.AppendAllText(Probe.ErrorPath, text + "\n");
    }

    private static void Write(string kind, object error)
    {
        if (writing) return;
        writing = true;
        lock (gate) File.AppendAllText(Probe.ErrorPath!, $"{kind}: {error}\n{Environment.StackTrace}\n\n");
        writing = false;
    }
}
