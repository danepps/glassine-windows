using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Glassine.Core;

/// <summary>
/// Finds web and email addresses in a run of text without spaces. It stands in
/// for the Mac's <c>NSDataDetector</c>, and its rules were read off that class
/// by trying it: which characters end an address, which domains it takes
/// without <c>http://</c>, and how it writes the address it returns.
/// </summary>
/// <remarks>
/// One deliberate difference: brackets are paired off properly. In
/// "(https://example.com/page_(x))" the Mac keeps the outer one as part of the
/// address, and it cuts "example.com/page_(x)" short at the first.
/// </remarks>
internal static partial class AddressDetector
{
    /// <summary>
    /// The address covering the character at <paramref name="offset"/>, ready to
    /// open: one with no scheme gets <c>https://</c> or <c>mailto:</c>, and
    /// anything an address cannot hold is percent-encoded. Null when there is
    /// none, or its scheme is not one of http, https, mailto and ftp.
    /// </summary>
    public static string? AddressAt(string run, int offset)
    {
        for (var match = Address().Match(run); match.Success;)
        {
            int start = match.Index, end = match.Index + match.Length;
            bool hasScheme = match.Groups["scheme"].Success;
            // A path, or everything after "scheme://".
            if (hasScheme) end = BodyEnd(run, start, end, inHost: true);
            else if (match.Groups["body"].Success) end = BodyEnd(run, start, match.Groups["body"].Index, inHost: false);

            // "https://" and nothing after it is not an address.
            bool found = !hasScheme || end > start + match.Length;
            if (found && offset < end)
            {
                return offset < start || (hasScheme && !IsSupported(match.Groups["scheme"].ValueSpan))
                    ? null
                    : Written(run[start..end], match);
            }
            match = Address().Match(run, Math.Max(end, start + match.Length));
        }
        return null;
    }

    private static bool IsSupported(ReadOnlySpan<char> scheme) =>
        scheme.Equals("http", StringComparison.OrdinalIgnoreCase)
        || scheme.Equals("https", StringComparison.OrdinalIgnoreCase)
        || scheme.Equals("ftp", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Where the address that began at <paramref name="start"/> ends, reading
    /// from <paramref name="from"/>.
    /// </summary>
    private static int BodyEnd(string run, int start, int from, bool inHost)
    {
        var open = new Stack<char>();
        int end = from;
        for (; end < run.Length; end++)
        {
            char c = run[end];
            if ("\"•。、）„†‡".Contains(c)) break;
            if (inHost && "%[\\]^`{|}<>()".Contains(c)) break;
            if (c is '/' or '?' or '#') inHost = false;
            // A bracket belongs to the address only as one of a pair inside it.
            int pair = "({<[".IndexOf(c);
            if (pair >= 0)
            {
                if (run.IndexOf(")}>]"[pair], end + 1) < 0) break;
                open.Push(")}>]"[pair]);
            }
            else if (")}>]".Contains(c) && !(open.TryPop(out char expected) && expected == c)) break;
        }
        // Punctuation at the end is the sentence's.
        while (end > from && "!,.;…“”".Contains(run[end - 1])) end--;
        // A straight quote may stand in an address, so one at the end goes only
        // when its partner is just before the start.
        if (end > from && start > 0 && run[start - 1] == '\'' && run[end - 1] == '\'') end--;
        return end;
    }

    /// <summary>The address as a URL, or null when its host cannot be one.</summary>
    private static string? Written(string address, Match match)
    {
        bool isMail = match.Groups["mail"].Success;
        if (isMail && !match.Groups["mailto"].Success) address = "mailto:" + address;
        if (!isMail && !match.Groups["scheme"].Success) address = "https://" + address;

        // An international host goes in its ASCII form.
        int hostStart = isMail ? address.IndexOf('@') + 1 : address.IndexOf("://", StringComparison.Ordinal) + 3;
        int hostEnd = address.AsSpan(hostStart).IndexOfAny("/?#:");
        hostEnd = hostEnd < 0 ? address.Length : hostStart + hostEnd;
        string host = address[hostStart..hostEnd];
        if (!Ascii.IsValid(host))
        {
            try
            {
                host = new IdnMapping().GetAscii(host);
            }
            catch (ArgumentException)
            {
                return null;
            }
        }
        return Encoded(address[..hostStart] + host + address[hostEnd..]);
    }

    /// <summary>Percent-encodes what an address cannot hold, a stray percent sign included.</summary>
    private static string Encoded(string address)
    {
        var result = new StringBuilder(address.Length);
        Span<byte> utf8 = stackalloc byte[4];
        for (int i = 0; i < address.Length;)
        {
            Rune.DecodeFromUtf16(address.AsSpan(i), out var rune, out int length);
            bool isStrayPercent = rune.Value == '%'
                && !(i + 2 < address.Length && char.IsAsciiHexDigit(address[i + 1]) && char.IsAsciiHexDigit(address[i + 2]));
            if (rune.Value is > ' ' and < 0x7F && !"\"<>[\\]^`{|}".Contains((char)rune.Value) && !isStrayPercent)
            {
                result.Append((char)rune.Value);
            }
            else
            {
                foreach (byte value in utf8[..rune.EncodeToUtf8(utf8)]) result.Append('%').Append(value.ToString("X2", CultureInfo.InvariantCulture));
            }
            i += length;
        }
        return result.ToString();
    }

    // One label of a host name, and the endings taken without "http://" or
    // "www." before them. The two-letter ones count only in lowercase: "See.In"
    // is two sentences with a space missing.
    private const string Label = @"[\p{L}\p{N}](?:[\p{L}\p{N}_-]*[\p{L}\p{N}])?";
    private const string CommonEndings = "com|edu|gov|net|org";
    private const string OtherEndings =
        "bid|biz|club|gdn|google|info|link|loan|online|site|social|tech|vip|wang|win|xin|xyz"
        + "|ae|ai|ar|at|au|be|bg|bo|br|bs|ca|cc|ch|cl|cm|cn|co|cx|cz|de|dk|ee|es|eu|fi|fm|fr|fw|gl|gr|hk|hn|hr|hu"
        + "|id|ie|il|in|io|ir|is|it|jo|jp|kr|la|lc|li|lk|lt|lu|lv|ly|ma|me|ms|mx|my|nl|no|nz|ph|pk|pl|pn|pt|pw"
        + "|ro|rs|ru|sa|se|sg|si|sk|so|st|th|tm|tn|to|tr|tt|tv|tw|ua|uk|us|uy|va|vn|za";

    /// <summary>An ending is whole, and is not the middle of a longer name.</summary>
    private const string EndingEnds = @"(?![\p{L}\p{N}_]|\.[\p{L}\p{N}])";

    /// <summary>Where a name can begin: not inside a word, nor after a dot in one.</summary>
    private const string NameStarts = @"(?<![\p{L}\p{N}]|[\p{L}\p{N}][._-])";

    [GeneratedRegex(
        @"(?<![\p{L}\p{N}])(?<scheme>[A-Za-z][A-Za-z0-9]*)://"
        + @"|(?<![\p{L}\p{N}]|[\p{L}\p{N}][._%+'=/-])(?<mail>(?<mailto>(?i:mailto:))?"
        +   @"[\p{L}\p{N}](?:[\p{L}\p{N}._%+'=/-]*[\p{L}\p{N}_%+'=/-])?@(?:" + Label + @"\.)+(?i:" + CommonEndings + "|" + OtherEndings + ")" + EndingEnds
        +   @"(?(mailto)(?<body>(?=\?.))?))"
        + "|" + NameStarts + @"(?:(?i:www)\.(?:" + Label + @"\.)+[A-Za-z]+"
        +   "|(?:" + Label + @"\.)+(?:(?i:" + CommonEndings + ")|" + OtherEndings + "))" + EndingEnds
        +   "(?::[0-9]+)?(?<body>(?=/))?",
        RegexOptions.CultureInvariant)]
    private static partial Regex Address();
}
