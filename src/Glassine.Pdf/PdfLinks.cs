using System.Runtime.InteropServices;
using Glassine.Core;

namespace Glassine.Pdf;

/// <summary>A place in the document.</summary>
/// <param name="PageIndex">The page, from 0.</param>
/// <param name="X">In page space, or null to leave the horizontal position alone.</param>
/// <param name="Y">In page space, the edge to bring to the top; null for the top of the page.</param>
/// <param name="Zoom">1 is actual size; null to leave the zoom alone.</param>
public readonly record struct PdfDestination(int PageIndex, double? X = null, double? Y = null, double? Zoom = null);

/// <summary>What following a link or an outline entry does: one of a place here, or an address elsewhere.</summary>
/// <param name="Address">
/// A web or mail address, or a path to another file, for
/// <see cref="LinkPolicy.Decide"/>. Exactly as the document gives it, but for a
/// path that came as a file name, which is escaped as an address.
/// </param>
public readonly record struct PdfTarget(PdfDestination? Destination, string? Address);

/// <summary>A link annotation.</summary>
/// <param name="Bounds">The area that can be clicked, in page space.</param>
/// <param name="Rects">Its parts, when a link runs over several lines; otherwise just the bounds.</param>
public sealed record PdfLink(PdfRect Bounds, IReadOnlyList<PdfRect> Rects, PdfTarget Target)
{
    public bool Contains(PdfPoint point) => Rects.Any(rect => rect.Contains(point));
}

/// <summary>An entry of the document's outline.</summary>
/// <param name="IsOpen">Its children are to be shown at first.</param>
public sealed record PdfOutlineItem(string Title, PdfTarget Target, bool IsOpen, IReadOnlyList<PdfOutlineItem> Children);

public sealed partial class PdfPage
{
    /// <summary>The page's links, in the document's order; where two overlap the later one is on top.</summary>
    public IReadOnlyList<PdfLink> ReadLinks() => [.. ReadLinkAnnotations().Select(found => found.Link)];

    /// <summary>The links with the place each has in the page's list of annotations, for <see cref="RemoveAnnotations"/>.</summary>
    internal unsafe IReadOnlyList<(int Index, PdfLink Link)> ReadLinkAnnotations()
    {
        var links = new List<(int, PdfLink)>();
        using (Pdfium.Enter())
        {
            nint handle = document.Handle.Document, page = document.Handle.Page(Index);
            int count = NativeMethods.FPDFPage_GetAnnotCount(page);
            for (int at = 0; at < count; at++)
            {
                using var annotation = OpenAnnotation.At(page, at);
                if (!annotation.IsOpen || NativeMethods.FPDFAnnot_GetSubtype(annotation.Handle) != (int)PdfAnnotationKind.Link) continue;
                nint link = NativeMethods.FPDFAnnot_GetLink(annotation.Handle);
                if (link == 0) continue;
                NativeMethods.Rect rect;
                if (NativeMethods.FPDFLink_GetAnnotRect(link, &rect) == 0) continue;
                var parts = new List<PdfRect>();
                for (int index = 0; index < NativeMethods.FPDFLink_CountQuadPoints(link); index++)
                {
                    NativeMethods.Quad quad;
                    if (NativeMethods.FPDFLink_GetQuadPoints(link, index, &quad) != 0) parts.Add(quad.ToPdfQuad().Bounds);
                }
                var bounds = rect.ToPdfRect();
                // Quads that stray outside the annotation are to be ignored (ISO 32000-1, 12.5.6.5).
                if (parts.Count == 0 || !parts.TrueForAll(part => bounds.InsetBy(-1, -1).Holds(part))) parts = [bounds];
                links.Add((at, new(bounds, parts, Targets.Read(handle, NativeMethods.FPDFLink_GetDest(handle, link), NativeMethods.FPDFLink_GetAction(link)))));
            }
        }
        return links;
    }

    /// <summary>Takes annotations of any kind off the page, by their places in its list.</summary>
    internal void RemoveAnnotations(IEnumerable<int> indexes)
    {
        using (Pdfium.Enter())
        {
            nint page = document.Handle.Page(Index);
            var known = document.Annotations.GetValueOrDefault(Index);
            foreach (int index in indexes.Distinct().OrderDescending())
            {
                Check(NativeMethods.FPDFPage_RemoveAnnot(page, index));
                known?.RemoveAt(index);
            }
        }
    }
}

internal static unsafe class Targets
{
    private const int GoTo = 1, RemoteGoTo = 2, Uri = 3, Launch = 4;
    private const int FitWidth = 3, FitRect = 5, FitVisibleWidth = 7;

    public static PdfTarget Read(nint document, nint destination, nint action)
    {
        if (destination != 0) return new(Destination(document, destination), null);
        if (action == 0) return default;
        switch ((int)NativeMethods.FPDFAction_GetType(action).Value)
        {
            case GoTo:
                return new(Destination(document, NativeMethods.FPDFAction_GetDest(document, action)), null);
            case Uri:
                return new(null, Pdfium.ReadBytes((buffer, length) => NativeMethods.FPDFAction_GetURIPath(document, action, buffer, length)));
            case RemoteGoTo or Launch:
                string? path = Pdfium.ReadBytes((buffer, length) => NativeMethods.FPDFAction_GetFilePath(action, buffer, length));
                return new(null, path is null ? null : string.Join('/', path.Split('/').Select(System.Uri.EscapeDataString)));
            default:
                return default;
        }
    }

    public static PdfDestination? Destination(nint document, nint destination)
    {
        if (destination == 0) return null;
        int page = NativeMethods.FPDFDest_GetDestPageIndex(document, destination);
        if (page < 0 || page >= NativeMethods.FPDF_GetPageCount(document)) return null;

        int hasX, hasY, hasZoom;
        float x, y, zoom;
        if (NativeMethods.FPDFDest_GetLocationInPage(destination, &hasX, &hasY, &hasZoom, &x, &y, &zoom) != 0)
            return new(page, hasX != 0 ? x : null, hasY != 0 ? y : null, hasZoom != 0 && zoom > 0 ? zoom : null);

        CULong count;
        float* parameters = stackalloc float[4];
        int view = (int)NativeMethods.FPDFDest_GetView(destination, &count, parameters).Value;
        return view switch
        {
            FitWidth or FitVisibleWidth when count.Value >= 1 => new(page, null, parameters[0]),
            FitRect when count.Value >= 4 => new(page, parameters[0], parameters[3]),
            _ => new(page),
        };
    }
}

public sealed partial class PdfDocument
{
    /// <summary>A guard against an outline that is damaged or made to be endless.</summary>
    internal const int MostOutlineItems = 50_000;
    private const int DeepestOutline = 64;

    /// <summary>The outline's top entries; empty when there is none.</summary>
    public IReadOnlyList<PdfOutlineItem> ReadOutline()
    {
        using (Pdfium.Enter())
        {
            nint document = handle.Document;
            var seen = new HashSet<nint>();
            return Children(0, 0);

            unsafe List<PdfOutlineItem> Children(nint parent, int depth)
            {
                var items = new List<PdfOutlineItem>();
                if (depth >= DeepestOutline) return items;
                for (nint item = NativeMethods.FPDFBookmark_GetFirstChild(document, parent);
                     item != 0 && seen.Count < MostOutlineItems && seen.Add(item);
                     item = NativeMethods.FPDFBookmark_GetNextSibling(document, item))
                {
                    nint current = item;
                    string title = Pdfium.ReadUtf16((buffer, length) => NativeMethods.FPDFBookmark_GetTitle(current, buffer, length)) ?? "";
                    var target = Targets.Read(document, NativeMethods.FPDFBookmark_GetDest(document, item), NativeMethods.FPDFBookmark_GetAction(item));
                    items.Add(new(title, target, NativeMethods.FPDFBookmark_GetCount(item) > 0, Children(item, depth + 1)));
                }
                return items;
            }
        }
    }

    internal int CountOutline()
    {
        return Count(ReadOutline());
        static int Count(IReadOnlyList<PdfOutlineItem> items) => items.Count + items.Sum(item => Count(item.Children));
    }

    /// <summary>The places the document gives names to. Links and the outline have theirs looked up already.</summary>
    public IReadOnlyDictionary<string, PdfDestination> ReadNamedDestinations()
    {
        var named = new Dictionary<string, PdfDestination>();
        using (Pdfium.Enter())
        unsafe
        {
            nint document = handle.Document;
            int count = (int)Math.Min(NativeMethods.FPDF_CountNamedDests(document).Value, int.MaxValue);
            for (int index = 0; index < count; index++)
            {
                CLong length = default;
                NativeMethods.FPDF_GetNamedDest(document, index, null, &length);
                if (length.Value < 2) continue;
                var buffer = new byte[length.Value];
                fixed (byte* p = buffer)
                {
                    nint destination = NativeMethods.FPDF_GetNamedDest(document, index, p, &length);
                    if (Targets.Destination(document, destination) is { } place)
                        named.TryAdd(System.Text.Encoding.Unicode.GetString(buffer, 0, buffer.Length - 2), place);
                }
            }
        }
        return named;
    }
}
