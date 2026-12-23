using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Windows.AppLifecycle;
using Windows.ApplicationModel.Activation;

namespace Glassine.App.Services;

/// <summary>
/// One running app for each reader. A second launch hands its files to the
/// first and ends. The app is known by its settings file, so one that the
/// harness gives settings of its own is on its own.
/// </summary>
internal static partial class SingleInstance
{
    private static readonly Lock gate = new();
    private static readonly List<IReadOnlyList<string>> waiting = [];
    private static Action<IReadOnlyList<string>>? receiver;

    /// <summary>Hands over to the app that is running already, if one is.</summary>
    /// <param name="files">What this launch was given, as it was given.</param>
    /// <returns>Whether it did, and this one is to end.</returns>
    public static bool HandOver(string settingsPath, string[] files)
    {
        var first = AppInstance.FindOrRegisterForKey(Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(settingsPath.ToUpperInvariant()))));
        if (first.IsCurrent)
        {
            first.Activated += (_, e) => Receive(FilesOf(e));
            return false;
        }
        if (files.Any(file => !Path.IsPathFullyQualified(file)))
        {
            // The other app gets the words of this launch and not the folder they count from. So launch again with whole paths.
            Process.Start(Environment.ProcessPath!, files.Select(Path.GetFullPath)).Dispose();
            return true;
        }
        AllowSetForegroundWindow((int)first.ProcessId);
        // On a thread of another kind: this one would have to go on taking messages meanwhile.
        Task.Run(async () => await first.RedirectActivationToAsync(AppInstance.GetCurrent().GetActivatedEventArgs())).Wait();
        return true;
    }

    /// <summary>What Windows opened a packaged app with, which need not be in its arguments.</summary>
    public static string[] FilesOfThisLaunch() => FilesOf(AppInstance.GetCurrent().GetActivatedEventArgs());

    /// <summary>From now on another launch starts an app of its own, since this one is about to end.</summary>
    public static void Leave() => AppInstance.GetCurrent().UnregisterKey();

    /// <param name="receive">Called on any thread, also for what has come already.</param>
    public static void Listen(Action<IReadOnlyList<string>> receive)
    {
        lock (gate)
        {
            receiver = receive;
            foreach (var files in waiting) receive(files);
            waiting.Clear();
        }
    }

    private static void Receive(IReadOnlyList<string> files)
    {
        lock (gate)
        {
            if (receiver is null) waiting.Add(files);
            else receiver(files);
        }
    }

    private static string[] FilesOf(AppActivationArguments? activation) => activation?.Data switch
    {
        IFileActivatedEventArgs opened => [.. opened.Files.Select(file => file.Path)],
        ILaunchActivatedEventArgs launched => FilesIn(launched.Arguments),
        _ => [],
    };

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
            return [.. found.Where(Path.IsPathFullyQualified)];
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
