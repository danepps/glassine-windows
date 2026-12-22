using Markdig;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;

namespace Glassine.Core.Tests;

public class HighlightMarkdownTests
{
    /// <summary>Exports quotes and notes by page, with distinct printed and physical page numbers.</summary>
    [Fact]
    public void PageGroups()
    {
        HighlightExcerpt[] excerpts =
        [
            new("First passage.", "Compare the later holding.", 0, "1", "Yellow"),
            new("Second passage.", "", 0, "1", "Blue"),
            new("Preface.", "Two lines.\n\nAnother paragraph.", 3, "iv", "Green"),
        ];
        string expected = string.Join('\n',
            "# Highlights — Reading", "",
            "Source: Reading.pdf", "",
            "3 highlights, 2 notes.", "",
            "## Page 1", "",
            "> First passage.", "",
            "**Note:** Compare the later holding.", "",
            "Yellow · Page 1", "",
            "---", "",
            "> Second passage.", "",
            "Blue · Page 1", "",
            "---", "",
            "## Page iv · PDF 4", "",
            "> Preface.", "",
            "**Note:** Two lines.", "",
            "Another paragraph.", "",
            "Green · Page iv · PDF 4", "",
            "---", "");
        Assert.Equal(expected, HighlightMarkdown.Render(excerpts, "Reading", "/Papers/Reading.pdf"));
    }

    /// <summary>Literal Markdown and HTML in PDFs and notes stay literal.</summary>
    [Fact]
    public void Escaping()
    {
        string markdown = HighlightMarkdown.Render(
            [new("A *quote* [link](https://example.com) <b>bold</b>", "# Heading\r\n1. item\r\n- item\n`code`", 1, "2", "Pink")],
            "A [draft]", "/Papers/A [draft] #1.pdf");
        Assert.Contains(@"A \*quote\* \[link\](https://example.com) \<b\>bold\</b\>", markdown);
        Assert.Contains("**Note:** \\# Heading\n1\\. item\n\\- item\n\\`code\\`", markdown);
        Assert.Contains(@"Source: A \[draft\] \#1.pdf", markdown);
        Assert.Contains("Pink · Page 2", markdown);
        Assert.DoesNotContain("file:", markdown);
        Assert.DoesNotContain("\r", markdown);
    }

    /// <summary>No parent folder or file URL appears in the output.</summary>
    [Theory]
    [InlineData("/Users/reader/Matters/Example Client/Brief.pdf")]
    [InlineData(@"C:\Users\reader\Matters\Example Client\Brief.pdf")]
    [InlineData(@"\\server\Matters\Example Client\Brief.pdf")]
    [InlineData(@"C:\Matters/Example Client\Brief.pdf")]
    public void NoPath(string source)
    {
        string markdown = HighlightMarkdown.Render([new("A passage.", "A note.", 2, "3", "Yellow")], "Brief", source);
        Assert.Contains("Source: Brief.pdf\n", markdown);
        Assert.Contains("Yellow · Page 3", markdown);
        Assert.DoesNotContain("Example Client", markdown);
        Assert.DoesNotContain("Example%20Client", markdown);
        Assert.DoesNotContain("file:", markdown);
        Assert.DoesNotContain("](", markdown);
    }

    /// <summary>Image-only highlights export notes without inventing quoted text.</summary>
    [Fact]
    public void NoTextOrSource()
    {
        string markdown = HighlightMarkdown.Render(
            [new("", "A comment, not a quote.", 0, "", "Custom color")], "Untitled", null);
        Assert.Contains("1 highlight, 1 note.", markdown);
        Assert.Contains("*No extractable text.*", markdown);
        Assert.Contains("**Note:** A comment, not a quote.", markdown);
        Assert.DoesNotContain("> A comment", markdown);
        Assert.DoesNotContain("file:", markdown);
        Assert.Contains("Custom color · Page 1", markdown);
    }

    /// <summary>Plain-text block markers and indentation cannot create Markdown structure.</summary>
    [Theory]
    [InlineData("Key point\n---")]
    [InlineData("Key point\n===")]
    [InlineData("Key point\n-")]
    [InlineData("Key point\n--")]
    [InlineData("---")]
    [InlineData("- - -")]
    [InlineData("  ---")]
    [InlineData("\t---")]
    [InlineData("Key point\n\n    Indented text")]
    [InlineData("Key point\n\n\tIndented text")]
    [InlineData("Key point\n\n  - item")]
    [InlineData("Key point\n\n + item")]
    [InlineData("Key point\n\n  1. item")]
    [InlineData("Key point\n1)\titem")]
    [InlineData("Key point\n\n    # Heading")]
    [InlineData("Key point\n\n```swift\ncode\n```")]
    [InlineData("Key point\n\n> nested quote")]
    public void LiteralBlocks(string text)
    {
        var document = Parse(HighlightMarkdown.Render([new(text, text, 0, "1", "Yellow")], "Reading", null));
        var all = document.Descendants().ToList();
        Assert.Equal([1, 2], all.OfType<HeadingBlock>().Select(heading => heading.Level));
        Assert.Single(all.OfType<ThematicBreakBlock>()); // The export's own separator.
        var quote = Assert.Single(all.OfType<QuoteBlock>());
        Assert.DoesNotContain(all, node => node is CodeBlock or ListItemBlock or HtmlBlock);
        Assert.Equal(text, LiteralText(quote));
        var paragraphs = document.OfType<ParagraphBlock>().ToList();
        string note = string.Join("\n\n", paragraphs.Skip(1).SkipLast(1).Select(LiteralText));
        Assert.Equal("Note: " + text, note);
    }

    /// <summary>HTML entity spellings in literal text are preserved.</summary>
    [Fact]
    public void LiteralEntities()
    {
        const string text = "A & B &copy; &#35; &lt;script&gt;";
        var all = Parse(HighlightMarkdown.Render([new(text, text, 0, "1", "Yellow")], "Reading", null)).Descendants().ToList();
        Assert.Equal(text, LiteralText(all.OfType<QuoteBlock>().First()));
        Assert.Contains(all.OfType<ParagraphBlock>(), paragraph => LiteralText(paragraph) == "Note: " + text);
    }

    /// <summary>With the extensions the Mac's parser has: smart punctuation, tables and strikethrough.</summary>
    private static MarkdownDocument Parse(string markdown) => Markdig.Markdown.Parse(markdown,
        new MarkdownPipelineBuilder().UseSmartyPants().UsePipeTables().UseEmphasisExtras().Build());

    private static string LiteralText(MarkdownObject? node) => node switch
    {
        LiteralInline literal => literal.Content.ToString(),
        HtmlEntityInline entity => entity.Transcoded.ToString(),
        LineBreakInline => "\n",
        ContainerInline inlines => string.Concat(inlines.Select(LiteralText)),
        LeafBlock leaf => LiteralText(leaf.Inline),
        ContainerBlock blocks => string.Join("\n\n", blocks.Select(LiteralText)),
        _ => $"[{node?.GetType().Name}]",
    };
}
