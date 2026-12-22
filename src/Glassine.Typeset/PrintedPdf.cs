using Glassine.Core;
using Glassine.Markdown;
using Glassine.Pdf;

namespace Glassine.Typeset;

/// <summary>
/// Finishes a file Chromium printed. Takes the headings' places out of it with
/// the links that marked them, writes those as an outline, and puts right
/// where the internal links lead.
/// </summary>
internal static class PrintedPdf
{
    private const string OutlineScheme = "glassine-outline://";

    /// <summary>The Mac's gap above a heading that the outline jumps to.</summary>
    private const double HeadingClearance = 4;

    /// <param name="layout">As printed, which is not always as asked.</param>
    public static TypesetResult Finish(byte[] printed, MarkdownLayout layout, IReadOnlyList<MarkdownHeading> headings,
        TypesetOptions options, PageAddress address)
    {
        try
        {
            using var document = PdfDocument.Open(printed);
            var heights = document.ReadPageSizes().Select(size => size.Height).ToArray();
            var found = new Dictionary<int, (int Page, double Top)>();
            var links = new List<(int Page, PdfRect Bounds, PdfPoint Stored, int Target)>();
            var isMarked = false;
            foreach (var page in document.Pages)
            {
                var remove = new List<int>();
                foreach (var (index, link) in page.ReadLinkAnnotations())
                {
                    if (link.Target.Address is { } uri)
                    {
                        if (uri.StartsWith(OutlineScheme, StringComparison.OrdinalIgnoreCase))
                        {
                            remove.Add(index);
                            // The topmost one counts, as on the Mac.
                            if (int.TryParse(uri[OutlineScheme.Length..].TrimEnd('/'), out var ordinal)
                                && (!found.TryGetValue(ordinal, out var best) || (best.Page == page.Index && link.Bounds.MaxY > best.Top)))
                                found[ordinal] = (page.Index, link.Bounds.MaxY);
                        }
                        else if (address.IsPrivate(uri)) remove.Add(index);
                    }
                    else if (link.Target.Destination is { Y: { } y } place)
                    {
                        links.Add((page.Index, link.Bounds, new(place.X ?? 0, y), place.PageIndex));
                    }
                }
                page.RemoveAnnotations(remove);
                isMarked |= remove.Count > 0;
            }

            var margins = layout == MarkdownLayout.Continuous ? default : options.Margins;
            PdfPoint Correct(int page, PdfPoint stored) => Corrected(stored, heights[page], margins, options.Scale);
            var outline = Outline(headings, found, heights[0]);
            var finished = PdfPostProcessor.Finish(isMarked ? document.ToBytes() : printed,
                [.. outline.Select(entry => new PdfOutlineEntry(entry.Level, entry.Text, new(entry.PageIndex, 0, entry.Y)))], Correct, mendText: true);
            return new(finished.Bytes, heights.Length, outline,
                [.. links.Select(link => new InternalLink(link.Page, link.Bounds, link.Target, Correct(link.Target, link.Stored).Y))])
            {
                Layout = layout,
                Problem = finished.Problem,
            };
        }
        catch (PdfException e)
        {
            throw new TypesetException(TypesetFailure.PrintFailed, "The browser produced a PDF that could not be read.", e);
        }
    }

    /// <summary>
    /// Chromium writes a destination as if the page had no margin and no
    /// scale. Both are measured from the page's top left.
    /// </summary>
    internal static PdfPoint Corrected(PdfPoint stored, double pageHeight, PageMargins margins, double scale) =>
        new(margins.Left + stored.X * scale, pageHeight - (margins.Top + (pageHeight - stored.Y) * scale));

    /// <summary>
    /// The Mac's <c>MarkdownDocumentModel.applyOutline</c>: a heading with no
    /// marker in the file goes where the one before it did, and to the top of
    /// the document if it is the first.
    /// </summary>
    internal static IReadOnlyList<OutlineEntry> Outline(IReadOnlyList<MarkdownHeading> headings,
        IReadOnlyDictionary<int, (int Page, double Top)> found, double firstPageHeight)
    {
        var entries = new List<OutlineEntry>(headings.Count);
        (int Page, double Y) at = (0, firstPageHeight);
        foreach (var heading in headings)
        {
            if (found.TryGetValue(heading.Ordinal, out var hit)) at = (hit.Page, hit.Top + HeadingClearance);
            entries.Add(new(heading.Level, heading.Text, heading.Ordinal, at.Page, at.Y));
        }
        return entries;
    }
}
