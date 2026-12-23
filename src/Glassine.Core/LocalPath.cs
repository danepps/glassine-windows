using System.Globalization;
using System.Text;

namespace Glassine.Core;

/// <summary>
/// Paths and percent-encoding for the link rules, worked out on text alone so
/// that every platform gives the same answer and nothing touches the disk.
/// </summary>
/// <remarks>
/// Paths come out with forward slashes: <c>C:/Papers/Memo.md</c>, or
/// <c>/Papers/Memo.md</c> with no drive. Both separators are read, because
/// Windows takes both.
/// </remarks>
internal static class LocalPath
{
    /// <summary>
    /// The path with its separators, doubled slashes, <c>.</c> and <c>..</c>
    /// tidied and no trailing slash, as Foundation's
    /// <c>standardizedFileURL</c> does. A path with no root counts from the
    /// top of the disk.
    /// </summary>
    /// <param name="keepShare">
    /// Whether two leading slashes name a server and share. Only for a file the
    /// reader has already opened. In a link they fold to one, as on the Mac:
    /// merely looking at <c>\\server\share</c> makes Windows sign in to that
    /// server, and a document can come from anyone.
    /// </param>
    public static string Standardize(string path, bool keepShare = false)
    {
        path = path.Replace('\\', '/');
        string root = Root(path, keepShare, out string rest);
        var kept = new List<string>();
        foreach (string part in rest.Split('/'))
        {
            if (part is "" or ".") continue;
            if (part != "..") kept.Add(part);
            else if (kept.Count > 0) kept.RemoveAt(kept.Count - 1);
        }
        return root + string.Join('/', kept);
    }

    /// <summary>
    /// Resolves the path of a relative link against the folder of
    /// <paramref name="document"/>. A link that starts with a slash starts at
    /// the document's own drive or share.
    /// </summary>
    public static string Resolve(string link, string document)
    {
        link = link.Replace('\\', '/');
        if (IsDrive(link.TrimStart('/'))) return Standardize(link);
        string from = link.StartsWith('/')
            ? Root(document.Replace('\\', '/'), keepShare: true, out _)
            : document + "/../";
        return Standardize(from + link.TrimStart('/'), keepShare: true);
    }

    /// <summary>
    /// True for a path Windows takes for a server's, or for a device's
    /// (<c>\\?\</c>, <c>\\.\</c>): two separators first, of either kind.
    /// </summary>
    public static bool IsNetwork(string path) => path.Length > 1 && path[0] is '/' or '\\' && path[1] is '/' or '\\';

    /// <summary>True when both are on one share of one server, however it is spelled.</summary>
    public static bool OnSameShare(string path, string other) => IsNetwork(path) && IsNetwork(other)
        && Root(path.Replace('\\', '/'), keepShare: true, out _).Equals(Root(other.Replace('\\', '/'), keepShare: true, out _), StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// True when every name in a tidied path can be a file's or a folder's.
    /// Windows also takes <c>memo.pdf:other</c>, a second stream hidden in a
    /// file, and names such as <c>NUL</c> and <c>COM1.pdf</c>, which are
    /// devices in any folder.
    /// </summary>
    public static bool NamesFile(string path)
    {
        Root(path, keepShare: true, out string rest);
        foreach (string name in rest.Split('/'))
        {
            if (name.AsSpan().IndexOfAny(":<>|*?\"") >= 0 || name.Any(c => c < ' ')) return false;
            string stem = name.Split('.')[0].TrimEnd(' ');
            if (Devices.Contains(stem)) return false;
        }
        return true;
    }

    private static readonly HashSet<string> Devices = new(
        ((string[])["CON", "PRN", "AUX", "NUL", "CONIN$", "CONOUT$"]).Concat("0123456789\u00B9\u00B2\u00B3".SelectMany(digit => (string[])[$"COM{digit}", $"LPT{digit}"])),
        StringComparer.OrdinalIgnoreCase);

    /// <summary>True for a path that says where it starts: a leading separator, or a drive and a separator.</summary>
    public static bool IsRooted(string path) =>
        path.StartsWith('/') || path.StartsWith('\\') || (IsDrive(path) && path.Length > 2);

    /// <summary>True for the top of a disk, which is not a file.</summary>
    public static bool IsRootOnly(string path) => Standardize(path).EndsWith('/');

    /// <summary>
    /// The extension without its dot, lowercase. As in Foundation, a name that
    /// is only dots and an extension (<c>.pdf</c>) has none; <c>Path.GetExtension</c>
    /// says otherwise.
    /// </summary>
    public static string Extension(string path)
    {
        string name = path[(path.LastIndexOf('/') + 1)..];
        int dot = name.LastIndexOf('.');
        return dot > 0 && !name.AsSpan(0, dot).Trim('.').IsEmpty ? name[(dot + 1)..].ToLowerInvariant() : "";
    }

    /// <summary><c>C:</c>, alone or followed by a separator.</summary>
    private static bool IsDrive(string path) =>
        path.Length >= 2 && char.IsAsciiLetter(path[0]) && path[1] == ':'
        && (path.Length == 2 || path[2] is '/' or '\\');

    private static string Root(string path, bool keepShare, out string rest)
    {
        if (keepShare && path.StartsWith("//", StringComparison.Ordinal))
        {
            string[] parts = path.TrimStart('/').Split('/', 3);
            if (parts.Length >= 2)
            {
                rest = parts.Length == 3 ? parts[2] : "";
                return $"//{parts[0]}/{parts[1]}/";
            }
        }
        rest = path.TrimStart('/');
        if (!IsDrive(rest)) return "/";
        string root = $"{char.ToUpperInvariant(rest[0])}:/";
        rest = rest[2..];
        return root;
    }

    // Addresses

    /// <summary>
    /// Splits an address at its scheme, as <c>URL(string:)</c> reads one. The
    /// scheme is null for a relative address. False when it is no address:
    /// empty, or with a colon in its first part and no valid scheme before it.
    /// </summary>
    public static bool TrySplitScheme(string address, out string? scheme, out string rest)
    {
        scheme = null;
        rest = address;
        if (address.Length == 0) return false;
        int stop = address.AsSpan().IndexOfAny(":/?#");
        if (stop < 0 || address[stop] != ':') return true;
        var name = address.AsSpan(0, stop);
        if (name.IsEmpty || !char.IsAsciiLetter(name[0])) return false;
        foreach (char c in name)
        {
            if (!char.IsAsciiLetterOrDigit(c) && c is not ('+' or '-' or '.')) return false;
        }
        scheme = address[..stop];
        rest = address[(stop + 1)..];
        return true;
    }

    /// <summary>
    /// The decoded path of what follows an address's scheme, without the
    /// server, query and fragment; null when it cannot be read. An encoded
    /// slash or NUL stays encoded, as in Foundation: neither can be part of a
    /// name.
    /// </summary>
    public static string? AddressPath(string rest)
    {
        int end = rest.AsSpan().IndexOfAny('?', '#');
        if (end >= 0) rest = rest[..end];
        if (rest.StartsWith("//", StringComparison.Ordinal))
        {
            // "file://C:/Memo.md" is a common slip: the drive is not a server.
            string host = rest[2..].Split('/')[0];
            rest = IsDrive(host) ? rest[1..] : rest[(2 + host.Length)..];
        }
        return Decode(rest, keepSeparators: true);
    }

    /// <summary>
    /// <see cref="AddressPath"/> with the server kept, if one is named, as
    /// <c>//server/share/Memo.md</c>. This computer's own name for itself is not a server.
    /// </summary>
    public static string? NamedPath(string rest)
    {
        if (AddressPath(rest) is not { } path || !rest.StartsWith("//", StringComparison.Ordinal)) return AddressPath(rest);
        int end = rest.AsSpan(2).IndexOfAny("/?#");
        string host = end < 0 ? rest[2..] : rest.Substring(2, end);
        // A server's name can come after a sign-in name, or have slashes of the other kind in it: neither is nobody.
        return host.Length == 0 || IsDrive(host) || host.Equals("localhost", StringComparison.OrdinalIgnoreCase) ? path : $"//{Decode(host) ?? host}{path}";
    }

    /// <summary>
    /// Percent-decoding. Text with a stray <c>%</c> was never encoded and is
    /// returned as it is; null when the bytes are not UTF-8, which
    /// <c>Uri.UnescapeDataString</c> would pass over in silence.
    /// </summary>
    public static string? Decode(string text, bool keepSeparators = false)
    {
        if (!text.Contains('%')) return text;
        for (int i = text.IndexOf('%'); i >= 0; i = text.IndexOf('%', i + 1))
        {
            if (i + 2 >= text.Length || !char.IsAsciiHexDigit(text[i + 1]) || !char.IsAsciiHexDigit(text[i + 2])) return text;
        }

        var bytes = new List<byte>(text.Length);
        for (int i = 0; i < text.Length;)
        {
            int percent = text.IndexOf('%', i);
            int literalEnd = percent < 0 ? text.Length : percent;
            bytes.AddRange(Encoding.UTF8.GetBytes(text[i..literalEnd]));
            if (percent < 0) break;
            byte value = byte.Parse(text.AsSpan(percent + 1, 2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture);
            if (keepSeparators && value is (0 or (byte)'/')) bytes.AddRange(Encoding.ASCII.GetBytes(text.Substring(percent, 3)));
            else bytes.Add(value);
            i = percent + 3;
        }
        try
        {
            return StrictUtf8.GetString([.. bytes]);
        }
        catch (DecoderFallbackException)
        {
            return null;
        }
    }

    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
}
