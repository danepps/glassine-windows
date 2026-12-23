using Glassine.Core;
using Glassine.Pdf;

namespace Glassine.Viewer;

/// <summary>A line of the sidebar's list of highlights.</summary>
/// <param name="Page">"Page 3", or "Page iii · PDF 3".</param>
/// <param name="Note">Empty when there is none.</param>
public sealed record HighlightRow(PdfHighlight Highlight, string Page, string Passage, string Note, PdfColor Color, bool CanChange)
{
    public PdfAnnotation Annotation => Highlight.Annotation;

    /// <summary>For a screen reader.</summary>
    public string Spoken => $"{Page}. {Passage}. {Note}".TrimEnd();

    public override string ToString() => Spoken;

    /// <summary>What a highlight marks, for the list and over its note.</summary>
    public static string PassageOf(PdfHighlight highlight) => highlight.Text.Length == 0 ? "Highlight (no extractable text)" : highlight.Text;

    /// <summary>
    /// Reads every page the first time, so not for the interface's thread. Rows
    /// read twice are equal unless something on their page has changed.
    /// </summary>
    /// <exception cref="ObjectDisposedException"/>
    public static List<HighlightRow> Read(ViewerDocument document) =>
    [
        .. document.Highlights.ReadAll().Select(highlight =>
        {
            var annotation = highlight.Annotation;
            string note = string.Join(' ', annotation.Contents.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
            return new HighlightRow(highlight, highlight.ToExcerpt(document.Pdf.PageLabels[annotation.PageIndex]).PageReference, PassageOf(highlight),
                note.Length == 0 ? "" : "Note: " + note, annotation.Color ?? HighlightColor.Yellow.Color, document.Highlights.CanChange(annotation));
        }),
    ];

    /// <summary>What it says above the list.</summary>
    public static string Status(ViewerDocument document, int count) =>
        document.File is null ? "Highlighting is available for PDF files"
        : !document.Highlights.CanEdit ? "Highlights are read-only in this PDF"
        : count switch { 0 => "Select text to highlight it (Ctrl+Shift+H)", 1 => "1 highlight", _ => $"{count} highlights" };
}

/// <summary>What can be done with the lines chosen from the list.</summary>
public sealed record HighlightChoice(IReadOnlyList<HighlightRow> Rows, bool MayCopy)
{
    public HighlightRow? Single => Rows is [var only] ? only : null;

    public bool CanRecolor => Single is { CanChange: true };
    public bool CanDelete => Rows.Count > 0 && Rows.All(row => row.CanChange);

    /// <summary>To write one, or only to read it.</summary>
    public bool CanOpenNote => Single is { } row && (row.CanChange || row.Annotation.Contents.Length > 0);

    public bool CanCopy => Rows.Count > 0 && MayCopy;
}
