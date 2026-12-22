namespace Glassine.Core;

/// <summary>
/// Finds the web address under a click in a page's plain text, for PDFs that
/// print addresses without making them links (Word does this). An address the
/// word processor wrapped after "ginsburg-" would open as
/// ".../ruth-bader-ginsburg-" if only its line were read, so this joins the
/// pieces back together first.
/// </summary>
public static class TextLinks
{
    /// <summary>
    /// Characters a wrapped address can break a line on. A period is left out
    /// on purpose: a line ending in "example.com." is almost always the end of
    /// a sentence, not a break inside an address.
    /// </summary>
    private const string WrapEnders = "-/_=&?#~%+";

    /// <summary>Most lines an address is joined across; a guard against runaway joins.</summary>
    private const int MaxLines = 6;

    /// <summary>
    /// The address covering the character at <paramref name="index"/> (a UTF-16
    /// offset into <paramref name="text"/>, the page's text), or null. The
    /// index comes from <see cref="PageTextMap.StrictCharacterIndex"/>.
    /// </summary>
    /// <param name="joins">
    /// Asked about each pair of runs before they are joined (the run that ends
    /// a line and the run that begins the next, as ranges into
    /// <paramref name="text"/>); false stops the join there. The text alone
    /// cannot tell a wrapped line from a paragraph that ends in <c>/</c>:
    /// "…/the-court/" at the end of one list item and "Marquette" at the start
    /// of the next look exactly like an address wrapped after its slash. The
    /// caller answers from the page's geometry. Without it every candidate pair
    /// is joined.
    /// </param>
    public static string? Url(string text, int index, Func<TextRange, TextRange, bool>? joins = null)
    {
        if (index < 0 || index >= text.Length || TextElements.IsWhitespaceOrNewline(text[index])) return null;
        var clicked = RunAround(text, index);

        List<TextRange> runs = [clicked];
        while (runs.Count < MaxLines
            && WrapEnders.Contains(text[runs[^1].End - 1])
            && RunAfter(text, runs[^1].End) is { } next
            && (joins is null || joins(runs[^1], next)))
        {
            runs.Add(next);
        }
        while (runs.Count < MaxLines
            && RunBefore(text, runs[0].Location) is { } previous
            && WrapEnders.Contains(text[previous.End - 1])
            && (joins is null || joins(previous, runs[0])))
        {
            runs.Insert(0, previous);
        }

        int offset = index - clicked.Location + runs.TakeWhile(run => run != clicked).Sum(run => run.Length);
        return AddressDetector.AddressAt(string.Concat(runs.Select(run => run.In(text))), offset);
    }

    /// <summary>The run of characters without white space that holds <paramref name="index"/>.</summary>
    private static TextRange RunAround(string text, int index)
    {
        int start = index, end = index + 1;
        while (start > 0 && !TextElements.IsWhitespaceOrNewline(text[start - 1])) start--;
        while (end < text.Length && !TextElements.IsWhitespaceOrNewline(text[end])) end++;
        return new TextRange(start, end - start);
    }

    /// <summary>
    /// The word that starts the next line, when only whitespace including a
    /// line break separates it from <paramref name="position"/>.
    /// </summary>
    private static TextRange? RunAfter(string text, int position)
    {
        int i = position;
        bool sawBreak = false;
        for (; i < text.Length && TextElements.IsWhitespaceOrNewline(text[i]); i++) sawBreak |= TextElements.IsNewline(text[i]);
        return sawBreak && i < text.Length ? RunAround(text, i) : null;
    }

    /// <summary>
    /// The word that ends the previous line, when only whitespace including a
    /// line break separates it from <paramref name="position"/>.
    /// </summary>
    private static TextRange? RunBefore(string text, int position)
    {
        int i = position;
        bool sawBreak = false;
        for (; i > 0 && TextElements.IsWhitespaceOrNewline(text[i - 1]); i--) sawBreak |= TextElements.IsNewline(text[i - 1]);
        return sawBreak && i > 0 ? RunAround(text, i - 1) : null;
    }
}
