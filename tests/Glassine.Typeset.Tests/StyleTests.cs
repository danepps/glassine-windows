using Glassine.Markdown;
using static Glassine.Typeset.Tests.TypesetterFixture;

namespace Glassine.Typeset.Tests;

/// <summary>What the typesetter changes in a page for Windows.</summary>
[Collection("typesetter")]
public sealed class StyleTests(TypesetterFixture shared, ITestOutputHelper output)
{
    private readonly MarkdownTypesetter typesetter = shared.Typesetter;

    private const string Sample = "# A difficult lamp\n\nAn *official* and **difficult** office, five flights up: waffle.\n\n`lamp`\n";

    public static TheoryData<string> Styles => ["manuscript", "antique", "ink", "academic", "modern", "github"];

    [Theory]
    [InlineData("manuscript", "SitkaText")]
    [InlineData("antique", "Constantia")]
    [InlineData("ink", "PalatinoLinotype")]
    [InlineData("academic", "TimesNewRoman")]
    [InlineData("modern", "SegoeUIVariable")]
    [InlineData("github", "SegoeUI")]
    public async Task EveryStyleHasItsWindowsFonts(string style, string text)
    {
        using var pdf = new PdfReader((await typesetter.TypesetAsync(Render(Sample, style: style))).Pdf);
        output.WriteLine(string.Join(", ", pdf.FontNames()));
        Assert.Contains(pdf.FontNames(), name => name.StartsWith("CascadiaMono"));
        Assert.Contains(pdf.FontNames(), name => name.StartsWith(text));
        Assert.All(pdf.FontNames(), name => Assert.True(name.StartsWith("CascadiaMono") || name.StartsWith(text), name));
    }

    [Fact]
    public async Task TheDefaultStyleHasThemToo()
    {
        using var pdf = new PdfReader((await typesetter.TypesetAsync(Sample, new MarkdownOptions())).Pdf);
        Assert.Contains(pdf.FontNames(), name => name.StartsWith("SitkaText"));
    }

    [Theory]
    [InlineData("p { margin: 0; }", "Georgia", "Consolas")]
    [InlineData(":root { --body-font: Verdana; --mono-font: \"Courier New\"; }", "Verdana", "CourierNew")]
    public async Task AStylesheetOfTheUsersOwnKeepsItsFonts(string css, string text, string code)
    {
        using var pdf = new PdfReader((await typesetter.TypesetAsync(Sample, new MarkdownOptions { Css = css })).Pdf);
        output.WriteLine(string.Join(", ", pdf.FontNames()));
        Assert.Contains(pdf.FontNames(), name => name.StartsWith(text));
        Assert.Contains(pdf.FontNames(), name => name.StartsWith(code));
        Assert.All(pdf.FontNames(), name => Assert.True(name.StartsWith(text) || name.StartsWith(code), name));
    }

    /// <summary>
    /// What Preview needs, as far as it can be told without a Mac. That it does
    /// find these words has to be checked by hand, on the files this keeps.
    /// </summary>
    [Theory]
    [MemberData(nameof(Styles))]
    public async Task ItsTextCanBeRead(string style)
    {
        var result = await typesetter.TypesetAsync(Render(Sample, style: style));
        Keep($"letters-{style}", result);
        Assert.Null(result.Problem);
        using var pdf = new PdfReader(result.Pdf);
        output.WriteLine(pdf.AllText());
        foreach (var word in new[] { "official", "difficult", "office", "five", "flights", "waffle", "lamp" })
            Assert.Contains(word, pdf.AllText(), StringComparison.OrdinalIgnoreCase);
        Assert.NotEmpty(pdf.Fonts());
        Assert.All(pdf.Fonts(), font =>
        {
            Assert.DoesNotMatch("(?i)<FB0[0-6]>", font.Characters);
            // PDFKit breaks up the words of a font like this.
            Assert.False(font is { Kind: "Type3", HasDescriptor: true } && font.Characters.Contains("<0020>"));
        });
    }

    /// <summary>Neither the rule for tables nor the Windows fonts change the memo's length.</summary>
    [Theory]
    [InlineData("manuscript", 12)]
    [InlineData("antique", 13)]
    [InlineData("ink", 11)]
    [InlineData("academic", 12)]
    [InlineData("modern", 15)]
    [InlineData("github", 13)]
    public async Task TheMemoHasTheSamePages(string style, int expected)
    {
        var page = Render(Fixture.Memo(), style: style);
        using var untouched = new PdfReader((await typesetter.PrintOnlyAsync(page, new())).Pdf);
        using var ruled = new PdfReader((await typesetter.TypesetAsync(page with { StyleId = null })).Pdf);
        using var finished = new PdfReader((await typesetter.TypesetAsync(page)).Pdf);
        output.WriteLine($"{style}: {untouched.PageCount} pages as rendered, {ruled.PageCount} with the rule, {finished.PageCount} with the fonts");
        for (var i = 0; i < untouched.PageCount; i++)
            if (untouched.Text(i) != ruled.Text(i)) output.WriteLine($"  page {i + 1} breaks its lines differently");
        Assert.Equal(untouched.PageCount, ruled.PageCount);
        Assert.Equal(untouched.Text(0), ruled.Text(0));
        Assert.Equal(expected, finished.PageCount);
    }
}
