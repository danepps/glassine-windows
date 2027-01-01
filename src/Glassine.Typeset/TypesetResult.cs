using Glassine.Core;
using Glassine.Markdown;

namespace Glassine.Typeset;

/// <param name="Pdf">The finished file, with <paramref name="Outline"/> as its bookmarks. See <see cref="Problem"/>.</param>
/// <param name="Outline">Every heading, in document order.</param>
/// <param name="InternalLinks">The links within the document, which the file has too.</param>
public sealed record TypesetResult(
    byte[] Pdf, int PageCount, IReadOnlyList<OutlineEntry> Outline, IReadOnlyList<InternalLink> InternalLinks)
{
    /// <summary>
    /// The layout of the file. Pages, though a continuous page was asked for,
    /// when the content's height could not be measured.
    /// </summary>
    public MarkdownLayout Layout { get; init; }

    /// <summary>The <see cref="MarkdownResult.HashOfHtml"/> of what was typeset.</summary>
    public string HashOfHtml { get; init; } = "";

    /// <summary>
    /// Why the file could not be finished, for a log; null when it was. Such a
    /// file can be read and printed, but has no bookmarks, and its internal links lead
    /// to the wrong height. <see cref="Outline"/> and <see cref="InternalLinks"/>
    /// are right even so.
    /// </summary>
    public string? Problem { get; init; }

    /// <summary>Check the finishing diagnostic of the actual output, which may differ from the displayed PDF.</summary>
    public static void CheckOutput(string? problem, bool forPrinting)
    {
        if (!forPrinting && problem is not null) throw new TypesetException(TypesetFailure.IncompleteOutput, problem);
    }
}

/// <param name="Level">1 to 6.</param>
/// <param name="Ordinal">Zero-based position among the document's headings.</param>
/// <param name="PageIndex">Zero-based.</param>
/// <param name="Y">Where to scroll to: just above the heading, in points from the foot of the page.</param>
public sealed record OutlineEntry(int Level, string Text, int Ordinal, int PageIndex, double Y);

/// <param name="PageIndex">The page the link is on, zero-based.</param>
/// <param name="Bounds">The area to click. A link that wraps gives one of these per line.</param>
/// <param name="TargetPageIndex">Zero-based.</param>
/// <param name="TargetY">The top of what it points to, in points from the foot of that page.</param>
public sealed record InternalLink(int PageIndex, PdfRect Bounds, int TargetPageIndex, double TargetY);
