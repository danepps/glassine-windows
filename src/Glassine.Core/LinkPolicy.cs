namespace Glassine.Core;

/// <summary>What to do with a clicked link.</summary>
public enum LinkAction
{
    /// <summary>
    /// Nothing to do: a link to the document already on screen (a fragment
    /// that matched no heading), or one that names nothing.
    /// </summary>
    Ignore,

    /// <summary>A web page or an email address: handed to the system as it is.</summary>
    Open,

    /// <summary>A PDF or Markdown file, opened in Glassine.</summary>
    OpenInGlassine,

    /// <summary>Any other file or folder, selected in File Explorer and never opened.</summary>
    RevealInExplorer,

    /// <summary>Any other scheme, opened only if the reader confirms.</summary>
    Confirm,
}

/// <summary>An action and what it acts on.</summary>
/// <param name="Target">
/// The address exactly as the document gave it for <see cref="LinkAction.Open"/>
/// and <see cref="LinkAction.Confirm"/>; a full path with forward slashes for
/// the two file actions; null for <see cref="LinkAction.Ignore"/>.
/// </param>
public readonly record struct LinkDecision(LinkAction Action, string? Target = null);

/// <summary>
/// What a click on a link in a document does: one rule for real link
/// annotations and for plain-text addresses alike.
/// </summary>
/// <remarks>
/// A link is part of the document, and a document can come from anyone. A
/// rendered Markdown file turns a relative link into a <c>file:</c> one, so a
/// cloned repository's README could otherwise hand a script or a program to the
/// system with one click. Only web and mail addresses open without a question;
/// a file Glassine reads opens in Glassine; any other file is shown in its
/// folder, never opened; anything else is opened only once the reader has seen
/// the whole address and said yes.
/// </remarks>
public static class LinkPolicy
{
    private static readonly HashSet<string> MarkdownExtensions = ["md", "markdown", "mdown", "mkdn", "mkd", "mdwn"];

    /// <summary>
    /// Decides for <paramref name="link"/>, the address in the document.
    /// <paramref name="document"/> is the full path of the file on screen,
    /// against whose folder a relative link is resolved. Nothing is opened,
    /// and the disk is not read.
    /// </summary>
    public static LinkDecision Decide(string link, string? document)
    {
        if (!LocalPath.TrySplitScheme(link, out string? scheme, out string rest)) return new(LinkAction.Ignore);

        if (scheme is null)
        {
            // A relative link, as a PDF's URI action can carry.
            return document is not null && LocalPath.AddressPath(link) is { } relative
                ? DecideFile(LocalPath.Resolve(relative, document), document)
                : new(LinkAction.Ignore);
        }
        switch (scheme.ToLowerInvariant())
        {
            case "http" or "https" or "mailto":
                return new(LinkAction.Open, link);
            case "file":
                return LocalPath.AddressPath(rest) is { Length: > 0 } path
                    ? DecideFile(LocalPath.Standardize(path), document)
                    : new(LinkAction.Ignore);
            // Glassine's own scheme names a file; treat it as that file.
            case GlassineUrl.Scheme:
                return GlassineUrl.FilePath(link) is { } file ? DecideFile(file, document) : new(LinkAction.Ignore);
            // Windows only: "C:\Tools\setup.exe" is a file, not an address with
            // the scheme "c", and confirming it would run it.
            case { Length: 1 }:
                return LocalPath.AddressPath($"/{scheme}:{rest}") is { } drivePath
                    ? DecideFile(LocalPath.Standardize(drivePath), document)
                    : new(LinkAction.Ignore);
            default:
                return new(LinkAction.Confirm, link);
        }
    }

    /// <summary>True for a file this reader can open, by its extension.</summary>
    public static bool CanOpen(string path)
    {
        string extension = LocalPath.Extension(path.Replace('\\', '/'));
        return extension == "pdf" || MarkdownExtensions.Contains(extension);
    }

    private static LinkDecision DecideFile(string file, string? document)
    {
        if (document is not null
            && TextElements.CanonicalKey(file) == TextElements.CanonicalKey(LocalPath.Standardize(document, keepShare: true)))
        {
            return new(LinkAction.Ignore);
        }
        return new(CanOpen(file) ? LinkAction.OpenInGlassine : LinkAction.RevealInExplorer, file);
    }
}
