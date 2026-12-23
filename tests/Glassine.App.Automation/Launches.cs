using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace Glassine.App.Automation;

/// <summary>Times launches from outside and collects the app's own account of each.</summary>
/// <remarks>
/// 'seen' is the time from just before the process is created to the first look
/// at the screen that finds the window, or the coloured band of the page. It
/// includes everything a person waits for, plus up to one look (a few
/// milliseconds) of lateness. The app's own marks count from the creation of the
/// process and stop where XAML hands its frame to the compositor.
/// </remarks>
public static partial class Launches
{
    [LibraryImport("ntdll")] private static partial int NtSetSystemInformation(int kind, in int command, int length);
    [LibraryImport("ntdll")] private static partial int RtlAdjustPrivilege(int privilege, byte enable, byte currentThread, out byte was);

    private delegate bool WindowCallback(nint window, nint state);
    [DllImport("user32")] private static extern bool EnumWindows(WindowCallback callback, nint state);
    [DllImport("user32")] private static extern bool EnumChildWindows(nint parent, WindowCallback callback, nint state);
    [DllImport("user32", CharSet = CharSet.Unicode)] private static extern int GetWindowText(nint window, System.Text.StringBuilder text, int length);
    [LibraryImport("user32")] private static partial uint GetWindowThreadProcessId(nint window, out int process);
    [LibraryImport("user32")] private static partial int IsWindowVisible(nint window);

    public sealed record Launch(double WindowSeen, double? PageSeen, Dictionary<string, double> Marks);

    /// <summary>A launch that was still running at the limit, with no window yet.</summary>
    /// <param name="state">What it was doing.</param>
    public sealed class LateException(string state, string errors) : TimeoutException($"The launch never showed a window. Exited: False\n{state}\n{errors}")
    {
        public string State => state;
        public string Errors => errors;
    }

    /// <summary>How long a launch may take.</summary>
    public static TimeSpan Limit { get; } = TimeSpan.FromSeconds(25);

    /// <summary>Empties Windows' cache of files, so that the next launch reads the disk. Needs an administrator.</summary>
    public static bool DropFileCache()
    {
        const int memoryList = 80, flushModified = 3, purgeStandby = 4, profileSingleProcess = 13;
        if (RtlAdjustPrivilege(profileSingleProcess, 1, 0, out _) < 0) return false;
        bool done = true;
        foreach (int command in (int[])[flushModified, purgeStandby])
            done &= NtSetSystemInformation(memoryList, command, sizeof(int)) >= 0;
        Thread.Sleep(1500);
        return done;
    }

    /// <summary>Whether a process is working, waiting for the disk or waiting for something else, and the last of what it has loaded.</summary>
    public static string StateOf(Process process)
    {
        try
        {
            process.Refresh();
            var threads = process.Threads.Cast<ProcessThread>().CountBy(thread => thread.ThreadState == System.Diagnostics.ThreadState.Wait ? $"{thread.WaitReason}" : $"{thread.ThreadState}");
            var modules = process.Modules.Cast<ProcessModule>().Select(module => module.ModuleName).ToList();
            return $"{process.TotalProcessorTime.TotalMilliseconds:0} ms of processor time, {process.WorkingSet64 >> 20} MB, threads {string.Join(", ", threads.Select(count => $"{count.Value} {count.Key}"))}, {modules.Count} modules, last {string.Join(", ", modules.TakeLast(4))}";
        }
        catch (Exception error) when (error is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return $"not to be had: {error.Message}";
        }
    }

    /// <summary>Times one launch and ends it.</summary>
    /// <exception cref="LateException">It has shown no window within the limit. It is ended all the same.</exception>
    /// <exception cref="TimeoutException">It ended by itself, or showed a window and not its page.</exception>
    public static Launch Time(string exe, string? document, Dictionary<string, string> settings, TimeSpan limit)
    {
        string timeline = Path.Combine(Path.GetTempPath(), $"glassine-{Guid.NewGuid():N}.json");
        settings = new(settings) { ["TIMELINE"] = timeline };
        long start = Stopwatch.GetTimestamp();
        using var process = AppSession.Start(exe, document, settings);
        try
        {
            double? window = null, page = null;
            nint handle = 0;
            while (window is null || document is not null && page is null)
            {
                if (Stopwatch.GetElapsedTime(start) > limit || process.HasExited)
                {
                    bool ended = process.HasExited;
                    string state = string.Join("; ", [StateOf(process), .. WindowsOf(process.Id).Select(line => $"window '{line}'")]);
                    if (window is null && !ended) throw new LateException(state, AppSession.Errors());
                    throw new TimeoutException($"The launch never showed {(window is null ? "a window" : "its page")}. Exited: {ended}\n{state}\n{AppSession.Errors()}");
                }
                if (handle == 0 && (handle = VisibleWindow(process.Id)) == 0)
                {
                    Thread.Sleep(1);
                    continue;
                }
                var frame = Screen.FrameOf(handle);
                if (frame.Height < 100) continue;
                using var strip = Screen.Capture(new(frame.X + frame.Width / 2 + 40, frame.Y + 4, 1, frame.Height - 8));
                double now = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                for (int y = 0; y < strip.Height; y += 3)
                {
                    var pixel = strip.GetPixel(0, y);
                    if (window is null && !Screen.Near(pixel, 0xFF00FF, 8)) window = now;
                    if (page is null && Screen.Near(pixel, SamplePdf.Swatches[0], 6)) page = now;
                }
            }
            string marks = AppSession.WaitForFile(timeline, TimeSpan.FromSeconds(10));
            return new(window.Value, page, JsonSerializer.Deserialize<Dictionary<string, double>>(marks)!);
        }
        finally
        {
            if (!process.HasExited) process.Kill();
            process.WaitForExit();
        }
    }

    /// <summary>The words in a process's windows: what a message box from before the app proper says.</summary>
    private static List<string> WindowsOf(int process)
    {
        List<string> lines = [];
        void Add(nint window)
        {
            var text = new System.Text.StringBuilder(1000);
            GetWindowText(window, text, text.Capacity);
            if (text.Length > 0) lines.Add(text.ToString().ReplaceLineEndings(" "));
        }
        EnumWindows((window, _) =>
        {
            GetWindowThreadProcessId(window, out int owner);
            if (owner != process || IsWindowVisible(window) == 0) return true;
            Add(window);
            EnumChildWindows(window, (child, _) => { Add(child); return true; }, 0);
            return true;
        }, 0);
        return lines;
    }

    private static nint VisibleWindow(int process)
    {
        nint found = 0;
        EnumWindows((window, _) =>
        {
            GetWindowThreadProcessId(window, out int owner);
            if (owner != process || IsWindowVisible(window) == 0) return true;
            if (Screen.FrameOf(window) is { Width: > 300, Height: > 300 }) found = window;
            return found == 0;
        }, 0);
        return found;
    }
}
