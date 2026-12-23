using Glassine.Pdf;

namespace Glassine.Viewer;

/// <summary>Something on a page that can be followed.</summary>
/// <param name="IsPrinted">It is an address in the page's text, with no link made of it.</param>
public sealed record PageLink(PdfTarget Target, bool IsPrinted)
{
    /// <summary>What to say while the pointer rests on it, as PDFKit does: the page it goes to, or the address in full.</summary>
    public string Hint => Target.Destination is { } place ? $"Go to page {place.PageIndex + 1}" : LinkWords.Visible(Target.Address ?? "");
}

public enum LinkPressResult
{
    /// <summary>It is not a link's: select text as anywhere else.</summary>
    Select,

    /// <summary>It is a link's, and selects nothing.</summary>
    Hold,
}

/// <summary>
/// Tells a click on a link from the beginning of a selection, by PDFKit's
/// rules. A press on a link selects nothing, wherever it is dragged, and
/// follows the link if it is let go on it. An address that is only printed is
/// text as well: dragging from it selects.
/// </summary>
/// <param name="width">How far across the pointer can stray before a press is a drag; and down.</param>
public sealed class LinkPress(double width, double height)
{
    private PageLink? held;
    private bool counts;
    private (double X, double Y) start;

    /// <param name="clicks">Which of several quick clicks this is.</param>
    /// <param name="shift">Shift extends the selection over a printed address.</param>
    public LinkPressResult Press(PageLink? link, int clicks, bool shift, double x, double y)
    {
        held = link is { IsPrinted: true } && (clicks > 1 || shift) ? null : link;
        counts = clicks == 1; // the first of two has followed it already
        start = (x, y);
        return held is null ? LinkPressResult.Select : LinkPressResult.Hold;
    }

    public bool IsHeld => held is not null;

    /// <summary>The pointer has moved with the button down. <see cref="LinkPressResult.Select"/> once it turns out to be selecting, from where it was pressed.</summary>
    public LinkPressResult Move(double x, double y)
    {
        if (held is null) return LinkPressResult.Select;
        if (!held.IsPrinted || (Math.Abs(x - start.X) <= width && Math.Abs(y - start.Y) <= height)) return LinkPressResult.Hold;
        held = null;
        return LinkPressResult.Select;
    }

    /// <summary>The button is let go.</summary>
    /// <param name="under">The link under the pointer now.</param>
    /// <returns>The link to follow, or null.</returns>
    public PageLink? Release(PageLink? under)
    {
        var link = counts && held == under ? held : null;
        held = null;
        return link;
    }

    public void Cancel() => held = null;
}
