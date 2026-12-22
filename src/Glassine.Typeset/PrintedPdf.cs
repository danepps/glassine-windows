using System.Text;
using Glassine.Core;
using Glassine.Markdown;

namespace Glassine.Typeset;

/// <summary>
/// Reads the outline and the internal links out of a file Chromium printed,
/// and takes out the links that only served the typesetter.
/// </summary>
internal static unsafe class PrintedPdf
{
    private const string OutlineScheme = "glassine-outline://";

    /// <summary>The Mac's gap above a heading that the outline jumps to.</summary>
    private const double HeadingClearance = 4;

    public static TypesetResult Read(byte[] printed, IReadOnlyList<MarkdownHeading> headings, TypesetOptions options, PageAddress address)
    {
        lock (Pdfium.Gate)
        fixed (byte* data = printed)
        {
            var document = Pdfium.FPDF_LoadMemDocument64(data, (nuint)printed.Length, null);
            if (document == 0) throw Unreadable();
            try
            {
                var count = Pdfium.FPDF_GetPageCount(document);
                if (count <= 0) throw Unreadable();

                var found = new Dictionary<int, (int Page, double Top)>();
                var links = new List<(int Page, PdfRect Bounds, int Target, double StoredY)>();
                var heights = new double[count];
                var removed = false;
                for (var index = 0; index < count; index++)
                {
                    var page = Pdfium.FPDF_LoadPage(document, index);
                    if (page == 0) throw Unreadable();
                    try
                    {
                        heights[index] = Pdfium.FPDF_GetPageHeightF(page);
                        removed |= ReadLinks(document, page, index, address, found, links);
                    }
                    finally
                    {
                        Pdfium.FPDF_ClosePage(page);
                    }
                }

                var margin = options.Layout == MarkdownLayout.Continuous ? 0 : options.Margins.Top;
                return new(
                    removed ? Pdfium.Save(document) ?? throw Unreadable() : printed,
                    count,
                    Outline(headings, found, heights[0]),
                    [.. links.Where(l => l.Target < count).Select(l => new InternalLink(l.Page, l.Bounds, l.Target,
                        CorrectedY(l.StoredY, heights[l.Target], margin, options.Scale)))]);
            }
            finally
            {
                Pdfium.FPDF_CloseDocument(document);
            }
        }
    }

    private static TypesetException Unreadable() =>
        new(TypesetFailure.PrintFailed, "The browser produced a PDF that could not be read.");

    /// <summary>
    /// Chromium writes a destination as if the page had no margin and no
    /// scale. Both are measured from the top of the page.
    /// </summary>
    internal static double CorrectedY(double storedY, double pageHeight, double topMargin, double scale) =>
        pageHeight - (topMargin + (pageHeight - storedY) * scale);

    private static bool ReadLinks(nint document, nint page, int pageIndex, PageAddress address,
        Dictionary<int, (int Page, double Top)> found, List<(int, PdfRect, int, double)> links)
    {
        var removed = false;
        var kept = links.Count;
        for (var i = Pdfium.FPDFPage_GetAnnotCount(page) - 1; i >= 0; i--) // backwards, because some are removed
        {
            var annotation = Pdfium.FPDFPage_GetAnnot(page, i);
            if (annotation == 0) continue;
            var remove = false;
            try
            {
                if (Pdfium.FPDFAnnot_GetSubtype(annotation) != Pdfium.LinkSubtype) continue;
                var link = Pdfium.FPDFAnnot_GetLink(annotation);
                Pdfium.Rect rect;
                if (link == 0 || Pdfium.FPDFAnnot_GetRect(annotation, &rect) == 0) continue;

                if (Address(document, link) is { } uri)
                {
                    if (uri.StartsWith(OutlineScheme, StringComparison.OrdinalIgnoreCase))
                    {
                        remove = true;
                        // The topmost one counts, as on the Mac.
                        if (int.TryParse(uri[OutlineScheme.Length..].TrimEnd('/'), out var ordinal)
                            && (!found.TryGetValue(ordinal, out var best) || (best.Page == pageIndex && rect.Top > best.Top)))
                            found[ordinal] = (pageIndex, rect.Top);
                    }
                    else remove = address.IsPrivate(uri);
                }
                else if (Destination(document, link) is { } target)
                {
                    links.Add((pageIndex, new PdfRect(rect.Left, rect.Bottom, rect.Right - rect.Left, rect.Top - rect.Bottom),
                        target.Page, target.Top));
                }
            }
            finally
            {
                Pdfium.FPDFPage_CloseAnnot(annotation);
                if (remove && Pdfium.FPDFPage_RemoveAnnot(page, i) != 0) removed = true;
            }
        }
        links.Reverse(kept, links.Count - kept);
        return removed;
    }

    private static string? Address(nint document, nint link)
    {
        var action = Pdfium.FPDFLink_GetAction(link);
        if (action == 0 || Pdfium.FPDFAction_GetType(action) != Pdfium.UriAction) return null;
        var length = Pdfium.FPDFAction_GetURIPath(document, action, null, 0);
        if (length == 0) return "";
        var buffer = new byte[length];
        fixed (byte* p = buffer) Pdfium.FPDFAction_GetURIPath(document, action, p, length);
        return Encoding.UTF8.GetString(buffer).TrimEnd('\0');
    }

    private static (int Page, double Top)? Destination(nint document, nint link)
    {
        var destination = Pdfium.FPDFLink_GetDest(document, link);
        if (destination == 0) return null;
        int hasX, hasY, hasZoom;
        float x, y, zoom;
        var page = Pdfium.FPDFDest_GetDestPageIndex(document, destination);
        return page >= 0 && Pdfium.FPDFDest_GetLocationInPage(destination, &hasX, &hasY, &hasZoom, &x, &y, &zoom) != 0 && hasY != 0
            ? (page, y) : null;
    }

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
