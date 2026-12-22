using System.Globalization;

namespace Glassine.Core;

/// <summary>
/// What the toolbar's page indicator says, and what Go to Page opens with.
/// </summary>
/// <remarks>
/// A page whose label says something its physical number does not (front matter
/// "ii", an appendix's "A-1") reads "ii (2 of 20)": the label first, the way a
/// citation names the page, and its place in the file after it. Every other
/// page keeps "Page 2 of 20". The shell reads the current page's label and
/// measures text; this only decides.
/// </remarks>
public static class PageReadout
{
    /// <summary>
    /// The readout in its three runs: <paramref name="Value"/> is drawn in the
    /// label colour, <paramref name="Prefix"/> and <paramref name="Trailing"/>
    /// a shade back.
    /// </summary>
    /// <param name="IsLabelled">True when the value is the page's label rather than its number.</param>
    public sealed record Readout(string Prefix, string Value, string Trailing, bool IsLabelled)
    {
        public string String => Prefix + Value + Trailing;
    }

    /// <summary>
    /// <paramref name="label"/> as the indicator would show it, or null when it
    /// says nothing the physical number does not: missing, blank, or the
    /// number itself.
    /// </summary>
    public static string? DistinctLabel(string? label, int index)
    {
        if (label is null) return null;
        string trimmed = TextElements.Trim(label);
        return trimmed.Length == 0 || trimmed == Number(index) ? null : trimmed;
    }

    /// <summary>
    /// The readout for the zero-based page <paramref name="index"/>.
    /// <paramref name="label"/> is null for a document whose catalog has no
    /// labels worth reading.
    /// </summary>
    public static Readout Text(int index, int pageCount, string? label)
    {
        string number = Number(index), count = Decimal(pageCount);
        return DistinctLabel(label, index) is { } distinct
            ? new Readout("", distinct, $" ({number} of {count})", IsLabelled: true)
            : new Readout("Page ", number, $" of {count}", IsLabelled: false);
    }

    /// <summary>
    /// The room a label gets when the capsule is sized, so the capsule can be
    /// fixed at open without reading every page's label. Roman front matter to
    /// xxviii and appendix pages like "A-123" fit; anything longer is
    /// shortened in the middle by <see cref="Fitted"/>.
    /// </summary>
    public const string LabelAllowance = "XXVIII";

    /// <summary>
    /// The strings the capsule must hold for a document of
    /// <paramref name="pageCount"/> pages, widest page numbers assumed.
    /// Without labels that is exactly the unlabelled readout, so such a
    /// document keeps the width it always had.
    /// </summary>
    public static IReadOnlyList<string> SizingSamples(int pageCount, bool labelled)
    {
        int count = Math.Max(pageCount, 1);
        string plain = Text(count - 1, count, label: null).String;
        return labelled ? [plain, $"{LabelAllowance} ({Decimal(count)} of {Decimal(count)})"] : [plain];
    }

    /// <summary>
    /// <paramref name="label"/> shortened in the middle ("Appen…A-12") to the
    /// most characters that <paramref name="measure"/> says fit within
    /// <paramref name="width"/>; whole when it already fits. Both ends survive
    /// because either can be the part that tells pages apart. Measured, not
    /// counted: the indicator's font is proportional. Cut between grapheme
    /// clusters, so an accent or an emoji is never split.
    /// </summary>
    public static string Fitted(string label, double width, Func<string, double> measure)
    {
        if (!(measure(label) > width)) return label;
        var characters = TextElements.Split(label);

        string Shortened(int keep)
        {
            int head = (keep + 1) / 2;
            return string.Concat(characters.Take(head)) + "\u2026" + string.Concat(characters.TakeLast(keep - head));
        }

        // Wider the more is kept, so the most that fits is a binary search.
        int low = 0, high = characters.Count - 1;
        while (low < high)
        {
            int mid = (low + high + 1) / 2;
            if (measure(Shortened(mid)) <= width) low = mid;
            else high = mid - 1;
        }
        return Shortened(low);
    }

    /// <summary>
    /// What Go to Page opens with on the zero-based page
    /// <paramref name="index"/>: the label the indicator shows, if typing it
    /// back unchanged lands on this same page, and the physical number
    /// otherwise. A label fails that when an earlier page carries it too. The
    /// number can itself be some other page's label, so committing the prefill
    /// unchanged should stay put rather than resolve it again.
    /// </summary>
    public static string Prefill(int index, string? label, PageJump jump) =>
        DistinctLabel(label, index) is { } distinct && jump.Resolve(distinct) == index ? distinct : Number(index);

    /// <summary>
    /// One range of a <c>/PageLabels</c> number tree as the catalog states it.
    /// </summary>
    /// <param name="Start">The page it starts on.</param>
    /// <param name="Style">The numbering style (<c>/S</c>), null when it has none.</param>
    /// <param name="Prefix">The prefix (<c>/P</c>).</param>
    /// <param name="FirstNumber">The first number (<c>/St</c>).</param>
    public sealed record LabelRange(int Start, string? Style, string Prefix = "", int FirstNumber = 1)
    {
        /// <summary>
        /// True when every page in the range is labelled with its own physical
        /// number, or with nothing: decimal, unprefixed, counting from the
        /// range's own position. Many generated PDFs carry only such ranges.
        /// </summary>
        /// <remarks>Added as a long: a damaged file can state any start, and Swift's integers are 64-bit.</remarks>
        public bool RestatesPageNumbers =>
            Prefix.Length == 0 && (Style is null || (Style == "D" && FirstNumber == Start + 1L));
    }

    /// <summary>
    /// True when no range can produce a label worth showing, so neither the
    /// indicator nor Go to Page need ask a single page for its label.
    /// </summary>
    public static bool OnlyRestatesPageNumbers(IEnumerable<LabelRange> ranges) =>
        ranges.All(range => range.RestatesPageNumbers);

    /// <summary>The physical number of the zero-based page <paramref name="index"/>.</summary>
    internal static string Number(int index) => Decimal(index + 1);

    private static string Decimal(int value) => value.ToString(CultureInfo.InvariantCulture);
}
