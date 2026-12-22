using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Glassine.Pdf;

/// <summary>
/// Two things Chromium writes about its fonts that keep PDFKit, and so Preview
/// and Glassine on the Mac, from reading the text. Glyphs are not touched.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>A glyph that joins letters is said to stand for the one character
/// U+FB03, not for 'ffi', and a search for 'official' passes it by.</item>
/// <item>A variable font such as Sitka is written as drawing procedures (Type
/// 3). When such a font has a space in it as well as a descriptor, PDFKit
/// splits words and lines at random. Without the descriptor it does not. The
/// format asks for one only in tagged files, which are left alone. A font
/// without a space keeps its own: PDFKit loses its characters otherwise. That
/// is what PDFKit was seen to do, not anything it documents.</item>
/// </list>
/// </remarks>
internal static partial class PdfFontText
{
    private const int LargestMap = 4 << 20;

    [GeneratedRegex(@"(?<=beginbfchar\b)(.*?)(?=endbfchar\b)", RegexOptions.Singleline)] private static partial Regex Characters();
    [GeneratedRegex(@"(?<=beginbfrange\b)(.*?)(?=endbfrange\b)", RegexOptions.Singleline)] private static partial Regex Ranges();
    [GeneratedRegex(@"(<[0-9A-Fa-f]+>\s*)<([0-9A-Fa-f]{4})>")] private static partial Regex Character();
    [GeneratedRegex(@"<([0-9A-Fa-f]{1,8})>(\s*)<([0-9A-Fa-f]{1,8})>(\s*)<([0-9A-Fa-f]{4})>")] private static partial Regex Range();

    public static void Mend(PdfObjectFile objects)
    {
        var catalog = (PdfDictionary)objects.Catalog.Value;
        bool isTagged = catalog["StructTreeRoot"] is not null || catalog["MarkInfo"] is not null;
        var mended = new Dictionary<int, PdfReference?>(); // maps may be shared between fonts
        foreach (var item in objects.All())
        {
            if (item is not { IsStream: false, Value: PdfDictionary font } || Name(font["Type"]) != "Font") continue;
            if (objects.Object(font["ToUnicode"]) is not { IsStream: true } map || objects.Content(map, LargestMap) is not { } content) continue;
            string text = Encoding.Latin1.GetString(content);

            if (!mended.TryGetValue(map.Number, out var better))
            {
                string apart = TakeApart(text);
                better = apart == text ? null : objects.Add(new PdfNewStream(Encoding.Latin1.GetBytes(apart))).Reference;
                mended.Add(map.Number, better);
            }
            if (better is not null)
            {
                font["ToUnicode"] = better;
                objects.Change(item);
            }
            if (!isTagged && Name(font["Subtype"]) == "Type3" && font["FontDescriptor"] is not null && HasSpace(text))
            {
                font["FontDescriptor"] = null;
                objects.Change(item);
            }
        }

        string? Name(PdfItem? item) => (objects.Resolve(item, objects.Catalog).Item as PdfName)?.Text;
    }

    private static int Hex(string digits) => int.Parse(digits, NumberStyles.HexNumber, CultureInfo.InvariantCulture);

    private static bool IsJoined(int character) => character is >= 0xFB00 and <= 0xFB06;

    /// <summary>The letters a character stands for, in the UTF-16 a map is written in.</summary>
    private static string Letters(int character) =>
        "<" + Convert.ToHexString(Encoding.BigEndianUnicode.GetBytes(
            IsJoined(character) ? ((char)character).ToString().Normalize(NormalizationForm.FormKC) : ((char)character).ToString())) + ">";

    private static string TakeApart(string map)
    {
        map = Characters().Replace(map, block => Character().Replace(block.Value, entry =>
            Hex(entry.Groups[2].Value) is var to && IsJoined(to) ? entry.Groups[1].Value + Letters(to) : entry.Value));
        return Ranges().Replace(map, block => Range().Replace(block.Value, entry =>
        {
            uint first = (uint)Hex(entry.Groups[1].Value), last = (uint)Hex(entry.Groups[3].Value);
            int to = Hex(entry.Groups[5].Value);
            if (last < first || last - first > 255 || to + (int)(last - first) > 0xFFFF) return entry.Value;
            var characters = Enumerable.Range(to, (int)(last - first) + 1);
            return characters.Any(IsJoined)
                ? $"<{entry.Groups[1].Value}>{entry.Groups[2].Value}<{entry.Groups[3].Value}>{entry.Groups[4].Value}[{string.Join(" ", characters.Select(Letters))}]"
                : entry.Value;
        }));
    }

    private static bool HasSpace(string map) =>
        Characters().Matches(map).Any(block => Character().Matches(block.Value).Any(entry => Hex(entry.Groups[2].Value) is 0x20 or 0xA0))
        || Ranges().Matches(map).Any(block => Range().Matches(block.Value).Any(entry =>
        {
            long to = Hex(entry.Groups[5].Value), end = to + (uint)Hex(entry.Groups[3].Value) - (uint)Hex(entry.Groups[1].Value);
            return (to <= 0x20 && end >= 0x20) || (to <= 0xA0 && end >= 0xA0);
        }));
}
