namespace Glassine.Core;

/// <summary>
/// Where a page's text is, computed from the text and per-character boxes
/// rather than from the PDF engine's own point hit-testing.
/// </summary>
/// <remarks>
/// Why it exists: on a scanned page with an invisible OCR layer, the kind JSTOR
/// serves, the Mac's PDF engine puts the page image into the page's text as one
/// U+FFFC (object replacement) character whose bounds cover the whole page, and
/// every point-based lookup lands on that character instead of the words
/// beneath it. The text and its boxes are still right, so this answers the same
/// questions from them: which caret is nearest a point, and what a drag,
/// double-click or triple-click between two points should select.
///
/// Pure geometry: indices are UTF-16 offsets into <see cref="Text"/>, and the
/// boxes come from a function. Coordinates are page space, origin bottom-left,
/// y up.
/// </remarks>
public sealed class PageTextMap
{
    public enum Granularity
    {
        Character,
        Word,
        Line,
    }

    /// <summary>A U+FFFC in the text: an image or other object put in line.</summary>
    /// <param name="IsTextBearing">Real text lies on top of it: the image is a scan under an OCR layer.</param>
    public readonly record struct Graphic(int Index, PdfRect Rect, bool IsTextBearing);

    /// <summary>
    /// A run of text between line breaks (or graphics), with the union of its
    /// characters' boxes and the characters that have one, in text order.
    /// </summary>
    private sealed record Line(TextRange Range, PdfRect Rect, List<Glyph> Glyphs);

    private readonly record struct Glyph(int Index, double MinX, double MaxX)
    {
        public double MidX => (MinX + MaxX) / 2;
    }

    private readonly record struct Hit(int Line, int Character, int Caret);

    /// <summary>
    /// How many real characters must sit on a graphic before it counts as a
    /// scan under text rather than a figure beside it.
    /// </summary>
    private const int TextBearingThreshold = 3;

    /// <summary>
    /// How much more a vertical miss counts than a horizontal one when finding
    /// the line nearest a point. A point in the leading between two lines of
    /// one column should go to one of them, not to the line level with it in
    /// the next column over.
    /// </summary>
    private const double VerticalWeight = 3;

    private const char ObjectReplacement = '\uFFFC';

    private readonly List<Line> lines = [];

    /// <param name="text">The page's text.</param>
    /// <param name="bounds">
    /// The box of the character at a UTF-16 index of <paramref name="text"/>, in
    /// page space. A null, zero or non-finite rectangle means it has none.
    /// Called once per character, except for line breaks.
    /// </param>
    public PageTextMap(string text, Func<int, PdfRect> bounds)
    {
        Text = text;
        var graphicSlots = new List<(int Index, PdfRect Rect)>();
        var textCenters = new List<PdfPoint>();
        int start = 0;
        List<Glyph> glyphs = [];
        var rect = PdfRect.Null;

        void CloseLine(int end)
        {
            if (glyphs.Count > 0) lines.Add(new Line(new TextRange(start, end - start), rect, glyphs));
            glyphs = [];
            rect = PdfRect.Null;
            start = end + 1;
        }

        for (int index = 0; index < text.Length; index++)
        {
            char unit = text[index];
            if (unit == ObjectReplacement)
            {
                CloseLine(index);
                graphicSlots.Add((index, bounds(index).OrZeroIfUnusable()));
                continue;
            }
            if (unit is '\n' or '\r' or '\u2028' or '\u2029')
            {
                // A break's own box is not trusted: the Mac's engine has been
                // seen to hand back the whole-page graphic's rectangle for one.
                CloseLine(index);
                continue;
            }
            var box = bounds(index).OrZeroIfUnusable();
            // In the range, but no use for geometry.
            if (!(box.Width > 0)) continue;
            glyphs.Add(new Glyph(index, box.MinX, box.MaxX));
            rect = rect.Union(box);
            if (unit is not (' ' or '\t' or '\u00A0')) textCenters.Add(new PdfPoint(box.MidX, box.MidY));
        }
        CloseLine(text.Length);

        Graphics = [.. graphicSlots.Select(slot => new Graphic(slot.Index, slot.Rect,
            textCenters.Where(slot.Rect.Contains).Take(TextBearingThreshold).Count() >= TextBearingThreshold))];
    }

    public string Text { get; }

    public IReadOnlyList<Graphic> Graphics { get; }

    // Questions about graphics

    /// <summary>The graphic at <paramref name="index"/> has text on top of it.</summary>
    public bool IsTextBearingGraphic(int index) =>
        Graphics.Any(graphic => graphic.Index == index && graphic.IsTextBearing);

    /// <summary>The point lies on a scan that carries text.</summary>
    public bool TextBearingGraphicContains(PdfPoint point) =>
        Graphics.Any(graphic => graphic.IsTextBearing && graphic.Rect.Contains(point));

    /// <summary>
    /// <paramref name="range"/> minus any text-bearing graphic characters
    /// inside it, as the runs that are left. Empty runs are dropped.
    /// </summary>
    public IReadOnlyList<TextRange> RemovingTextBearingGraphics(TextRange range)
    {
        var kept = new List<TextRange>();
        int location = range.Location;
        foreach (var graphic in Graphics)
        {
            if (!graphic.IsTextBearing || !range.Contains(graphic.Index)) continue;
            if (graphic.Index > location) kept.Add(new TextRange(location, graphic.Index - location));
            location = graphic.Index + 1;
        }
        if (range.End > location) kept.Add(new TextRange(location, range.End - location));
        return kept;
    }

    // Points to text

    /// <summary>
    /// The insertion point nearest <paramref name="point"/>: before the nearest
    /// character when the point is left of its middle, after it otherwise.
    /// Null when the page has no text with geometry.
    /// </summary>
    public int? Caret(PdfPoint point) => HitAt(point)?.Caret;

    /// <summary>
    /// The character under <paramref name="point"/>, and only a real hit:
    /// horizontally inside the character's box and vertically inside its line.
    /// For link detection, where "nearest" would turn a click in the margin
    /// into a click on a word.
    /// </summary>
    public int? StrictCharacterIndex(PdfPoint point)
    {
        foreach (var line in lines)
        {
            if (point.Y < line.Rect.MinY || point.Y > line.Rect.MaxY) continue;
            foreach (var glyph in line.Glyphs)
            {
                if (glyph.MinX <= point.X && point.X <= glyph.MaxX) return glyph.Index;
            }
        }
        return null;
    }

    /// <summary>
    /// Whether <paramref name="point"/> is on a line of text, between its words
    /// included. For the pointer: an I-beam over the lines and an arrow in the
    /// margins. A hair of slack keeps the I-beam steady along a line's edge.
    /// </summary>
    public bool IsOverTextLine(PdfPoint point) => lines.Any(line => line.Rect.InsetBy(-2, -1).Contains(point));

    /// <summary>
    /// What a press at <paramref name="from"/> dragged to <paramref name="to"/>
    /// selects, at the given granularity. Null when nothing would be selected
    /// (a character drag that never crossed a character's middle) or the page
    /// has no text.
    /// </summary>
    public TextRange? Range(PdfPoint from, PdfPoint to, Granularity granularity)
    {
        if (HitAt(from) is not { } a || HitAt(to) is not { } b) return null;
        switch (granularity)
        {
            case Granularity.Word:
                TextRange first = WordRange(a), last = WordRange(b);
                return Between(Math.Min(first.Location, last.Location), Math.Max(first.End, last.End));
            case Granularity.Line:
                return Between(lines[Math.Min(a.Line, b.Line)].Range.Location, lines[Math.Max(a.Line, b.Line)].Range.End);
            default:
                return Between(Math.Min(a.Caret, b.Caret), Math.Max(a.Caret, b.Caret));
        }
    }

    /// <summary>
    /// From <paramref name="point"/> to the end of the page's text: the first
    /// page's share of a drag that continues onto the next page.
    /// </summary>
    public TextRange? RangeToEnd(PdfPoint point, Granularity granularity)
    {
        if (HitAt(point) is not { } hit) return null;
        int start = granularity switch
        {
            Granularity.Word => WordRange(hit).Location,
            Granularity.Line => lines[hit.Line].Range.Location,
            _ => hit.Caret,
        };
        return Between(start, lines[^1].Range.End);
    }

    /// <summary>
    /// From the start of the page's text to <paramref name="point"/>: the last
    /// page's share of a drag that began on an earlier page.
    /// </summary>
    public TextRange? RangeFromStart(PdfPoint point, Granularity granularity)
    {
        if (HitAt(point) is not { } hit) return null;
        int end = granularity switch
        {
            Granularity.Word => WordRange(hit).End,
            Granularity.Line => lines[hit.Line].Range.End,
            _ => hit.Caret,
        };
        return Between(lines[0].Range.Location, end);
    }

    private static TextRange? Between(int start, int end) => end > start ? new TextRange(start, end - start) : null;

    // Hit testing

    /// <summary>The nearest line, then the horizontally nearest character on it.</summary>
    /// <remarks>
    /// Containment is never required: OCR glyph boxes are often a fraction of
    /// the printed line's height, so a click on a visible letter can miss its
    /// box entirely and has to fall to the nearest one. A tie goes to the
    /// earlier line, and to the earlier character.
    /// </remarks>
    private Hit? HitAt(PdfPoint point)
    {
        int best = -1;
        double bestScore = 0;
        for (int number = 0; number < lines.Count; number++)
        {
            var r = lines[number].Rect;
            double score = Miss(point.X, r.MinX, r.MaxX) + VerticalWeight * Miss(point.Y, r.MinY, r.MaxY);
            if (best >= 0 && !(score < bestScore)) continue;
            best = number;
            bestScore = score;
        }
        if (best < 0) return null;

        // A line is only kept when it has a glyph.
        var glyphs = lines[best].Glyphs;
        var nearest = glyphs[0];
        double nearestDistance = Miss(point.X, nearest.MinX, nearest.MaxX);
        foreach (var glyph in glyphs)
        {
            double distance = Miss(point.X, glyph.MinX, glyph.MaxX);
            if (!(distance < nearestDistance)) continue;
            nearest = glyph;
            nearestDistance = distance;
        }
        return new Hit(best, nearest.Index, point.X < nearest.MidX ? nearest.Index : nearest.Index + 1);
    }

    /// <summary>How far <paramref name="value"/> lies outside the span; 0 inside it.</summary>
    private static double Miss(double value, double min, double max) => Math.Max(Math.Max(min - value, 0), value - max);

    /// <summary>
    /// The word containing the hit character, found the way the text system
    /// finds words; a hit on punctuation or a space selects just that character
    /// (a double-click on "scholars," selects "scholars").
    /// </summary>
    private TextRange WordRange(Hit hit) =>
        WordBreaks.WordAt(Text, lines[hit.Line].Range, hit.Character) ?? new TextRange(hit.Character, 1);

    // Characters

    /// <summary>
    /// A string with an object replacement character and nothing else but
    /// whitespace: the text of a selection that holds only an image.
    /// </summary>
    public static bool IsGraphicOnly(string text)
    {
        bool sawGraphic = false;
        foreach (char c in text)
        {
            if (c == ObjectReplacement) sawGraphic = true;
            else if (!TextElements.IsWhitespaceOrNewline(c)) return false;
        }
        return sawGraphic;
    }
}
