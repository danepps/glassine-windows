using System.Text.Json.Serialization;

namespace Glassine.Markdown;

/// <summary>What the renderer returns: either <c>error</c> alone or everything else.</summary>
internal sealed record WireResponse(string? Error, string? Html, MarkdownHeading[]? Headings, WireStats? Stats);

internal sealed record WireStats(int Words);

// Generated serialisers, so the library works in an ahead-of-time compiled app.
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    UseStringEnumConverter = true)]
[JsonSerializable(typeof(MarkdownOptions))]
[JsonSerializable(typeof(WireResponse))]
internal sealed partial class WireContext : JsonSerializerContext;
