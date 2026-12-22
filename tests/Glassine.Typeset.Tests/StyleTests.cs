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
    /// Preview does not find 'official' when the file says U+FB03 for its 'ffi'.
    /// That it finds these has to be checked by hand, on a Mac.
    /// </summary>
    [Theory]
    [MemberData(nameof(Styles))]
    public async Task JoinedLettersStayLetters(string style)
    {
        using var pdf = new PdfReader((await typesetter.TypesetAsync(Render(Sample, style: style))).Pdf);
        var text = pdf.AllText();
        foreach (var word in new[] { "difficult", "official", "office", "five", "flights", "waffle" })
            Assert.Contains(word, text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(text, letter => letter is >= '\uFB00' and <= '\uFB06');
        Assert.NotEmpty(pdf.CharacterMaps());
        Assert.All(pdf.CharacterMaps(), map => Assert.DoesNotMatch("(?i)<FB0[0-6]>", map));
    }

    /// <summary>The rules every page gets move nothing. The fonts do, by a known amount.</summary>
    [Theory]
    [InlineData("manuscript", 12)]
    [InlineData("antique", 12)]
    [InlineData("ink", 12)]
    [InlineData("academic", 12)]
    [InlineData("modern", 12)]
    [InlineData("github", 12)]
    public async Task TheMemoHasTheSamePages(string style, int expected)
    {
        var page = Render(Fixture.Memo(), style: style);
        using var untouched = new PdfReader((await typesetter.PrintOnlyAsync(page, new())).Pdf);
        using var ruled = new PdfReader((await typesetter.TypesetAsync(page with { StyleId = null })).Pdf);
        using var finished = new PdfReader((await typesetter.TypesetAsync(page)).Pdf);
        output.WriteLine($"{style}: {untouched.PageCount} pages as rendered, {ruled.PageCount} with the rules, {finished.PageCount} with the fonts");
        for (var i = 0; i < untouched.PageCount; i++)
            if (untouched.Text(i) != ruled.Text(i)) output.WriteLine($"  page {i + 1} breaks its lines differently");
        Assert.Equal(untouched.PageCount, ruled.PageCount);
        Assert.Equal(untouched.Text(0), ruled.Text(0));
        Assert.Equal(expected, finished.PageCount);
    }
}
