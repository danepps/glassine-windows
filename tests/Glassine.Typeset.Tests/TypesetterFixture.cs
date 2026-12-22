using System.Text;
using Glassine.Markdown;

[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace Glassine.Typeset.Tests;

/// <summary>One typesetter for every test that does not need its own.</summary>
public sealed class TypesetterFixture : IAsyncLifetime
{
    public MarkdownTypesetter Typesetter { get; } = new(new() { UserDataFolder = NewFolder("shared") });

    public Task InitializeAsync() => Typesetter.WarmUpAsync();
    public Task DisposeAsync() => Typesetter.DisposeAsync().AsTask();

    /// <summary>A new, empty folder's path. Left behind for the system to clear.</summary>
    public static string NewFolder(string name) =>
        Path.Combine(Path.GetTempPath(), "glassine-typeset-tests", $"{name}-{Guid.NewGuid():N}");

    /// <summary>Saves a file for CI to upload, if it asked for them.</summary>
    public static void Keep(string name, TypesetResult result)
    {
        if (Environment.GetEnvironmentVariable("GLASSINE_TYPESET_OUTPUT") is not { Length: > 0 } folder) return;
        Directory.CreateDirectory(folder);
        File.WriteAllBytes(Path.Combine(folder, name + ".pdf"), result.Pdf);
        var notes = new StringBuilder();
        foreach (var o in result.Outline) notes.AppendLine($"heading L{o.Level} page {o.PageIndex + 1} y {o.Y:0.0} {o.Text}");
        foreach (var l in result.InternalLinks) notes.AppendLine($"link page {l.PageIndex + 1} to page {l.TargetPageIndex + 1} y {l.TargetY:0.0}");
        File.WriteAllText(Path.Combine(folder, name + ".txt"), notes.ToString());
    }

    internal static MarkdownResult Render(string markdown, MarkdownLayout layout = MarkdownLayout.Pages, string? style = null) =>
        MarkdownRenderer.Render(markdown, new() { Layout = layout, StyleId = style, Title = "Harbour memo" });

    /// <summary>Slow work: the memo over and over in one page. Rendering this much Markdown would take longer still.</summary>
    internal static MarkdownResult Long(int copies)
    {
        var memo = Render(Fixture.Memo());
        int start = memo.Html.IndexOf("<body>", StringComparison.Ordinal) + 6, end = memo.Html.LastIndexOf("</body>", StringComparison.Ordinal);
        var body = memo.Html[start..end];
        return memo with { Html = memo.Html[..start] + new StringBuilder().Insert(0, body, copies) + memo.Html[end..] };
    }

    /// <summary>The memo with raw hostile markup in its body, and the policy that would stop some of it taken out.</summary>
    internal static MarkdownResult Hostile(string host)
    {
        var memo = Render(Fixture.Memo());
        var html = System.Text.RegularExpressions.Regex.Replace(memo.Html, "<meta http-equiv=\"Content-Security-Policy\"[^>]*>", "")
            .Replace("<body>", "<body>" + Fixture.RawHostile).Replace("https://tracker.invalid", host);
        Assert.Contains(host + "/refresh", html);
        Assert.DoesNotContain("Content-Security-Policy", html);
        return memo with { Html = html };
    }
}

[CollectionDefinition("typesetter")]
public sealed class TypesetterCollection : ICollectionFixture<TypesetterFixture>;
