using System.Globalization;
using Glassine.Viewer;
using Microsoft.UI.Xaml;

namespace Glassine.App.Diagnostics;

/// <summary>
/// Writes the error that ends the app to a file, since Windows shows neither it
/// nor any message, and the few it gets over that should not have come about.
/// When the harness asks, writes every exception.
/// </summary>
internal static class ErrorLog
{
    private static readonly Lock gate = new();
    [ThreadStatic] private static bool writing;

    public static BuildStamp Build => BuildStamp.Of(typeof(ErrorLog).Assembly);

    /// <summary>The file, which is there only once something has been written.</summary>
    public static string Location { get; } = Path.GetFullPath(Probe.ErrorPath
        ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Glassine", "errors.log"));

    public static void Start()
    {
        if (Probe.ErrorPath is not null) AppDomain.CurrentDomain.FirstChanceException += (_, e) => Write("thrown", e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Write("UNHANDLED", e.ExceptionObject);
    }

    public static void Watch(Application app) => app.UnhandledException += (_, e) => Write("UNHANDLED IN XAML", $"{e.Message}\n{e.Exception}");

    /// <summary>An error that did not end the app, and should not have come about.</summary>
    public static void Caught(string where, Exception error) => Write($"caught in {where}", error);

    public static void Note(string text)
    {
        if (Probe.ErrorPath is not null) lock (gate) File.AppendAllText(Location, text + "\n");
    }

    private static void Write(string kind, object error)
    {
        if (writing) return;
        writing = true;
        try
        {
            string when = DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss zzz", CultureInfo.InvariantCulture);
            lock (gate)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Location)!);
                File.AppendAllText(Location, $"{when}, {Build.Text.ReplaceLineEndings(", ")}\n{kind}: {error}\n{Environment.StackTrace}\n\n");
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Nowhere to say so.
        }
        finally
        {
            writing = false;
        }
    }
}
