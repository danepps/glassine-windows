namespace Glassine.Core;

/// <summary>
/// The <c>glassine:</c> URL scheme, which opens a local file in Glassine.
/// </summary>
/// <remarks>
/// Accepted forms (all name the same file):
/// <code>
/// glassine:///Papers/Memo.md
/// glassine://open?path=/Papers/Memo.md
/// glassine://open?file=/Papers/Memo.md
/// glassine://open?url=file:///Papers/Memo.md
/// glassine://Papers/Memo.md      (forgiving: host taken as the first folder)
/// glassine:~/Memo.md             (a leading ~ is the user's folder)
/// </code>
/// Each also takes a Windows path with its drive, <c>glassine:///C:/Papers/Memo.md</c>
/// or <c>path=C:\Papers\Memo.md</c>. Spaces may be percent-encoded or, where a
/// terminal passes them through, left literal. Only file locations come out;
/// anything else yields null.
/// </remarks>
public static class GlassineUrl
{
    public const string Scheme = "glassine";

    /// <summary>
    /// The full path <paramref name="raw"/> names, or null if it is not a
    /// usable <c>glassine:</c> link. The path has forward slashes, and nothing
    /// has checked that the file exists.
    /// </summary>
    public static string? FilePath(string raw) => Named(raw) is { } path ? LocalPath.Standardize(path) : null;

    /// <summary>
    /// What Windows can ask Glassine to open by protocol. There is no document
    /// to supply a drive or a trusted share, and no other action is allowed.
    /// </summary>
    public static string? DocumentToOpen(string raw)
    {
        if (!raw.StartsWith(Scheme + ":", StringComparison.OrdinalIgnoreCase)) return null;
        var decision = LinkPolicy.Decide(raw, document: null);
        return decision.Action == LinkAction.OpenInGlassine && decision.Target is [var drive, ':', '/', ..] && char.IsAsciiLetter(drive)
            ? decision.Target : null;
    }

    /// <summary>The path as the link gives it, which can be a server's.</summary>
    internal static string? Named(string raw)
    {
        string trimmed = TextElements.Trim(raw);
        int colon = trimmed.IndexOf(':');
        if (colon < 0 || !trimmed.AsSpan(0, colon).Equals(Scheme, StringComparison.OrdinalIgnoreCase)) return null;
        string rest = trimmed[(colon + 1)..];

        // Query forms: glassine://open?path=… (also file= / url=).
        var items = QueryItems(rest);
        if (items.Count > 0)
        {
            foreach (string name in (ReadOnlySpan<string>)["path", "file", "url"])
            {
                var item = items.Find(item => string.Equals(item.Name, name, StringComparison.OrdinalIgnoreCase));
                if (!string.IsNullOrEmpty(item.Value)) return Location(item.Value);
            }
            return null;
        }

        // Path forms. Strip the authority marker; a lone "open" host is a verb.
        if (rest.StartsWith("//", StringComparison.Ordinal))
        {
            rest = rest[2..];
            int hostEnd = rest.AsSpan().IndexOfAny('/', '?', '#');
            string host = hostEnd < 0 ? rest : rest[..hostEnd];
            if (host.Equals("open", StringComparison.OrdinalIgnoreCase))
            {
                rest = rest[host.Length..];
                // The verb alone (glassine://open, glassine://open?) names no
                // file; it is not a file called "open" at the top of the disk.
                if (!rest.StartsWith('/')) return null;
            }
        }
        int hash = rest.IndexOf('#');
        if (hash >= 0) rest = rest[..hash];
        string decoded = LocalPath.Decode(rest) ?? rest;
        // A bare "/" is the top of the disk, not a file.
        if (decoded.Length == 0 || (decoded[0] != '~' && LocalPath.IsRootOnly(decoded))) return null;
        if (LocalPath.IsRooted(decoded) || decoded[0] == '~') return Location(decoded);
        // glassine://Papers/Memo.md: the "host" was really the first folder.
        return Location("/" + decoded);
    }

    private static string? Location(string value)
    {
        string path;
        if (value.StartsWith("file:", StringComparison.OrdinalIgnoreCase))
        {
            if (LocalPath.NamedPath(value["file:".Length..]) is not { Length: > 0 } named) return null;
            path = named;
        }
        else
        {
            path = ExpandingTilde(value);
            if (!LocalPath.IsRooted(path)) return null;
        }
        // .NET's file methods throw on a NUL rather than failing to find the file.
        return path.Contains('\0') ? null : path;
    }

    /// <summary>
    /// <c>~</c> and <c>~/…</c> only. The Mac also reads <c>~name</c> as another
    /// user's folder; here that stays as it is, and so names nothing.
    /// </summary>
    private static string ExpandingTilde(string path) =>
        path == "~" || path.StartsWith("~/", StringComparison.Ordinal) || path.StartsWith(@"~\", StringComparison.Ordinal)
            ? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) + path[1..]
            : path;

    /// <summary>The query's items, decoded; a value is null when missing or unreadable. A plus is a plus, not a space.</summary>
    private static List<(string Name, string? Value)> QueryItems(string rest)
    {
        int hash = rest.IndexOf('#');
        if (hash >= 0) rest = rest[..hash];
        int question = rest.IndexOf('?');
        if (question < 0 || question == rest.Length - 1) return [];
        return [.. rest[(question + 1)..].Split('&').Select(item =>
        {
            int equals = item.IndexOf('=');
            return equals < 0
                ? (LocalPath.Decode(item) ?? "", null)
                : (LocalPath.Decode(item[..equals]) ?? "", LocalPath.Decode(item[(equals + 1)..]));
        })];
    }
}
