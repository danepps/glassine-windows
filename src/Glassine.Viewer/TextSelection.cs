using Glassine.Core;
using Glassine.Pdf;

namespace Glassine.Viewer;

/// <summary>
/// A run of the document's text. It names only its two ends, so that selecting
/// all of a long document does not read it.
/// </summary>
/// <param name="Start">Where it begins in the first page's text.</param>
/// <param name="End">Just past its last character in the last page's text, or null for the end of the page.</param>
public sealed record TextSelection(int FirstPage, int Start, int LastPage, int? End)
{
    /// <summary>The part on one page, given the length of its text; null when there is none.</summary>
    public TextRange? RangeOn(int page, int length)
    {
        if (page < FirstPage || page > LastPage) return null;
        int start = page == FirstPage ? Start : 0, end = page == LastPage ? Math.Min(End ?? length, length) : length;
        return end > start ? new TextRange(start, end - start) : null;
    }
}

/// <summary>Turns presses and drags into a selection.</summary>
/// <param name="text">A page's text, or null when it has none that can be read.</param>
public sealed class TextSelector(int pageCount, Func<int, PdfPageText?> text)
{
    private PagePoint? anchor;
    private PageTextMap.Granularity unit;

    public TextSelection? Selection { get; private set; }

    /// <summary>The button goes down.</summary>
    /// <param name="clicks">1 selects by the character, 2 by the word, 3 by the line.</param>
    /// <param name="extend">Moves the end of the selection there is, as Shift does, rather than starting another.</param>
    public void Press(PagePoint at, int clicks, bool extend)
    {
        if (extend && (anchor is not null || Selection is not null))
        {
            if (clicks > 1) unit = Unit(clicks);
            Drag(at);
            return;
        }
        anchor = at;
        unit = Unit(clicks);
        Selection = null;
        // Beside the text a double click selects nothing, as on the Mac, though
        // a drag that starts there takes the nearest line.
        if (clicks > 1 && !IsBeside(at)) Drag(at);
    }

    private static PageTextMap.Granularity Unit(int clicks) => clicks switch
    {
        <= 1 => PageTextMap.Granularity.Character,
        2 => PageTextMap.Granularity.Word,
        _ => PageTextMap.Granularity.Line,
    };

    /// <summary>The pointer moves with the button down.</summary>
    public void Drag(PagePoint to)
    {
        // All was selected, not dragged over: it is held by its beginning.
        if (anchor is not { } from)
        {
            Selection = new(0, 0, to.Page, text(to.Page)?.SelectFromStart(to.Point, unit)?.End ?? 0);
            return;
        }
        if (from.Page == to.Page)
        {
            Selection = text(to.Page)?.Select(from.Point, to.Point, unit) is { } range
                ? new(to.Page, range.Location, to.Page, range.End) : null;
            return;
        }
        var (first, last) = from.Page < to.Page ? (from, to) : (to, from);
        Selection = new(first.Page, text(first.Page)?.SelectToEnd(first.Point, unit)?.Location ?? int.MaxValue,
            last.Page, text(last.Page)?.SelectFromStart(last.Point, unit)?.End ?? 0);
    }

    public void SelectAll()
    {
        anchor = null;
        unit = PageTextMap.Granularity.Character;
        Selection = pageCount == 0 ? null : new(0, 0, pageCount - 1, null);
    }

    /// <summary>Forgets the selection, and where the next Shift+click would extend from.</summary>
    public void Clear()
    {
        anchor = null;
        Selection = null;
    }

    /// <summary>
    /// Off the end of the nearest line. Above and below do not count: a scan's
    /// recognised text can be much shorter than the letters seen.
    /// </summary>
    private bool IsBeside(PagePoint at)
    {
        const double slack = 2;
        if (text(at.Page) is not { } page || page.Select(at.Point, at.Point, PageTextMap.Granularity.Line) is not { } range) return true;
        var line = page.Bounds(range);
        return line.Width >= line.Height
            ? at.Point.X < line.MinX - slack || at.Point.X > line.MaxX + slack
            : at.Point.Y < line.MinY - slack || at.Point.Y > line.MaxY + slack; // the text runs up or down the page
    }
}

/// <summary>Counts presses that come close together in time and place: 1, 2, 3 and no higher.</summary>
/// <param name="interval">The most time between two presses.</param>
/// <param name="width">The size of the area, centred on the press before, that the next must fall in.</param>
public sealed class ClickCounter(TimeSpan interval, double width, double height)
{
    private (TimeSpan Time, double X, double Y)? last;
    private int count;

    public int Press(TimeSpan time, double x, double y)
    {
        bool again = last is { } before && time - before.Time <= interval
            && Math.Abs(x - before.X) <= width / 2 && Math.Abs(y - before.Y) <= height / 2;
        count = again ? Math.Min(count + 1, 3) : 1;
        last = (time, x, y);
        return count;
    }
}
