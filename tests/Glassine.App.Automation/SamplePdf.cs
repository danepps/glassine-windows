using System.Globalization;
using System.Text;

namespace Glassine.App.Automation;

/// <summary>A link over the beginning of a line.</summary>
/// <param name="Page">From 0; and <paramref name="Line"/> on it.</param>
/// <param name="Address">Where it leads, unless that is <paramref name="To"/>: a page and a height on it, from the bottom.</param>
public sealed record SampleLink(int Page, int Line, string? Address, (int Page, double Y)? To = null)
{
    /// <summary>Points across.</summary>
    public const double Width = 120;
}

/// <summary>A bookmark. Those with a higher level are under the one before.</summary>
public sealed record SampleBookmark(int Level, string Title, int Page, double Y);

/// <summary>Writes a plain PDF of invented text with a row of known colours at the head of each page.</summary>
public static class SamplePdf
{
    /// <summary>The colours along the top, left to right, as 0xRRGGBB. The first is the wide band the timing looks for.</summary>
    public static readonly uint[] Swatches = [0x0066CC, 0xFF0000, 0x00FF00, 0xFFFF00, 0x808080, 0x1F497D, 0xFAF0C8];

    /// <summary>Points from the top left of the page to the middle of a swatch.</summary>
    public static (double X, double Y) SwatchCentre(int index) => index == 0 ? (306, 36) : (72 + (index - 1) * 80 + 34, 76);

    private static readonly string[] words =
        "harbour tide lantern gull rope mast anchor quay storm chart compass sail keel barrel fog bell wharf net oar drift".Split(' ');

    /// <summary>The lines of text on each page, under its heading, as they are written: each ends in a space.</summary>
    public static string[][] Lines(int pages)
    {
        var random = new Random(7);
        return [.. Enumerable.Range(0, pages).Select(_ => Enumerable.Range(0, 40).Select(_ =>
        {
            var text = new StringBuilder();
            while (text.Length < 80) text.Append(words[random.Next(words.Length)]).Append(' ');
            return text.ToString();
        }).ToArray())];
    }

    /// <summary>How often something is on the pages, headings aside.</summary>
    public static int Count(int pages, string wanted) => Lines(pages).Sum(page => page.Sum(line => line.Split(wanted).Length - 1));

    /// <summary>Characters that lines may hold besides ASCII. The file says each is one character; its shape is the font's fi or fl.</summary>
    private const string Ligatures = "\uFB00\uFB01\uFB02\uFB03\uFB04";

    /// <summary>Points from the top left of the page to the beginning of a line, in the middle of its small letters.</summary>
    public static (double X, double Y) LineStart(int line) => (72, 159.5 + 14 * line);

    // The lines of the guide's first page that are links, by where they lead.
    public const int InnerLine = 1, WebLine = 3, AppLine = 5, ServerLine = 7, SettingsLine = 9, ShortcutLine = 11, ProgramLine = 13, MemoLine = 15,
        MissingLine = 17, PrintedLine = 19;

    /// <summary>The top of the blue band at the head of a page, from the page's bottom.</summary>
    public const double BandTop = 770;

    /// <summary>Nine pages with links of every kind on the first, and an outline of three levels.</summary>
    public static void WriteGuide(string path)
    {
        string[][] lines = Lines(9);
        (int Line, string Words, string? Address)[] links =
        [
            (InnerLine, "Tide tables, page 3", null),
            (WebLine, "A page on the web", "https://example.com/tides?table=2"),
            (AppLine, "Another app", "example-app:open?item=4"),
            (ServerLine, "A file on a server", "file://server.invalid/share/memo.md"),
            (SettingsLine, "Windows settings", "ms-settings:privacy"),
            (ShortcutLine, "A shortcut", "memo.lnk"),
            (ProgramLine, "A program", "setup.exe"),
            (MemoLine, "Another memo", "second.md#later"),
            (MissingLine, "A missing memo", "missing.md"),
        ];
        foreach (var (line, words, _) in links) lines[0][line] = words;
        lines[0][PrintedLine] = "https://example.com/printed is only text.";
        Write(path, lines, [.. links.Select(link => new SampleLink(0, link.Line, link.Address, link.Address is null ? (2, BandTop) : null))],
        [
            new(1, "Arrivals", 0, BandTop), new(2, "Morning", 1, BandTop), new(3, "First bell", 1, 400), new(2, "Evening", 2, BandTop),
            new(1, "Boats", 4, BandTop), new(2, "Ferries", 5, BandTop), new(1, "Closing", 8, 100),
        ]);
    }

    public static void Write(string path, int pages) => Write(path, Lines(pages));

    /// <param name="lines">For each page, what to print on it, without brackets or backslashes.</param>
    /// <param name="bookmarks">Closed in the file, all of them.</param>
    public static void Write(string path, string[][] lines, IReadOnlyList<SampleLink>? links = null, IReadOnlyList<SampleBookmark>? bookmarks = null)
    {
        int pages = lines.Length;
        var file = new StringBuilder("%PDF-1.4\n");
        List<int> offsets = [];
        void Add(string body)
        {
            offsets.Add(file.Length);
            file.Append(CultureInfo.InvariantCulture, $"{offsets.Count} 0 obj\n{body}\nendobj\n");
        }

        string Place(int page, double y) => string.Create(CultureInfo.InvariantCulture, $"[{4 + 2 * page} 0 R /XYZ null {y} null]");
        string Links(int page) => string.Join(' ', (links ?? []).Where(link => link.Page == page).Select(link =>
        {
            string leads = link.To is { } to ? $"/Dest {Place(to.Page, to.Y)}"
                : $"/A << /S /URI /URI ({link.Address!.Replace(@"\", @"\\").Replace("(", @"\(").Replace(")", @"\)")}) >>";
            return string.Create(CultureInfo.InvariantCulture,
                $"<< /Type /Annot /Subtype /Link /Border [0 0 1] /C [0 0.4 0.8] /Rect [72 {626 - 14 * link.Line} {72 + SampleLink.Width} {639 - 14 * link.Line}] {leads} >>");
        }));

        int outline = 4 + 2 * pages; // after the pages
        bool joined = lines.Any(page => page.Any(line => line.AsSpan().ContainsAny(Ligatures)));
        int map = outline + (bookmarks is null ? 0 : 1 + bookmarks.Count); // last of all
        Add($"<< /Type /Catalog /Pages 2 0 R{(bookmarks is null ? "" : $" /Outlines {outline} 0 R")} >>");
        Add($"<< /Type /Pages /Count {pages} /Kids [{string.Join(' ', Enumerable.Range(0, pages).Select(page => $"{4 + 2 * page} 0 R"))}] >>");
        Add($"<< /Type /Font /Subtype /Type1 /BaseFont /Times-Roman{(joined ? $" /Encoding << /Type /Encoding /Differences [1 /fi /fi /fl /fi /fl] >> /ToUnicode {map} 0 R" : "")} >>");
        for (int page = 0; page < pages; page++)
        {
            var content = new StringBuilder();
            for (int index = 0; index < Swatches.Length; index++)
            {
                uint color = Swatches[index];
                content.Append(CultureInfo.InvariantCulture, $"{(color >> 16) / 255.0:0.#####} {(color >> 8 & 255) / 255.0:0.#####} {(color & 255) / 255.0:0.#####} rg ");
                content.Append(index == 0 ? "36 742 540 28 re f" : $"{72 + (index - 1) * 80} 702 68 28 re f").Append('\n');
            }
            content.Append($"0 g BT /F 24 Tf 72 660 Td (Page {page + 1}) Tj /F 11 Tf 0 -30 Td 14 TL").Append('\n');
            foreach (string text in lines[page]) content.Append($"({string.Concat(text.Select(Written))}) Tj T*").Append('\n');
            content.Append("ET");
            Add($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Resources << /Font << /F 3 0 R >> >> /Contents {5 + 2 * page} 0 R{(Links(page) is { Length: > 0 } found ? $" /Annots [{found}]" : "")} >>");
            Add($"<< /Length {content.Length} >>\nstream\n{content}\nendstream");
        }
        if (bookmarks is not null) AddOutline(bookmarks);
        if (joined)
        {
            string pairs = string.Join('\n', Ligatures.Select((c, at) => $"<{at + 1:X2}> <{(int)c:X4}>"));
            string cmap = "/CIDInit /ProcSet findresource begin\n12 dict begin\nbegincmap\n/CMapName /Sample def\n/CMapType 2 def\n"
                + $"1 begincodespacerange\n<00> <FF>\nendcodespacerange\n{Ligatures.Length} beginbfchar\n{pairs}\nendbfchar\nendcmap\nend\nend";
            Add($"<< /Length {cmap.Length} >>\nstream\n{cmap}\nendstream");
        }
        int start = file.Length;
        file.Append($"xref\n0 {offsets.Count + 1}\n0000000000 65535 f \n");
        foreach (int offset in offsets) file.Append($"{offset:0000000000} 00000 n \n");
        file.Append($"trailer\n<< /Size {offsets.Count + 1} /Root 1 0 R >>\nstartxref\n{start}\n%%EOF\n");
        File.WriteAllText(path, file.ToString(), Encoding.ASCII);

        static string Written(char c) => Ligatures.IndexOf(c) is >= 0 and var at ? $@"\{at + 1:000}" : c.ToString();

        void AddOutline(IReadOnlyList<SampleBookmark> marks)
        {
            // Each one's parent, by its place in the list; -1 for the outline itself.
            int[] parents = [.. marks.Index().Select(mark => Enumerable.Range(0, mark.Index).LastOrDefault(at => marks[at].Level < mark.Item.Level, -1))];
            string Number(int at) => $"{outline + 1 + at} 0 R";
            string Under(int parent)
            {
                int[] children = [.. Enumerable.Range(0, marks.Count).Where(at => parents[at] == parent)];
                return children.Length == 0 ? "" : $"/First {Number(children[0])} /Last {Number(children[^1])} /Count {(parent < 0 ? children.Length : -children.Length)} ";
            }
            Add($"<< /Type /Outlines {Under(-1)}>>");
            foreach (var (at, mark) in marks.Index())
            {
                int next = Enumerable.Range(at + 1, marks.Count - at - 1).FirstOrDefault(other => parents[other] == parents[at], -1);
                int before = Enumerable.Range(0, at).LastOrDefault(other => parents[other] == parents[at], -1);
                Add($"<< /Title ({mark.Title}) /Parent {Number(parents[at])} /Dest {Place(mark.Page, mark.Y)} {(next < 0 ? "" : $"/Next {Number(next)} ")}{(before < 0 ? "" : $"/Prev {Number(before)} ")}{Under(at)}>>");
            }
        }
    }
}
