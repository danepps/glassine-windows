using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Glassine.App.Automation;

/// <summary>What became of a file given to a launch while another window was closing, or did not answer.</summary>
public enum Outcome
{
    /// <summary>A window has it.</summary>
    Shown,

    /// <summary>The launch was over before the window was asked to close, which then took the file with it.</summary>
    ClosedWithTheWindow,

    /// <summary>No app is left, and none showed it.</summary>
    Lost,

    /// <summary>The launch is still running, with nothing to be seen of it.</summary>
    Hung,
}

/// <summary>Launches that come at a bad moment for the app that is running already.</summary>
public static partial class Handovers
{
    [LibraryImport("ntdll")] private static partial int NtSuspendProcess(nint process);
    [LibraryImport("user32", EntryPoint = "PostMessageW")] private static partial int PostMessage(nint window, uint message, nint first, nint second);

    private static readonly TimeSpan limit = TimeSpan.FromSeconds(25);

    /// <summary>Closes a window and gives a file to another launch at nearly the same time.</summary>
    /// <param name="after">Milliseconds from the asking to close to the launch. Less than nothing for a launch that comes first.</param>
    public static (Outcome Outcome, double Seconds) WhileClosing(string exe, string first, string second, int after, IReadOnlyDictionary<string, string> settings)
    {
        var since = DateTime.Now;
        using var app = Shown(exe, first, settings);
        nint window = app.MainWindowHandle;
        var clock = Stopwatch.StartNew();
        const int lead = 100;
        double closed = 0;
        var closing = new Thread(() =>
        {
            Until(clock, lead);
            closed = clock.Elapsed.TotalMilliseconds;
            PostMessage(window, 0x10, 0, 0); // WM_CLOSE
        });
        closing.Start();
        Until(clock, lead + after);
        using var launch = AppSession.Start(exe, second, settings);
        closing.Join();
        long asked = Environment.TickCount64 - (long)(clock.Elapsed.TotalMilliseconds - closed);
        var result = Watch(exe, since, second, launch, closed, clock);
        if (result.Item1 == Outcome.Lost) Console.WriteLine($"lost: first {app.Id}, second {launch.Id}, asked to close {asked % 100000}, launch ended {(launch.ExitTime - launch.StartTime).TotalMilliseconds:0} ms after its start: {Read(settings["TRACE"])}");
        return result;
    }

    /// <summary>Gives a file to a launch while the app that is running is held still, as one that has stopped answering.</summary>
    /// <param name="endsAfter">When the one held still is ended, or null for never.</param>
    public static (Outcome Outcome, double Seconds) WhileNotAnswering(string exe, string first, string second, TimeSpan? endsAfter, IReadOnlyDictionary<string, string> settings)
    {
        var since = DateTime.Now;
        using var app = Shown(exe, first, settings);
        try
        {
            NtSuspendProcess(app.Handle);
            var clock = Stopwatch.StartNew();
            using var launch = AppSession.Start(exe, second, settings);
            if (endsAfter is { } moment)
            {
                Thread.Sleep(moment);
                app.Kill();
            }
            return Watch(exe, since, second, launch, closed: 0, clock);
        }
        finally
        {
            if (!app.HasExited) app.Kill();
        }
    }

    private static Process Shown(string exe, string document, IReadOnlyDictionary<string, string> settings)
    {
        var app = AppSession.Start(exe, document, settings);
        AppSession.WaitFor($"the window with {Path.GetFileName(document)}", () => Shows(app, document) ? app : null);
        return app;
    }

    private static bool Shows(Process app, string document)
    {
        try
        {
            app.Refresh();
            return !app.HasExited && app.MainWindowTitle.StartsWith(Path.GetFileName(document), StringComparison.Ordinal);
        }
        catch (InvalidOperationException) { return false; } // gone between the two
    }

    /// <summary>Waits for a window with the file, in whichever process, and then ends them all.</summary>
    private static (Outcome, double) Watch(string exe, DateTime since, string document, Process launch, double closed, Stopwatch clock)
    {
        TimeSpan? empty = null;
        bool wasEarly = false;
        try
        {
            while (clock.Elapsed < limit)
            {
                var running = Running(exe, since);
                if (running.Any(app => Shows(app, document))) return (Outcome.Shown, clock.Elapsed.TotalSeconds);
                if (launch.HasExited && !wasEarly) wasEarly = closed > 0 && (launch.ExitTime - launch.StartTime).TotalMilliseconds + Begun(launch, clock) < closed;
                if (running.Length > 0) empty = null;
                else if ((empty ??= clock.Elapsed) < clock.Elapsed - TimeSpan.FromSeconds(1)) return (wasEarly ? Outcome.ClosedWithTheWindow : Outcome.Lost, clock.Elapsed.TotalSeconds);
                Thread.Sleep(5);
            }
            return (launch.HasExited ? Outcome.Lost : Outcome.Hung, clock.Elapsed.TotalSeconds);
        }
        finally
        {
            foreach (var app in Running(exe, since))
            {
                try { app.Kill(entireProcessTree: true); app.WaitForExit(); }
                catch (InvalidOperationException) { } // it has ended by itself
            }
        }
    }

    /// <summary>When a process began, by the clock of the trial.</summary>
    private static double Begun(Process launch, Stopwatch clock) => clock.Elapsed.TotalMilliseconds - (DateTime.Now - launch.StartTime).TotalMilliseconds;

    /// <summary>The processes of the build on trial, begun since the trial was. Others of the same name are somebody's own.</summary>
    private static Process[] Running(string exe, DateTime since) =>
        [.. Process.GetProcessesByName(Path.GetFileNameWithoutExtension(exe)).Where(app =>
        {
            try { return app.StartTime >= since && string.Equals(app.MainModule?.FileName, Path.GetFullPath(exe), StringComparison.OrdinalIgnoreCase); }
            catch (Exception error) when (error is InvalidOperationException or System.ComponentModel.Win32Exception) { return false; } // it has ended
        })];

    public static string Read(string path) // temporary
    {
        using var reader = new StreamReader(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
        return reader.ReadToEnd().ReplaceLineEndings(" ");
    }

    private static void Until(Stopwatch clock, double milliseconds)
    {
        while (clock.Elapsed.TotalMilliseconds is var now && now < milliseconds)
            if (milliseconds - now > 20) Thread.Sleep(1);
    }
}
