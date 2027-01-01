using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using Glassine.Core;

namespace Glassine.Pdf;

/// <summary>How a search compares. The defaults are the Mac app's.</summary>
public sealed record PdfSearchOptions
{
    public static PdfSearchOptions Default { get; } = new();

    /// <summary>"cafe" finds "Cafe", and "strasse" finds "Straße".</summary>
    public bool IgnoreCase { get; init; } = true;

    /// <summary>"cafe" finds "café", and "café" finds "cafe".</summary>
    public bool IgnoreDiacritics { get; init; } = true;

    /// <summary>
    /// A space in the query also matches the end of a line. Off by default:
    /// the Mac's search does not find a phrase that is broken across lines.
    /// </summary>
    public bool AcrossLines { get; init; }
}

/// <summary>Something found.</summary>
/// <param name="Range">Where it is in the page's text.</param>
/// <param name="Text">The words as they stand on the page.</param>
/// <param name="Rects">What to highlight, one rectangle to a printed line, in page space.</param>
public sealed record PdfSearchMatch(int PageIndex, TextRange Range, string Text, IReadOnlyList<PdfRect> Rects);

public sealed partial class PdfDocument
{
    /// <summary>
    /// Pages' text from earlier searches. A search is usually one of a series,
    /// a letter longer each time, and reading the text is nearly all its cost.
    /// </summary>
    private readonly string?[] searchedText;

    /// <summary>
    /// Finds every match in reading order. Pages are searched as the results
    /// are asked for, so the first ones are ready long before the last.
    /// </summary>
    /// <exception cref="OperationCanceledException"/>
    public IEnumerable<PdfSearchMatch> Search(string query, PdfSearchOptions? options = null, CancellationToken cancel = default)
    {
        var search = new TextSearch(query, options ?? PdfSearchOptions.Default);
        for (int index = 0; index < pages.Length; index++)
        {
            cancel.ThrowIfCancellationRequested();
            foreach (var match in SearchPage(search, index, cancel)) yield return match;
        }
    }

    /// <summary>
    /// The same search off the calling thread, one page's matches at a time.
    /// Pages with none are reported too, with an empty list, to show progress.
    /// </summary>
    /// <exception cref="OperationCanceledException"/>
    public async IAsyncEnumerable<(int PageIndex, IReadOnlyList<PdfSearchMatch> Matches)> SearchAsync(string query,
        PdfSearchOptions? options = null, [EnumeratorCancellation] CancellationToken cancel = default)
    {
        var search = new TextSearch(query, options ?? PdfSearchOptions.Default);
        for (int index = 0; index < pages.Length; index++)
        {
            int page = index;
            yield return (page, await Task.Run(() => SearchPage(search, page, cancel).ToList(), cancel).ConfigureAwait(false));
        }
    }

    private IEnumerable<PdfSearchMatch> SearchPage(TextSearch search, int index, CancellationToken cancel)
    {
        ObjectDisposedException.ThrowIf(handle.IsClosed, this);
        PdfPageText? page = null;
        string text;
        try
        {
            text = searchedText[index] ??= (page = pages[index].Text).Text;
        }
        catch (PdfException)
        {
            yield break; // a damaged page does not stop the search of the others
        }
        foreach (var range in search.Find(text, cancel))
        {
            page ??= pages[index].Text;
            yield return new(index, range, range.In(text),
                [.. page.LinesIn(range).Select(line => line.Bounds).Where(rect => !rect.IsEmpty)]);
        }
    }
}

/// <summary>
/// Finds text the way <c>NSString</c> does for the Mac app's options, checked
/// against it case by case: letters are compared by their folded form without
/// accents, a match covers whole characters, and nothing else is loosened, so
/// a straight quotation mark does not find a curly one.
/// </summary>
internal sealed class TextSearch(string query, PdfSearchOptions options)
{
    private readonly record struct Folded(string Text, int[] Starts, int[] Ends);

    private readonly string wanted = Fold(query, options).Text;

    public IEnumerable<TextRange> Find(string text, CancellationToken cancel = default)
    {
        if (wanted.Length == 0) yield break;
        var (folded, starts, ends) = Fold(text, options, cancel);
        for (int from = 0; (from = folded.IndexOf(wanted, from, StringComparison.Ordinal)) >= 0;)
        {
            cancel.ThrowIfCancellationRequested();
            int last = from + wanted.Length - 1;
            // "ff" is part of the one character "ﬃ", and part of a character is not a match.
            bool whole = (from == 0 || starts[from - 1] != starts[from]) && (last + 1 == folded.Length || starts[last + 1] != starts[last]);
            if (!whole)
            {
                from++;
                continue;
            }
            yield return new(starts[from], ends[last] - starts[from]);
            from = last + 1;
        }
    }

    /// <summary>The text in the form that is compared, and which characters of the original each unit came from.</summary>
    private static Folded Fold(string text, PdfSearchOptions options, CancellationToken cancel = default)
    {
        var folded = new StringBuilder(text.Length);
        var starts = new List<int>(text.Length);
        var ends = new List<int>(text.Length);
        Span<char> units = stackalloc char[2];
        for (int at = 0; at < text.Length;)
        {
            cancel.ThrowIfCancellationRequested();
            int length = Rune.TryGetRuneAt(text, at, out var rune) ? rune.Utf16SequenceLength : 1;
            if (length == 1 && text[at] < 0x80)
            {
                char c = text[at];
                Add(c == '\n' && options.AcrossLines ? ' ' : options.IgnoreCase ? char.ToLowerInvariant(c) : c, at, 1);
            }
            else if (rune.Value == 0)
            {
                Add(text[at], at, 1);
            }
            else if (options.IgnoreCase && Rune.GetUnicodeCategory(rune) == UnicodeCategory.OtherNumber
                && CharUnicodeInfo.GetDigitValue(text, at) is >= 0 and var digit)
            {
                Add((char)('0' + digit), at, length); // superscript, subscript, circled
            }
            else if (options.IgnoreCase && Expansion(rune.Value) is { } letters)
            {
                foreach (char c in letters) Add(c, at, length);
            }
            else
            {
                foreach (var part in Decompose(rune))
                {
                    if (options.IgnoreDiacritics && IsIgnoredMark(part))
                    {
                        // A mark typed after its letter belongs to the letter's match.
                        if (ends.Count > 0 && ends[^1] == at) ends[^1] = at + length;
                        continue;
                    }
                    var plain = options.IgnoreCase ? Rune.ToLowerInvariant(Rune.ToUpperInvariant(part)) : part;
                    foreach (char c in units[..plain.EncodeToUtf16(units)]) Add(c, at, length);
                }
            }
            at += length;
        }
        return new(folded.ToString(), [.. starts], [.. ends]);

        void Add(char c, int at, int length)
        {
            folded.Append(c);
            starts.Add(at);
            ends.Add(at + length);
        }
    }

    /// <summary>A letter and its marks apart. Not Korean syllables, whose parts are letters rather than marks.</summary>
    private static StringRuneEnumerator Decompose(Rune rune)
    {
        string text = rune.ToString();
        return (rune.Value is >= 0xAC00 and <= 0xD7A3 ? text : text.Normalize(NormalizationForm.FormD)).EnumerateRunes();
    }

    /// <summary>
    /// Accents, vowel points and the like. The marks that make a different
    /// letter in Japanese and Arabic are not ignored.
    /// </summary>
    private static bool IsIgnoredMark(Rune rune) =>
        Rune.GetUnicodeCategory(rune) == UnicodeCategory.NonSpacingMark
        && rune.Value is not (0x3099 or 0x309A or 0x0653 or 0x0654 or 0x0655);

    /// <summary>Single characters that match a run of letters when case is ignored.</summary>
    private static string? Expansion(int character) => character switch
    {
        0x00DF or 0x1E9E => "ss",
        0xFB00 => "ff",
        0xFB01 => "fi",
        0xFB02 => "fl",
        0xFB03 => "ffi",
        0xFB04 => "ffl",
        0xFB05 or 0xFB06 => "st",
        _ => null,
    };
}
