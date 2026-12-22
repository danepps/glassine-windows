namespace Glassine.Typeset;

/// <summary>
/// The made-up address a page is served from. Its folder is the document's, so
/// relative links come out as they do on the Mac; its name is random, so
/// nothing in a document can name it.
/// </summary>
internal sealed class PageAddress
{
    // Reserved never to exist (RFC 2606). Every relative link of a document
    // with no folder resolves to this host, "../" and "/" included, and so can
    // be told from a link its author wrote in full.
    private const string Nowhere = "https://glassine-typeset.invalid/";

    private readonly string name = $"{Guid.NewGuid():N}.html";

    public PageAddress(string? directory)
    {
        if (directory is null)
        {
            Document = Nowhere + name;
            return;
        }
        var path = Path.GetFullPath(directory);
        if (path.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase)) path = @"\\" + path[8..];
        else if (path.StartsWith(@"\\?\", StringComparison.Ordinal)) path = path[4..];
        Document = new Uri(Path.Combine(path, name)).AbsoluteUri;
    }

    public string Document { get; }

    /// <summary>Chromium may spell the folder differently, so only the name is compared.</summary>
    public bool IsDocument(string address)
    {
        var end = address.AsSpan().IndexOfAny('?', '#');
        return (end < 0 ? address : address.AsSpan(0, end)).EndsWith("/" + name, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>A link that means nothing outside the typesetter: to the made-up page or host.</summary>
    public bool IsPrivate(string address) =>
        IsDocument(address) || address.StartsWith(Nowhere, StringComparison.OrdinalIgnoreCase);
}
