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

    /// <summary>Never opened, and the reader is told why. Windows only: the Mac has nothing like it.</summary>
    Refuse,
}

/// <summary>Why a link is refused.</summary>
public enum LinkRefusal
{
    None,

    /// <summary>A file on a server, or a scheme for one. Only looking at it can make Windows sign in there.</summary>
    Network,

    /// <summary>A shortcut, or another kind of file that stands for something else.</summary>
    Shortcut,

    /// <summary>A device, or a stream hidden in a file.</summary>
    NotAFile,

    /// <summary>A scheme that reaches into Windows, or carries a script.</summary>
    Scheme,
}

/// <summary>An action and what it acts on.</summary>
/// <param name="Target">
/// The address exactly as the document gave it for <see cref="LinkAction.Open"/>,
/// <see cref="LinkAction.Confirm"/> and <see cref="LinkAction.Refuse"/>; a full
/// path with forward slashes for the two file actions; null for
/// <see cref="LinkAction.Ignore"/>.
/// </param>
public readonly record struct LinkDecision(LinkAction Action, string? Target = null, LinkRefusal Refusal = LinkRefusal.None)
{
    /// <summary>
    /// What to hand to Windows for <see cref="LinkAction.Open"/>, and for
    /// <see cref="LinkAction.Confirm"/> once the reader has said yes: the
    /// address as it was understood, with anything odd in it encoded. Null when
    /// it is no whole address, or reads as another scheme than the one that was judged.
    /// </summary>
    public Uri? ToLaunch()
    {
        if (Action is not (LinkAction.Open or LinkAction.Confirm) || !Uri.TryCreate(Target, UriKind.Absolute, out var read)) return null;
        if (read.IsFile || read.IsUnc || !Target.StartsWith(read.Scheme + ":", StringComparison.OrdinalIgnoreCase)) return null;
        if (read.Scheme is "http" or "https" && read.Host.Length == 0) return null;
        return new Uri(read.AbsoluteUri);
    }
}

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
///
/// So far the Mac's rules. Windows adds links that are refused outright,
/// because a yes given to them does more than it seems to: see
/// <see cref="LinkRefusal"/>.
/// </remarks>
public static class LinkPolicy
{
    private static readonly HashSet<string> MarkdownExtensions = ["md", "markdown", "mdown", "mkdn", "mkd", "mdwn"];

    /// <summary>The file picker's dotted extensions, kept in step with links and dropped files.</summary>
    public static IReadOnlyList<string> DocumentExtensions { get; } = [".pdf", .. MarkdownExtensions.Select(extension => "." + extension)];

    /// <summary>Files that stand for a program, an address or a search. A folder's window draws some with a picture fetched from wherever they say.</summary>
    private static readonly HashSet<string> ShortcutExtensions =
    [
        "lnk", "url", "pif", "scf", "website", "appref-ms", "library-ms", "search-ms", "searchconnector-ms", "settingcontent-ms",
        "theme", "themepack", "deskthemepack", "contact", "rdp", "application",
    ];

    private static readonly HashSet<string> NetworkSchemes = ["smb", "cifs", "nfs", "afp", "dav", "davs", "webdav", "webdavs", "ldap", "ldaps"];

    private static readonly HashSet<string> RefusedSchemes =
    [
        "search", "search-ms", "shell", // File Explorer's own
        "javascript", "vbscript", "jscript", "livescript", "data", "about", "blob", "filesystem", "view-source",
        "res", "mk", "its", "mhtml", "hcp", "jar", "local",
    ];

    /// <summary>Families Windows and its parts register: settings, installers, troubleshooters, Office's openers.</summary>
    private static readonly string[] RefusedPrefixes = ["ms-", "microsoft", "windows", "explorer.", "xbox"];

    /// <summary>
    /// Decides for <paramref name="link"/>, the address in the document.
    /// <paramref name="document"/> is the full path of the file on screen,
    /// against whose folder a relative link is resolved. Nothing is opened,
    /// and the disk is not read.
    /// </summary>
    public static LinkDecision Decide(string link, string? document)
    {
        if (!LocalPath.TrySplitScheme(link, out string? scheme, out string rest)) return new(LinkAction.Ignore);

        string? path;
        switch (scheme?.ToLowerInvariant())
        {
            case null:
                // A relative link, as a PDF's URI action can carry.
                if (document is null || LocalPath.NamedPath(link) is not { } relative) return new(LinkAction.Ignore);
                path = LocalPath.IsNetwork(relative) ? relative : LocalPath.Resolve(relative, document);
                break;
            case "http" or "https" or "mailto":
                return new(LinkAction.Open, link);
            case "file":
                path = LocalPath.NamedPath(rest);
                break;
            // Glassine's own scheme names a file; treat it as that file.
            case GlassineUrl.Scheme:
                path = GlassineUrl.Named(link);
                break;
            // Windows only: "C:\Tools\setup.exe" is a file, not an address with
            // the scheme "c", and confirming it would run it.
            case { Length: 1 }:
                path = LocalPath.AddressPath($"/{scheme}:{rest}");
                break;
            case var known when NetworkSchemes.Contains(known):
                return new(LinkAction.Refuse, link, LinkRefusal.Network);
            case var known when RefusedSchemes.Contains(known) || RefusedPrefixes.Any(prefix => known.StartsWith(prefix, StringComparison.Ordinal)):
                return new(LinkAction.Refuse, link, LinkRefusal.Scheme);
            default:
                return new(LinkAction.Confirm, link);
        }
        // As on the Mac, a file address with no full path (file:Memo.md, file:https://x) names no file.
        return path is not null && LocalPath.IsRooted(path) ? DecideFile(link, path, document) : new(LinkAction.Ignore);
    }

    /// <summary>True for a file this reader can open, by its extension.</summary>
    public static bool CanOpen(string path) => IsMarkdown(path) || LocalPath.Extension(path.Replace('\\', '/')) == "pdf";

    /// <summary>True for a Markdown file, by its extension.</summary>
    public static bool IsMarkdown(string path) => MarkdownExtensions.Contains(LocalPath.Extension(path.Replace('\\', '/')));

    private static LinkDecision DecideFile(string link, string path, string? document)
    {
        bool network = LocalPath.IsNetwork(path);
        // The reader opened this document from there, so Windows has signed in already.
        if (network && (document is null || !LocalPath.OnSameShare(path, document))) return new(LinkAction.Refuse, link, LinkRefusal.Network);

        string file = LocalPath.Standardize(path, keepShare: network);
        if (document is not null && TextElements.CanonicalKey(file).Equals(
            TextElements.CanonicalKey(LocalPath.Standardize(document, keepShare: true)), StringComparison.OrdinalIgnoreCase))
        {
            return new(LinkAction.Ignore);
        }
        if (!LocalPath.NamesFile(file)) return new(LinkAction.Refuse, link, LinkRefusal.NotAFile);
        // Windows drops dots and spaces from a name's end.
        if (ShortcutExtensions.Contains(LocalPath.Extension(file.TrimEnd('.', ' ')))) return new(LinkAction.Refuse, link, LinkRefusal.Shortcut);
        return new(CanOpen(file) ? LinkAction.OpenInGlassine : LinkAction.RevealInExplorer, file);
    }
}
