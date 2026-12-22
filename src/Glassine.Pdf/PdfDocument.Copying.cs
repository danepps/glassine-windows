using Glassine.Core;

namespace Glassine.Pdf;

/// <summary>A run of one page's text: a selection is one or more, in page order.</summary>
public readonly record struct PdfTextSpan(int PageIndex, TextRange Range);

public sealed partial class PdfDocument
{
    /// <summary>A selection's text as it should be pasted: see <see cref="CopyCleanup"/>.</summary>
    /// <param name="isWord">Whether a dictionary has the word, for hyphens at line ends. Null when there is none.</param>
    public string CopyText(IEnumerable<PdfTextSpan> selection, Func<string, bool>? isWord = null)
    {
        var lines = new List<CopyCleanup.Line>();
        var raw = new List<string>();
        foreach (var span in selection)
        {
            var text = pages[span.PageIndex].Text;
            lines.AddRange(text.CopyLines(span.Range));
            raw.Add(span.Range.In(text.Text));
        }
        return CopyCleanup.TextForSelection(lines, string.Join('\n', raw), isWord);
    }
}
