using Glassine.Core;

namespace Glassine.Viewer;

/// <summary>What an exported PDF is called, and where it may not go.</summary>
public static class PdfExport
{
    /// <summary>
    /// The name to suggest, without its extension: the document's own. The Mac does so for a PDF too,
    /// which in its own folder is the name of the document itself, so that one is called a copy here.
    /// </summary>
    public static string SuggestedName(string document)
    {
        string name = Path.GetFileNameWithoutExtension(document);
        return LinkPolicy.IsMarkdown(document) ? name : name + " copy";
    }

    /// <summary>Whether a path leads to the document itself, which an export must never write over.</summary>
    /// <param name="document">Null when it is not known.</param>
    public static bool IsDocument(string path, string? document) => document is not null
        && string.Equals(FileStamp.Follow(path).FullName, FileStamp.Follow(document).FullName, StringComparison.OrdinalIgnoreCase);
}
