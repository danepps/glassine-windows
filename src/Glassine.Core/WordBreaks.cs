using System.Globalization;
using System.Text;

namespace Glassine.Core;

/// <summary>
/// Finds the word at an index by the Unicode word-boundary rules (UAX #29),
/// which are what Foundation's <c>enumerateSubstrings(options: .byWords)</c>
/// follows; .NET has no equivalent. "don't", "3.14" and "example.com" are one
/// word each, and a hyphen ends one.
/// </summary>
/// <remarks>
/// Languages written without spaces need a dictionary, which the Mac has and
/// this does not: a Chinese character or a hiragana is a word of its own here,
/// and a run of Thai is one word.
/// </remarks>
internal static class WordBreaks
{
    private enum Kind
    {
        Other,
        Letter,
        Number,
        Katakana,
        /// <summary>Korean, which the Mac parts from Latin letters and digits beside it.</summary>
        Hangul,
        /// <summary>A word by itself.</summary>
        Ideograph,
        /// <summary>An underscore and its like, which join anything.</summary>
        Connector,
        /// <summary>Joins two letters.</summary>
        MidLetter,
        /// <summary>Joins two numbers.</summary>
        MidNumber,
        /// <summary>Joins two letters or two numbers.</summary>
        MidEither,
    }

    /// <summary>One character and any marks that follow it.</summary>
    private readonly record struct Unit(int Start, Kind Kind);

    /// <summary>The word in <paramref name="within"/> that covers <paramref name="index"/>, or null when none does.</summary>
    public static TextRange? WordAt(string text, TextRange within, int index)
    {
        var units = Units(text, within);
        for (int first = 0; first < units.Count;)
        {
            int last = first;
            while (last + 1 < units.Count && Joined(units, last)) last++;
            int end = last + 1 < units.Count ? units[last + 1].Start : within.End;
            if (index < end)
            {
                bool isWord = index >= units[first].Start && units[first..(last + 1)].Exists(unit =>
                    unit.Kind is Kind.Letter or Kind.Number or Kind.Katakana or Kind.Hangul or Kind.Ideograph);
                return isWord ? new TextRange(units[first].Start, end - units[first].Start) : null;
            }
            first = last + 1;
        }
        return null;
    }

    private static List<Unit> Units(string text, TextRange within)
    {
        var units = new List<Unit>(within.Length);
        for (int i = within.Location; i < within.End;)
        {
            Rune.DecodeFromUtf16(text.AsSpan(i, within.End - i), out var rune, out int length);
            // Marks and invisible format characters belong to what they follow.
            if (units.Count == 0 || !IsAttached(rune)) units.Add(new Unit(i, KindOf(rune)));
            i += length;
        }
        return units;
    }

    /// <summary>No boundary between unit <paramref name="i"/> and the next.</summary>
    private static bool Joined(List<Unit> units, int i)
    {
        Kind Look(int at) => at >= 0 && at < units.Count ? units[at].Kind : Kind.Other;
        Kind before = Look(i - 1), left = Look(i), right = Look(i + 1), after = Look(i + 2);
        return (left, right) switch
        {
            (Kind.Letter or Kind.Number, Kind.Letter or Kind.Number) => true,
            (Kind.Letter, Kind.MidLetter or Kind.MidEither) => after == Kind.Letter,
            (Kind.MidLetter or Kind.MidEither, Kind.Letter) => before == Kind.Letter,
            (Kind.Number, Kind.MidNumber or Kind.MidEither) => after == Kind.Number,
            (Kind.MidNumber or Kind.MidEither, Kind.Number) => before == Kind.Number,
            (Kind.Katakana, Kind.Katakana) or (Kind.Hangul, Kind.Hangul) => true,
            (Kind.Letter or Kind.Number or Kind.Katakana or Kind.Connector, Kind.Connector) => true,
            (Kind.Connector, Kind.Letter or Kind.Number or Kind.Katakana) => true,
            _ => false,
        };
    }

    private static bool IsAttached(Rune rune) =>
        rune.Value != 0x200B && Rune.GetUnicodeCategory(rune) is UnicodeCategory.NonSpacingMark
            or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark or UnicodeCategory.Format;

    private static Kind KindOf(Rune rune)
    {
        switch (rune.Value)
        {
            case '.' or '\'' or 0x2018 or 0x2019 or 0x2024 or 0xFE52 or 0xFF07 or 0xFF0E:
                return Kind.MidEither;
            // Not the colon, which UAX #29 has here but Foundation does not.
            case 0x00B7 or 0x0387 or 0x055F or 0x05F4 or 0x2027:
                return Kind.MidLetter;
            case ',' or ';' or 0x037E or 0x0589 or 0x060C or 0x060D or 0x066C or 0x07F8 or 0x2044
                or 0xFE10 or 0xFE14 or 0xFE50 or 0xFE54 or 0xFF0C or 0xFF1B:
                return Kind.MidNumber;
            case (>= 0x3031 and <= 0x3035) or 0x309B or 0x309C or (>= 0x30A0 and <= 0x30FF)
                or (>= 0x31F0 and <= 0x31FF) or (>= 0xFF66 and <= 0xFF9F):
                return Kind.Katakana;
            case (>= 0x1100 and <= 0x11FF) or (>= 0x3131 and <= 0x318E) or (>= 0xA960 and <= 0xA97F) or (>= 0xAC00 and <= 0xD7FF):
                return Kind.Hangul;
            // Kana, and the ideographs with their extensions.
            case (>= 0x3005 and <= 0x3007) or (>= 0x3041 and <= 0x309F) or (>= 0x3400 and <= 0x4DBF)
                or (>= 0x4E00 and <= 0x9FFF) or (>= 0xF900 and <= 0xFAFF) or (>= 0x20000 and <= 0x3FFFF):
                return Kind.Ideograph;
        }
        return Rune.GetUnicodeCategory(rune) switch
        {
            UnicodeCategory.UppercaseLetter or UnicodeCategory.LowercaseLetter or UnicodeCategory.TitlecaseLetter
                or UnicodeCategory.ModifierLetter or UnicodeCategory.OtherLetter or UnicodeCategory.LetterNumber => Kind.Letter,
            UnicodeCategory.DecimalDigitNumber => Kind.Number,
            UnicodeCategory.ConnectorPunctuation => Kind.Connector,
            _ => Kind.Other,
        };
    }
}
