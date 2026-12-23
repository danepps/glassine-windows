namespace Glassine.Viewer;

public enum ScrollCommand { PreviousPage, NextPage, FirstPage, LastPage, WindowUp, WindowDown }

/// <summary>Where the paging keys go.</summary>
public static class Scrolling
{
    /// <summary>What stays in sight when moving by a window, as on the Mac. Device-independent pixels.</summary>
    public const double Overlap = 24;

    /// <summary>The offset to scroll to: device pixels from the top of the document to the top of the window.</summary>
    /// <param name="overlap">Device pixels.</param>
    /// <remarks>
    /// As on the Mac, a document of one page taller than the window (a
    /// continuous Markdown page) has no next page to go to, so the page
    /// commands move it by a window instead.
    /// </remarks>
    public static double Target(ScrollCommand command, PageLayout layout, double top, double height, double overlap)
    {
        if (layout.PageCount == 0) return 0;
        double end = Math.Max(0, layout.Height - height);
        if (layout.PageCount == 1 && layout.Height > height)
        {
            if (command == ScrollCommand.PreviousPage) command = ScrollCommand.WindowUp;
            if (command == ScrollCommand.NextPage) command = ScrollCommand.WindowDown;
        }
        double step = Math.Max(1, height - overlap);
        int current = layout.CurrentPage(top, height);
        double target = command switch
        {
            ScrollCommand.PreviousPage => PageTop(layout, current - 1),
            ScrollCommand.NextPage => current + 1 < layout.PageCount ? PageTop(layout, current + 1) : end,
            ScrollCommand.LastPage => layout.PageCount == 1 ? end : PageTop(layout, layout.PageCount - 1),
            ScrollCommand.WindowUp => top - step,
            ScrollCommand.WindowDown => top + step,
            _ => 0,
        };
        return Math.Clamp(target, 0, end);
    }

    /// <summary>
    /// Whether the command goes to a page, which Back returns from, rather than
    /// scrolling. In a document of one page they all scroll.
    /// </summary>
    public static bool IsJump(ScrollCommand command, PageLayout layout) =>
        layout.PageCount > 1 && command is not (ScrollCommand.WindowUp or ScrollCommand.WindowDown);

    /// <summary>
    /// The offset that shows something found: the one there is when it is well
    /// inside the window already, and otherwise one that puts it a third of the
    /// way down. Any units, so long as they are all the same.
    /// </summary>
    /// <param name="margin">How near the window's edge is too near.</param>
    public static (double X, double Y) ToShow(PixelRect target, PixelRect window, double margin)
    {
        double x = window.X, y = window.Y;
        if (target.Y < y + margin || target.Bottom > window.Bottom - margin) y = target.Y - window.Height / 3;
        if (target.X < x + margin) x = target.X - margin;
        else if (target.Right > window.Right - margin) x = Math.Min(target.X - margin, target.Right + margin - window.Width);
        return (x, y);
    }

    /// <summary>
    /// How far to scroll at each tick of a drag that has left the window: more
    /// the further out it is, and nothing while it is inside.
    /// </summary>
    /// <param name="at">Where the pointer is along the window's side.</param>
    /// <param name="length">The side's length.</param>
    public static double Pull(double at, double length)
    {
        double past = at < 0 ? at : at > length ? at - length : 0;
        return past == 0 ? 0 : Math.Clamp(past * 0.4 + Math.Sign(past) * 2, -80, 80);
    }

    /// <summary>The offset that brings a page's top, and the gap above it, to the top of the window.</summary>
    public static double PageTop(PageLayout layout, int page) =>
        layout.PageCount == 0 ? 0 : layout[Math.Clamp(page, 0, layout.PageCount - 1)].Y - layout.Gap;
}
