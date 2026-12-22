namespace Glassine.Markdown;

/// <param name="Html">The complete HTML page.</param>
/// <param name="Headings">The headings in document order.</param>
/// <param name="WordCount">Words of readable text, markup excluded.</param>
public sealed record MarkdownResult(string Html, IReadOnlyList<MarkdownHeading> Headings, int WordCount)
{
    /// <summary>The built-in style of the page. Null when it has a stylesheet of its own.</summary>
    public string? StyleId { get; init; }
}

/// <param name="Level">1 to 6.</param>
/// <param name="Text">The heading as plain text.</param>
/// <param name="Ordinal">Zero-based position, matching the outline links in reader HTML.</param>
public sealed record MarkdownHeading(int Level, string Text, int Ordinal);

/// <summary>The renderer refused the input. The message is the renderer's own.</summary>
public sealed class MarkdownRenderException(string message) : Exception(message);
