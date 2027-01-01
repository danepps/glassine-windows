using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Windows.AppLifecycle;
using Windows.ApplicationModel.Activation;

namespace Glassine.App.Services;

/// <summary>
/// One running app for each reader. A second launch hands its files to the
/// first and ends, or opens them itself if the first does not take them. The app is known by its settings file, so one that the
/// harness gives settings of its own is on its own.
/// </summary>
internal static partial class SingleInstance
{
    /// <summary>How long a launch waits for the app that is running, which answers in a few milliseconds, before it opens its files itself.</summary>
    private static readonly TimeSpan patience = TimeSpan.FromSeconds(5);

    private static readonly Lock gate = new();
    private static readonly List<IReadOnlyList<string>> waiting = [];
    private static Action? arrived;
    private static bool hasLeft;

    /// <summary>Hands over to the app that is running already, if one is and it answers.</summary>
    /// <param name="files">What this launch was given, as it was given.</param>
    /// <returns>Whether it did, and this one is to end. If not, this one is an app like any other, though
    /// after waiting in vain not the one that later launches find.</returns>
    public static bool HandOver(string settingsPath, string[] files)
    {
        string key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(settingsPath.ToUpperInvariant())));
        var clock = Stopwatch.StartNew();
        try
        {
            for (; clock.Elapsed < patience; Thread.Sleep(20))
            {
                var first = AppInstance.FindOrRegisterForKey(key);
                if (first is null) continue; // it ended between the two questions this asks
                if (first.IsCurrent)
                {
                    first.Activated += (_, e) => Receive(FilesOf(e));
                    return false;
                }
                if (files.Any(file => !Path.IsPathFullyQualified(file)))
                {
                    // The other app gets the words of this launch and not the folder they count from. So launch again with whole paths.
                    Launch(files.Select(Path.GetFullPath));
                    return true;
                }
                if (Give(first, patience - clock.Elapsed)) return true;
            }
        }
        catch (Exception error) when (error is COMException or UnauthorizedAccessException or ArgumentException or InvalidOperationException or Win32Exception)
        {
            // An app that cannot be reached, such as an administrator's, is as good as none.
        }
        return false;
    }

    /// <summary>
    /// The other app may end before it answers, or not answer at all. The
    /// Windows App SDK would wait for ever, in a process with nothing to be seen.
    /// </summary>
    private static bool Give(AppInstance first, TimeSpan limit)
    {
        using var app = Process.GetProcessById((int)first.ProcessId);
        AllowSetForegroundWindow(app.Id);
        // On a thread of another kind: this one would have to go on taking messages meanwhile.
        var giving = Task.Run(async () => await first.RedirectActivationToAsync(AppInstance.GetCurrent().GetActivatedEventArgs()));
        Task.WaitAny([giving, app.WaitForExitAsync()], limit);
        return giving.IsCompletedSuccessfully;
    }

    private static void Launch(IEnumerable<string> files)
    {
        using var app = Process.Start(Environment.ProcessPath!, files);
        AllowSetForegroundWindow(app.Id);
    }

    /// <summary>Packaged activations can have arguments of their own that are not file names.</summary>
    public static string[] FilesOfThisLaunch(string[] args) => FilesOf(AppInstance.GetCurrent().GetActivatedEventArgs(), args);

    /// <summary>
    /// The window has closed. From now on another launch starts an app of its
    /// own, and what has been handed over and not opened goes to a new one too.
    /// On the thread that began the app, which holds the key.
    /// </summary>
    public static void Leave()
    {
        AppInstance.GetCurrent().UnregisterKey();
        lock (gate) hasLeft = true;
        foreach (var files in Take()) Launch(files);
    }

    /// <param name="tell">Called on any thread when there is something to <see cref="Take"/>, also for what has come already.</param>
    public static void Listen(Action tell)
    {
        lock (gate) arrived = tell;
        tell();
    }

    /// <summary>What other launches have handed over since this was last asked: the files of each, or none for one that had none.</summary>
    public static List<IReadOnlyList<string>> Take()
    {
        lock (gate)
        {
            List<IReadOnlyList<string>> taken = [.. waiting];
            waiting.Clear();
            return taken;
        }
    }

    private static void Receive(IReadOnlyList<string> files)
    {
        Action? tell;
        bool late;
        lock (gate)
        {
            tell = arrived;
            late = hasLeft;
            if (!late) waiting.Add(files);
        }
        if (late) Launch(files); // it found this app a moment before it left
        else tell?.Invoke();
    }

    private static string[] FilesOf(AppActivationArguments? activation, string[]? args = null) => activation?.Data switch
    {
        IFileActivatedEventArgs opened => [.. opened.Files.Select(file => file.Path).Where(Path.IsPathFullyQualified)],
        IProtocolActivatedEventArgs protocol => FromProtocol(protocol.Uri?.OriginalString),
        _ when args is { Length: > 0 } => FromArguments(args),
        ILaunchActivatedEventArgs launched => FilesIn(launched.Arguments),
        _ => [],
    };

    private static string[] FromProtocol(string? address) =>
        address is not null && Core.GlassineUrl.DocumentToOpen(address) is { } path ? [path] : [];

    private static string[] FromArguments(string[] args)
    {
        // Some launches supply the URL as a command-line argument. A URL must stand alone.
        if (!args.Any(arg => arg.StartsWith(Core.GlassineUrl.Scheme + ":", StringComparison.OrdinalIgnoreCase))) return args;
        return args is [var address] ? FromProtocol(address) : [];
    }

    /// <summary>A command line, which may begin with the app itself.</summary>
    private static unsafe string[] FilesIn(string line)
    {
        if (string.IsNullOrWhiteSpace(line)) return []; // which would be read as this app's own
        char** words = CommandLineToArgv(line, out int count);
        if (words is null) return [];
        try
        {
            List<string> found = [];
            for (int index = 0; index < count; index++) found.Add(new(words[index]));
            if (found is [var app, ..] && Path.GetFileNameWithoutExtension(app).Equals(Path.GetFileNameWithoutExtension(Environment.ProcessPath), StringComparison.OrdinalIgnoreCase)
                && !Core.LinkPolicy.CanOpen(app)) found.RemoveAt(0);
            return [.. FromArguments([.. found]).Where(Path.IsPathFullyQualified)];
        }
        finally
        {
            LocalFree((nint)words);
        }
    }

    [LibraryImport("shell32", EntryPoint = "CommandLineToArgvW", StringMarshalling = StringMarshalling.Utf16)]
    private static unsafe partial char** CommandLineToArgv(string line, out int count);

    [LibraryImport("kernel32")] private static partial nint LocalFree(nint memory);

    [LibraryImport("user32")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AllowSetForegroundWindow(int process);
}
