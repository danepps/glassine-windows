using System.Globalization;
using System.Text.RegularExpressions;

namespace Glassine.Core;

/// <summary>An immutable export snapshot; the formatter never touches a live PDF.</summary>
public sealed record HighlightExcerpt(string Text, string Note, int PageIndex, string PageLabel, string Color)
{
    public string PageReference
    {
        get
        {
            string number = PageReadout.Number(PageIndex);
            return PageLabel == number || PageLabel.Length == 0
                ? $"Page {number}"
                : $"Page {PageLabel} · PDF {number}";
        }
    }
}

/// <summary>Highlights and their notes, exported as Markdown.</summary>
public static partial class HighlightMarkdown
{
    /// <summary>
    /// Excerpts must already be in page order and the desired order within
    /// each page. Adjacent excerpts from the same page share a heading. Lines
    /// end in LF.
    /// </summary>
    /// <remarks>
    /// Only the file name of <paramref name="sourcePath"/> is used. The path is
    /// left out, and page references are not links, because this text is meant
    /// to be pasted and shared, and the path would show the sender's folder
    /// names.
    /// </remarks>
    public static string Render(IReadOnlyList<HighlightExcerpt> excerpts, string title, string? sourcePath)
    {
        List<string> lines = [$"# Highlights — {Escape(title)}", ""];
        if (sourcePath is not null) lines.AddRange([$"Source: {Escape(FileName(sourcePath))}", ""]);

        int notes = excerpts.Count(excerpt => excerpt.Note.Length > 0);
        lines.AddRange([$"{Counted(excerpts.Count, "highlight")}, {Counted(notes, "note")}.", ""]);

        int? previousPage = null;
        foreach (var excerpt in excerpts)
        {
            string reference = Escape(excerpt.PageReference);
            if (previousPage != excerpt.PageIndex)
            {
                lines.AddRange([$"## {reference}", ""]);
                previousPage = excerpt.PageIndex;
            }
            if (excerpt.Text.Length == 0) lines.Add("*No extractable text.*");
            else lines.AddRange(Escape(excerpt.Text).Split('\n').Select(line => $"> {line}"));
            lines.Add("");
            if (excerpt.Note.Length > 0) lines.AddRange([$"**Note:** {Escape(excerpt.Note)}", ""]);
            lines.AddRange([$"{Escape(excerpt.Color)} · {reference}", "", "---", ""]);
        }
        return string.Join('\n', lines);
    }

    private static string Counted(int count, string noun) =>
        count.ToString(CultureInfo.InvariantCulture) + " " + noun + (count == 1 ? "" : "s");

    /// <summary>
    /// The last component, whichever separator the path uses. Not
    /// <c>Path.GetFileName</c>: off Windows that does not see a backslash, and
    /// leaving a folder name in is the one mistake this must not make.
    /// </summary>
    private static string FileName(string path)
    {
        string trimmed = path.TrimEnd('/', '\\');
        return trimmed[(trimmed.LastIndexOfAny(['/', '\\']) + 1)..];
    }

    /// <summary>PDF text and notes are plain text, not executable HTML or Markdown.</summary>
    private static string Escape(string text) =>
        string.Join('\n', text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n').Select(EscapeLine));

    /// <summary>
    /// Works through grapheme clusters, as the Mac does, so a marker
    /// character with a combining mark on it is left alone.
    /// </summary>
    private static string EscapeLine(string line)
    {
        var elements = TextElements.Split(line);
        // Entity-encode indentation so literal tabs and spaces cannot start a
        // code block or nested list, even after a blank line or inside a quote.
        int indentation = elements.TakeWhile(element => element is " " or "\t").Count();
        string prefix = string.Concat(elements.Take(indentation).Select(element => element == "\t" ? "&#9;" : "&#32;"));

        var rest = elements.Skip(indentation).ToList();
        string? first = rest.FirstOrDefault();
        string escaped = string.Concat(rest.Select(element => element switch
        {
            "&" => "&amp;",
            "\\" or "`" or "*" or "_" or "[" or "]" or "<" or ">" or "#" or "|" or "~" => "\\" + element,
            // Leading hyphens and equals signs also form setext headings and
            // thematic breaks; escaping only list markers misses those blocks.
            // Escape the entire separator, including its remaining dashes, so
            // smart punctuation cannot turn them into an en or em dash.
            "-" when first == "-" => "\\-",
            _ => element,
        }));
        if (first is "+" or "=") escaped = "\\" + escaped;
        return prefix + OrderedListMarker().Replace(escaped, @"$1\$2");
    }

    // "$" is spelled out: ICU's also matches before any final line
    // terminator, .NET's only before a final LF.
    [GeneratedRegex(@"^(\d+)([.)])(?=[ \t]|[\v\f\u0085\u2028\u2029]?\z)", RegexOptions.CultureInvariant)]
    private static partial Regex OrderedListMarker();
}
