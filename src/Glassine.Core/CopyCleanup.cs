using System.Text;

namespace Glassine.Core;

/// <summary>Turns a PDF selection into text a person can paste.</summary>
/// <remarks>
/// A PDF engine extracts what was <em>printed</em>: one hard line break per
/// typeset line, and words broken across a line end still carrying their hyphen
/// ("consti-" / "tution"). Pasted into Word or a mail message that is a wall of
/// ragged short lines with hyphens in the middle of words, and re-flowing it by
/// hand is the single most tedious thing about quoting from a PDF.
///
/// So the lines are put back together: the ones that belong to the same
/// paragraph are joined with a single space, a line-end hyphen is dropped when
/// it was a syllable break and kept when it belongs to the word ("well-known"),
/// and a real paragraph break stays a break. A ligature that the text holds as
/// one character comes out as its letters (<see cref="JoinedLetters"/>).
///
/// Where a paragraph ends is a question the text alone cannot answer (a
/// sentence ends mid-paragraph on nearly every page), so the decision is made
/// from the <em>geometry</em> of the lines, which is what a reader's eye uses
/// too: a first-line indent, a line that stops well short of the right margin
/// with a full stop on it, a wider gap, a centred heading.
///
/// Page coordinates put the origin at the bottom left with y growing upward, so
/// the <em>next</em> line down the page has the smaller <c>MinY</c>.
///
/// Characters are counted and classed as grapheme clusters throughout, as on
/// the Mac; see <see cref="TextElements"/>.
/// </remarks>
public static class CopyCleanup
{
    /// <summary>One printed line of a selection, with its geometry on its page.</summary>
    /// <param name="Text">The line's text, as extracted. Trimmed and space-collapsed here.</param>
    /// <param name="Bounds">The line's bounds in page space (origin bottom-left, y up); <see cref="PdfRect.Null"/> when unknown.</param>
    /// <param name="Page">
    /// The page's index in its document. Only ever compared, never indexed
    /// with, so a caller with one page can pass 0 for all of them.
    /// </param>
    public readonly record struct Line(string Text, PdfRect Bounds, int Page);

    // Entry points

    /// <summary>
    /// What Copy uses: the geometry-aware cleanup, or the text-only one when no
    /// line has usable bounds. Some generated documents report none, and a
    /// column of zero-width rectangles would make every heuristic here answer
    /// nonsense.
    /// </summary>
    /// <param name="lines">The selection's printed lines, in reading order.</param>
    /// <param name="selectedText">The whole selection as the engine extracts it, line breaks included.</param>
    public static string TextForSelection(IReadOnlyList<Line> lines, string selectedText,
        Func<string, bool>? isWord = null, string paragraphSeparator = "\n") =>
        lines.Any(line => line.Bounds.OrZeroIfUnusable() is { Width: > 0, Height: > 0 })
            ? Text(lines, isWord, paragraphSeparator)
            : Text(selectedText, isWord, paragraphSeparator);

    /// <summary>Geometry-aware cleanup.</summary>
    /// <param name="lines">The selection's printed lines, in reading order.</param>
    /// <param name="isWord">
    /// "Is this a word in the dictionary", for deciding whether a line-end
    /// hyphen belongs to the word. Null means no dictionary is available, in
    /// which case a hyphen before a lowercase letter is treated as a syllable
    /// break, which it usually is.
    /// </param>
    /// <param name="paragraphSeparator">
    /// What goes between paragraphs. One newline by default: a paste then gets
    /// one paragraph mark per paragraph, which is what a word processor wants.
    /// </param>
    public static string Text(IReadOnlyList<Line> lines, Func<string, bool>? isWord = null, string paragraphSeparator = "\n")
    {
        var prepared = Normalised(lines);
        if (prepared.Count == 0) return "";
        var columns = Columns(prepared);

        var result = new StringBuilder(prepared[0].Text);
        for (int index = 1; index < prepared.Count; index++)
        {
            string text = prepared[index].Text;
            if (BreaksParagraph(index - 1, index, prepared, columns)) result.Append(paragraphSeparator).Append(text);
            else Join(result, text, isWord);
        }
        return result.ToString();
    }

    /// <summary>
    /// Text-only fallback: no geometry, so the only paragraph break it can see
    /// is a blank line. A sentence ending at a line end is <em>not</em> treated
    /// as a paragraph break (most of them are not), so the result runs
    /// paragraphs together rather than shattering them, which is the
    /// recoverable mistake.
    /// </summary>
    public static string Text(string raw, Func<string, bool>? isWord = null, string paragraphSeparator = "\n")
    {
        var result = new StringBuilder();
        bool pendingBreak = false;
        foreach (string rawLine in SplitLines(raw))
        {
            // A page image is neither text nor a blank line.
            if (PageTextMap.IsGraphicOnly(rawLine)) continue;
            string line = CollapsingSpaces(JoinedLetters.Apart(WithoutGraphics(rawLine)));
            if (line.Length == 0)
            {
                pendingBreak = result.Length > 0;
                continue;
            }
            if (result.Length == 0) result.Append(line);
            else if (pendingBreak) result.Append(paragraphSeparator).Append(line);
            else Join(result, line, isWord);
            pendingBreak = false;
        }
        return result.ToString();
    }

    /// <summary>Any line end, not just LF. CR LF is one, or every line would seem to have a blank one after it.</summary>
    private static IEnumerable<string> SplitLines(string raw)
    {
        int start = 0;
        for (int i = 0; i < raw.Length; i++)
        {
            if (!TextElements.IsNewline(raw[i])) continue;
            yield return raw[start..i];
            if (raw[i] == '\r' && i + 1 < raw.Length && raw[i + 1] == '\n') i++;
            start = i + 1;
        }
        yield return raw[start..];
    }

    // Preparation

    /// <summary>
    /// A line that survived normalisation, plus the one thing the empty lines
    /// were carrying: that a blank line came before this one.
    /// </summary>
    private readonly record struct Prepared(string Text, PdfRect Bounds, int Page, bool AfterBlank);

    private static List<Prepared> Normalised(IReadOnlyList<Line> lines)
    {
        var prepared = new List<Prepared>(lines.Count);
        bool blankSeen = false;
        foreach (var line in lines)
        {
            // The page image of a scan (U+FFFC; see PageTextMap) arrives as a
            // line of its own in a selection that spans pages or covers a whole
            // page. It is skipped rather than treated as a blank line, which
            // would break a paragraph running across the page turn.
            if (PageTextMap.IsGraphicOnly(line.Text)) continue;
            string text = CollapsingSpaces(JoinedLetters.Apart(WithoutGraphics(line.Text)));
            if (text.Length == 0)
            {
                // Not dropped so much as remembered: a blank line is a
                // paragraph break, and it is the only one the text can state
                // outright.
                blankSeen = prepared.Count > 0;
                continue;
            }
            var bounds = line.Bounds.OrZeroIfUnusable();
            if (!blankSeen && prepared.Count > 0 && Merging(prepared[^1], text, bounds, line.Page) is { } merged)
            {
                prepared[^1] = merged;
                continue;
            }
            prepared.Add(new Prepared(text, bounds, line.Page, blankSeen));
            blankSeen = false;
        }
        return prepared;
    }

    /// <summary>Put back together a printed line that the PDF engine cut in two.</summary>
    /// <remarks>
    /// The Mac's engine cuts a line wherever the font changes, so a footnote
    /// marker, an italicised case name or a small-caps author's name can each
    /// arrive as a "line" of its own, sitting on the same baseline as the text
    /// it belongs to and starting where that text left off. Rejoining them here,
    /// before anything measures a margin, is not cosmetic: a superscript marker
    /// cut off the end of a line starts 300 pt from the left margin, which the
    /// first-line-indent test would read as the start of a new paragraph, and a
    /// marker cut off the <em>front</em> of a footnote would leave "28" a
    /// paragraph of its own.
    ///
    /// Whether a space goes between them is the page's answer rather than a
    /// guess: the two faces of "Lochner-era" touch, and so does a footnote
    /// marker set against the comma before it, while "28" and the name that
    /// follows it do not.
    /// </remarks>
    private static Prepared? Merging(Prepared previous, string text, PdfRect bounds, int page)
    {
        if (previous.Page != page || !(bounds.Width > 0) || !(previous.Bounds.Width > 0)) return null;
        // Measured against the shorter of the two, and only when the two are
        // comparably tall at all. A page can carry a line that has nothing to
        // do with the text and happens to lie across it: the sideways
        // "Downloaded from …" watermark a publisher stamps down the margin is
        // 750 pt tall and would otherwise swallow the line it ends beside.
        double scale = Math.Min(previous.Bounds.Height, bounds.Height);
        double tolerance = 0.25 * scale;
        double gap = bounds.MinX - previous.Bounds.MaxX;
        bool belongs = scale > 0
            && scale >= 0.4 * Math.Max(previous.Bounds.Height, bounds.Height)
            && Math.Abs(previous.Bounds.MinY - bounds.MinY) < 0.5 * scale
            && gap >= -tolerance
            // Adjacent, not merely level: a running head's page number and its
            // title share a baseline with a hand's breadth between them, and
            // they are two blocks of text, not one line.
            && gap <= 2 * scale;
        if (!belongs) return null;
        return previous with
        {
            Text = previous.Text + (gap > tolerance ? " " : "") + text,
            Bounds = previous.Bounds.Union(bounds),
        };
    }

    /// <summary>
    /// Trim, and collapse internal runs of ASCII whitespace to one space.
    /// Deliberately blind to the exotic spaces (no-break, thin, figure): those
    /// are characters the author chose, and this is not a place that rewrites
    /// the text.
    /// </summary>
    private static string CollapsingSpaces(string raw)
    {
        string trimmed = TextElements.Trim(raw);
        if (trimmed.AsSpan().IndexOfAny(" \t\n\r") < 0) return trimmed;
        var result = new StringBuilder(trimmed.Length);
        bool gap = false;
        foreach (string element in TextElements.Split(trimmed))
        {
            if (element is " " or "\t" or "\n" or "\r")
            {
                gap = true;
                continue;
            }
            if (gap) result.Append(' ');
            gap = false;
            result.Append(element);
        }
        return result.ToString();
    }

    /// <summary>
    /// The text with any object replacement characters (inline images) taken
    /// out: they paste as an unreadable box.
    /// </summary>
    private static string WithoutGraphics(string text) => TextElements.Without(text, "\uFFFC");

    // Columns

    /// <summary>
    /// The column a line sits in: the margins its paragraphs are measured
    /// against, and the type size those margins are measured in.
    /// </summary>
    /// <remarks>
    /// The margins are quartiles rather than the extremes. A page carries lines
    /// that are in a column without being <em>of</em> it (a running head above
    /// it, a figure caption across it, a publisher's sideways watermark beside
    /// it), and one of those at an outer edge would move a margin every line is
    /// then measured against. A quarter of the lines have to agree before an
    /// edge counts as the column's.
    /// </remarks>
    /// <param name="Id">
    /// Identifies one column of one page, so "same column" is a comparison
    /// rather than a re-derivation.
    /// </param>
    private readonly record struct Column(double Left, double Right, double LineHeight, int Id);

    /// <summary>Split each page's lines into columns by their left edges.</summary>
    /// <remarks>
    /// A first-line indent is one or two ems; the gutter between two columns of
    /// a law review is a dozen. Three line heights sits comfortably between them
    /// and needs no page-width guess. Clustering is done on the <em>sorted</em>
    /// left edges, so the two columns separate however their lines were
    /// interleaved in reading order.
    ///
    /// A wide gap is necessary but not sufficient: a centred heading also starts
    /// far to the right of the body's left margin, and a column of its own is
    /// exactly what it must not become, because the body's margins are the ones
    /// that make it look centred. So a split also has to <em>clear</em> the
    /// lines above it: a real second column begins to the right of where the
    /// first one ends.
    /// </remarks>
    private static Column[] Columns(List<Prepared> lines)
    {
        var columns = new Column[lines.Count];
        int nextId = 0;
        foreach (var page in Enumerable.Range(0, lines.Count).GroupBy(index => lines[index].Page).OrderBy(page => page.Key))
        {
            double gutter = LineHeight(page) * 3;
            var cluster = new List<int>();
            double? previousLeft = null;
            double clusterRight = double.MinValue;

            void Flush()
            {
                if (cluster.Count == 0) return;
                var column = new Column(
                    Quantile(cluster.Select(index => lines[index].Bounds.MinX), 0.25),
                    Quantile(cluster.Select(index => lines[index].Bounds.MaxX), 0.75),
                    LineHeight(cluster),
                    nextId);
                foreach (int index in cluster) columns[index] = column;
                nextId++;
                cluster.Clear();
                clusterRight = double.MinValue;
            }

            // OrderBy is stable, as Swift's sort is; List.Sort is not.
            foreach (int index in page.OrderBy(index => lines[index].Bounds.MinX))
            {
                double left = lines[index].Bounds.MinX;
                // With no height information there is no scale to judge a gutter
                // by, so the page stays one column.
                if (previousLeft is { } previous && gutter > 0 && left - previous > gutter && left >= clusterRight) Flush();
                cluster.Add(index);
                clusterRight = Math.Max(clusterRight, lines[index].Bounds.MaxX);
                previousLeft = left;
            }
            Flush();
        }
        return columns;

        double LineHeight(IEnumerable<int> indices) =>
            Quantile(indices.Select(index => lines[index].Bounds.Height).Where(height => height > 0), 0.5);
    }

    /// <summary>
    /// Nearest-rank quantile: with one value it is that value, and with two it
    /// is the lower of them at 0.25 and the upper at 0.75. A short selection
    /// therefore falls back to the extremes, which is right: three lines are
    /// not enough to call one of them an outlier. Halves round away from zero,
    /// as Swift's <c>rounded()</c> does and <c>Math.Round</c> by default does
    /// not.
    /// </summary>
    private static double Quantile(IEnumerable<double> values, double fraction)
    {
        double[] sorted = [.. values.Order()];
        return sorted.Length == 0
            ? 0
            : sorted[(int)Math.Round((sorted.Length - 1) * fraction, MidpointRounding.AwayFromZero)];
    }

    // Where the paragraphs are

    /// <summary>
    /// Is there a paragraph break between line <paramref name="a"/> and the line
    /// <paramref name="b"/> that follows it in reading order?
    /// </summary>
    /// <remarks>
    /// A page or column boundary is deliberately <em>not</em> one of the
    /// reasons: a paragraph running from the foot of one column to the head of
    /// the next is the normal case in a two-column article, and the tests below
    /// answer it correctly on their own.
    /// </remarks>
    private static bool BreaksParagraph(int a, int b, List<Prepared> lines, Column[] columns)
    {
        Prepared previous = lines[a], line = lines[b];
        Column previousColumn = columns[a], column = columns[b];

        // (a) A blank line said so outright.
        if (line.AfterBlank) return true;

        // (f) A list marker starts an item, whatever the line before it did.
        if (StartsWithListMarker(line.Text)) return true;

        // How much further in this line starts than the one before it, each
        // measured against its own column so that a column change is not itself
        // an indent. Nearly everything below turns on this rather than on the
        // absolute indent: a block quote is a run of lines that are all indented
        // and none of which begins a paragraph, and the only thing that
        // distinguishes its first line is that it steps in from the line above.
        double step = (line.Bounds.MinX - column.Left) - (previous.Bounds.MinX - previousColumn.Left);
        bool indentChanged = column.LineHeight > 0 && Math.Abs(step) > 0.25 * column.LineHeight;

        // (e) A centred line is a heading (or a display line): break on both
        // sides of it. Only where the indent changes, though: every line of a
        // block quote is inset from both margins, and a run of them is one
        // paragraph rather than a dozen headings.
        if (indentChanged && (IsCentred(previous, previousColumn) || IsCentred(line, column))) return true;

        // (b) A first-line indent. A line that steps back out is not one: it is
        // the second line of a paragraph whose first line was indented.
        if (column.LineHeight > 0 && step > 0.8 * column.LineHeight) return true;

        // (c) The previous line ended a sentence and stopped short of its right
        // margin, with room to spare for the next word. Measured in the previous
        // line's own column, so it works at the foot of a column too.
        if (EndsSentence(previous.Text) && StopsShort(previous, previousColumn, line)) return true;

        // (d) Extra leading between two lines of the same column: a blank line
        // that carried no text, or the air around a heading.
        return previousColumn.Id == column.Id && previous.Page == line.Page
            && previousColumn.LineHeight > 0
            && previous.Bounds.MinY - line.Bounds.MinY > 1.6 * previousColumn.LineHeight;
    }

    /// <summary>
    /// Indented from both margins by more than two line heights: nothing set as
    /// running text is, and headings and display lines usually are.
    /// </summary>
    private static bool IsCentred(Prepared line, Column column)
    {
        double slack = 2 * column.LineHeight;
        return column.LineHeight > 0
            && line.Bounds.MinX - column.Left > slack
            && column.Right - line.Bounds.MaxX > slack;
    }

    /// <summary>
    /// Did <paramref name="line"/> stop short of its right margin by more than
    /// the first word of <paramref name="next"/> would have needed? Then the
    /// words did not run out; the paragraph did. The width per character comes
    /// from the <em>next</em> line, which is set in the same face, and is the
    /// only estimate available without the fonts.
    /// </summary>
    private static bool StopsShort(Prepared line, Column column, Prepared next)
    {
        if (!(column.LineHeight > 0) || !(next.Bounds.Width > 0) || next.Text.Length == 0) return false;
        var characters = TextElements.Split(next.Text);
        int word = characters.TakeWhile(character => !TextElements.IsWhitespace(character)).Count();
        double perCharacter = next.Bounds.Width / Math.Max(1, characters.Count);
        double needed = perCharacter * (word + 1);
        return column.Right - line.Bounds.MaxX > needed + 0.5 * column.LineHeight;
    }

    /// <summary>
    /// Does the line end a sentence? Closing quotes and brackets are looked
    /// through; a line ending in a dash is a sentence interrupted, not finished.
    /// </summary>
    private static bool EndsSentence(string text) =>
        TextElements.Split(text).FindLast(character =>
            character is not ("\"" or "\u201D" or "\u2019" or "'" or ")" or "]" or "}" or "»"))
            is "." or "?" or "!" or ":" or ";" or "…";

    /// <summary>
    /// "1.", "(a)", "•", "iii)" and friends, followed by a space and something
    /// else. Hand-written rather than a regular expression so the one case that
    /// matters to a law library can be excluded: a wrapped line beginning "v.
    /// Board of Education" is a case name, not roman numeral five.
    /// </summary>
    private static bool StartsWithListMarker(string text)
    {
        var characters = TextElements.Split(text);
        var token = characters.TakeWhile(character => !TextElements.IsWhitespace(character)).ToList();
        // The marker has to be followed by a space and some text; a line that is
        // nothing but "1." is not an item, it is a stray number.
        if (token.Count == 0 || token.Count == characters.Count) return false;

        if (token is ["•" or "·" or "◦" or "▪" or "‣" or "–" or "—" or "*"]) return true;

        if (token is ["(", .. { Count: >= 1 and <= 3 } inner, ")"]
            && inner.TrueForAll(c => (TextElements.IsLowercase(c) && TextElements.IsLetter(c)) || TextElements.IsNumber(c)))
        {
            return true;
        }

        if (token is not [.. { Count: >= 1 } stem, "." or ")"]) return false;
        if (stem.Count <= 3 && stem.TrueForAll(TextElements.IsNumber)) return true;
        // Roman numerals, minus "v.", overwhelmingly a case name here.
        return stem.Count <= 5 && stem.TrueForAll(c => c is "i" or "v" or "x" or "I" or "V" or "X") && stem is not ["v"];
    }

    // Joining, and the hyphen

    /// <summary>
    /// Append <paramref name="next"/> to what has been built so far, deciding
    /// what to do about a hyphen at the end of it. In place, and looking only
    /// at the last word: Select All and Copy on a long document joins thousands
    /// of lines, and rebuilding the accumulated text for each one was quadratic.
    /// </summary>
    private static void Join(StringBuilder result, string next, Func<string, bool>? isWord)
    {
        var tail = LastWord(result);
        string? last = tail.LastOrDefault();

        // A soft hyphen is by definition the typesetter's line-break hyphen, so
        // its presence is the answer: drop it and close the word up. It is also
        // invisible, so keeping one would paste a character nobody can see.
        if (last == "\u00AD")
        {
            result.Length--;
            result.Append(next);
            return;
        }

        if (last is "-" or "\u2010")
        {
            tail.RemoveAt(tail.Count - 1);
            var left = tail.Skip(tail.FindLastIndex(c => !TextElements.IsLetterOrNumber(c)) + 1).ToList();
            var right = TextElements.Split(next).TakeWhile(TextElements.IsLetterOrNumber).ToList();
            // Nothing that reads as a word on one side of it: an em dash written
            // as "--", a hyphen carrying a closing quote after it. Not a broken
            // word, so it is left alone and spaced like any other join.
            if (left.Count > 0 && right.Count > 0)
            {
                if (!KeepsHyphen(left, right, isWord)) result.Length--;
                result.Append(next);
                return;
            }
        }
        result.Append(' ').Append(next);
    }

    /// <summary>The characters after the last white space, and that white space.</summary>
    private static List<string> LastWord(StringBuilder text)
    {
        // Indexing a StringBuilder is quick only near its end, which is where this stays.
        int start = text.Length;
        while (start > 0 && !char.IsWhiteSpace(text[--start])) { }
        return TextElements.Split(text.ToString(start, text.Length - start));
    }

    /// <summary>Was the hyphen the word's own, or the line's?</summary>
    /// <remarks>
    /// The dictionary is asked in the order that keeps the two mistakes apart:
    /// "constitution" is a word, so "consti-tution" closes up; "well" and
    /// "known" are both words and "wellknown" is not, so "well-known" keeps its
    /// hyphen. A fragment pair the dictionary cannot place at all ("certio",
    /// "rari") closes up, because a line-end hyphen between two lowercase
    /// non-words is a syllable break far more often than it is anything else.
    /// </remarks>
    private static bool KeepsHyphen(List<string> left, List<string> right, Func<string, bool>? isWord)
    {
        // "Smith-Jones", "Fourth-Amendment", "18-19": a capital or a digit on
        // either side of the hyphen means the hyphen is part of the text.
        if (TextElements.IsUppercase(right[0]) || TextElements.IsNumber(right[0]) || TextElements.IsNumber(left[^1])) return true;
        if (isWord is null) return false;
        string before = string.Concat(left), after = string.Concat(right);
        return !isWord(before + after) && isWord(before) && isWord(after);
    }
}
