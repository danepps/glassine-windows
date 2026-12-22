using System.Text;
using Glassine.Markdown;
using static Glassine.Typeset.Tests.TypesetterFixture;

namespace Glassine.Typeset.Tests;

[Collection("typesetter")]
public sealed class LoadingTests(TypesetterFixture shared, ITestOutputHelper output)
{
    private readonly MarkdownTypesetter typesetter = shared.Typesetter;

    [Fact]
    public async Task LoadsAThirtyMegabytePage()
    {
        var memo = Render(Fixture.Memo());
        var large = memo with { Html = memo.Html.Replace("<body>", $"<body><!--{new string('x', 30 << 20)}-->") };
        var result = await typesetter.TypesetAsync(large, new() { BaseDirectory = @"C:\Invented\Notes" });
        Assert.Equal(12, result.PageCount);
        Assert.Equal(15, result.Outline.Select(o => (o.PageIndex, o.Y)).Distinct().Count());
    }

    [Theory]
    [InlineData(@"C:\Invented\Notes", "file:///C:/Invented/Notes/annex-b.md", "file:///C:/Invented/other.md")]
    [InlineData(@"C:\Invented\Notes\", "file:///C:/Invented/Notes/annex-b.md", "file:///C:/Invented/other.md")]
    [InlineData(@"C:\Invented\Tide & lamp #3 100% [é]", null, "file:///C:/Invented/other.md")]
    [InlineData(@"\\server.invalid\share\Notes", "file://server.invalid/share/Notes/annex-b.md", "file://server.invalid/share/other.md")]
    public async Task RelativeLinksCountFromTheDocumentsFolder(string folder, string? annex, string other)
    {
        var result = await typesetter.TypesetAsync("[a](annex-b.md) [b](../other.md)", new() { BaseDirectory = folder });
        using var pdf = new PdfReader(result.Pdf);
        var links = pdf.Links().Select(l => l.Uri!).ToList();
        output.WriteLine(string.Join("  ", links));
        Assert.Equal(2, links.Count);
        if (annex is not null) Assert.Equal(annex, links[0]);
        Assert.Equal(Path.Combine(folder, "annex-b.md"), new Uri(links[0]).LocalPath, ignoreCase: true);
        Assert.Equal(other, links[1]);
    }

    [Fact]
    public async Task LinksThatLeadNowhereAreLeftOut()
    {
        const string text = "[a](annex-b.md) [b](../b.md) [c](/c.md) [d](#nothing) [e]() [f](https://example.com/f) [g](file:///C:/Invented/g.md)";
        var unsaved = await typesetter.TypesetAsync(text, new());
        using var pdf = new PdfReader(unsaved.Pdf);
        output.WriteLine(string.Join("  ", pdf.Links().Select(l => l.Uri)));
        Assert.Contains(pdf.Links(), l => l.Uri == "https://example.com/f");
        Assert.DoesNotContain(pdf.Links(), l => l.Uri?.Contains("glassine", StringComparison.Ordinal) == true);

        var saved = await typesetter.TypesetAsync(text, new() { BaseDirectory = @"C:\Invented" });
        using var other = new PdfReader(saved.Pdf);
        output.WriteLine(string.Join("  ", other.Links().Select(l => l.Uri)));
        Assert.DoesNotContain(other.Links(), l => l.Uri?.Contains(".html", StringComparison.Ordinal) == true);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(@"C:\Invented\Notes")]
    public async Task NothingReachesTheNetwork(string? folder)
    {
        using var listener = new LocalListener();
        using (var client = new HttpClient()) await client.GetAsync(listener.Address + "/control");
        await Task.Delay(500);
        Assert.Single(listener.Take()); // the listener does count

        foreach (var layout in new[] { MarkdownLayout.Pages, MarkdownLayout.Continuous })
        {
            var result = await typesetter.TypesetAsync(Hostile(listener.Address), new() { Layout = layout, BaseDirectory = folder });
            using var pdf = new PdfReader(result.Pdf);
            Assert.Contains(Fixture.EndMarker, pdf.AllText());
            Assert.DoesNotContain("OWNED", pdf.Title()); // no script ran
        }
        await Task.Delay(3000);
        var connections = listener.Take();
        output.WriteLine($"connections: {connections.Count}");
        Assert.Empty(connections);
    }

    [Fact]
    public async Task LeavesNoTraceOfTheDocumentOnDisk()
    {
        const string name = "Zanzibarquayside";
        var data = NewFolder("trace");
        await using (var own = new MarkdownTypesetter(new() { UserDataFolder = data }))
            await own.TypesetAsync($"# {name}text\n\n[{name}](a.md)", new() { Title = name + "title", BaseDirectory = $@"C:\Invented\{name}" });

        var files = 0;
        foreach (var path in Directory.EnumerateFiles(data, "*", SearchOption.AllDirectories))
        {
            byte[] bytes;
            try { bytes = await File.ReadAllBytesAsync(path); }
            catch (IOException e) { output.WriteLine($"unread: {Path.GetFileName(path)} {e.Message}"); continue; }
            files++;
            Assert.True(bytes.AsSpan().IndexOf(Encoding.UTF8.GetBytes(name)) < 0, path);
            Assert.True(bytes.AsSpan().IndexOf(Encoding.Unicode.GetBytes(name)) < 0, path);
        }
        output.WriteLine($"{files} files searched");
        Assert.True(files > 0);
    }
}
