namespace Glassine.Markdown.Tests;

public class MarkdownRendererTests
{
    [Fact]
    public void ReportsTheInterfaceVersion() => Assert.Equal(1, MarkdownRenderer.InterfaceVersion);

    [Fact]
    public void RendersAReaderPage()
    {
        var result = MarkdownRenderer.Render(
            "# Harbour survey\n\n## North *channel*\n\nCalm water today.\n",
            new MarkdownOptions
            {
                StyleId = "ink",
                BodySize = 14,
                Layout = MarkdownLayout.Continuous,
                Output = MarkdownOutput.Reader,
                Title = "Tides & channels",
            });

        Assert.Contains("<title>Tides &amp; channels</title>", result.Html);
        Assert.Contains("--body-size: 14pt", result.Html);
        Assert.Contains("href=\"glassine-outline://1\"", result.Html);
        // The Mac's markup: an empty marker beside the title, not around it.
        Assert.Contains("&#160;</a>Harbour survey</h1>", result.Html);
        Assert.Contains("<p>Calm water today.</p>", result.Html);
        Assert.Equal(
            [new MarkdownHeading(1, "Harbour survey", 0), new MarkdownHeading(2, "North channel", 1)],
            result.Headings);
        Assert.Equal(7, result.WordCount);
    }

    [Theory]
    [InlineData("ink")]
    [InlineData("github")]
    public void PaginatingTheDisplayedPageKeepsTheOriginalPictures(string style)
    {
        var folder = Directory.CreateTempSubdirectory("glassine-markdown-");
        try
        {
            const string dot = "R0lGODlhAQABAIAAAAAAAP///yH5BAEAAAAALAAAAAABAAEAAAIBRAA7";
            string image = Path.Combine(folder.FullName, "dot.gif");
            File.WriteAllBytes(image, Convert.FromBase64String(dot));
            const string memo = "# Tides\n\n![Dot](dot.gif)\n\n[Back](#tides)\n";
            var look = new MarkdownOptions
            {
                StyleId = style, BodySize = 14, Title = "Tides & channels", BaseDirectory = folder.FullName,
                Output = MarkdownOutput.Reader, Layout = MarkdownLayout.Continuous,
            };
            var displayed = MarkdownRenderer.Render(memo, look);
            var expected = MarkdownRenderer.Render(memo, look with { Layout = MarkdownLayout.Pages });
            Assert.Contains("data:image/gif;base64," + dot, displayed.Html);
            Assert.NotEqual(expected.Html, displayed.Html);
            File.Delete(image);
            var printed = MarkdownRenderer.InPages(displayed, look);
            Assert.Equal(expected.Html, printed.Html);
            Assert.Equal(expected.Headings, printed.Headings);
            Assert.Equal(expected.WordCount, printed.WordCount);
            Assert.Equal(expected.StyleId, printed.StyleId);
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    [Fact]
    public void KeepsNonAsciiText()
    {
        const string text = "Café naïve, 潮汐表, 🌊👩‍🚀";
        var result = MarkdownRenderer.Render($"# {text}\n\n{text}\n", new MarkdownOptions { Title = text });

        Assert.Contains($"<title>{text}</title>", result.Html);
        Assert.Contains($"<p>{text}</p>", result.Html);
        Assert.Equal(text, Assert.Single(result.Headings).Text);
    }

    [Fact]
    public void RendersEmptyMarkdown()
    {
        var result = MarkdownRenderer.Render("", new MarkdownOptions());

        Assert.Contains("<body", result.Html);
        Assert.Empty(result.Headings);
        Assert.Equal(0, result.WordCount);
    }

    [Fact]
    public void ReadsPastAnEmbeddedNul()
    {
        var result = MarkdownRenderer.Render("before\0after\n\nlast", new MarkdownOptions());

        Assert.Contains("<p>last</p>", result.Html);
    }

    [Fact]
    public void RendersAPreviewWithCustomCss()
    {
        var result = MarkdownRenderer.Render(
            "# Heading\n\n[Open](other.md)",
            new MarkdownOptions { Css = "p { color: green }", Output = MarkdownOutput.Preview });

        Assert.Contains("p { color: green }", result.Html);
        Assert.Contains("<h1 id=\"heading\">Heading</h1>", result.Html);
        Assert.DoesNotContain("glassine-outline://", result.Html);
        Assert.DoesNotContain("href=\"other.md\"", result.Html);
    }

    [Fact]
    public void ReportsBadOptionsAsATypedException()
    {
        var both = Assert.Throws<MarkdownRenderException>(() => MarkdownRenderer.Render(
            "Text", new MarkdownOptions { StyleId = "ink", Css = "p {}" }));
        Assert.Equal("Use a built-in styleID or supply css alone.", both.Message);

        var size = Assert.Throws<MarkdownRenderException>(() => MarkdownRenderer.Render(
            "Text", new MarkdownOptions { BodySize = 0 }));
        Assert.Equal("bodySize must be positive.", size.Message);
    }

    /// <summary>Catches a double free or a leak. The padding makes a leaked page large beside heap noise.</summary>
    [Fact]
    public void SurvivesThousandsOfRenders()
    {
        const int renders = 4_000;
        const string markdown = "# Heading\n\nSome *emphasised* text, 潮汐表.\n";
        var options = new MarkdownOptions { Css = $"/* {new string('x', 100_000)} */" };
        var expected = MarkdownRenderer.Render(markdown, options);

        void Run(int count)
        {
            for (var i = 0; i < count; i++)
            {
                Assert.Equal(expected.Html, MarkdownRenderer.Render(markdown, options).Html);
            }
        }

        // The first renders grow the heaps to their working size.
        Run(500);
        var before = PrivateBytes();
        Run(renders);
        var grown = PrivateBytes() - before;

        var leakedIfNeverFreed = (long)renders * expected.Html.Length;
        Assert.True(grown < leakedIfNeverFreed / 2, $"Memory grew by {grown:N0} bytes.");
    }

    private static long PrivateBytes()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        using var process = System.Diagnostics.Process.GetCurrentProcess();
        // macOS reports no private size, so use the resident one there.
        return OperatingSystem.IsWindows() ? process.PrivateMemorySize64 : process.WorkingSet64;
    }
}
