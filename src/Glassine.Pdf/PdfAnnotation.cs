using Glassine.Core;

namespace Glassine.Pdf;

/// <summary>What an annotation is. The numbers are PDFium's.</summary>
public enum PdfAnnotationKind
{
    Unknown, Text, Link, FreeText, Line, Square, Circle, Polygon, PolyLine, Highlight, Underline, Squiggly, StrikeOut,
    Stamp, Caret, Ink, Popup, FileAttachment, Sound, Movie, Widget, Screen, PrinterMark, TrapNet, Watermark, ThreeD,
    RichMedia, XfaWidget, Redact,
}

[Flags]
public enum PdfAnnotationFlags
{
    None = 0,
    Invisible = 1,
    Hidden = 2,
    Print = 4,
    NoZoom = 8,
    NoRotate = 16,
    NoView = 32,
    ReadOnly = 64,
    Locked = 128,
    ToggleNoView = 256,
    LockedContents = 512,
}

public readonly record struct PdfColor(byte R, byte G, byte B);

/// <summary>Four corners, in the order every reader writes them, whatever the standard says.</summary>
public readonly record struct PdfQuad(PdfPoint TopLeft, PdfPoint TopRight, PdfPoint BottomLeft, PdfPoint BottomRight)
{
    public PdfQuad(PdfRect rect) : this(new(rect.MinX, rect.MaxY), new(rect.MaxX, rect.MaxY),
        new(rect.MinX, rect.MinY), new(rect.MaxX, rect.MinY)) { }

    /// <summary>The upright rectangle around it.</summary>
    public PdfRect Bounds
    {
        get
        {
            double left = Math.Min(Math.Min(TopLeft.X, TopRight.X), Math.Min(BottomLeft.X, BottomRight.X));
            double right = Math.Max(Math.Max(TopLeft.X, TopRight.X), Math.Max(BottomLeft.X, BottomRight.X));
            double bottom = Math.Min(Math.Min(TopLeft.Y, TopRight.Y), Math.Min(BottomLeft.Y, BottomRight.Y));
            double top = Math.Max(Math.Max(TopLeft.Y, TopRight.Y), Math.Max(BottomLeft.Y, BottomRight.Y));
            return new(left, bottom, right - left, top - bottom);
        }
    }
}

/// <summary>An annotation as it was when it was read. Changing one returns a new record with the same <see cref="Id"/>.</summary>
/// <param name="Id">Names the annotation for as long as the document is open.</param>
/// <param name="Bounds">Its rectangle, in page space.</param>
/// <param name="Quads">For text markup, one per printed line.</param>
/// <param name="Color">Null when the file gives none.</param>
/// <param name="Opacity">From 0 to 1.</param>
/// <param name="Contents">The note; empty when there is none.</param>
/// <param name="Author">Null when the file gives none, and for form fields, screens and films, which have a title there instead.</param>
/// <param name="Name">The unique name some programs give their annotations.</param>
public sealed record PdfAnnotation(int Id, int PageIndex, PdfAnnotationKind Kind, PdfRect Bounds, IReadOnlyList<PdfQuad> Quads,
    PdfColor? Color, double Opacity, string Contents, string? Author, DateTimeOffset? Modified, DateTimeOffset? Created,
    PdfAnnotationFlags Flags, string? Name)
{
    public bool IsTextMarkup => Kind is PdfAnnotationKind.Highlight or PdfAnnotationKind.Underline
        or PdfAnnotationKind.Squiggly or PdfAnnotationKind.StrikeOut;

    /// <summary>What it marks: the quads as rectangles, or its bounds when it has none.</summary>
    public IReadOnlyList<PdfRect> Rects => Quads.Count > 0 ? [.. Quads.Select(quad => quad.Bounds)] : [Bounds];

    /// <summary>Its own flags allow a change.</summary>
    public bool IsUnlocked =>
        (Flags & (PdfAnnotationFlags.ReadOnly | PdfAnnotationFlags.Locked | PdfAnnotationFlags.LockedContents)) == 0;
}

/// <summary>A highlight, underline or strikethrough to be made.</summary>
/// <param name="Rects">One per printed line, in page space and reading order.</param>
/// <param name="Author">
/// Written exactly as given. When null or empty the file says nothing of an author.
/// </param>
/// <param name="Modified">Now, when null.</param>
public sealed record PdfMarkup(PdfAnnotationKind Kind, IReadOnlyList<PdfRect> Rects, PdfColor Color,
    string? Note = null, string? Author = null, DateTimeOffset? Modified = null)
{
    public double Opacity { get; init; } = 1;

    public PdfAnnotationFlags Flags { get; init; } = PdfAnnotationFlags.Print;

    /// <summary>The same mark again, to put back one that was deleted.</summary>
    public static PdfMarkup From(PdfAnnotation annotation) =>
        new(annotation.Kind, annotation.Rects, annotation.Color ?? HighlightColor.Yellow.Color,
            annotation.Contents, annotation.Author, annotation.Modified)
        { Opacity = annotation.Opacity, Flags = annotation.Flags };
}

/// <summary>The highlight colours offered, the same four as on the Mac: Zotero's, opaque, and multiplied onto the page.</summary>
public sealed record HighlightColor(string Title, PdfColor Color)
{
    public static HighlightColor Yellow { get; } = new("Yellow", new(255, 212, 0));
    public static HighlightColor Green { get; } = new("Green", new(95, 178, 54));
    public static HighlightColor Blue { get; } = new("Blue", new(46, 168, 229));
    public static HighlightColor Pink { get; } = new("Pink", new(229, 110, 238));

    public static IReadOnlyList<HighlightColor> All { get; } = [Yellow, Green, Blue, Pink];

    /// <summary>The name of a colour, allowing for the rounding a file does; "Custom color" for any other.</summary>
    public static string TitleOf(PdfColor? color) =>
        All.FirstOrDefault(known => color is { } c && Near(known.Color.R, c.R) && Near(known.Color.G, c.G) && Near(known.Color.B, c.B))
            ?.Title ?? "Custom color";

    private static bool Near(byte a, byte b) => Math.Abs(a - b) < 0.02 * 255;
}

/// <summary>A highlight with the words it marks.</summary>
/// <param name="Text">Empty on a page without text.</param>
public sealed record PdfHighlight(PdfAnnotation Annotation, string Text, int? Start)
{
    /// <summary>For <see cref="HighlightMarkdown"/>.</summary>
    public HighlightExcerpt ToExcerpt(string? pageLabel) =>
        new(Text, Annotation.Contents, Annotation.PageIndex, pageLabel ?? "", HighlightColor.TitleOf(Annotation.Color));
}
