using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using Glassine.App.Viewing;
using Microsoft.UI.Xaml.Media;

namespace Glassine.App.Diagnostics;

/// <summary>
/// Scrolls through the document at a steady speed and records how the
/// interface's thread kept up, for comparing drawing surfaces.
/// </summary>
/// <remarks>
/// It sees the time between the frames XAML draws, the time spent in the view
/// for each, and how much of the page was still blank. It does not see frames
/// dropped later, by the compositor or the display.
/// </remarks>
internal sealed partial class ScrollProbe
{
    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryCounters
    {
        public uint Size, PageFaults;
        public nuint PeakWorkingSet, WorkingSet, PeakPagedPool, PagedPool, PeakNonPagedPool, NonPagedPool, PagefileUsage, PeakPagefileUsage, PrivateUsage;
    }

    [LibraryImport("kernel32")] private static partial int K32GetProcessMemoryInfo(nint process, out MemoryCounters counters, uint size);
    [LibraryImport("kernel32")] private static partial nint GetCurrentProcess();

    private readonly PdfView view;
    private readonly string path;
    private readonly List<double> frames = [], updates = [], bare = [];
    private readonly Stopwatch clock = new();
    private double last, position, peak;
    private readonly double before = PrivateMegabytes();

    /// <summary>Device-independent pixels a second: about three screens.</summary>
    private const double Speed = 2400, Seconds = 12;

    private ScrollProbe(PdfView view, string path)
    {
        this.view = view;
        this.path = path;
    }

    public static void Run(PdfView view, string path)
    {
        var probe = new ScrollProbe(view, path);
        probe.clock.Start();
        CompositionTarget.Rendering += probe.OnRendering;
    }

    private static double PrivateMegabytes()
    {
        K32GetProcessMemoryInfo(GetCurrentProcess(), out var counters, (uint)Marshal.SizeOf<MemoryCounters>());
        return counters.PrivateUsage / 1048576.0;
    }

    private void OnRendering(object? sender, object e)
    {
        double now = clock.Elapsed.TotalSeconds;
        if (last > 0) frames.Add((now - last) * 1000);
        last = now;
        bare.Add(view.BareShare);
        if (frames.Count % 30 == 0) peak = Math.Max(peak, PrivateMegabytes());
        if (now < Seconds)
        {
            position = now * Speed;
            view.ScrollToTop(position);
            updates.Add(view.LastUpdateMilliseconds);
            return;
        }
        CompositionTarget.Rendering -= OnRendering;
        File.WriteAllText(path, string.Create(CultureInfo.InvariantCulture, $$"""
            {"frames":{{frames.Count}},"frameMedian":{{At(frames, 0.5):0.00}},"frame95":{{At(frames, 0.95):0.00}},"frame99":{{At(frames, 0.99):0.00}},"frameWorst":{{frames.Max():0.0}},
             "updateMedian":{{At(updates, 0.5):0.00}},"update95":{{At(updates, 0.95):0.00}},"updateWorst":{{updates.Max():0.0}},
             "bareMean":{{bare.Average():0.000}},"framesWithBare":{{bare.Count(share => share > 0.001)}},
             "tilesDrawn":{{view.TilesDrawn}},"tileMilliseconds":{{view.MeanTileMilliseconds:0.00}},
             "privateBefore":{{before:0.0}},"privatePeak":{{peak:0.0}},"privateAfter":{{PrivateMegabytes():0.0}},"scrolled":{{position:0}}}
            """));
    }

    private static double At(List<double> values, double share)
    {
        if (values.Count == 0) return 0;
        List<double> sorted = [.. values.Order()];
        return sorted[(int)(share * (sorted.Count - 1))];
    }
}
