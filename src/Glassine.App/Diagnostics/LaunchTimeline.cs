using System.Collections.Concurrent;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.UI.Xaml.Media;

namespace Glassine.App.Diagnostics;

/// <summary>
/// When each step of a launch happened, in milliseconds from the moment Windows
/// created the process. Costs a clock reading a step, and writes nothing unless
/// the harness asks.
/// </summary>
/// <remarks>
/// A frame is timed when XAML has handed it to the compositor
/// (<c>CompositionTarget.Rendered</c>). The compositor puts it on screen after
/// that, normally at the next refresh or the one after, which is not included.
/// </remarks>
internal static partial class LaunchTimeline
{
    [LibraryImport("kernel32")] private static partial nint GetCurrentProcess();
    [LibraryImport("kernel32")] private static partial int GetProcessTimes(nint process, out long created, out long exited, out long kernel, out long user);
    [LibraryImport("kernel32")] private static partial void GetSystemTimePreciseAsFileTime(out long time);

    private static readonly ConcurrentQueue<(string Name, long Time)> marks = new();

    private static long Now
    {
        get
        {
            GetSystemTimePreciseAsFileTime(out long now);
            return now;
        }
    }

    public static void Mark(string name)
    {
        if (Environment.GetEnvironmentVariable("GLASSINE_TRACE") is { Length: > 0 } trace) // temporary
        {
            GetProcessTimes(GetCurrentProcess(), out long created, out _, out _, out _);
            lock (marks)
            {
                using var stream = new FileStream(trace, FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
                stream.Write(Encoding.UTF8.GetBytes(FormattableString.Invariant($"{name}@{(Now - created) / 10_000.0:0}/{Environment.ProcessId}/{Environment.TickCount64 % 100000}\n")));
            }
        }
        if (Probe.TimelinePath is not null) marks.Enqueue((name, Now));
    }

    /// <summary>Marks the next frame drawn. Call on the interface's thread.</summary>
    public static void MarkFrame(string name, bool thenWrite)
    {
        if (Probe.TimelinePath is null) return;
        CompositionTarget.Rendered += OnRendered;

        void OnRendered(object? sender, RenderedEventArgs e)
        {
            CompositionTarget.Rendered -= OnRendered;
            Mark(name);
            if (thenWrite) Write();
        }
    }

    public static void MarkFirstFrame(bool thenWrite) => MarkFrame("first frame", thenWrite);

    private static void Write()
    {
        GetProcessTimes(GetCurrentProcess(), out long created, out _, out _, out _);
        var text = new StringBuilder("{");
        foreach (var (name, time) in marks)
            text.Append(text.Length > 1 ? "," : "").Append(CultureInfo.InvariantCulture, $"\"{name}\":{(time - created) / 10_000.0:0.0}");
        Finished.Write(Probe.TimelinePath!, text.Append('}').ToString());
    }
}
