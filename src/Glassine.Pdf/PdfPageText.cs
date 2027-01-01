using System.Text;
using Glassine.Core;

namespace Glassine.Pdf;

/// <summary>A printed line, or the part of one that a range covers.</summary>
/// <param name="Range">Its characters in the page's text, without the line break.</param>
/// <param name="Text">Those characters.</param>
/// <param name="Bounds">What they cover, in page space.</param>
public readonly record struct PdfTextLine(TextRange Range, string Text, PdfRect Bounds);

/// <summary>
/// A page's text in reading order, with a box in page space for every UTF-16
/// index, and what the rest of the app asks of it.
/// </summary>
/// <remarks>
/// The text is laid out as the Mac's engine gives it, not as PDFium does:
/// printed lines end in a single <c>\n</c> with no space before it, a hyphen at
/// a line's end is a plain <c>-</c> and is followed by its line break, and what
/// lies outside the visible page is left out. A scan with recognised text begins with
/// a U+FFFC whose box is the picture, then a line break.
///
/// Immutable, so it needs no lock.
/// </remarks>
public sealed class PdfPageText
{
    internal readonly record struct Line(TextRange Range, int Direction);

    private const char ObjectReplacement = '\uFFFC';

    private readonly PdfPageGeometry geometry;
    private readonly Box[] boxes;
    private readonly Line[] lines;
    private readonly int direction;
    private readonly Lazy<PageTextMap> map;
    private readonly Lazy<IReadOnlyList<PdfTextLine>> printed;

    internal PdfPageText(int page, PdfPageGeometry geometry, string text, Box[] boxes, Line[] lines, PdfRect scan)
    {
        PageIndex = page;
        this.geometry = geometry;
        Text = text;
        this.boxes = boxes;
        this.lines = lines;
        ScanArea = scan;
        direction = lines.Length == 0 ? 0 : lines.GroupBy(line => line.Direction).MaxBy(group => group.Sum(line => line.Range.Length))!.Key;
        map = new(() => new PageTextMap(Text, index => ReadingSpace.Turn(this.boxes[index].Rect, direction)));
        printed = new(() => LinesIn(new TextRange(0, Text.Length)));
    }

    public int PageIndex { get; }

    public string Text { get; }

    /// <summary>The picture of the page, when the page is a scan; otherwise a null rectangle.</summary>
    public PdfRect ScanArea { get; }

    public bool IsScan => !ScanArea.IsNull;

    /// <summary>There is something here to select, search and highlight. False for a scan nobody has run OCR on.</summary>
    public bool HasText => lines.Length > 0;

    /// <summary>
    /// The box of the character at a UTF-16 index, in page space. Both halves
    /// of a surrogate pair have the pair's box. Null for a line break and for a
    /// space that is only implied by a gap.
    /// </summary>
    public PdfRect BoxAt(int index) => boxes[index].Rect;

    /// <summary>The union of the boxes in a range.</summary>
    public PdfRect Bounds(TextRange range)
    {
        var all = PdfRect.Null;
        for (int index = range.Location; index < range.End; index++)
            if (boxes[index].Rect is { IsEmpty: false } box) all = all.Union(box);
        return all;
    }

    /// <summary>The page's printed lines, in reading order.</summary>
    public IReadOnlyList<PdfTextLine> Lines => printed.Value;

    /// <summary>
    /// A range as printed lines, each cut to the range and without spaces at
    /// its ends. A scan's picture is not a line.
    /// </summary>
    public IReadOnlyList<PdfTextLine> LinesIn(TextRange range)
    {
        var found = new List<PdfTextLine>();
        // Lines are disjoint and in text order, even on a page with several columns.
        // A short match on a tall page need only visit the lines it touches.
        int first = 0, limit = lines.Length;
        while (first < limit)
        {
            int mid = first + (limit - first) / 2;
            if (lines[mid].Range.End <= range.Location) first = mid + 1;
            else limit = mid;
        }
        for (int i = first; i < lines.Length && lines[i].Range.Location < range.End; i++)
        {
            var line = lines[i];
            int start = Math.Max(line.Range.Location, range.Location), end = Math.Min(line.Range.End, range.End);
            while (start < end && char.IsWhiteSpace(Text[start])) start++;
            while (end > start && char.IsWhiteSpace(Text[end - 1])) end--;
            if (end <= start) continue;
            var part = new TextRange(start, end - start);
            found.Add(new(part, part.In(Text), Bounds(part)));
        }
        return found;
    }

    // Selecting

    /// <summary>
    /// The rules for selecting by point. It works in reading space, which is
    /// page space unless the page's text runs up, down or upside down; use the
    /// methods here, which take page-space points, rather than its own.
    /// </summary>
    public PageTextMap Map => map.Value;

    /// <summary>What dragging, double-clicking or triple-clicking between two points selects.</summary>
    public TextRange? Select(PdfPoint from, PdfPoint to, PageTextMap.Granularity granularity) =>
        Map.Range(Turn(from), Turn(to), granularity);

    /// <summary>This page's part of a drag that goes on to a later page.</summary>
    public TextRange? SelectToEnd(PdfPoint from, PageTextMap.Granularity granularity) => Map.RangeToEnd(Turn(from), granularity);

    /// <summary>This page's part of a drag that began on an earlier page.</summary>
    public TextRange? SelectFromStart(PdfPoint to, PageTextMap.Granularity granularity) => Map.RangeFromStart(Turn(to), granularity);

    /// <summary>The character under a point; null between words and in the margins.</summary>
    public int? CharacterAt(PdfPoint point) => Map.StrictCharacterIndex(Turn(point));

    /// <summary>Whether the pointer should be an I-beam here.</summary>
    public bool IsOverText(PdfPoint point) => Map.IsOverTextLine(Turn(point));

    private PdfPoint Turn(PdfPoint point) => ReadingSpace.Turn(point, direction);

    /// <summary>A range's text, without a scan's picture.</summary>
    public string TextIn(TextRange range) => string.Concat(Map.RemovingTextBearingGraphics(range).Select(part => part.In(Text)));

    /// <summary>The lines of a selection on this page, for <see cref="CopyCleanup"/>.</summary>
    public IEnumerable<CopyCleanup.Line> CopyLines(TextRange range) =>
        LinesIn(range).Select(line => new CopyCleanup.Line(line.Text, line.Bounds, PageIndex));

    /// <summary>
    /// The words under some rectangles, such as a highlight's, on one line;
    /// and where the first of them is in the text. A character is under a
    /// rectangle when its middle is.
    /// </summary>
    public (string Text, int? Start) TextUnder(IEnumerable<PdfRect> rects)
    {
        var words = new StringBuilder();
        int? first = null;
        foreach (var rect in rects)
        {
            bool inside = false;
            words.Append(' ');
            for (int index = 0; index < Text.Length; index++)
            {
                if (Text[index] == ObjectReplacement) continue;
                var box = boxes[index].Rect;
                // An implied space belongs with the character before it.
                if (!box.IsNull) inside = rect.Contains(new PdfPoint(box.MidX, box.MidY));
                if (!inside) continue;
                words.Append(Text[index]);
                if (!box.IsNull && !(first <= index)) first = index;
            }
        }
        return (string.Join(' ', words.ToString().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)), first);
    }

    // Printed web addresses. Translated from the Mac app's TextLinkGeometry.swift.

    /// <summary>Slack, in points, for kerning and for a margin estimated from ragged lines.</summary>
    private const double LineWrapTolerance = 2;

    /// <summary>The web address printed under a point, or null.</summary>
    public string? AddressAt(PdfPoint point) => CharacterAt(point) is { } index ? AddressAt(index) : null;

    /// <summary>
    /// The web address the character at an index is part of, joined across
    /// lines only where the layout says the line wrapped.
    /// </summary>
    /// <remarks>
    /// <see cref="TextLinks"/> joins a run that ends a line in <c>/</c>, <c>-</c>
    /// and the like to the first run of the next line, because that is how a
    /// word processor wraps an address. The text cannot tell that from a
    /// paragraph or list item that simply ends in <c>/</c>. The page can: a
    /// word is moved to the next line only when it does not fit, so if the
    /// whole next run would have fitted after the previous one with room to
    /// spare, the line was ended by hand and the address ends there.
    /// </remarks>
    public string? AddressAt(int index) => TextLinks.Url(Text, index, (previous, next) => LineWrapped(previous, next));

    /// <summary>
    /// Whether the run <paramref name="next"/>, the first word of a line, could
    /// have been carried there by wrapping from the line that
    /// <paramref name="previous"/> ends. One-sided on purpose: false only when
    /// it is certainly a paragraph break, and true whenever the evidence is
    /// missing (a rotated page, a scan, too few lines to find the margin).
    /// </summary>
    /// <param name="among">The page's line boxes, or null for <see cref="Lines"/>.</param>
    internal bool LineWrapped(TextRange previous, TextRange next, IReadOnlyList<PdfRect>? among = null)
    {
        // Page space is not reading space on a rotated page; no opinion.
        if (geometry.Rotation != 0 || direction != 0) return true;
        // A scan's text is an invisible layer over a picture of the page; its
        // boxes say little about where the printed lines broke.
        if (IsScan) return true;
        PdfRect before = Bounds(previous), after = Bounds(next);
        if (before.IsEmpty || after.IsEmpty) return true;
        if (RightMargin(before, among ?? LineBoxes()) is not { } margin) return true;
        return before.MaxX + after.Width > margin - LineWrapTolerance;
    }

    internal IReadOnlyList<PdfRect> LineBoxes() => [.. Lines.Select(line => line.Bounds).Where(box => !box.IsEmpty)];

    /// <summary>
    /// The right edge lines normally reach in the column that holds
    /// <paramref name="box"/>: the upper quartile of the right edges of the
    /// lines that overlap its line horizontally. Overlap keeps a two-column
    /// page to its own column; the quartile rather than the maximum keeps a
    /// title spanning both columns, or one overlong line, from moving the
    /// margin. Null with fewer than three such lines.
    /// </summary>
    internal static double? RightMargin(PdfRect box, IReadOnlyList<PdfRect> lines)
    {
        // The whole line the box sits on, if there is one.
        var line = lines.Where(candidate => candidate.MinY <= box.MidY && box.MidY <= candidate.MaxY && candidate.Overlaps(box))
            .Cast<PdfRect?>().FirstOrDefault() ?? box;
        double[] rights = [.. lines.Where(other => other.MinX < line.MaxX && line.MinX < other.MaxX).Select(other => other.MaxX).Order()];
        return rights.Length < 3 ? null : rights[(rights.Length - 1) * 3 / 4];
    }

    /// <summary>A box in half the space of a <see cref="PdfRect"/>: a page has thousands.</summary>
    internal readonly record struct Box(float X, float Y, float Width, float Height)
    {
        public static Box None { get; } = new(float.PositiveInfinity, float.PositiveInfinity, 0, 0);

        public static Box From(PdfRect rect) => rect.IsNull ? None : new((float)rect.X, (float)rect.Y, (float)rect.Width, (float)rect.Height);

        public PdfRect Rect => new(X, Y, Width, Height);
    }
}

/// <summary>
/// Page space turned so that text runs left to right: a direction is the
/// number of quarter turns anticlockwise that the text itself was given.
/// </summary>
internal static class ReadingSpace
{
    public static PdfPoint Turn(PdfPoint point, int direction) => direction switch
    {
        1 => new(point.Y, -point.X),
        2 => new(-point.X, -point.Y),
        3 => new(-point.Y, point.X),
        _ => point,
    };

    public static PdfRect Turn(PdfRect rect, int direction)
    {
        if (direction == 0 || rect.IsNull) return rect;
        PdfPoint a = Turn(new PdfPoint(rect.MinX, rect.MinY), direction), b = Turn(new PdfPoint(rect.MaxX, rect.MaxY), direction);
        return new(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y));
    }

    /// <summary>From the clockwise angle in radians that PDFium reports, to the nearest quarter turn.</summary>
    public static int Direction(float angle) => (4 - (int)Math.Round(angle / (Math.PI / 2)) % 4) % 4;
}

/// <summary>Puts a page's text together from PDFium's characters, in the order it gives them.</summary>
internal sealed class PageTextBuilder(PdfRect visible)
{
    private readonly StringBuilder text = new();
    private readonly List<PdfPageText.Box> boxes = [];
    private readonly List<PdfPageText.Line> lines = [];

    private int lineStart;
    /// <summary>The line so far, and its last character, in reading space.</summary>
    private PdfRect lineBox = PdfRect.Null, lastBox = PdfRect.Null;
    private int direction;
    private bool breakDue, spaceDue, afterHyphen;

    public void AddScan(PdfRect area)
    {
        Append('\uFFFC', area);
        Append('\n', PdfRect.Null);
        lineStart = text.Length;
    }

    /// <summary>A character PDFium put in: the end of a line, or a space for a gap.</summary>
    public void AddGenerated(uint unicode)
    {
        if (unicode is '\r' or '\n') breakDue = true;
        else spaceDue = true;
    }

    public void Add(uint unicode, PdfRect box, float angle, bool endsInHyphen)
    {
        if (!Rune.TryCreate(unicode, out var rune) && !char.IsSurrogate((char)unicode)) return;
        // Some files carry control characters, or real line breaks, as text.
        if (unicode is '\r' or '\n' or 0x2028 or 0x2029)
        {
            breakDue = true;
            return;
        }
        if (unicode < ' ')
        {
            if (unicode == '\t') spaceDue = true;
            return;
        }
        if (!box.IsEmpty && !box.Overlaps(visible)) return;

        int turned = ReadingSpace.Direction(angle);
        var placed = ReadingSpace.Turn(box, turned);
        if (text.Length > lineStart)
        {
            if (breakDue ? !ContinuesLine(placed, turned) : afterHyphen && BeginsLine(placed)) EndLine();
            else if (spaceDue && text[^1] != ' ' && unicode != ' ') Append(' ', PdfRect.Null);
        }
        breakDue = spaceDue = false;

        if (text.Length == lineStart) direction = turned;
        Span<char> units = stackalloc char[2];
        int length = 1;
        if (rune.Value != 0) length = rune.EncodeToUtf16(units);
        else units[0] = (char)unicode;
        foreach (char unit in units[..length]) Append(unit, box);

        if (!placed.IsEmpty)
        {
            lineBox = lineBox.Union(placed);
            lastBox = placed;
        }
        if (unicode != ' ') afterHyphen = endsInHyphen;
    }

    /// <summary>
    /// PDFium ends a line wherever two pieces of text do not overlap in
    /// height, going by their ink, so a raised note number or a quotation mark
    /// set on its own can seem to. Not when their full heights do and the one
    /// follows directly on the other.
    /// </summary>
    private bool ContinuesLine(PdfRect box, int turned)
    {
        if (box.IsEmpty || lastBox.IsEmpty || turned != direction) return false;
        double overlap = Math.Min(box.MaxY, lastBox.MaxY) - Math.Max(box.MinY, lastBox.MinY);
        double height = Math.Max(box.Height, lastBox.Height), gap = box.MinX - lastBox.MaxX;
        if (overlap < Math.Min(box.Height, lastBox.Height) / 2 || gap < -height / 4 || gap > height) return false;
        if (gap > height / 6) spaceDue = true;
        return true;
    }

    /// <summary>PDFium joins a word broken by a hyphen without a line break; this finds the break again.</summary>
    private bool BeginsLine(PdfRect box) =>
        !box.IsEmpty && !lastBox.IsEmpty && (box.MinX < lastBox.MinX || box.MinY >= lineBox.MaxY || box.MaxY <= lineBox.MinY);

    private void EndLine()
    {
        CloseLine();
        Append('\n', PdfRect.Null);
        lineStart = text.Length;
        lineBox = lastBox = PdfRect.Null;
        afterHyphen = false;
    }

    private void CloseLine()
    {
        if (text.Length > lineStart) lines.Add(new(new TextRange(lineStart, text.Length - lineStart), direction));
    }

    private void Append(char unit, PdfRect box)
    {
        text.Append(unit);
        boxes.Add(PdfPageText.Box.From(box));
    }

    public PdfPageText Build(int page, PdfPageGeometry geometry, PdfRect scan)
    {
        CloseLine();
        // A picture with no words has no text at all, as on the Mac.
        if (lines.Count == 0) return new(page, geometry, "", [], [], scan);
        return new(page, geometry, text.ToString(), [.. boxes], [.. lines], scan);
    }
}
