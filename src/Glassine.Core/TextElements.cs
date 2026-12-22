using System.Globalization;
using System.Text;

namespace Glassine.Core;

/// <summary>
/// Swift's view of a string, for the rules written against it. A Swift
/// <c>Character</c> is a grapheme cluster ("é" as two code points is one,
/// and so is CR LF), its <c>==</c> is canonical equivalence, and its
/// properties are mostly those of its first scalar. A C# <c>char</c> is a
/// UTF-16 code unit. Nothing here depends on the current culture.
/// </summary>
internal static class TextElements
{
    /// <summary>The grapheme clusters of <paramref name="text"/>, in order.</summary>
    public static List<string> Split(string text)
    {
        var elements = new List<string>(text.Length);
        for (int start = 0; start < text.Length;)
        {
            int length = StringInfo.GetNextTextElementLength(text, start);
            elements.Add(text.Substring(start, length));
            start += length;
        }
        return elements;
    }

    public static int Count(string text)
    {
        int count = 0;
        for (int start = 0; start < text.Length; start += StringInfo.GetNextTextElementLength(text, start)) count++;
        return count;
    }

    /// <summary>
    /// <paramref name="text"/> without any whole element equal to
    /// <paramref name="element"/>. A hyphen carrying a combining mark is not a hyphen.
    /// </summary>
    public static string Without(string text, string element) =>
        text.Contains(element, StringComparison.Ordinal)
            ? string.Concat(Split(text).Where(e => e != element))
            : text;

    /// <summary>
    /// A form that is ordinally equal for canonically equivalent strings.
    /// Swift compares strings that way; C# compares code units. Text from a
    /// PDF can hold lone surrogates and noncharacters, which
    /// <see cref="string.Normalize()"/> refuses with an exception.
    /// </summary>
    public static string CanonicalKey(string text)
    {
        if (Ascii.IsValid(text)) return text;
        try
        {
            return text.Normalize(NormalizationForm.FormC);
        }
        catch (ArgumentException)
        {
            return text;
        }
    }

    /// <summary>
    /// Foundation's <c>CharacterSet.whitespacesAndNewlines</c>. It has the
    /// zero-width space, which .NET does not count as white space.
    /// </summary>
    public static bool IsWhitespaceOrNewline(char c) => char.IsWhiteSpace(c) || c == '\u200B';

    /// <summary>Foundation's <c>CharacterSet.newlines</c>, and the one-scalar cases of Swift's <c>Character.isNewline</c>.</summary>
    public static bool IsNewline(char c) => c is (>= '\n' and <= '\r') or '\u0085' or '\u2028' or '\u2029';

    /// <summary>Trims as Foundation's <c>trimmingCharacters(in: .whitespacesAndNewlines)</c>.</summary>
    public static string Trim(string text)
    {
        int start = 0, end = text.Length;
        while (start < end && IsWhitespaceOrNewline(text[start])) start++;
        while (end > start && IsWhitespaceOrNewline(text[end - 1])) end--;
        return text[start..end];
    }

    // Properties of one element, from its first scalar.

    public static bool IsWhitespace(string element) => Rune.IsWhiteSpace(First(element));

    /// <summary>Letters, and the letter-like numbers (Roman numeral signs) Swift counts as letters too.</summary>
    public static bool IsLetter(string element)
    {
        var first = First(element);
        return Rune.IsLetter(first) || Rune.GetUnicodeCategory(first) == UnicodeCategory.LetterNumber;
    }

    /// <summary>
    /// Anything with a numeric value: digits of every script, fractions,
    /// superscripts, circled numbers. .NET's own data leaves out the
    /// ideographs that are numbers, which Swift has.
    /// </summary>
    public static bool IsNumber(string element) =>
        CharUnicodeInfo.GetNumericValue(element, 0) != -1 || NumericIdeographs.Contains(element[0]);

    public static bool IsLetterOrNumber(string element) => IsLetter(element) || IsNumber(element);

    public static bool IsUppercase(string element) =>
        IsOnly(element, UnicodeCategory.UppercaseLetter)
        || (element.ToUpperInvariant() == element && element.ToLowerInvariant() != element);

    public static bool IsLowercase(string element) =>
        IsOnly(element, UnicodeCategory.LowercaseLetter)
        || (element.ToLowerInvariant() == element && element.ToUpperInvariant() != element);

    private static bool IsOnly(string element, UnicodeCategory category)
    {
        var first = First(element);
        return first.Utf16SequenceLength == element.Length && Rune.GetUnicodeCategory(first) == category;
    }

    private static Rune First(string element)
    {
        Rune.DecodeFromUtf16(element, out var rune, out _);
        return rune;
    }

    private const string NumericIdeographs = "㐅㒃㠪㭍一七万三两九二五亖京亿什仟仨伍佰俩倆億兆兩八六十千卄卅卌叁参參叄四壱壹幺廾廿弌弍弎弐拐拾捌柒洞漆玖百皕秭肆萬貮貳贰鈎钩阡陆陌陸零";
}
