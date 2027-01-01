using System.Text;
using Glassine.Core;
using Glassine.Pdf;

namespace Glassine.Viewer;

/// <summary>Exporting a document or its highlights without replacing the original.</summary>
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
        && FileIdentity.AreSame(path, document);

    /// <summary>Writes a complete UTF-8 copy of the highlights, including when recovering displaced edits.</summary>
    public static void WriteHighlights(string path, string? document, string markdown) =>
        WriteCopy(path, document, Encoding.UTF8.GetBytes(markdown));

    /// <summary>Checks the chosen path and the file actually replaced, following aliases to the original.</summary>
    public static void WriteCopy(string path, string? document, byte[] contents)
    {
        DemandOther(path);
        AtomicFile.Write(path, contents, DemandOther);

        void DemandOther(string target)
        {
            if (IsDocument(target, document)) throw new PdfException("That file is the document itself. Choose another name or folder.");
        }
    }
}
