namespace Glassine.Viewer;

/// <summary>
/// Where the reader is, told by the headings and not the pages: so far below
/// the fourth heading, the one called so. Typesetting a Markdown document
/// again at another size moves every page break, and a heading survives that.
/// Follows the Mac's ReadingAnchor.
/// </summary>
/// <param name="Index">The heading's place in the outline. Titles repeat, so the nearest of the same name is wanted.</param>
/// <param name="Offset">Points below the heading, down the document.</param>
public sealed record ReadingAnchor(int Index, string Title, double Offset)
{
    /// <summary>How far short of the next heading a section that has become shorter stops the reader: about a line.</summary>
    private const double Clearance = 24;

    /// <param name="top">Points from the top of the page.</param>
    /// <param name="selectionTop">Where the outline looks for the current heading, allowing for display rounding.</param>
    /// <param name="sizes">Of the pages, in points.</param>
    /// <returns>Null above the first heading, or when there is none.</returns>
    public static ReadingAnchor? At(int page, double top, IReadOnlyList<OutlineRow> outline, IReadOnlyList<(double Width, double Height)> sizes, double? selectionTop = null)
    {
        int index = OutlineTree.IndexAt(outline, page, selectionTop ?? top);
        return index < 0 ? null : new(index, outline[index].Title, Math.Max(0, Depth(page, top, sizes) - Depth(outline[index], sizes)));
    }

    /// <summary>The same place in another version of the document.</summary>
    /// <returns>Null when the heading is not there.</returns>
    public (int Page, double Top)? In(IReadOnlyList<OutlineRow> outline, IReadOnlyList<(double Width, double Height)> sizes)
    {
        int row = Index < outline.Count && outline[Index].Title == Title ? Index
            : outline.Index().Where(entry => entry.Item.Title == Title).OrderBy(entry => Math.Abs(entry.Index - Index)).Select(entry => entry.Index).FirstOrDefault(-1);
        if (row < 0 || outline[row].Page is null) return null;
        double start = Depth(outline[row], sizes), depth = start + Offset;
        if (outline.Skip(row + 1).FirstOrDefault(entry => entry.Page is not null) is { } next)
            depth = Math.Min(depth, Math.Max(Depth(next, sizes) - Clearance, start));

        int page = 0;
        for (; page < sizes.Count - 1 && depth >= sizes[page].Height; page++) depth -= sizes[page].Height;
        return (page, Math.Min(depth, sizes[page].Height));
    }

    private static double Depth(OutlineRow row, IReadOnlyList<(double Width, double Height)> sizes) => Depth(row.Page!.Value, row.Top ?? 0, sizes);

    /// <summary>Points from the top of the document, its pages laid end to end.</summary>
    private static double Depth(int page, double top, IReadOnlyList<(double Width, double Height)> sizes) => sizes.Take(page).Sum(size => size.Height) + top;
}
