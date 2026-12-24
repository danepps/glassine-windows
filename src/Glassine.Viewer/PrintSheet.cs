using Glassine.Pdf;

namespace Glassine.Viewer;

/// <summary>A sheet of paper in points, upright or on its side as the reader has chosen.</summary>
/// <param name="Printable">What of it the printer can reach.</param>
public sealed record PrintPaper(double Width, double Height, (double Left, double Top, double Width, double Height) Printable);

/// <summary>
/// Where a page goes on a sheet. As on the Mac it keeps its size and is in the middle, and it is
/// turned a quarter to the left if the sheet is upright and the page is not, or the other way
/// round. What is larger than the sheet is cut off, unless the reader has it fitted.
/// </summary>
/// <param name="IsTurned">The page's top is along the left of the sheet.</param>
/// <param name="Scale">Pixels to a point of the page, for <see cref="PdfPage.Render(PdfTile, double, PdfRenderOptions?)"/>.</param>
/// <param name="Tile">What there is to be seen of the page, as it is before it is turned.</param>
/// <param name="Left">Points on the sheet; and so <paramref name="Top"/>, <paramref name="Width"/> and <paramref name="Height"/>.</param>
public sealed record PrintSheet(bool IsTurned, double Scale, PdfTile Tile, double Left, double Top, double Width, double Height)
{
    /// <summary>Sharp for text, and a sheet of Letter paper is 34 MB while it is drawn.</summary>
    public const double Finest = 300;

    /// <summary>So that a poster is not a gigabyte. It is as much as a sheet of 11 by 17 inches at 360 dots.</summary>
    private const double MostPixels = 24e6;

    private const double Inch = 72;

    /// <param name="page">Points, as displayed.</param>
    /// <param name="dots">Pixels to the inch of paper.</param>
    /// <param name="fits">Whether the page is made as large as the printer can print it whole.</param>
    public static PrintSheet Place((double Width, double Height) page, PrintPaper paper, double dots, bool fits)
    {
        dots = Math.Min(dots, Math.Sqrt(MostPixels / (paper.Width / Inch * (paper.Height / Inch))));
        bool turned = page.Width > page.Height && paper.Width < paper.Height || page.Width < page.Height && paper.Width > paper.Height;
        var (acrossPage, downPage) = turned ? (page.Height, page.Width) : page;
        var (left, top, width, height) = fits && paper.Printable is { Width: > 0, Height: > 0 } ? paper.Printable : (0, 0, paper.Width, paper.Height);
        double size = fits ? Math.Min(width / acrossPage, height / downPage) : 1;

        double scale = size * dots / Inch;
        // The room for the page's own width and height.
        var (roomAcross, roomDown) = turned ? (height, width) : (width, height);
        var (x, tileWidth) = Seen(page.Width * scale, roomAcross * dots / Inch);
        var (y, tileHeight) = Seen(page.Height * scale, roomDown * dots / Inch);
        var (shownWidth, shownHeight) = ((turned ? tileHeight : tileWidth) * Inch / dots, (turned ? tileWidth : tileHeight) * Inch / dots);
        return new(turned, scale, new(x, y, tileWidth, tileHeight), left + (width - shownWidth) / 2, top + (height - shownHeight) / 2, shownWidth, shownHeight);

        // The middle of it, if there is no room for all.
        static (int From, int Length) Seen(double whole, double room)
        {
            int length = Math.Max(1, (int)Math.Round(whole)), seen = Math.Clamp((int)Math.Ceiling(room - 1e-6), 1, length);
            return ((length - seen) / 2, seen);
        }
    }

    /// <summary>
    /// Draws what goes on the sheet: the page in its own colours with the highlights that
    /// are marked to be printed. Nothing of how it looks in the window (dark paper, what is selected or found) comes into it.
    /// </summary>
    /// <returns>Four bytes a pixel (blue, green, red, alpha), top row first, turned as it goes on the sheet.</returns>
    public (byte[] Pixels, int Width, int Height) Draw(PdfPage page)
    {
        byte[] pixels = page.Render(Tile, Scale, new PdfRenderOptions { ForPrinting = true });
        return IsTurned ? (Turned(pixels, Tile.Width, Tile.Height), Tile.Height, Tile.Width) : (pixels, Tile.Width, Tile.Height);
    }

    /// <summary>A picture turned a quarter to the left.</summary>
    internal static byte[] Turned(byte[] pixels, int width, int height)
    {
        byte[] turned = new byte[pixels.Length];
        var from = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, uint>(pixels);
        var to = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, uint>(turned);
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++) to[(width - 1 - x) * height + y] = from[y * width + x];
        return turned;
    }
}

/// <summary>Which pages the reader has asked for.</summary>
public static class PrintRange
{
    /// <summary>The pages to print, from 0, in the order asked for; one asked for twice is printed twice.</summary>
    /// <param name="ranges">First and last, from 1. None at all means every page. What the document does not have is passed over.</param>
    public static IReadOnlyList<int> Pages(IReadOnlyList<(int First, int Last)> ranges, int count) => ranges.Count == 0
        ? [.. Enumerable.Range(0, count)]
        : [.. ranges.SelectMany(range =>
        {
            int first = Math.Max(range.First, 1), last = Math.Min(range.Last, count);
            return Enumerable.Range(first - 1, Math.Max(0, last - first + 1));
        })];
}
