namespace Glassine.Viewer;

/// <summary>
/// Where the reader was before each jump, for Back and Forward. As in PDFKit
/// every jump counts, whether by a link, the outline, a match or a page key,
/// and scrolling does not; and the place kept is the one left, not the one the
/// last jump led to.
/// </summary>
public sealed class NavigationHistory
{
    private readonly Stack<PageAnchor> back = [], forward = [];

    public bool CanGoBack => back.Count > 0;
    public bool CanGoForward => forward.Count > 0;

    /// <summary>The reader has jumped away from here.</summary>
    public void Left(PageAnchor here)
    {
        back.Push(here);
        forward.Clear();
    }

    /// <returns>Where to go, or null when there is nowhere.</returns>
    public PageAnchor? Back(PageAnchor here) => Step(back, forward, here);

    /// <inheritdoc cref="Back"/>
    public PageAnchor? Forward(PageAnchor here) => Step(forward, back, here);

    private static PageAnchor? Step(Stack<PageAnchor> from, Stack<PageAnchor> to, PageAnchor here)
    {
        if (!from.TryPop(out var place)) return null;
        to.Push(here);
        return place;
    }

    public void Clear()
    {
        back.Clear();
        forward.Clear();
    }
}
