namespace Glassine.Viewer;

/// <summary>A place on a page, as fractions of its width and height, so that it survives a change of zoom.</summary>
/// <param name="X">Below 0 or above 1 when the place is beside the page.</param>
/// <param name="Y">Above 1 when it is in the gap below the page.</param>
public readonly record struct PageAnchor(int Page, double X, double Y);

/// <summary>
/// Where every page of a document lies at one zoom: one column, centred, with a
/// gap around each page.
/// </summary>
/// <remarks>
/// Everything is in whole device pixels, so that a page's edges and its tiles
/// fall on the display's own grid at any display scale. The view divides by the
/// display scale only when it places things.
/// </remarks>
public sealed class PageLayout
{
    private readonly PixelRect[] pages;

    /// <param name="sizes">Each page's size in points, as displayed.</param>
    /// <param name="scale">Device pixels to the point.</param>
    /// <param name="viewportWidth">In device pixels. The column is centred in it when it is narrower.</param>
    /// <param name="gap">Device pixels around and between pages.</param>
    /// <param name="density">The display scale this is for: device pixels to the device-independent one.</param>
    public PageLayout(IReadOnlyList<(double Width, double Height)> sizes, double scale, double viewportWidth, int gap, double density = 1)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(scale);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(density);
        Scale = scale;
        Density = density;
        Gap = gap;
        pages = new PixelRect[sizes.Count];
        double widest = 0;
        foreach (var size in sizes) widest = Math.Max(widest, PageSize(size, scale).Width);
        Width = Math.Max(Math.Floor(viewportWidth), widest + 2 * gap);
        double y = gap;
        for (int index = 0; index < pages.Length; index++)
        {
            var (width, height) = PageSize(sizes[index], scale);
            pages[index] = new(Math.Floor((Width - width) / 2), y, width, height);
            y += height + gap;
        }
        Height = pages.Length == 0 ? 0 : y;
    }

    /// <summary>The layout for a window on a display.</summary>
    /// <param name="zoom">As in <see cref="ZoomLevels"/>.</param>
    /// <param name="density">The display scale.</param>
    /// <param name="viewportWidth">Device-independent pixels; and so <paramref name="gap"/>.</param>
    public static PageLayout For(IReadOnlyList<(double Width, double Height)> sizes, double zoom, double density, double viewportWidth, double gap) =>
        new(sizes, zoom * ZoomLevels.ActualSize * density, viewportWidth * density, (int)Math.Round(gap * density), density);

    /// <summary>The size of the page's image. The same rounding as <c>PdfPage.PixelSize</c>, which the tiles are cut by.</summary>
    public static (int Width, int Height) PageSize((double Width, double Height) points, double scale) =>
        (Math.Max(1, (int)Math.Round(points.Width * scale)), Math.Max(1, (int)Math.Round(points.Height * scale)));

    public double Scale { get; }

    /// <summary>
    /// The display scale it was made for. The window's own offsets are to be converted by this and not
    /// by the display's scale now, which can have changed since.
    /// </summary>
    public double Density { get; }

    public int Gap { get; }
    public double Width { get; }
    public double Height { get; }
    public int PageCount => pages.Length;

    public PixelRect this[int page] => pages[page];

    /// <summary>The page at a height, or the one above when it falls in a gap.</summary>
    public int PageAt(double y)
    {
        int low = 0, high = pages.Length - 1;
        while (low < high)
        {
            int middle = (low + high + 1) / 2;
            if (pages[middle].Y <= y) low = middle;
            else high = middle - 1;
        }
        return low;
    }

    /// <summary>The pages with any part between two heights: the first, and the one past the last.</summary>
    public (int First, int End) PagesBetween(double top, double bottom)
    {
        if (pages.Length == 0 || bottom <= top) return (0, 0);
        int first = PageAt(top);
        if (pages[first].Bottom <= top) first++;
        int end = first;
        while (end < pages.Length && pages[end].Y < bottom) end++;
        return (first, end);
    }

    /// <summary>The page the reader is on: the one with the most of the window's height, the earlier of two alike.</summary>
    public int CurrentPage(double top, double height)
    {
        var (first, end) = PagesBetween(top, top + height);
        if (first >= end) return pages.Length == 0 ? 0 : PageAt(top);
        int best = first;
        double most = -1;
        for (int page = first; page < end; page++)
        {
            double shown = Math.Min(pages[page].Bottom, top + height) - Math.Max(pages[page].Y, top);
            if (shown <= most + 0.5) continue;
            (best, most) = (page, shown);
        }
        return best;
    }

    /// <summary>The place at the top of the window, which is where the reader is taken to be: points from the top of the page.</summary>
    /// <remarks>In the gap above a page it is that page's top, since going to a page leaves the gap in sight.</remarks>
    public (int Page, double Top) PlaceAt(double top)
    {
        if (pages.Length == 0) return default;
        int page = PageAt(top);
        if (top >= pages[page].Bottom && page + 1 < pages.Length) return (page + 1, 0);
        return (page, Math.Max(0, (top - pages[page].Y) / Scale));
    }

    /// <summary>The place at the top left of the window, in points and so for a window of any size.</summary>
    public (int Page, double? Top, double? Left) SpotAt(PixelRect window)
    {
        if (pages.Length == 0) return default;
        var (page, top) = PlaceAt(window.Y);
        return (page, window.Y < pages[page].Y ? null : top, Width > window.Width + 1 ? (window.X - pages[page].X) / Scale : null);
    }

    /// <summary>Where to scroll to for a place that <see cref="SpotAt"/> gave.</summary>
    public (double X, double Y) PointAt(int page, double? top, double? left) =>
        (left is { } across ? pages[page].X + across * Scale : 0, top is { } down ? pages[page].Y + down * Scale : Scrolling.PageTop(this, page));

    /// <summary>What is at an offset of the window's, in device-independent pixels.</summary>
    public PageAnchor AnchorAtOffset(double x, double y) => AnchorAt(x * Density, y * Density);

    public PageAnchor AnchorAt(double x, double y)
    {
        if (pages.Length == 0) return default;
        int page = PageAt(y);
        var rect = pages[page];
        return new(page, (x - rect.X) / rect.Width, (y - rect.Y) / rect.Height);
    }

    public (double X, double Y) PointAt(PageAnchor anchor)
    {
        if (pages.Length == 0) return default;
        var rect = pages[Math.Clamp(anchor.Page, 0, pages.Length - 1)];
        return (rect.X + anchor.X * rect.Width, rect.Y + anchor.Y * rect.Height);
    }
}
