using Glassine.Core;

namespace Glassine.Typeset;

/// <param name="Pdf">The file. It has no bookmarks of its own: they are in <paramref name="Outline"/>.</param>
/// <param name="Outline">Every heading, in document order.</param>
/// <param name="InternalLinks">
/// The links within the document. Use these targets, not the ones in the file:
/// Chromium stores a destination without the page margin or the print scale.
/// </param>
public sealed record TypesetResult(
    byte[] Pdf, int PageCount, IReadOnlyList<OutlineEntry> Outline, IReadOnlyList<InternalLink> InternalLinks);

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
