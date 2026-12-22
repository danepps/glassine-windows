using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Glassine.Markdown;

namespace TypesetProbe;

/// <summary>What PDFium reads back from a printed file, as JSON.</summary>
internal static partial class Analysis
{
    private const string Scheme = "glassine-outline://";

    [GeneratedRegex(@"[\s\u00A0]+")] private static partial Regex Spaces();
    [GeneratedRegex(@"Row(\d{3})")] private static partial Regex RowStart();
    [GeneratedRegex(@"fin(\d{3})")] private static partial Regex RowEnd();
    [GeneratedRegex(@"Para(\d{5})")] private static partial Regex Paragraph();

    public static string Squash(string s) => Spaces().Replace(s, "");
    private static double R(double v) => Math.Round(v, 2);

    private static int? Ordinal(PdfLink link)
    {
        if (link.Uri is null || !link.Uri.StartsWith(Scheme, StringComparison.OrdinalIgnoreCase)) return null;
        return int.TryParse(link.Uri[Scheme.Length..].TrimEnd('/'), out var n) ? n : -1;
    }

    public static JsonObject Pages(PdfFile pdf)
    {
        var sizes = new List<string>();
        for (var i = 0; i < pdf.PageCount; i++)
        {
            using var page = pdf.Page(i);
            sizes.Add($"{page.Width:0.###}x{page.Height:0.###}");
        }
        return new()
        {
            ["pages"] = pdf.PageCount,
            ["sizes"] = new JsonArray([.. sizes.Distinct().Select(s => (JsonNode)s)]),
            ["bytes"] = pdf.Bytes.Length,
            ["tagged"] = pdf.Tagged,
        };
    }

    public static JsonObject Links(PdfFile pdf, IReadOnlyList<MarkdownHeading>? headings)
    {
        var links = pdf.Links();
        var marks = links.Where(l => Ordinal(l) is not null).ToList();
        var ordinals = marks.Select(l => Ordinal(l)!.Value).ToList();
        var position = marks.Select(l => l.Page * 1e7 - l.Top).ToList();
        var result = new JsonObject
        {
            ["annotations"] = links.Count,
            ["outlineLinks"] = marks.Count,
            ["headings"] = headings?.Count,
            ["missing"] = headings is null ? null : new JsonArray([.. headings.Select(h => h.Ordinal).Except(ordinals).Select(n => (JsonNode)n)]),
            ["repeated"] = new JsonArray([.. ordinals.GroupBy(n => n).Where(g => g.Count() > 1).Select(g => (JsonNode)$"{g.Key}x{g.Count()}")]),
            ["enumeratedInOrder"] = ordinals.SequenceEqual(ordinals.Order()),
            ["positionsInOrder"] = position.SequenceEqual(position.Order()),
        };
        if (marks.Count <= 40)
            result["marks"] = new JsonArray([.. marks.Select(l => (JsonNode)new JsonObject
            {
                ["uri"] = l.Uri, ["page"] = l.Page + 1,
                ["rect"] = $"{l.Left:0.##},{l.Bottom:0.##},{l.Right:0.##},{l.Top:0.##}",
                ["heading"] = headings?.FirstOrDefault(h => h.Ordinal == Ordinal(l))?.Text,
            })]);
        var others = links.Where(l => Ordinal(l) is null).ToList();
        if (others.Count <= 40)
            result["others"] = new JsonArray([.. others.Select(l =>
            {
                using var page = pdf.Page(l.Page);
                var label = page.TextIn(l.Left - 1, l.Top + 1, l.Right + 1, l.Bottom - 1).Trim();
                string? target = null;
                if (l.DestPage is >= 0 and var d && l.DestY is { } y)
                {
                    using var there = pdf.Page(d);
                    var text = there.TextIn(0, y + 2, there.Width, y - 40).Trim();
                    target = text.Length > 60 ? text[..60] : text;
                }
                return (JsonNode)new JsonObject
                {
                    ["label"] = label, ["page"] = l.Page + 1, ["kind"] = l.Kind, ["uri"] = l.Uri,
                    ["destPage"] = l.DestPage + 1, ["destY"] = l.DestY, ["textAtDest"] = target,
                };
            })]);
        return result;
    }

    /// <summary>
    /// For each heading link: is the heading's text at that spot, and is there any
    /// text after it on the same page? A heading with none is stranded.
    /// </summary>
    public static JsonObject Stranded(PdfFile pdf, IReadOnlyList<MarkdownHeading> headings)
    {
        var stranded = new JsonArray();
        var mismatched = new JsonArray();
        var nearFoot = 0;
        foreach (var link in pdf.Links())
        {
            if (Ordinal(link) is not (>= 0 and var n) || n >= headings.Count) continue;
            using var page = pdf.Page(link.Page);
            var text = Squash(page.TextIn(0, link.Top + 3, page.Width, 0));
            var title = Squash(headings[n].Text);
            if (link.Bottom < 72 + 90) nearFoot++;
            if (!text.StartsWith(title, StringComparison.Ordinal))
                mismatched.Add($"{n} p{link.Page + 1}: {text[..Math.Min(50, text.Length)]}");
            else if (text.Length == title.Length) stranded.Add($"{n} p{link.Page + 1} {headings[n].Text}");
        }
        return new() { ["stranded"] = stranded, ["titleNotAtLink"] = mismatched, ["headingsWithin90ptOfFoot"] = nearFoot };
    }

    public static JsonObject Table(PdfFile pdf)
    {
        var pages = new JsonArray();
        var rows = new List<int>();
        var split = new List<int>();
        for (var i = 0; i < pdf.PageCount; i++)
        {
            using var page = pdf.Page(i);
            var text = page.Text();
            var starts = RowStart().Matches(text).Select(m => int.Parse(m.Groups[1].Value)).ToList();
            var ends = RowEnd().Matches(text).Select(m => int.Parse(m.Groups[1].Value)).ToList();
            if (starts.Count == 0 && ends.Count == 0) continue;
            rows.AddRange(starts);
            split.AddRange(starts.Except(ends));
            pages.Add($"p{i + 1}: rows {starts.FirstOrDefault()}-{starts.LastOrDefault()}, header x{page.Find(Fixture.TableHeader).Count}");
        }
        return new()
        {
            ["pages"] = pages,
            ["everyRowOnceInOrder"] = rows.SequenceEqual(Enumerable.Range(1, 120)),
            ["rowsSplitAcrossPages"] = new JsonArray([.. split.Distinct().Select(n => (JsonNode)n)]),
        };
    }

    /// <summary>
    /// Darkest shade each outer border of the table reaches on a page that is all
    /// table, sampled down (or across) its length. 208 is the rule's own grey, 255 is nothing.
    /// </summary>
    public static JsonObject TableEdges(PdfFile pdf, int pageIndex)
    {
        using var page = pdf.Page(pageIndex);
        var (pixels, width, height) = page.Tile(0, page.Height, 4);
        int Median(IEnumerable<int> shades) { var all = shades.Order().ToList(); return all[all.Count / 2]; }
        int Shade(int x, int y) => pixels[(y * width + x) * 4];
        int Column(double left, double right) => Enumerable.Range((int)(left * 4), (int)((right - left) * 4))
            .Min(x => Median(Enumerable.Range(120 * 4, 500 * 4).Select(y => Shade(x, y))));
        var rows = Enumerable.Range(0, height).Where(y => Median(Enumerable.Range(80 * 4, 440 * 4).Select(x => Shade(x, y))) < 230).ToList();
        return new()
        {
            ["leftShade"] = Column(70, 74), ["rightShade"] = Column(538, 542),
            ["firstRulePt"] = rows.Count > 0 ? rows[0] / 4.0 : null, ["lastRulePt"] = rows.Count > 0 ? rows[^1] / 4.0 : null,
        };
    }

    public static JsonArray CharactersPerPage(PdfFile pdf) =>
        new([.. Enumerable.Range(0, pdf.PageCount).Select(i => { using var p = pdf.Page(i); return (JsonNode)p.Text().Length; })]);

    public static JsonArray Outline(PdfFile pdf) =>
        new([.. pdf.Outline().Select(b => (JsonNode)$"L{b.Level} p{b.Page + 1} y={b.Y:0.#} {b.Title.Replace('\u00A0', '~')}")]);

    public static JsonObject Fonts(PdfFile pdf)
    {
        var result = new JsonObject();
        foreach (var (role, phrase) in new[]
                 { ("body", Fixture.BodyPhrase), ("heading1", "Memo on the harbour"), ("heading2", "Background"), ("code", Fixture.CodePhrase) })
            for (var i = 0; i < pdf.PageCount && result[role] is null; i++)
            {
                using var page = pdf.Page(i);
                if (page.Find(phrase) is [var hit, ..]) { var (name, size) = page.FontAt(hit.Index); result[role] = $"{name} @ {size}"; }
            }
        var counts = new Dictionary<string, int>();
        for (var i = 0; i < pdf.PageCount; i++)
        {
            using var page = pdf.Page(i);
            for (var c = 0; c < page.Text().Length; c++)
            {
                var name = page.FontAt(c).Name;
                counts[name] = counts.GetValueOrDefault(name) + 1;
            }
        }
        result["characters"] = new JsonObject(counts.OrderByDescending(k => k.Value).Select(k => KeyValuePair.Create(k.Key, (JsonNode?)k.Value)));
        return result;
    }

    /// <summary>Whether a tall file is one complete page, and whether its foot draws.</summary>
    public static JsonObject Tall(PdfFile pdf, int paragraphs, string? tilePath)
    {
        var result = Pages(pdf);
        var numbers = new List<int>();
        for (var i = 0; i < pdf.PageCount; i++)
        {
            using var page = pdf.Page(i);
            numbers.AddRange(Paragraph().Matches(page.Text()).Select(m => int.Parse(m.Groups[1].Value)));
        }
        result["paragraphsExpected"] = paragraphs;
        result["paragraphsFound"] = numbers.Distinct().Count();
        result["paragraphsInOrder"] = numbers.SequenceEqual(numbers.Order());
        result["lastParagraph"] = numbers.LastOrDefault();
        End(pdf, Fixture.EndMarker, result, tilePath);
        return result;
    }

    public static void End(PdfFile pdf, string marker, JsonObject result, string? tilePath)
    {
        for (var i = 0; i < pdf.PageCount; i++)
        {
            using var page = pdf.Page(i);
            if (page.Find(marker) is not [.., var hit]) continue;
            var first = page.CharBox(hit.Index);
            var last = page.CharBox(hit.Index + hit.Count - 1);
            result["endMarker"] = $"page {i + 1}, bottom {R(last.Bottom)} pt above the foot, x {R(first.Left)}-{R(last.Right)}";
            if (tilePath is null) return;
            var top = Math.Max(0, page.Height - Math.Max(first.Top, 0) - 300);
            var tile = page.Tile(top, Math.Min(400, page.Height - top), 2);
            Png.Save(tilePath, tile.Pixels, tile.Width, tile.Height);
            // Ink inside the marker's own box: the proof that this text drew here.
            int x0 = (int)(first.Left * 2), x1 = (int)(last.Right * 2);
            int y0 = (int)((page.Height - first.Top - top) * 2) - 2, y1 = (int)((page.Height - last.Bottom - top) * 2) + 2;
            var dark = 0;
            for (var y = Math.Max(0, y0); y < Math.Min(tile.Height, y1); y++)
                for (var x = Math.Max(0, x0); x < Math.Min(tile.Width, x1); x++)
                    if (tile.Pixels[(y * tile.Width + x) * 4] < 128) dark++;
            result["tileInkInMarkerBox"] = dark;
            return;
        }
        result["endMarker"] = "not found";
    }

    public static int CountRaw(byte[] bytes, string token)
    {
        var needle = System.Text.Encoding.ASCII.GetBytes(token);
        int count = 0, at = 0;
        for (int i; (i = bytes.AsSpan(at).IndexOf(needle)) >= 0; at += i + needle.Length) count++;
        return count;
    }
}
