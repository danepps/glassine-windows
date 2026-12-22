using System.Text.Json.Serialization;

namespace Glassine.Markdown;

/// <summary>How the page is laid out. Unset, readers use pages and previews are continuous.</summary>
public enum MarkdownLayout
{
    [JsonStringEnumMemberName("pages")] Pages,
    [JsonStringEnumMemberName("continuous")] Continuous,
}

/// <summary>
/// Reader HTML carries the outline links the PDF step reads back. Preview HTML
/// is passive and uses fragment links.
/// </summary>
public enum MarkdownOutput
{
    [JsonStringEnumMemberName("reader")] Reader,
    [JsonStringEnumMemberName("preview")] Preview,
}

/// <summary>Rendering options. Anything left null takes the renderer's default.</summary>
public sealed record MarkdownOptions
{
    /// <summary>A built-in style, such as <c>ink</c>. Cannot be combined with <see cref="Css"/>.</summary>
    [JsonPropertyName("styleID")]
    public string? StyleId { get; init; }

    /// <summary>A stylesheet to use instead of a built-in one. Inserted verbatim, so it must be trusted.</summary>
    public string? Css { get; init; }

    /// <summary>Body text size in points.</summary>
    public int? BodySize { get; init; }

    public MarkdownLayout? Layout { get; init; }

    /// <summary>The folder relative images are read from. Null disables local image reads.</summary>
    public string? BaseDirectory { get; init; }

    public MarkdownOutput? Output { get; init; }

    /// <summary>The HTML document title, as plain text.</summary>
    public string? Title { get; init; }
}
