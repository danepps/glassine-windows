using Glassine.Core;

namespace Glassine.Pdf;

/// <summary>
/// Where a page's visible part is and which way up it is shown, and the way
/// between page space and the page as displayed.
/// </summary>
/// <remarks>
/// Page space is the PDF's own: points, origin at the bottom left, before any
/// rotation. Everything in this library is in it: text, links, annotations.
/// The display has its origin at the visible page's top left with y growing
/// downward, after rotation, also in points; multiply by the zoom for pixels.
/// </remarks>
/// <param name="Box">
/// The visible part of the page: its crop box within its media box. Its
/// corner need not be at the origin.
/// </param>
/// <param name="Rotation">Degrees clockwise the page is turned for display: 0, 90, 180 or 270.</param>
public readonly record struct PdfPageGeometry(PdfRect Box, int Rotation)
{
    private bool IsSideways => Rotation is 90 or 270;

    public double DisplayWidth => IsSideways ? Box.Height : Box.Width;
    public double DisplayHeight => IsSideways ? Box.Width : Box.Height;

    public PdfPoint ToDisplay(PdfPoint point) => Rotation switch
    {
        90 => new(point.Y - Box.MinY, point.X - Box.MinX),
        180 => new(Box.MaxX - point.X, point.Y - Box.MinY),
        270 => new(Box.MaxY - point.Y, Box.MaxX - point.X),
        _ => new(point.X - Box.MinX, Box.MaxY - point.Y),
    };

    public PdfPoint ToPage(PdfPoint display) => Rotation switch
    {
        90 => new(display.Y + Box.MinX, display.X + Box.MinY),
        180 => new(Box.MaxX - display.X, display.Y + Box.MinY),
        270 => new(Box.MaxX - display.Y, Box.MaxY - display.X),
        _ => new(display.X + Box.MinX, Box.MaxY - display.Y),
    };

    /// <summary>The rectangle as displayed; its Y is the distance of its top edge from the page's top.</summary>
    public PdfRect ToDisplay(PdfRect rect) => rect.IsNull ? rect
        : Between(ToDisplay(new PdfPoint(rect.MinX, rect.MinY)), ToDisplay(new PdfPoint(rect.MaxX, rect.MaxY)));

    /// <summary>The page-space rectangle shown at a rectangle of the display.</summary>
    public PdfRect ToPage(PdfRect display) => display.IsNull ? display
        : Between(ToPage(new PdfPoint(display.MinX, display.MinY)), ToPage(new PdfPoint(display.MaxX, display.MaxY)));

    private static PdfRect Between(PdfPoint a, PdfPoint b) =>
        new(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y));
}

/// <summary>One page of a <see cref="PdfDocument"/>. Cheap to hold; the page is read when something is asked of it.</summary>
public sealed partial class PdfPage
{
    private readonly PdfDocument document;
    private PdfPageGeometry? geometry;

    internal PdfPage(PdfDocument document, int index)
    {
        this.document = document;
        Index = index;
    }

    /// <summary>The page's place in the document, from 0.</summary>
    public int Index { get; }

    public string? Label => document.PageLabels[Index];

    public PdfPageGeometry Geometry
    {
        get
        {
            using (Pdfium.Enter()) return ReadGeometry(document.Handle.Page(Index));
        }
    }

    /// <summary>With the gate held.</summary>
    private unsafe PdfPageGeometry ReadGeometry(nint page)
    {
        if (geometry is { } known) return known;
        NativeMethods.Rect box;
        if (NativeMethods.FPDF_GetPageBoundingBox(page, &box) == 0) throw new PdfException($"Page {Index + 1} has no size.");
        var read = new PdfPageGeometry(box.ToPdfRect(), (NativeMethods.FPDFPage_GetRotation(page) & 3) * 90);
        geometry = read;
        return read;
    }
}

internal static class RectConversions
{
    public static PdfRect ToPdfRect(this NativeMethods.Rect rect) =>
        new(rect.Left, rect.Bottom, (double)rect.Right - rect.Left, (double)rect.Top - rect.Bottom);

    public static NativeMethods.Rect ToNative(this PdfRect rect) =>
        new() { Left = (float)rect.MinX, Bottom = (float)rect.MinY, Right = (float)rect.MaxX, Top = (float)rect.MaxY };

    /// <summary>The two have some area in common.</summary>
    public static bool Overlaps(this PdfRect a, PdfRect b) =>
        !a.IsEmpty && !b.IsEmpty && a.MinX < b.MaxX && b.MinX < a.MaxX && a.MinY < b.MaxY && b.MinY < a.MaxY;

    /// <summary>The other lies wholly within this one.</summary>
    public static bool Holds(this PdfRect outer, PdfRect inner) =>
        inner.MinX >= outer.MinX && inner.MaxX <= outer.MaxX && inner.MinY >= outer.MinY && inner.MaxY <= outer.MaxY;

    public static PdfRect Union(this IEnumerable<PdfRect> rects) => rects.Aggregate(PdfRect.Null, (all, rect) => all.Union(rect));
}
