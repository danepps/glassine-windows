using System.Text.RegularExpressions;
using Glassine.Markdown;
using static Glassine.Typeset.Tests.TypesetterFixture;

namespace Glassine.Typeset.Tests;

[Collection("typesetter")]
public sealed partial class ContinuousTests(TypesetterFixture shared, ITestOutputHelper output)
{
    private static readonly TypesetOptions Continuous = new() { Layout = MarkdownLayout.Continuous };
    private readonly MarkdownTypesetter typesetter = shared.Typesetter;

    [GeneratedRegex(@"Para(\d{5})")] private static partial Regex Paragraph();

    [Fact]
    public async Task IsOnePageWithEverythingOnIt()
    {
        var result = await typesetter.TypesetAsync(Fixture.Memo(), new() { Title = "Harbour memo" }, Continuous);
        Keep("memo-continuous", result);
        using var pdf = new PdfReader(result.Pdf);
        var (width, height) = pdf.Size(0);
        output.WriteLine($"{width:0.##} x {height:0.##} pt, body {pdf.FontSize(0, Fixture.BodyPhrase):0.00} pt");
        Assert.Equal(1, result.PageCount);
        Assert.Equal(612, width, 0.1);
        Assert.InRange(pdf.FontSize(0, Fixture.BodyPhrase), 11.70, 11.76);
        // The last note is there, with the document's own inch of padding (at 0.8) under it and little more.
        Assert.Contains("the volume is missing", pdf.TextBelow(0, 72 * 1.25 + 40));
        Assert.DoesNotContain("the volume is missing", pdf.TextBelow(0, 72));
    }

    [Fact]
    public async Task AShortPageIsAsTallAsTheMacs()
    {
        // The Mac measures in a view 792 pixels high, and prints 0.8 points to the pixel, plus 2.
        var result = await typesetter.TypesetAsync("One line.", new(), Continuous);
        using var pdf = new PdfReader(result.Pdf);
        Assert.Equal(1, result.PageCount);
        Assert.Equal(636, pdf.Size(0).Height, 1.0);
    }

    [Theory]
    [InlineData(1000)] // just under the limit: one page
    [InlineData(2500)] // well over it
    public async Task LongContentLosesNothing(int paragraphs)
    {
        var result = await typesetter.TypesetAsync(Render(Fixture.Tall(paragraphs), MarkdownLayout.Continuous), Continuous);
        Keep($"tall-{paragraphs}", result);
        using var pdf = new PdfReader(result.Pdf);
        var text = pdf.AllText();
        var last = pdf.Text(result.PageCount - 1);
        output.WriteLine($"{paragraphs} paragraphs: {result.PageCount} page(s) of {pdf.Size(0).Height:0} pt, {result.Pdf.Length} bytes");
        Assert.Equal(Enumerable.Range(1, paragraphs), Paragraph().Matches(text).Select(m => int.Parse(m.Groups[1].Value)));
        Assert.Contains(Fixture.EndMarker, last);
        Assert.Equal(1 + paragraphs / 25, result.Outline.Count);
        foreach (var entry in new[] { result.Outline[1], result.Outline[^2], result.Outline[^1] })
            Assert.StartsWith(entry.Text, pdf.TextBelow(entry.PageIndex, entry.Y).TrimStart());
        if (paragraphs == 2500)
        {
            Assert.True(result.PageCount > 1);
            Assert.InRange(pdf.Size(0).Height, 14400, 28801);
        }
    }

    /// <summary>As on the Mac: ordinary pages with their margins, though the stylesheet has its own as well.</summary>
    [Theory]
    [InlineData("null")]
    [InlineData("0")]
    [InlineData("throw new Error('refused')")]
    [InlineData("(")]
    public async Task WhatCannotBeMeasuredGoesOnLetterPages(string script)
    {
        var result = await typesetter.TypesetAsync(Render(Fixture.Memo(), MarkdownLayout.Continuous), Continuous with { HeightScript = script });
        Assert.Equal(MarkdownLayout.Pages, result.Layout);
        Assert.Null(result.Problem);
        using var pdf = new PdfReader(result.Pdf);
        output.WriteLine($"{result.PageCount} pages");
        Assert.True(result.PageCount > 10);
        for (var i = 0; i < result.PageCount; i++) Assert.Equal((612, 792), pdf.Size(i));
        Assert.Contains(Fixture.EndMarker, pdf.AllText());
        Assert.Equal(15, pdf.Bookmarks().Count);
        // The links are corrected for the margins it really has.
        var method = pdf.Links().First(l => l.TargetPage is not null);
        Assert.StartsWith("Method", pdf.TextBelow(method.TargetPage!.Value, method.TargetY!.Value + 2).TrimStart());
    }

    [Theory]
    [InlineData(1000.2, 1003)]
    [InlineData(64998, 65000)]
    [InlineData(64999, 21739)] // three pages
    public void PageHeight(double content, double expected) =>
        Assert.Equal(expected, Browser.ContinuousPageHeight(content, 65000));

    [Fact]
    public async Task APrintTheBrowserRefusesIsAnError()
    {
        // Lifts the limit, so that the browser is asked for a page it cannot make.
        var tall = Render(Fixture.Tall(2500), MarkdownLayout.Continuous);
        var error = await Assert.ThrowsAsync<TypesetException>(() =>
            typesetter.TypesetAsync(tall, Continuous with { ContinuousLimit = double.MaxValue }));
        output.WriteLine($"{error.Reason}: {error.Message} [{error.InnerException?.GetType().Name} {error.InnerException?.HResult:X8}]");
        Assert.Equal(TypesetFailure.PrintFailed, error.Reason);

        Assert.Equal(1, (await typesetter.TypesetAsync("After it.", new())).PageCount);
    }
}
