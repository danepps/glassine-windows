using System.Globalization;

namespace Glassine.Core;

/// <summary>
/// What Go to Page makes of what the reader typed: a physical page number, or
/// one of the document's own page labels (front matter "ii", an appendix's
/// "A-1"), the way a citation names the page.
/// </summary>
/// <remarks>
/// A label typed exactly wins, even over a whole number: the indicator reads
/// "1 (3 of 20)" on a body page labelled 1, so "1" goes there, to the first
/// page carrying that label. Only then does a whole number within the document
/// mean the physical page, so "5" in a book with no page labelled 5 still goes
/// to the fifth page; a near miss such as a label "5-" never takes it. Anything
/// else is looked up among the labels, strictest match first, so a near miss
/// never shadows an exact one further on.
///
/// Built once per document from its labels (index = physical page, zero-based)
/// and then reused; the shell reads the labels, this only decides.
/// </remarks>
public sealed class PageJump
{
    /// <summary>
    /// One labelled page, with its label folded beforehand for each looser
    /// tier, so a lookup on a long document is string compares, not string
    /// building. Every form is a canonical key: Swift finds "é" typed one way
    /// equal to "é" stored the other, and an ordinal compare would not.
    /// </summary>
    private readonly record struct Entry(int Index, string Exact, string Folded, string Dashed, string Dashless);

    private readonly List<Entry> entries = [];

    /// <summary>
    /// Every labelled page is kept, even one whose label just repeats its
    /// physical number: "1" means the first page carrying the label 1, and in
    /// a book whose two parts are each numbered from 1 that is the first
    /// part's page, not the second's. A missing label is left out.
    /// </summary>
    public PageJump(IReadOnlyList<string?> labels)
    {
        PageCount = labels.Count;
        for (int index = 0; index < labels.Count; index++)
        {
            if (labels[index] is not { Length: > 0 } label) continue;
            string dashed = Dashed(label);
            entries.Add(new Entry(index, TextElements.CanonicalKey(label), Folded(label), dashed, Dashless(dashed)));
        }
        HasLabels = entries.Any(entry => entry.Exact != PageReadout.Number(entry.Index));
    }

    public int PageCount { get; }

    /// <summary>
    /// True when at least one page carries a label other than its own number,
    /// which is when the field is worth telling the reader that labels work.
    /// </summary>
    public bool HasLabels { get; }

    /// <summary>
    /// The zero-based page <paramref name="input"/> names, or null when it
    /// names none. A whole number outside the document is null unless some
    /// page is labelled with it; what to do with it then (Go to Page clamps)
    /// is the caller's call.
    /// </summary>
    public int? Resolve(string input)
    {
        string text = TextElements.Trim(input);
        if (text.Length == 0) return null;

        string exact = TextElements.CanonicalKey(text);
        if (First(entry => entry.Exact == exact) is { } exactHit) return exactHit;
        if (WholeNumber(text) is { } number && number >= 1 && number <= PageCount) return (int)number - 1;
        if (entries.Count == 0) return null;

        string folded = Folded(text);
        if (First(entry => entry.Folded == folded) is { } foldedHit) return foldedHit;
        string dashed = Dashed(text);
        if (First(entry => entry.Dashed == dashed) is { } dashedHit) return dashedHit;
        string dashless = Dashless(dashed);
        return dashless.Length == 0 ? null : First(entry => entry.Dashless == dashless);
    }

    /// <summary>Convenience for a one-off lookup.</summary>
    public static int? Resolve(string input, IReadOnlyList<string?> labels) => new PageJump(labels).Resolve(input);

    private int? First(Func<Entry, bool> matches)
    {
        foreach (var entry in entries)
        {
            if (matches(entry)) return entry.Index;
        }
        return null;
    }

    /// <summary>
    /// Swift's <c>Int(_:)</c>: an optional sign and ASCII digits, nothing
    /// else, and null rather than an exception when it does not fit.
    /// <c>long.TryParse</c> alone would also take trailing NULs.
    /// </summary>
    private static long? WholeNumber(string text)
    {
        var digits = text.AsSpan(text[0] is '+' or '-' ? 1 : 0);
        if (digits.IsEmpty || digits.ContainsAnyExceptInRange('0', '9')) return null;
        return long.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long number)
            ? number
            : null;
    }

    // Normalising

    /// <summary>
    /// Case only. Invariant, so "i" and "I" match on a Turkish system too.
    /// Going up and then down folds the letters with two lowercase forms (a
    /// final sigma, a long s). The mappings to more than one letter that a
    /// label could plausibly hold are spelled out, because .NET's case
    /// methods never change a string's length and Foundation's folding does.
    /// </summary>
    private static string Folded(string text)
    {
        if (!System.Text.Ascii.IsValid(text))
        {
            text = text
                .Replace("\u00DF", "ss").Replace("\u1E9E", "ss")
                .Replace("\uFB00", "ff").Replace("\uFB01", "fi").Replace("\uFB02", "fl")
                .Replace("\uFB03", "ffi").Replace("\uFB04", "ffl")
                .Replace("\uFB05", "st").Replace("\uFB06", "st");
        }
        return TextElements.CanonicalKey(text.ToUpperInvariant().ToLowerInvariant());
    }

    /// <summary>
    /// Folded, every space gone (a label "A - 1" or an input "A 1"), and every
    /// dash a plain hyphen: hyphens, the dashes a typesetter puts in "A–1",
    /// and the minus sign are typed interchangeably.
    /// </summary>
    private static string Dashed(string text) =>
        string.Concat(TextElements.Split(Folded(text))
            .Where(element => !TextElements.IsWhitespace(element))
            .Select(element => element is "\u2010" or "\u2011" or "\u2012" or "\u2013" or "\u2014" or "\u2212"
                ? "-"
                : element));

    /// <summary>The last resort: no dashes at all, so "a1" finds "A-1".</summary>
    private static string Dashless(string dashed) => TextElements.Without(dashed, "-");
}
