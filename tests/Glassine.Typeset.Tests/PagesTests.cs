using System.Text.RegularExpressions;
using Glassine.Markdown;
using static Glassine.Typeset.Tests.TypesetterFixture;

namespace Glassine.Typeset.Tests;

[Collection("typesetter")]
public sealed partial class PagesTests(TypesetterFixture shared, ITestOutputHelper output)
{
    private readonly MarkdownTypesetter typesetter = shared.Typesetter;

    [GeneratedRegex(@"[\s\u00A0\uFFFE\u0002]+")] private static partial Regex Spaces();
    private static string Squash(string text) => Spaces().Replace(text, "");

    [Fact]
    public async Task PrintsTheMemoAtTheMacsSizeOnLetterPages()
    {
        var result = await typesetter.TypesetAsync(Fixture.Memo(), new() { Title = "Harbour memo", BodySize = 11 });
        Keep("memo-pages", result);
        using var pdf = new PdfReader(result.Pdf);
        var size = pdf.FontSize(0, Fixture.BodyPhrase);
        output.WriteLine($"{result.PageCount} pages, body {size:0.00} pt, {result.Pdf.Length} bytes, title '{pdf.Title()}'");
        Assert.Equal(12, result.PageCount);
        Assert.Equal(12, pdf.PageCount);
        Assert.InRange(size, 11.70, 11.76);
        for (var i = 0; i < pdf.PageCount; i++) Assert.Equal((612, 792), pdf.Size(i));
        Assert.Contains(Fixture.EndMarker, pdf.AllText());
    }

    [Theory]
    [InlineData(MarkdownLayout.Pages)]
    [InlineData(MarkdownLayout.Continuous)]
    public async Task OutlineHasEveryHeadingWhereItIsPrinted(MarkdownLayout layout)
    {
        var memo = Render(Fixture.Memo(), layout);
        var result = await typesetter.TypesetAsync(memo, new() { Layout = layout });
        using var pdf = new PdfReader(result.Pdf);

        Assert.Equal(memo.Headings.Select(h => (h.Level, h.Text, h.Ordinal)), result.Outline.Select(o => (o.Level, o.Text, o.Ordinal)));
        Assert.Equal(15, result.Outline.Count);
        Assert.Single(result.Outline, o => o.Text == Fixture.WrappedHeading);
        foreach (var entry in result.Outline)
        {
            output.WriteLine($"L{entry.Level} page {entry.PageIndex + 1} y {entry.Y:0.0} {entry.Text}");
            Assert.StartsWith(Squash(entry.Text), Squash(pdf.TextBelow(entry.PageIndex, entry.Y)));
        }

        var summaries = result.Outline.Where(o => o.Text == "Summary").ToList();
        Assert.Equal(2, summaries.Count);
        Assert.NotEqual((summaries[0].PageIndex, summaries[0].Y), (summaries[1].PageIndex, summaries[1].Y));

        // The markers have done their work, and the reader must not find them.
        Assert.DoesNotContain(pdf.Links(), l => l.Uri?.StartsWith("glassine-outline", StringComparison.OrdinalIgnoreCase) == true);
        Assert.Contains(pdf.Links(), l => l.Uri == "https://example.com/harbour/index?part=2#top");
    }

    [Fact]
    public async Task TheLongHeadingReallyWraps()
    {
        var result = await typesetter.TypesetAsync(Render(Fixture.Memo()));
        using var pdf = new PdfReader(result.Pdf);
        var entry = result.Outline.Single(o => o.Text == Fixture.WrappedHeading);
        var first = pdf.TextBelow(entry.PageIndex, entry.Y).TrimStart().Split('\n')[0].Trim();
        output.WriteLine(first);
        Assert.StartsWith("Why the harbour ledger", first);
        Assert.True(first.Length < Fixture.WrappedHeading.Length);
    }

    public static TheoryData<double, double, double> Geometries => new()
    {
        { 72, 72, TypesetOptions.MacScale }, { 36, 36, 1 }, { 100, 50, TypesetOptions.MacScale }, { 0, 0, 1.2 },
    };

    [Theory]
    [MemberData(nameof(Geometries))]
    public async Task InternalLinksLeadToTheirTargets(double top, double bottom, double scale)
    {
        var page = new TypesetOptions { Margins = new(72, top, 72, bottom), Scale = scale };
        var result = await typesetter.TypesetAsync(Render(Fixture.Memo()), page);
        CheckInternalLinks(result);
    }

    [Fact]
    public async Task InternalLinksLeadToTheirTargetsOnAContinuousPage() =>
        CheckInternalLinks(await typesetter.TypesetAsync(
            Render(Fixture.Memo(), MarkdownLayout.Continuous), new() { Layout = MarkdownLayout.Continuous }));

    private void CheckInternalLinks(TypesetResult result)
    {
        using var pdf = new PdfReader(result.Pdf);
        // One link to a heading, three footnote references and the three ways back.
        Assert.Equal(7, result.InternalLinks.Count);
        var method = result.InternalLinks[0];
        var heading = result.Outline.Single(o => o.Text == "Method");
        output.WriteLine($"Method: outline y {heading.Y:0.0} (4 above it), link y {method.TargetY:0.0}");
        Assert.Equal(heading.PageIndex, method.TargetPageIndex);
        Assert.InRange(method.TargetY, heading.Y - 4 - 2, heading.Y - 4 + 2);

        // The three notes, in the order they are referred to.
        string[] notes = ["The first note cites", "The second note cites", "The third note says"];
        foreach (var (link, note) in result.InternalLinks.Skip(1).Zip(notes))
        {
            var below = pdf.TextBelow(link.TargetPageIndex, link.TargetY + 2);
            output.WriteLine($"page {link.PageIndex + 1} to page {link.TargetPageIndex + 1} y {link.TargetY:0.0}: {below.Trim().Split('\n')[0].Trim()}");
            Assert.Contains(note, below[..Math.Min(below.Length, 60)]);
        }

        // The file keeps Chromium's own numbers. If this fails, Chromium has changed and the correction must go.
        var stored = pdf.Links().First(l => l.TargetPage is not null);
        output.WriteLine($"stored in the file: y {stored.TargetY:0.0}");
        Assert.True(Math.Abs(stored.TargetY!.Value - method.TargetY) > 5);
    }

    [Theory]
    [InlineData("manuscript", 612, 792, 72, TypesetOptions.MacScale)]
    [InlineData("github", 612, 792, 72, TypesetOptions.MacScale)] // its tables are only as wide as they need; these fill the page
    [InlineData("manuscript", 612, 792, 36, TypesetOptions.MacScale)]
    [InlineData("manuscript", 612, 792, 54, TypesetOptions.MacScale)]
    [InlineData("manuscript", 595.28, 841.89, 72, TypesetOptions.MacScale)]
    [InlineData("manuscript", 595.28, 841.89, 50, TypesetOptions.MacScale)]
    [InlineData("manuscript", 612, 792, 72, 1)]
    [InlineData("manuscript", 612, 792, 72, 1.25)]
    public async Task AWideTableKeepsItsRightBorder(string style, double width, double height, double margin, double scale)
    {
        var memo = Render(Fixture.Memo(), style: style);
        var paper = new TypesetOptions { PageWidth = width, PageHeight = height, Margins = new(margin), Scale = scale };
        async Task<(int Left, int Right)> Edges(string html)
        {
            var result = await typesetter.TypesetAsync(memo with { Html = html }, paper);
            using var pdf = new PdfReader(result.Pdf);
            var page = Enumerable.Range(0, pdf.PageCount).First(i => pdf.Text(i).Contains("Row060"));
            var right = width - margin;
            return (pdf.DarkestColumn(page, margin - 2, margin + 2, 120, 620), pdf.DarkestColumn(page, right - 4, right + 2, 120, 620));
        }
        var with = await Edges(memo.Html);
        var without = await Edges(memo.Html + "<style>table { max-width: none !important; }</style>");
        output.WriteLine($"with the rule left {with.Left} right {with.Right}; without it left {without.Left} right {without.Right} (255 is no line)");
        Assert.InRange(with.Left, 0, 230);
        Assert.InRange(with.Right, 0, 230);
    }

    [Fact]
    public async Task ANarrowTableIsNotStretched()
    {
        const string table = "| a | b |\n|---|---|\n| c | d |\n| c | d |\n| c | d |\n| c | d |\n";
        var result = await typesetter.TypesetAsync(Render(table, style: "github"));
        using var pdf = new PdfReader(result.Pdf);
        Assert.Equal(255, pdf.DarkestColumn(0, 500, 542, 80, 130));
        Assert.InRange(pdf.DarkestColumn(0, 70, 74, 80, 130), 0, 230);
    }

    [Fact]
    public async Task HonoursPaperAndMargins()
    {
        var result = await typesetter.TypesetAsync(Render(Fixture.Memo()), new() { PageWidth = 595, PageHeight = 842, Margins = new(36) });
        using var pdf = new PdfReader(result.Pdf);
        var (width, height) = pdf.Size(0);
        Assert.InRange(width, 594, 596);
        Assert.InRange(height, 841, 843);
        Assert.Equal(842 - 36 + 4, result.Outline[0].Y, 1.5);
    }

    [Fact]
    public async Task RejectsSettingsThatCannotBePrinted()
    {
        var page = Render("Text.");
        await Assert.ThrowsAsync<ArgumentException>(() => typesetter.TypesetAsync(page, new() { PageHeight = 70000 }));
        await Assert.ThrowsAsync<ArgumentException>(() => typesetter.TypesetAsync(page, new() { Margins = new(400) }));
        await Assert.ThrowsAsync<ArgumentException>(() => typesetter.TypesetAsync(page, new() { Scale = 3 }));
        await Assert.ThrowsAsync<ArgumentException>(() => typesetter.TypesetAsync(page, new() { BaseDirectory = "Notes" }));
    }

    [Fact]
    public async Task AnEmptyDocumentIsOnePage()
    {
        var result = await typesetter.TypesetAsync("", new());
        using var pdf = new PdfReader(result.Pdf);
        Assert.Equal(1, result.PageCount);
        Assert.Empty(result.Outline);
        Assert.Equal("Untitled", pdf.Title()); // and not the address it was served from
    }
}
