namespace Glassine.Typeset;

public enum TypesetFailure
{
    /// <summary>The WebView2 runtime is not installed, or not where it was said to be.</summary>
    RuntimeMissing,

    /// <summary>The browser could not start, or one of its processes ended or hung.</summary>
    BrowserFailed,

    /// <summary>The page did not load.</summary>
    LoadFailed,

    /// <summary>The browser reported that it could not print, or produced no readable PDF.</summary>
    PrintFailed,

    TimedOut,

    /// <summary>
    /// A newer call for the same <see cref="TypesetOptions.DocumentId"/> took this one's
    /// place. Nothing is wrong, and nothing needs saying to the reader.
    /// </summary>
    Superseded,

    /// <summary>The pages can be read and printed, but PDF finishing failed.</summary>
    IncompleteOutput,
}

/// <summary>A document could not be typeset. The typesetter itself stays usable.</summary>
public sealed class TypesetException(TypesetFailure reason, string message, Exception? inner = null)
    : Exception(message, inner)
{
    public TypesetFailure Reason { get; } = reason;
}
