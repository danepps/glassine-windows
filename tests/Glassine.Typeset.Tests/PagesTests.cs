using System.Text;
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
    public void UnfinishedPagesCanBePrintedButCannotBeExported()
    {
        var result = new TypesetResult([], 1, [], []) { Problem = "Could not finish the PDF." };
        TypesetResult.CheckOutput(result.Problem, forPrinting: true);
        var error = Assert.Throws<TypesetException>(() => TypesetResult.CheckOutput(result.Problem, forPrinting: false));
        Assert.Equal(TypesetFailure.IncompleteOutput, error.Reason);
        Assert.Equal(result.Problem, error.Message);
        TypesetResult.CheckOutput(null, forPrinting: false);
    }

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

        // The file has the same outline as its bookmarks, nested as on the Mac and closed.
        Assert.Null(result.Problem);
        Assert.Equal(layout, result.Layout);
        var bookmarks = pdf.Bookmarks();
        Assert.Equal(result.Outline.Select(o => (o.Text, o.PageIndex, Math.Round(o.Y, 2))), bookmarks.Select(b => (b.Title, b.Page, Math.Round(b.Y, 2))));
        Assert.Equal(result.Outline.Select(o => o.Level - 1), bookmarks.Select(b => b.Depth)); // the memo skips no level
        Assert.All(bookmarks, b => Assert.False(b.IsOpen));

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

        // The file says the same. A heading starts at the left edge of the text.
        Assert.Null(result.Problem);
        var stored = pdf.Links().Where(l => l.TargetPage is not null).ToList();
        Assert.Equal(result.InternalLinks.Select(l => (l.PageIndex, (int?)l.TargetPageIndex)), stored.Select(l => (l.Page, l.TargetPage)));
        foreach (var (link, file) in result.InternalLinks.Zip(stored)) Assert.Equal(link.TargetY, file.TargetY!.Value, 0.01);
        Assert.Equal(result.Layout == MarkdownLayout.Continuous ? 72 * 0.8 / 0.75 : 72, stored[0].TargetX!.Value, 1.0);
    }

    /// <summary>
    /// What the correction rests on. If this fails, Chromium has changed what it
    /// writes, and <see cref="PrintedPdf.Corrected"/> must change or go.
    /// </summary>
    [Fact]
    public async Task ChromiumStillLeavesTheMarginAndTheScaleOut()
    {
        var printed = await typesetter.PrintOnlyAsync(Render("# One\n\n[to two](#two)\n\n## Two"), new());
        using var pdf = new PdfReader(printed.Pdf);
        using var finished = new PdfReader((await typesetter.TypesetAsync(Render("# One\n\n[to two](#two)\n\n## Two"))).Pdf);
        double raw = pdf.Links().Single(l => l.TargetPage is not null).TargetY!.Value, right = finished.Links().Single().TargetY!.Value;
        output.WriteLine($"{raw} as printed, {right} corrected");
        Assert.Equal(792 - (72 + (792 - raw) * TypesetOptions.MacScale), right, 0.01);
        Assert.Contains("Two", finished.TextBelow(0, right + 2));
        Assert.DoesNotContain("to two", finished.TextBelow(0, right + 2));
        // The file is Chromium's with a section after it, and not one PDFium had to mend.
        Assert.StartsWith("%PDF-1.4", Encoding.ASCII.GetString(printed.Pdf, 0, 8));
    }

    [Fact]
    public async Task TitlesInEveryScriptBecomeBookmarks()
    {
        var result = await typesetter.TypesetAsync("# Tides (潮汐) \\ 港\n\n### Straight to three: *é* 🚢\n\n## Two\n\n[there](#two)", new());
        Assert.Null(result.Problem);
        using var pdf = new PdfReader(result.Pdf);
        Assert.Equal([(0, @"Tides (潮汐) \ 港"), (1, "Straight to three: é 🚢"), (1, "Two")], pdf.Bookmarks().Select(b => (b.Depth, b.Title)));
    }

    public static TheoryData<string, MarkdownLayout, double, double> TablePages()
    {
        var pages = new TheoryData<string, MarkdownLayout, double, double>();
        foreach (var style in new[] { "manuscript", "antique", "ink", "academic", "modern", "github" })
            foreach (var layout in new[] { MarkdownLayout.Pages, MarkdownLayout.Continuous })
            {
                pages.Add(style, layout, 612, 792);
                pages.Add(style, layout, 595.28, 841.89);
            }
        return pages;
    }

    // Left alone, Chromium cuts this border off. The memo's table hides that,
    // being too wide for the page; this one fills the text's width exactly.
    [Theory]
    [MemberData(nameof(TablePages))]
    public async Task ATableAsWideAsTheTextKeepsItsRightBorder(string style, MarkdownLayout layout, double width, double height)
    {
        var words = string.Concat(Enumerable.Repeat("the lamp and the tide ", 8));
        var table = "| Night | Remark |\n|---|---|\n" + string.Concat(Enumerable.Range(1, 12).Select(i => $"| {i} | {words}|\n"));
        var result = await typesetter.TypesetAsync(Render(table, layout, style), new() { Layout = layout, PageWidth = width, PageHeight = height });
        Assert.Equal(layout, result.Layout);
        using var pdf = new PdfReader(result.Pdf);
        var left = pdf.DarkestColumn(0, 60, 90, 200, 300);
        var right = pdf.DarkestColumn(0, width - 90, width - 60, 200, 300);
        output.WriteLine($"left {left}, right {right} (255 is no line)");
        Assert.InRange(left, 0, 240);
        Assert.InRange(right, 0, 240);
    }

    [Theory]
    [InlineData("manuscript", 612, 792, 72)]
    [InlineData("github", 612, 792, 72)]
    [InlineData("manuscript", 612, 792, 36)]
    [InlineData("manuscript", 612, 792, 54)]
    [InlineData("manuscript", 595.28, 841.89, 72)]
    [InlineData("manuscript", 595.28, 841.89, 50)]
    public async Task AWideTableKeepsItsRightBorder(string style, double width, double height, double margin)
    {
        var result = await typesetter.TypesetAsync(Render(Fixture.Memo(), style: style),
            new() { PageWidth = width, PageHeight = height, Margins = new(margin) });
        using var pdf = new PdfReader(result.Pdf);
        var page = Enumerable.Range(0, pdf.PageCount).First(i => pdf.Text(i).Contains("Row060"));
        var left = pdf.DarkestColumn(page, margin - 2, margin + 2, 120, 620);
        var right = pdf.DarkestColumn(page, width - margin - 2, width - margin + 2, 120, 620);
        output.WriteLine($"left {left}, right {right} (255 is no line)");
        Assert.InRange(left, 0, 230);
        Assert.InRange(right, 0, 230);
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
