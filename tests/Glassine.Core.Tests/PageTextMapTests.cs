using System.Text;
using static Glassine.Core.PageTextMap.Granularity;

namespace Glassine.Core.Tests;

public class PageTextMapTests
{
    /// <summary>
    /// Lays text down with known geometry: every character <c>Advance</c> wide,
    /// each line's glyph boxes <see cref="GlyphHeight"/> tall from its baseline.
    /// A page image (U+FFFC) can be put anywhere in the text with its own
    /// rectangle.
    /// </summary>
    private sealed class Layout
    {
        private const double Advance = 6;
        private readonly StringBuilder text = new();

        public List<PdfRect> Boxes { get; } = [];
        public double GlyphHeight { get; init; } = 10;
        public string Text => text.ToString();

        /// <summary>
        /// Starts a new line (a newline first, unless at the start or right
        /// after a graphic) and returns the UTF-16 index of its first character.
        /// </summary>
        public int Line(string line, double x, double y)
        {
            if (text.Length > 0 && text[^1] != '\uFFFC') Break();
            int start = Boxes.Count;
            for (int offset = 0; offset < line.Length; offset++) Boxes.Add(new PdfRect(x + offset * Advance, y, Advance, GlyphHeight));
            text.Append(line);
            return start;
        }

        public void Graphic(PdfRect rect)
        {
            if (text.Length > 0) Break();
            text.Append('\uFFFC');
            Boxes.Add(rect);
        }

        private void Break()
        {
            text.Append('\n');
            Boxes.Add(default);
        }

        public PageTextMap Map => new(Text, index => Boxes[index]);

        /// <summary>The middle of character <paramref name="index"/>, nudged left or right of its centre.</summary>
        public PdfPoint Point(int index, bool right = false)
        {
            var r = Boxes[index];
            return new PdfPoint(right ? r.MaxX - 1 : r.MinX + 1, r.MidY);
        }

        public string? String(TextRange? range) => range?.In(Text);
    }

    private static readonly PdfRect Scan = new(0, 0, 612, 792);

    /// <summary>Three lines down one column, 14 pt apart, under a page-sized scan.</summary>
    private static (Layout, int[]) Column()
    {
        var layout = new Layout();
        layout.Graphic(Scan);
        int[] starts =
        [
            layout.Line("First line of text.", 72, 700),
            layout.Line("Here scholars, argue it.", 72, 686),
            layout.Line("Third line ends here.", 72, 672),
        ];
        return (layout, starts);
    }

    /// <summary>Caret: left half before the character, right half after it.</summary>
    [Fact]
    public void CaretInsideLine()
    {
        var (layout, starts) = Column();
        var map = layout.Map;
        int third = starts[1] + 2;
        Assert.Equal(third, map.Caret(layout.Point(third)));
        Assert.Equal(third + 1, map.Caret(layout.Point(third, right: true)));
    }

    /// <summary>Caret: past the end of a line, before its start.</summary>
    [Fact]
    public void CaretOutsideLine()
    {
        var (layout, starts) = Column();
        var map = layout.Map;
        int end = starts[1] + "Here scholars, argue it.".Length;
        Assert.Equal(end, map.Caret(new(500, 690)));
        Assert.Equal(starts[1], map.Caret(new(10, 690)));
    }

    /// <summary>Caret: a point in the leading goes to the nearer line.</summary>
    [Fact]
    public void CaretBetweenLines()
    {
        var (layout, starts) = Column();
        var map = layout.Map;
        // Line 1 spans y 700...710, line 2 686...696.
        Assert.Equal(starts[0], map.Caret(new(73, 698.5)));
        Assert.Equal(starts[1], map.Caret(new(73, 697.5)));
    }

    /// <summary>Caret: OCR glyph boxes shorter than the printed line still claim the click.</summary>
    [Fact]
    public void ShortGlyphBoxes()
    {
        var layout = new Layout { GlyphHeight = 3 };
        layout.Graphic(Scan);
        int upper = layout.Line("upper words", 72, 714);
        int lower = layout.Line("lower words", 72, 700);
        var map = layout.Map;
        // On the visible x-height of the lower line, well above its boxes.
        Assert.Equal(lower, map.Caret(new(73, 706)));
        Assert.Equal(upper, map.Caret(new(73, 712)));
        // But a strict hit needs the box itself.
        Assert.Null(map.StrictCharacterIndex(new(73, 706)));
        Assert.Equal(lower, map.StrictCharacterIndex(new(73, 701)));
    }

    /// <summary>Two columns: the leading between two lines beats the line level with it across the gutter.</summary>
    [Fact]
    public void TwoColumns()
    {
        var layout = new Layout();
        layout.Graphic(Scan);
        // Left column x 72...252, right column x 300...480, lines at 700 and 686.
        int leftTop = layout.Line("left column top line text.", 72, 700);
        int leftNext = layout.Line("left column next line text", 72, 686);
        int rightTop = layout.Line("right column top line text", 300, 703);
        layout.Line("right column next line txt", 300, 689);
        var map = layout.Map;
        // Just right of the left column's end, in its leading (y 697), where the
        // right column has a line (703...713) only 3 pt above: still the left.
        int? caret = map.Caret(new(240, 697.5));
        Assert.NotNull(caret);
        Assert.True((caret >= leftTop && caret <= leftTop + 26) || (caret >= leftNext && caret <= leftNext + 26));
        // Inside the right column it is the right column.
        Assert.Equal(rightTop + 3, map.Caret(layout.Point(rightTop + 3)));
    }

    /// <summary>Character drag: the text between the carets, null when they meet.</summary>
    [Fact]
    public void CharacterRange()
    {
        var (layout, starts) = Column();
        var map = layout.Map;
        var from = layout.Point(starts[0] + 6); // "line ..."
        var to = layout.Point(starts[1] + 3, right: true); // "...Here"
        Assert.Equal("line of text.\nHere", layout.String(map.Range(from, to, Character)));
        // Backwards gives the same.
        Assert.Equal("line of text.\nHere", layout.String(map.Range(to, from, Character)));
        Assert.Null(map.Range(from, from, Character));
    }

    /// <summary>Word: the word under the point; punctuation alone; a span of words.</summary>
    [Fact]
    public void WordRange()
    {
        var (layout, starts) = Column();
        var map = layout.Map;
        int scholars = starts[1] + 5;
        var point = layout.Point(scholars + 3);
        Assert.Equal("scholars", layout.String(map.Range(point, point, Word)));
        var comma = layout.Point(scholars + 8);
        Assert.Equal(",", layout.String(map.Range(comma, comma, Word)));
        var argue = layout.Point(scholars + 11);
        Assert.Equal("scholars, argue", layout.String(map.Range(point, argue, Word)));
    }

    /// <summary>Line: whole lines between the two points, without the final newline.</summary>
    [Fact]
    public void LineRange()
    {
        var (layout, starts) = Column();
        var map = layout.Map;
        var one = layout.Point(starts[1] + 4);
        Assert.Equal("Here scholars, argue it.", layout.String(map.Range(one, one, Line)));
        var three = layout.Point(starts[2] + 1);
        Assert.Equal("Here scholars, argue it.\nThird line ends here.", layout.String(map.Range(three, one, Line)));
    }

    /// <summary>Edges: to the end of the page and from its start, never including the scan.</summary>
    [Fact]
    public void Edges()
    {
        var (layout, starts) = Column();
        var map = layout.Map;
        var point = layout.Point(starts[1] + 5);
        Assert.Equal("scholars, argue it.\nThird line ends here.", layout.String(map.RangeToEnd(point, Character)));
        Assert.Equal("First line of text.\nHere scholars", layout.String(map.RangeFromStart(point, Word)));
        Assert.Equal("Here scholars, argue it.\nThird line ends here.", layout.String(map.RangeToEnd(point, Line)));
    }

    /// <summary>A scan with text on it is text-bearing; a figure in the margin is not.</summary>
    [Fact]
    public void TextBearing()
    {
        var layout = new Layout();
        layout.Graphic(Scan);
        layout.Line("Body text on the scan.", 72, 700);
        layout.Graphic(new(400, 100, 100, 100));
        layout.Line("Caption.", 400, 80);
        var map = layout.Map;
        Assert.Equal([true, false], map.Graphics.Select(graphic => graphic.IsTextBearing));
        Assert.True(map.IsTextBearingGraphic(0));
        Assert.False(map.IsTextBearingGraphic(map.Graphics[1].Index));
        Assert.True(map.TextBearingGraphicContains(new(300, 300)));
        // The figure lies on the scan too, so the scan answers there.
        Assert.True(map.TextBearingGraphicContains(new(450, 150)));
    }

    /// <summary>A graphic without text over it is not text-bearing, and nothing claims a point.</summary>
    [Fact]
    public void BareGraphic()
    {
        var layout = new Layout();
        layout.Graphic(new(0, 400, 612, 392));
        layout.Line("Text below the picture.", 72, 300);
        var map = layout.Map;
        Assert.False(Assert.Single(map.Graphics).IsTextBearing);
        Assert.False(map.TextBearingGraphicContains(new(300, 600)));
    }

    /// <summary>Removing text-bearing graphics splits a range around them.</summary>
    [Fact]
    public void RemovingGraphics()
    {
        var layout = new Layout();
        layout.Line("before", 72, 700);
        layout.Graphic(Scan);
        layout.Line("after the scan", 72, 600);
        var map = layout.Map;
        var parts = map.RemovingTextBearingGraphics(new(0, layout.Text.Length));
        Assert.Equal(["before\n", "after the scan"], parts.Select(part => part.In(layout.Text)));
        Assert.Equal([new TextRange(0, 3)], map.RemovingTextBearingGraphics(new(0, 3)));
    }

    /// <summary>Strict index: inside a character only.</summary>
    [Fact]
    public void StrictIndex()
    {
        var (layout, starts) = Column();
        var map = layout.Map;
        Assert.Equal(starts[2] + 4, map.StrictCharacterIndex(layout.Point(starts[2] + 4)));
        Assert.Null(map.StrictCharacterIndex(new(30, 705))); // margin
        Assert.Null(map.StrictCharacterIndex(new(80, 698))); // leading
    }

    /// <summary>Over a text line: on a word or between words, not the margin or the leading.</summary>
    [Fact]
    public void OverTextLine()
    {
        var (layout, starts) = Column();
        var map = layout.Map;
        Assert.True(map.IsOverTextLine(layout.Point(starts[2] + 4)));
        Assert.False(map.IsOverTextLine(new(30, 705))); // margin
        Assert.False(map.IsOverTextLine(new(80, 698))); // leading
    }

    /// <summary>Empty boxes stay in the text but not in the geometry; no text means no caret.</summary>
    [Fact]
    public void EmptyBoxes()
    {
        var layout = new Layout();
        layout.Graphic(Scan);
        int start = layout.Line("a b", 72, 700);
        layout.Boxes[start + 1] = default; // the space has no box
        var map = layout.Map;
        Assert.Equal(start + 2, map.Caret(layout.Point(start + 2)));
        Assert.Equal("a b", layout.String(map.Range(layout.Point(start), layout.Point(start + 2, right: true), Character)));
        Assert.Null(new PageTextMap("\uFFFC", _ => new(0, 0, 10, 10)).Caret(default));
    }

    /// <summary>Graphic-only text.</summary>
    [Fact]
    public void GraphicOnly()
    {
        Assert.True(PageTextMap.IsGraphicOnly("\uFFFC"));
        Assert.True(PageTextMap.IsGraphicOnly(" \uFFFC\n"));
        Assert.False(PageTextMap.IsGraphicOnly("\uFFFCtext"));
        Assert.False(PageTextMap.IsGraphicOnly(""));
        Assert.False(PageTextMap.IsGraphicOnly("  "));
    }

    // Where .NET differs from Foundation

    /// <summary>
    /// The words Foundation finds, as the Mac reports them for the same text.
    /// Each <c>|</c> marks an end of the word (or lone character) at the caret.
    /// </summary>
    [Theory]
    [InlineData("I |don't| know", 4)]
    [InlineData("I |don’t| know", 4)]
    [InlineData("‘|quoted|’", 3)]
    [InlineData("a |3.14| b", 3)]
    [InlineData("a |1,000|, b", 3)]
    [InlineData("the |U.S|. Code", 5)]
    [InlineData("the U.S|.| Code", 7)]
    [InlineData("the |well|-known", 5)]
    [InlineData("|snake_case|", 2)]
    [InlineData("at |example.com|/a", 5)]
    [InlineData("note|:|this", 4)]
    [InlineData("|e\u0301te\u0301|!", 1)]
    [InlineData("§| |1", 1)]
    [InlineData("AI|는|", 2)]
    public void WordsAsFoundationFindsThem(string marked, int index)
    {
        int start = marked.IndexOf('|'), end = marked.LastIndexOf('|') - 1;
        string text = marked.Replace("|", "");
        var map = new PageTextMap(text, i => new(i * 6, 0, 6, 10));
        var point = new PdfPoint(index * 6 + 1, 5);
        Assert.Equal(new TextRange(start, end - start), map.Range(point, point, Word));
    }

    /// <summary>Indices are UTF-16 code units, so an emoji takes two.</summary>
    [Fact]
    public void IndicesAreCodeUnits()
    {
        var map = new PageTextMap("🌊 sea", i => new(i * 6, 0, 6, 10));
        Assert.Equal(new TextRange(3, 3), map.Range(new(25, 5), new(25, 5), Word));
    }

    [Fact]
    public void UnusableBoxesAreIgnored()
    {
        PdfRect[] boxes = [PdfRect.Null, new(double.NaN, 0, 6, 10), new(0, 0, double.PositiveInfinity, 10), new(24, 10, -6, -10)];
        var map = new PageTextMap("abcd", i => boxes[i]);
        Assert.Equal(3, map.StrictCharacterIndex(new(20, 5)));
        Assert.Equal(3, map.Caret(new(-100, 5)));
    }
}
