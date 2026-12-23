namespace Glassine.Viewer;

/// <summary>The zoom, where 1 shows a page at its printed size: 96 device-independent pixels to the inch.</summary>
public static class ZoomLevels
{
    /// <summary>Device-independent pixels to the point at a zoom of 1.</summary>
    public const double ActualSize = 96.0 / 72.0;

    public const double Least = 0.1, Most = 8;

    private static readonly double[] steps =
        [0.1, 0.25, 0.33, 0.5, 0.67, 0.75, 0.8, 0.9, 1, 1.1, 1.25, 1.5, 1.75, 2, 2.5, 3, 4, 5, 6, 8];

    public static IReadOnlyList<double> Steps => steps;

    public static double Clamp(double zoom) => double.IsNaN(zoom) ? 1 : Math.Clamp(zoom, Least, Most);

    /// <summary>The next step up. A zoom within half a percent of a step counts as being on it.</summary>
    public static double In(double zoom)
    {
        foreach (double step in steps)
            if (step > zoom * 1.005) return step;
        return Most;
    }

    public static double Out(double zoom)
    {
        for (int index = steps.Length - 1; index >= 0; index--)
            if (steps[index] < zoom * 0.995) return steps[index];
        return Least;
    }

    /// <summary>Ctrl and the wheel: a tenth more or less for each notch, and smoothly for a touchpad's smaller moves.</summary>
    /// <param name="wheelDelta">As Windows gives it: 120 to the notch, positive away from the user.</param>
    public static double ByWheel(double zoom, int wheelDelta) => Clamp(zoom * Math.Pow(1.1, wheelDelta / 120.0));

    /// <summary>The zoom at which the widest page and the gap on either side just fill the window.</summary>
    /// <param name="viewportWidth">Device-independent pixels.</param>
    /// <param name="gap">Device-independent pixels.</param>
    public static double FitWidth(IReadOnlyList<(double Width, double Height)> sizes, double viewportWidth, double gap)
    {
        double widest = 0;
        foreach (var (width, _) in sizes) widest = Math.Max(widest, width);
        double room = viewportWidth - 2 * gap;
        return widest <= 0 || room <= 0 ? 1 : Clamp(room / (widest * ActualSize));
    }
}
