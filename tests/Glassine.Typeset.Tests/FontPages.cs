using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using Glassine.Markdown;

namespace Glassine.Typeset.Tests;

/// <summary>
/// Not a test but a way to choose fonts: one sample in every built-in style,
/// as it is and with Windows fonts named first. The Font pages workflow runs
/// it. It does nothing unless GLASSINE_FONT_PAGES names a folder to write to.
/// </summary>
[Trait("Category", "FontPages")]
public sealed partial class FontPages(ITestOutputHelper output)
{
    private const string Code = "'Cascadia Mono', Consolas, monospace";

    /// <summary>The style, and the fonts proposed for its body and headings. Null keeps the style's own.</summary>
    private static readonly (string Style, string? Text)[] Proposals =
    [
        ("manuscript", "'Sitka Text', Georgia, serif"),
        ("antique", "Constantia, Georgia, serif"),
        ("ink", "'Palatino Linotype', 'Times New Roman', serif"),
        ("academic", null),
        ("modern", "'Segoe UI Variable Text', 'Segoe UI', sans-serif"),
        ("github", "'Segoe UI', sans-serif"),
    ];

    private static readonly string[] Candidates =
    [
        "Sitka Text", "Sitka", "Constantia", "Palatino Linotype", "Segoe UI Variable Text", "Segoe UI Variable", "Segoe UI",
        "Cascadia Mono", "Consolas", "Georgia", "Times New Roman", "Courier New", "Arial",
    ];

    private const string Heading = "Report on the harbour lamp", Body = "The lamp stood at the end of the long pier", CodeLine = "lamp_hours = hours_between";

    private const string Sample = $"""
        # {Heading}

        {Body} for ninety years, and in all that time *nobody agreed* on who should pay for its oil. This report sets out what the three surviving ledgers say, **where they differ**, and which of them ought to be believed. The harbour board met on 14 March 1902 and again on 6 September 1907, and spent £1,283 between the two.[^oil]

        A reader in a hurry may go straight to the findings. Everything else is here so that the next clerk, faced with the same boxes and the same bad handwriting, need not begin again from nothing. "Difficult" and "official" are the ledgers' own words; the figures 0123456789 are ours.

        ## What the ledgers record

        The first ledger is in a neat upright hand and gives the hour of lighting for every night but nine. The second was kept by the pilots, who wrote *only when something went wrong*. The third is a fair copy, made later, and it is the one that has been quoted ever since.

        > The keeper is to light the lamp before the tide turns, and is not to leave it for any reason, the weather and his supper included.

        That rule was pinned inside the door of the lamp room. It explains a good deal: a keeper who had left the lamp would hardly have written it down.

        ### Oil and hours

        The quantities can be checked against one another, because the lamp burned about a pint an hour:

        | Year | Nights lit | Oil (gallons) | Remark |
        |---|---:|---:|---|
        | 1902 | 356 | 498 | Nine nights missing |
        | 1903 | 365 | 511 | Agrees with the pilots |
        | 1904 | 361 | 733 | Counted twice in June |
        | 1905 | 365 | 509 | Fair copy only |

        The year 1904 stands out. Three explanations have been offered:

        - the June delivery was entered by two clerks on the same day;
        - oil was sold from the lamp room, which the board *strongly denied*;
        - a second lamp was lit on the breakwater, as `box-7/breakwater.txt` suggests.

        ### Checking the arithmetic

        The hours follow from the times of lighting and putting out. The short program used for the table keeps `minutes` whole and rounds once, at the end:

        ```python
        def oil_used(lit, put_out, pints_per_hour=1.0):
            # 0O 1lI: a night runs past midnight
            {CodeLine}(lit, put_out) % 24
            return round(lamp_hours * pints_per_hour / 8, 1)
        ```

        Run over the pilots' ledger it gives 502 gallons for 1904, within two per cent of the year before.

        ## Findings

        1. The first ledger is the only one written on the night itself, and should be **preferred** wherever it speaks.
        2. The fair copy repeats the double entry of June 1904, and so was made after it.
        3. Nobody sold any oil.

        The board thanked the clerks, declined to pay for the breakwater lamp, and adjourned for supper. What became of the second lamp is not recorded, though the pilots mention a light on the breakwater as late as 1911, and one of them had drawn it in the margin: a small square tower, a ladder, and a cat.

        [^oil]: The sum covers oil, wicks and one new ladder. It leaves out the keeper's wages, which were paid by the town.
        """;

    [StructLayout(LayoutKind.Sequential)]
    private unsafe struct LogFont
    {
        public int Height, Width, Escapement, Orientation, Weight;
        public byte Italic, Underline, StrikeOut, CharSet, OutPrecision, ClipPrecision, Quality, PitchAndFamily;
        public fixed char FaceName[32];
    }

    [LibraryImport("user32")] private static partial nint GetDC(nint window);
    [LibraryImport("user32")] private static partial int ReleaseDC(nint window, nint context);
    [LibraryImport("gdi32")]
    private static unsafe partial int EnumFontFamiliesExW(nint context, LogFont* font, delegate* unmanaged<LogFont*, nint, uint, nint, int> found, nint state, uint flags);

    [UnmanagedCallersOnly]
    private static unsafe int Found(LogFont* font, nint metrics, uint type, nint state)
    {
        *(bool*)state = true;
        return 0;
    }

    private static unsafe bool IsInstalled(string family)
    {
        var font = new LogFont { CharSet = 1 }; // any character set
        family.CopyTo(new Span<char>(font.FaceName, 31));
        var found = false;
        var context = GetDC(0);
        EnumFontFamiliesExW(context, &font, &Found, (nint)(&found), 0);
        ReleaseDC(0, context);
        return found;
    }

    /// <summary>
    /// Chromium draws a variable font's letters as procedures (Type 3), and
    /// PDFium has no name for those. The font's descriptor still has one.
    /// </summary>
    private static IEnumerable<string> NamesIn(byte[] pdf) =>
        Regex.Matches(Encoding.Latin1.GetString(pdf), @"/FontName\s*/[A-Z]{6}\+([^\s/<>\[\]()]+)").Select(match => match.Groups[1].Value).Distinct().Order();

    [Fact]
    public async Task Print()
    {
        if (Environment.GetEnvironmentVariable("GLASSINE_FONT_PAGES") is not { Length: > 0 } folder) return;
        Directory.CreateDirectory(folder);
        var report = new StringBuilder("Installed: ").AppendJoin(", ", Candidates.Where(IsInstalled))
            .Append("\nMissing: ").AppendJoin(", ", Candidates.Where(family => !IsInstalled(family)))
            .Append("\n\n| Style | Fonts | Pages | Heading | Body | Code | Every font, with its characters | Named in the file |\n|---|---|---:|---|---|---|---|---|\n");
        await using var typesetter = new MarkdownTypesetter(new() { UserDataFolder = TypesetterFixture.NewFolder("fonts") });

        foreach (var (style, text) in Proposals)
        {
            var current = new MarkdownOptions { StyleId = style, Title = $"{style}, current" };
            var html = MarkdownRenderer.Render(Sample, current).Html;
            // The style is the page's second stylesheet, after the one all styles share.
            var css = html.Split("<style>")[2].Split("</style>")[0];
            Assert.Contains("--body-font", css);
            Assert.Equal(html, MarkdownRenderer.Render(Sample, current with { StyleId = null, Css = css }).Html);

            var fonts = text is null ? "" : $"--body-font: {text}; --heading-font: {text}; ";
            var proposed = new MarkdownOptions { Css = $"{css}\n:root {{ {fonts}--mono-font: {Code}; }}", Title = $"{style}, proposed" };
            foreach (var (name, options) in new[] { ("current", current), ("proposed", proposed) })
            {
                var result = await typesetter.TypesetAsync(Sample, options);
                await File.WriteAllBytesAsync(Path.Combine(folder, $"{style}-{name}.pdf"), result.Pdf);
                using var pdf = new PdfReader(result.Pdf);
                var code = Enumerable.Range(0, pdf.PageCount).First(page => pdf.Text(page).Contains(CodeLine));
                report.Append($"| {style} | {name} | {result.PageCount} | {pdf.FontName(0, Heading)} | {pdf.FontName(0, Body)} | {pdf.FontName(code, CodeLine)} | ")
                    .AppendJoin(", ", pdf.FontCounts().OrderByDescending(font => font.Value).Select(font => $"{font.Key} {font.Value}"))
                    .Append(" | ").AppendJoin(", ", NamesIn(result.Pdf)).Append(" |\n");
            }
        }
        output.WriteLine(report.ToString());
        await File.WriteAllTextAsync(Path.Combine(folder, "fonts.md"), report.ToString());
    }
}
