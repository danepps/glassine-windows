using Glassine.Core;
using Glassine.Pdf;

namespace Glassine.Viewer;

/// <summary>A place on a page, in the page's own space.</summary>
public readonly record struct PagePoint(int Page, PdfPoint Point);

/// <summary>The way between a page's own space and the laid-out document.</summary>
public static class PagePlaces
{
    /// <summary>The place on a page shown at a point of the layout, which can be beside the page or in the gap below it.</summary>
    public static PagePoint PointAt(this PageLayout layout, int page, PdfPageGeometry geometry, double x, double y)
    {
        var sheet = layout[page];
        return new(page, geometry.ToPage(new PdfPoint(
            (x - sheet.X) * geometry.DisplayWidth / sheet.Width, (y - sheet.Y) * geometry.DisplayHeight / sheet.Height)));
    }

    /// <summary>Where a rectangle of a page is in the layout, out to whole pixels.</summary>
    public static PixelRect RectOf(this PageLayout layout, int page, PdfPageGeometry geometry, PdfRect rect)
    {
        var sheet = layout[page];
        var shown = geometry.ToDisplay(rect);
        double across = sheet.Width / geometry.DisplayWidth, down = sheet.Height / geometry.DisplayHeight;
        double left = Math.Floor(sheet.X + shown.MinX * across), top = Math.Floor(sheet.Y + shown.MinY * down);
        return new(left, top, Math.Ceiling(sheet.X + shown.MaxX * across) - left, Math.Ceiling(sheet.Y + shown.MaxY * down) - top);
    }

    /// <summary>The selection rectangles needed near the window. Select All can reuse the page's printed lines as it scrolls.</summary>
    public static IReadOnlyList<PixelRect> SelectionIn(this PageLayout layout, PdfPageText text, PdfPageGeometry geometry, TextRange range, PixelRect area)
    {
        var lines = range.Location == 0 && range.End == text.Text.Length ? text.Lines : text.LinesIn(range);
        return Parted(lines.Where(line => !line.Bounds.IsEmpty)
            .Select(line => layout.RectOf(text.PageIndex, geometry, line.Bounds))
            .Where(rect => !rect.Intersect(area).IsEmpty));
    }

    /// <summary>What some rectangles have in common with others.</summary>
    public static IEnumerable<PixelRect> Shared(IEnumerable<PixelRect> rects, IReadOnlyCollection<PixelRect> others) =>
        rects.SelectMany(rect => others.Select(rect.Intersect)).Where(both => !both.IsEmpty);

    /// <summary>
    /// The rectangles of lines that follow one another, with what two of them
    /// share divided between them, so that a translucent colour is not laid
    /// twice where lines are set close.
    /// </summary>
    public static IReadOnlyList<PixelRect> Parted(IEnumerable<PixelRect> lines)
    {
        List<PixelRect> parted = [];
        foreach (var line in lines)
        {
            var rest = line;
            if (parted.Count > 0 && parted[^1] is var above && !above.Intersect(line).IsEmpty && line.Y > above.Y + above.Height / 2)
            {
                double middle = Math.Round((above.Bottom + line.Y) / 2);
                parted[^1] = above with { Height = middle - above.Y };
                rest = line with { Y = middle, Height = line.Bottom - middle };
            }
            parted.Add(rest);
        }
        return parted;
    }
}
