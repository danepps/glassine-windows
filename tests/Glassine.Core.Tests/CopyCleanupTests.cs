using Line = Glassine.Core.CopyCleanup.Line;

namespace Glassine.Core.Tests;

public class CopyCleanupTests
{
    /// <summary>
    /// Lays synthetic lines down a column the way a typesetter would: 72 pt left
    /// margin, 300 pt right margin, 12 pt type on 14 pt leading, top line at y
    /// 720, each line below the last (y grows <em>upward</em>, so "down"
    /// subtracts).
    /// </summary>
    private sealed class ColumnLayout(double left = 72, double right = 300, double top = 720)
    {
        private const double LineHeight = 12, Leading = 14;
        private double y = top;

        public List<Line> Lines { get; } = [];

        /// <summary>
        /// One line. <paramref name="indent"/> moves its left edge in,
        /// <paramref name="width"/> shortens it (the default runs to the right
        /// margin), <paramref name="gap"/> adds leading above it, and
        /// <paramref name="top"/> resets the vertical position, as a new page does.
        /// </summary>
        public ColumnLayout Add(string text, double indent = 0, double? width = null, double gap = 0, int page = 0, double? top = null)
        {
            y = (top ?? y) - Leading - gap;
            double x = left + indent;
            Lines.Add(new Line(text, new PdfRect(x, y, width ?? right - x, LineHeight), page));
            return this;
        }

        /// <summary>
        /// A second piece of the line just added, on the same baseline and
        /// starting <paramref name="gap"/> beyond where it ended: what the Mac's
        /// PDF engine reports when the font changes mid-line (a footnote marker,
        /// a small-caps name).
        /// </summary>
        public ColumnLayout Fragment(string text, double gap = 0, double width = 40)
        {
            var last = Lines[^1];
            Lines.Add(new Line(text, new PdfRect(last.Bounds.MaxX + gap, last.Bounds.MinY, width, LineHeight), last.Page));
            return this;
        }

        /// <summary>A blank line, which is a paragraph break stated outright.</summary>
        public ColumnLayout Blank()
        {
            y -= Leading;
            Lines.Add(new Line("", default, 0));
            return this;
        }
    }

    /// <summary>A dictionary that knows exactly these words, for the hyphen decisions.</summary>
    private static Func<string, bool> Dictionary(params string[] words) =>
        new HashSet<string>(words, StringComparer.OrdinalIgnoreCase).Contains;

    // Joining

    /// <summary>Lines of one paragraph join with single spaces.</summary>
    [Fact]
    public void JoinsAParagraph()
    {
        var layout = new ColumnLayout();
        layout.Add("The Court held that the");
        layout.Add("statute was invalid on");
        layout.Add("its face and could not be");
        Assert.Equal(
            "The Court held that the statute was invalid on its face and could not be",
            CopyCleanup.Text(layout.Lines));
    }

    /// <summary>A syllable break loses its hyphen.</summary>
    [Fact]
    public void DropsASyllableHyphen()
    {
        var layout = new ColumnLayout();
        layout.Add("The text of the consti-");
        layout.Add("tution says otherwise");
        Assert.Equal(
            "The text of the constitution says otherwise",
            CopyCleanup.Text(layout.Lines));
    }

    /// <summary>A compound word keeps its hyphen when the dictionary knows both halves.</summary>
    [Fact]
    public void KeepsACompoundHyphen()
    {
        var layout = new ColumnLayout();
        layout.Add("It was a well-");
        layout.Add("known rule of law");
        var isWord = Dictionary("well", "known", "constitution", "rule", "law", "it", "was", "a");
        Assert.Equal(
            "It was a well-known rule of law",
            CopyCleanup.Text(layout.Lines, isWord));
    }

    /// <summary>The dictionary closes up a split word it recognises.</summary>
    [Fact]
    public void ClosesUpAKnownWord()
    {
        var layout = new ColumnLayout();
        layout.Add("The text of the consti-");
        layout.Add("tution says otherwise");
        var isWord = Dictionary("well", "known", "constitution");
        Assert.Equal(
            "The text of the constitution says otherwise",
            CopyCleanup.Text(layout.Lines, isWord));
    }

    /// <summary>Two fragments the dictionary cannot place close up anyway.</summary>
    [Fact]
    public void ClosesUpUnknownFragments()
    {
        var layout = new ColumnLayout();
        layout.Add("granted certio-");
        layout.Add("rari in the case");
        Assert.Equal(
            "granted certiorari in the case",
            CopyCleanup.Text(layout.Lines, Dictionary("case", "the")));
    }

    /// <summary>A capital after the hyphen keeps it.</summary>
    [Fact]
    public void KeepsHyphenBeforeACapital()
    {
        var layout = new ColumnLayout();
        layout.Add("the opinion in Smith-");
        layout.Add("Jones was unanimous");
        Assert.Equal(
            "the opinion in Smith-Jones was unanimous",
            CopyCleanup.Text(layout.Lines));
    }

    /// <summary>A numeric range keeps its hyphen.</summary>
    [Fact]
    public void KeepsHyphenInANumberRange()
    {
        var layout = new ColumnLayout();
        layout.Add("see pages 18-");
        layout.Add("19 of the brief");
        Assert.Equal(
            "see pages 18-19 of the brief",
            CopyCleanup.Text(layout.Lines));
    }

    /// <summary>A soft hyphen is always a line-break hyphen.</summary>
    [Fact]
    public void DropsASoftHyphen()
    {
        var layout = new ColumnLayout();
        layout.Add("the consti\u00AD");
        layout.Add("tution");
        Assert.Equal(
            "the constitution",
            CopyCleanup.Text(layout.Lines));
    }

    // Paragraph breaks

    /// <summary>A first-line indent starts a new paragraph.</summary>
    [Fact]
    public void IndentStartsAParagraph()
    {
        var layout = new ColumnLayout();
        layout.Add("the last line of the first paragraph");
        layout.Add("The second one begins here", indent: 18);
        Assert.Equal(
            "the last line of the first paragraph\nThe second one begins here",
            CopyCleanup.Text(layout.Lines));
    }

    /// <summary>A short line ending a sentence starts a new paragraph.</summary>
    [Fact]
    public void ShortTerminalLineStartsAParagraph()
    {
        var layout = new ColumnLayout();
        layout.Add("The Court held that the");
        layout.Add("statute was invalid.", width: 100);
        layout.Add("A second paragraph follows");
        Assert.Equal(
            "The Court held that the statute was invalid.\nA second paragraph follows",
            CopyCleanup.Text(layout.Lines));
    }

    /// <summary>A sentence ending at a full-width line stays inside its paragraph.</summary>
    [Fact]
    public void FullWidthSentenceEndDoesNotBreak()
    {
        var layout = new ColumnLayout();
        layout.Add("The Court held that the");
        layout.Add("statute was invalid on its face.");
        layout.Add("A second sentence follows it");
        Assert.Equal(
            "The Court held that the statute was invalid on its face."
            + " A second sentence follows it",
            CopyCleanup.Text(layout.Lines));
    }

    /// <summary>A line ending in a dash is not the end of a sentence.</summary>
    [Fact]
    public void DashIsNotTerminal()
    {
        var layout = new ColumnLayout();
        layout.Add("the rule --", width: 60);
        layout.Add("and its exception");
        Assert.Equal(
            "the rule -- and its exception",
            CopyCleanup.Text(layout.Lines));
    }

    /// <summary>A blank line is a paragraph break.</summary>
    [Fact]
    public void BlankLineBreaks()
    {
        var layout = new ColumnLayout();
        layout.Add("first paragraph");
        layout.Blank();
        layout.Add("second paragraph");
        Assert.Equal(
            "first paragraph\nsecond paragraph",
            CopyCleanup.Text(layout.Lines));
    }

    /// <summary>Extra leading between lines is a paragraph break.</summary>
    [Fact]
    public void ExtraLeadingBreaks()
    {
        var layout = new ColumnLayout();
        layout.Add("first paragraph");
        layout.Add("second paragraph", gap: 14);
        Assert.Equal(
            "first paragraph\nsecond paragraph",
            CopyCleanup.Text(layout.Lines));
    }

    /// <summary>Every line of a block quote is indented, so none of them breaks.</summary>
    [Fact]
    public void BlockQuoteJoins()
    {
        var layout = new ColumnLayout();
        layout.Add("the Court explained itself");
        layout.Add("A statute that reaches", indent: 18);
        layout.Add("this far is invalid on", indent: 18);
        layout.Add("its face and always was", indent: 18);
        Assert.Equal(
            "the Court explained itself\n"
            + "A statute that reaches this far is invalid on its face and always was",
            CopyCleanup.Text(layout.Lines));
    }

    /// <summary>A centred heading is a paragraph of its own.</summary>
    [Fact]
    public void CentredHeadingBreaksBothSides()
    {
        var layout = new ColumnLayout();
        layout.Add("the end of the previous section");
        layout.Add("II. The Rule", indent: 90, width: 60);
        layout.Add("The next section begins here");
        Assert.Equal(
            "the end of the previous section\nII. The Rule\nThe next section begins here",
            CopyCleanup.Text(layout.Lines));
    }

    /// <summary>A list marker starts an item.</summary>
    [Fact]
    public void ListMarkerBreaks()
    {
        var layout = new ColumnLayout();
        layout.Add("the statute lists three things");
        layout.Add("1. the first of them");
        layout.Add("that runs on to a second line");
        layout.Add("2. the second of them");
        layout.Add("(a) with a lettered clause");
        layout.Add("• and a bulleted one");
        Assert.Equal(
            "the statute lists three things\n"
            + "1. the first of them that runs on to a second line\n"
            + "2. the second of them\n"
            + "(a) with a lettered clause\n"
            + "• and a bulleted one",
            CopyCleanup.Text(layout.Lines));
    }

    /// <summary>A wrapped case name is not a roman-numeral list item.</summary>
    [Fact]
    public void CaseNameIsNotAListMarker()
    {
        var layout = new ColumnLayout();
        layout.Add("as the Court held in Brown");
        layout.Add("v. Board of Education");
        Assert.Equal(
            "as the Court held in Brown v. Board of Education",
            CopyCleanup.Text(layout.Lines));
    }

    // Pieces of one printed line

    /// <summary>A footnote marker cut off the end of a line is not a new paragraph.</summary>
    [Fact]
    public void SuperscriptFragmentRejoinsItsLine()
    {
        var layout = new ColumnLayout();
        layout.Add("the Court decided otherwise");
        layout.Add("in that Term,", width: 90);
        layout.Fragment("29 and said so", width: 138);
        layout.Add("in the opinion that followed");
        Assert.Equal(
            "the Court decided otherwise in that Term,29 and said so"
            + " in the opinion that followed",
            CopyCleanup.Text(layout.Lines));
    }

    /// <summary>A gap between two pieces of one line is a space.</summary>
    [Fact]
    public void SpacedFragmentKeepsItsSpace()
    {
        var layout = new ColumnLayout();
        layout.Add("28", width: 8);
        layout.Fragment("MICHAEL J. KLARMAN, FROM JIM CROW", gap: 4, width: 200);
        Assert.Equal(
            "28 MICHAEL J. KLARMAN, FROM JIM CROW",
            CopyCleanup.Text(layout.Lines));
    }

    /// <summary>A hyphen inside one printed line is not a line-end hyphen.</summary>
    [Fact]
    public void FragmentHyphenIsLeftAlone()
    {
        var layout = new ColumnLayout();
        layout.Add("the Lochner-", width: 70);
        layout.Fragment("era cases", width: 60);
        Assert.Equal(
            "the Lochner-era cases",
            CopyCleanup.Text(layout.Lines, Dictionary("era", "the")));
    }

    // Columns and pages

    /// <summary>Two columns on a page are separate columns, joined in reading order.</summary>
    [Fact]
    public void TwoColumnsJoinInOrder()
    {
        var left = new ColumnLayout(left: 72, right: 290);
        left.Add("the paragraph begins in");
        left.Add("the left column and runs");
        var right = new ColumnLayout(left: 320, right: 540);
        right.Add("on into the right column");
        right.Add("where it finishes");
        Assert.Equal(
            "the paragraph begins in the left column and runs on into the right column where it finishes",
            CopyCleanup.Text([.. left.Lines, .. right.Lines]));
    }

    /// <summary>A short line is measured against its own column's right margin.</summary>
    [Fact]
    public void ShortnessUsesTheOwnColumnMargin()
    {
        var left = new ColumnLayout(left: 72, right: 290);
        left.Add("the paragraph begins in");
        left.Add("the left column.", width: 80);
        var right = new ColumnLayout(left: 320, right: 540);
        right.Add("A new paragraph opens the");
        right.Add("right column");
        Assert.Equal(
            "the paragraph begins in the left column.\nA new paragraph opens the right column",
            CopyCleanup.Text([.. left.Lines, .. right.Lines]));
    }

    /// <summary>A running head across the page does not merge the columns beneath it.</summary>
    [Fact]
    public void RunningHeadDoesNotMergeColumns()
    {
        static Line At(string text, double x, double width, double y) => new(text, new PdfRect(x, y, width, 12), 0);
        // A page number and a title sharing the running head's baseline, then
        // two columns of one paragraph. Nothing may take the head's left edge
        // for the right column's margin, or its right edge for the left's.
        Line[] lines =
        [
            At("18", 72, 12, 730),
            At("THE JOURNAL OF THINGS", 300, 230, 730),
            At("the paragraph begins in", 72, 218, 700),
            At("the left column and runs", 72, 218, 686),
            At("past the foot of it, where", 72, 218, 672),
            At("it carries on into the right", 320, 220, 700),
            At("column and finishes", 320, 220, 686),
        ];
        Assert.Equal(
            "18 THE JOURNAL OF THINGS\n"
            + "the paragraph begins in the left column and runs past the foot of it,"
            + " where it carries on into the right column and finishes",
            CopyCleanup.Text(lines));
    }

    /// <summary>A sentence running across a page break joins.</summary>
    [Fact]
    public void PageBreakJoins()
    {
        var layout = new ColumnLayout();
        layout.Add("the sentence begins at the");
        layout.Add("foot of one page and", page: 0);
        layout.Add("continues at the head of", page: 1, top: 720);
        layout.Add("the next one", page: 1);
        Assert.Equal(
            "the sentence begins at the foot of one page and continues at the head of the next one",
            CopyCleanup.Text(layout.Lines));
    }

    // Shape of the output

    /// <summary>The paragraph separator is the caller's to choose.</summary>
    [Fact]
    public void ParagraphSeparatorIsHonoured()
    {
        var layout = new ColumnLayout();
        layout.Add("first paragraph");
        layout.Blank();
        layout.Add("second paragraph");
        Assert.Equal("first paragraph\n\nsecond paragraph", CopyCleanup.Text(layout.Lines, paragraphSeparator: "\n\n"));
    }

    /// <summary>Whitespace inside a line collapses, and empty input stays empty.</summary>
    [Fact]
    public void CollapsesWhitespace()
    {
        var layout = new ColumnLayout();
        layout.Add("  the   line \t was  padded  ");
        Assert.Equal("the line was padded", CopyCleanup.Text(layout.Lines));
        Assert.Equal("", CopyCleanup.Text([]));
        Assert.Equal("", CopyCleanup.Text(""));
    }

    // The text-only fallback

    /// <summary>The text-only path joins lines and keeps blank-line breaks.</summary>
    [Fact]
    public void TextOnlyFallback() =>
        Assert.Equal(
            "The text of the constitution says otherwise. A sentence ending a line is not a break.\nThe second paragraph.",
            CopyCleanup.Text("The text of the consti-\ntution says otherwise.\n"
                + "A sentence ending a line is not a break.\n\nThe second paragraph."));

    /// <summary>The text-only path applies the same hyphen rules.</summary>
    [Fact]
    public void TextOnlyHyphens()
    {
        Assert.Equal("a well-known rule", CopyCleanup.Text("a well-\nknown rule", Dictionary("well", "known")));
        Assert.Equal("pages 18-19", CopyCleanup.Text("pages 18-\n19"));
        Assert.Equal("certiorari", CopyCleanup.Text("certio-\nrari"));
        Assert.Equal("first\n\nsecond", CopyCleanup.Text("first\n\n\nsecond", paragraphSeparator: "\n\n"));
    }

    /// <summary>The text-only path splits CRLF and CR line ends as well as LF.</summary>
    [Fact]
    public void TextOnlyOtherLineEnds()
    {
        Assert.Equal("The text of the constitution says\notherwise.",
            CopyCleanup.Text("The text of the consti-\r\ntution says\r\n\r\notherwise."));
        Assert.Equal("The text of the constitution says\notherwise.",
            CopyCleanup.Text("The text of the consti-\rtution says\r\rotherwise."));
    }

    // Selections

    /// <summary>
    /// A selection is cleaned up through its own line geometry. The Mac's test
    /// draws a page and selects it; here the lines are given.
    /// </summary>
    [Fact]
    public void SelectionIsCleanedUp()
    {
        var layout = new ColumnLayout();
        layout.Add("the last line of the first paragraph");
        layout.Add("The second one begins here", indent: 18);
        Assert.Equal("the last line of the first paragraph\nThe second one begins here",
            CopyCleanup.TextForSelection(layout.Lines, "not used"));
    }

    /// <summary>With no usable box on any line, the selection's own text decides.</summary>
    [Fact]
    public void SelectionWithNoBoxesUsesItsText()
    {
        Line[] lines = [new("the consti-", PdfRect.Null, 0), new("tution", new PdfRect(0, 0, 40, 0), 0)];
        Assert.Equal("the constitution\nended", CopyCleanup.TextForSelection(lines, "the consti-\r\ntution\r\n\r\nended"));
    }

    /// <summary>A selection with no geometry reported still gets the text path.</summary>
    [Fact]
    public void SelectionWithoutGeometryFallsBack() =>
        Assert.Equal("the constitution", CopyCleanup.Text([new("the consti-", PdfRect.Null, 0), new("tution", PdfRect.Null, 0)]));

    // Scanned pages

    /// <summary>A scan's page image is dropped, without breaking a paragraph across the page turn.</summary>
    [Fact]
    public void DropsThePageImage()
    {
        var before = new ColumnLayout().Add("The paragraph runs to the foot of the").Lines;
        var after = new ColumnLayout().Add("page and carries on over the turn.", page: 1).Lines;
        // The next page's scan (U+FFFC with page-sized bounds) between them.
        var image = new Line("\uFFFC", new PdfRect(0, 0, 612, 792), 1);
        Assert.Equal("The paragraph runs to the foot of the page and carries on over the turn.",
            CopyCleanup.Text([.. before, image, .. after]));
    }

    /// <summary>Text-only path: page images are dropped too, and inline ones removed.</summary>
    [Fact]
    public void DropsThePageImageWithoutGeometry()
    {
        Assert.Equal("first line second line", CopyCleanup.Text("\uFFFC\nfirst line\n\uFFFC\nsecond line"));
        Assert.Equal("see the figure", CopyCleanup.Text("see the \uFFFC figure"));
    }

    // Ligatures

    [Fact]
    public void TakesLigaturesApart()
    {
        var lines = new ColumnLayout()
            .Add("An o\uFB03cial o\uFB00er to \uFB01nish the wa\uFB04es on the e\uFB03-")
            .Add("cient \uFB02ight.", width: 60).Lines;
        Assert.Equal("An official offer to finish the waffles on the efficient flight.", CopyCleanup.Text(lines, Dictionary("efficient")));
        Assert.Equal("official buffer", CopyCleanup.Text("o\uFB03cial\nbu\uFB00er"));
    }

    /// <summary>Only ligatures, not other compatibility characters.</summary>
    [Fact]
    public void LeavesOtherCharactersAlone()
    {
        Assert.Equal("stst", JoinedLetters.Apart("\uFB05\uFB06"));
        const string kept = "x² ½ № Ａ œ æ ĳ e\u0301 \u017Ft \uFB07 \uFAFF \U0001F6A2";
        Assert.Equal(kept, JoinedLetters.Apart(kept));
    }

    // Where C# strings and numbers differ from Swift's

    /// <summary>
    /// The margin is a rounded rank. Three lines at 0.25 give rank 0.5, which
    /// Swift rounds up to the second left edge (100). .NET's default would
    /// round down to the first (72), and the short lines would look centred.
    /// </summary>
    [Fact]
    public void QuartileRanksRoundAwayFromZero()
    {
        Line[] lines =
        [
            new("the first line", new PdfRect(100, 700, 60, 12), 0),
            new("the second line", new PdfRect(105, 686, 60, 12), 0),
            new("the third line", new PdfRect(72, 672, 228, 12), 0),
        ];
        Assert.Equal("the first line the second line the third line", CopyCleanup.Text(lines));
    }

    /// <summary>"é" in two code points is one letter, on either side of the hyphen.</summary>
    [Fact]
    public void AccentsWrittenApartStayInTheirWord()
    {
        Assert.Equal("the cafe\u0301teria", CopyCleanup.Text("the cafe\u0301-\nteria"));
        Assert.Equal("the ne\u0301e\u0301", CopyCleanup.Text("the ne\u0301-\ne\u0301"));
        Assert.Equal("the Pre\u0301-E\u0301tat", CopyCleanup.Text("the Pre\u0301-\nE\u0301tat"));
    }

    [Fact]
    public void NumbersAreMoreThanDigits()
    {
        // char.IsDigit knows none of these.
        Assert.Equal("x²-times", CopyCleanup.Text("x²-\ntimes"));
        Assert.Equal("第三-part", CopyCleanup.Text("第三-\npart"));
    }

    [Fact]
    public void AZeroWidthSpaceIsTrimmed() => Assert.Equal("the constitution", CopyCleanup.Text("the consti-\u200B\n\u200Btution"));

    [Fact]
    public void ExoticSpacesInsideALineAreKept() =>
        Assert.Equal("§\u00A02 of the\u2009Act", CopyCleanup.Text("§\u00A02  of the\u2009Act"));

    [Fact]
    public void AWordSplitOverManyLinesClosesUp() =>
        Assert.Equal("unconstitutional", CopyCleanup.Text("un-\ncon-\nstitu-\ntional", Dictionary("unconstitutional")));

    /// <summary>Joining looks only at the end of what is built, or this would take minutes.</summary>
    [Fact]
    public void ALongDocumentIsQuick()
    {
        string raw = string.Concat(Enumerable.Repeat("a line of the text that ends in a sylla-\nble and another\n", 50_000));
        var clock = System.Diagnostics.Stopwatch.StartNew();
        Assert.DoesNotContain("-", CopyCleanup.Text(raw));
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(10), $"{clock.Elapsed}");
    }
}
