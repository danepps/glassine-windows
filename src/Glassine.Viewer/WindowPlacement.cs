namespace Glassine.Viewer;

/// <summary>Where the window is when it is neither maximized nor minimized.</summary>
/// <param name="X">Pixels of the screen, and so <paramref name="Y"/>. They say which display it is on.</param>
/// <param name="Width">Of the whole window, in device-independent pixels, so that it is as large to the eye at another display scale; and so <paramref name="Height"/>.</param>
/// <param name="IsMaximized">It filled the screen, and goes back to this place from there.</param>
public sealed record WindowPlacement(double X, double Y, double Width, double Height, bool IsMaximized = false)
{
    public const double DefaultWidth = 1100, DefaultHeight = 900;

    /// <summary>The least the reader can make it, as on the Mac.</summary>
    public const double LeastWidth = 480, LeastHeight = 360;

    /// <summary>A window reaches this much further than is seen of it, but for the top: Windows gives it a border there to take hold of.</summary>
    private const double Border = 8;

    /// <summary>The first time: the usual size, where Windows has put it.</summary>
    public static WindowPlacement First(double x, double y) => new(x, y, DefaultWidth, DefaultHeight);

    /// <param name="bounds">Pixels of the screen.</param>
    /// <param name="scale">Of the display it is on.</param>
    public static WindowPlacement Of(PixelRect bounds, double scale, bool isMaximized) =>
        new(bounds.X, bounds.Y, Math.Round(bounds.Width / scale, 2), Math.Round(bounds.Height / scale, 2), isMaximized);

    /// <summary>The least size in pixels on a display, which can be smaller than that itself.</summary>
    public static (int Width, int Height) Least(PixelRect area, double scale) =>
        ((int)Math.Min(LeastWidth * scale, area.Width), (int)Math.Min(LeastHeight * scale, area.Height));

    /// <summary>Its bounds in whole pixels, with all of it on the display.</summary>
    /// <param name="area">What the taskbar leaves of the display, in pixels of the screen.</param>
    /// <param name="scale">The display's.</param>
    public PixelRect On(PixelRect area, double scale)
    {
        double border = Math.Round(Border * scale);
        var (leastWidth, leastHeight) = Least(area, scale);
        double width = Math.Clamp(Math.Round((Width > 0 ? Width : DefaultWidth) * scale), leastWidth, area.Width + 2 * border);
        double height = Math.Clamp(Math.Round((Height > 0 ? Height : DefaultHeight) * scale), leastHeight, area.Height + border);
        return new(Math.Clamp(Math.Round(X), area.X - border, area.Right + border - width),
            Math.Clamp(Math.Round(Y), area.Y, area.Bottom + border - height), width, height);
    }
}
