namespace Glassine.Core;

/// <summary>
/// The name saved as the author of a new highlight or note (<c>/T</c> in the
/// PDF). It travels with the file, so one is written only when the reader has
/// chosen it. Until the question has been answered, the field is left out.
/// </summary>
public sealed record AnnotationAuthor
{
    private AnnotationAuthor(string? stored) => Stored = stored;

    public static AnnotationAuthor NotAsked { get; } = new((string?)null);

    /// <summary>The reader has decided to add none.</summary>
    public static AnnotationAuthor NoName { get; } = new("");

    /// <summary>What a typed answer means. A blank one is a decision not to add a name.</summary>
    public static AnnotationAuthor FromAnswer(string answer) => new(TextElements.Trim(answer));

    /// <summary>From <see cref="Stored"/>.</summary>
    public static AnnotationAuthor FromStored(string? stored) => stored is null ? NotAsked : FromAnswer(stored);

    /// <summary>As settings keep it: null when not asked, empty for no name.</summary>
    public string? Stored { get; }

    /// <summary>The name to write, or null for no author field at all.</summary>
    public string? Name => Stored is { Length: > 0 } name ? name : null;
}
