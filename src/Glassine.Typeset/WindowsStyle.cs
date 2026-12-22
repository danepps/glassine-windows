using System.Text.RegularExpressions;
using Glassine.Markdown;

namespace Glassine.Typeset;

/// <summary>
/// What Chromium and Windows need of a page that WebKit and the Mac do not.
/// The stylesheets are shared with the Mac app and stay as they are; this
/// changes the page on its way to the browser.
/// </summary>
internal static partial class WindowsStyle
{
    /// <summary>
    /// Come before the page's own styles, so that theirs win.
    /// <list type="bullet">
    /// <item>Fonts such as Sitka and Constantia join the letters of 'ffi' into
    /// one, and Chromium records it in the PDF as the single character U+FB03.
    /// Some readers, Preview among them, then cannot find 'official'.</item>
    /// <item>The outer half of a collapsed table's border lies outside its box,
    /// and Chromium cuts off what lies outside the page's text. A table as wide
    /// as the text would lose its right border.</item>
    /// </list>
    /// </summary>
    private const string Rules = """
        <style>
        body { font-variant-ligatures: no-common-ligatures; }
        table { max-width: calc(100% - 2px); }
        </style>

        """;

    private const string CodeFonts = "\"Cascadia Mono\", Consolas";

    /// <summary>
    /// The fonts each built-in style asks for first on Windows. Its own list,
    /// which starts with the Mac's, follows them. Academic's already suits both.
    /// </summary>
    private static readonly Dictionary<string, string?> TextFonts = new()
    {
        ["manuscript"] = "\"Sitka Text\", Georgia",
        ["antique"] = "Constantia, Georgia",
        ["ink"] = "\"Palatino Linotype\", \"Times New Roman\"",
        ["academic"] = null,
        ["modern"] = "\"Segoe UI Variable Text\", \"Segoe UI\"",
        ["github"] = "\"Segoe UI\"",
    };

    [GeneratedRegex("--(body|mono)-font: ")] private static partial Regex FontList();

    /// <summary>The page to print. A stylesheet of the user's own keeps its fonts.</summary>
    public static string Apply(MarkdownResult rendered)
    {
        var html = rendered.Html;
        var start = html.IndexOf("<style>", StringComparison.Ordinal);
        var end = start < 0 ? -1 : html.IndexOf("</head>", start, StringComparison.Ordinal);
        if (end < 0) return html;

        var styles = html[start..end];
        if (rendered.StyleId is { } style && TextFonts.TryGetValue(style, out var text))
        {
            styles = FontList().Replace(styles, list =>
                (list.Groups[1].Value == "mono" ? CodeFonts : text) is { } fonts ? $"{list.Value}{fonts}, " : list.Value);
        }
        return string.Concat(html.AsSpan(0, start), Rules, styles, html.AsSpan(end));
    }
}
