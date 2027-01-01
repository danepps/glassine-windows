using Glassine.Core;
using Glassine.Markdown;
using Glassine.Pdf;

namespace Glassine.Viewer;

/// <summary>A line of the sidebar.</summary>
/// <param name="Level">1 for the top level.</param>
/// <param name="Page">From 0; null when the entry leads outside the document.</param>
/// <param name="Top">Points from the top of the page as displayed; null for the top itself.</param>
/// <param name="Left">Points from the left of the page; null to leave the window's place across it alone.</param>
public sealed record OutlineRow(int Level, string Title, int? Page, double? Top, double? Left = null);

/// <summary>The look and PDF finishing diagnostic of this revision. Only Continuous needs the rendered HTML and its embedded pictures again.</summary>
public sealed record MarkdownSource(MarkdownLook Look, string? Problem, MarkdownResult? Continuous);

/// <summary>A document ready to be shown: the PDF, and what the window needs to know about it.</summary>
public sealed class ViewerDocument : IDisposable
{
    /// <param name="outline">The outline when it is known from elsewhere, as for Markdown; otherwise the file's own is read.</param>
    /// <param name="file">Where the PDF is kept; null when it is not the reader's file, as for typeset Markdown, and so cannot be changed.</param>
    /// <param name="path">The full path of what was opened, when that is not <paramref name="file"/>.</param>
    /// <param name="stamp">Of the file at <paramref name="path"/>, taken before it was read.</param>
    /// <param name="page">A hash of the page it was typeset from, with its pictures.</param>
    /// <param name="source">The Markdown it was typeset from.</param>
    /// <param name="pageSizes">The dimensions if the outline has already needed them.</param>
    public ViewerDocument(PdfDocument pdf, string name, IReadOnlyList<OutlineRow>? outline = null, PdfFile? file = null, string? path = null,
        FileStamp? stamp = null, string? page = null, MarkdownSource? source = null, IReadOnlyList<(double Width, double Height)>? pageSizes = null)
    {
        Pdf = pdf;
        this.name = name;
        this.path = path;
        this.stamp = stamp;
        TypesetFrom = page;
        Source = source;
        File = file;
        Highlights = new(this);
        PageSizes = pageSizes ?? pdf.ReadPageSizes();
        _ = pdf.PageLabels; // read here, on whatever thread is opening it, not later on the interface's
        this.outline = new(() => outline ?? Flatten(pdf));
    }

    private readonly string name;
    private readonly string? path;
    private FileStamp? stamp;
    private readonly Lazy<IReadOnlyList<OutlineRow>> outline;

    public PdfDocument Pdf { get; }

    /// <summary>The file's name, for the window's title.</summary>
    public string Name => File?.Name ?? name;

    public PdfFile? File { get; }

    /// <summary>Where the document is, which its relative links count from: the Markdown file's path for typeset Markdown. Null when it is not known.</summary>
    public string? Path => File?.Path ?? path;

    /// <summary>The version of the file at <see cref="Path"/> that this is.</summary>
    public FileStamp? Stamp => File is { } file ? file.Stamp : stamp;

    /// <summary>For typeset Markdown, a hash of the page it was made from: another version of the file that gives the same looks the same.</summary>
    public string? TypesetFrom { get; }

    /// <summary>Null for a PDF.</summary>
    public MarkdownSource? Source { get; }

    /// <summary>
    /// It is one long page, which is a way to read and not a thing to hand someone or feed a
    /// printer. For that it is typeset once more, in pages.
    /// </summary>
    public bool NeedsPages => Source?.Continuous is not null;

    /// <summary>The file has been written again, and says what it did.</summary>
    public void Accept(FileStamp now)
    {
        if (File is { } file) file.Accept(now);
        else stamp = now;
    }

    public HighlightEditor Highlights { get; }

    /// <summary>In points, as displayed.</summary>
    public IReadOnlyList<(double Width, double Height)> PageSizes { get; }

    /// <summary>Read on first use, because the first page can be shown without it.</summary>
    public IReadOnlyList<OutlineRow> Outline => outline.Value;

    public string Readout(int page) => PageReadout.Text(page, Pdf.PageCount, Pdf.PageLabels[page]).String;

    /// <summary>Whether the file lets itself be printed.</summary>
    public bool CanPrint => PageSizes.Count > 0 && Pdf.Permissions.HasFlag(PdfPermissions.Print);

    /// <summary>Whether the file lets its text be copied.</summary>
    public bool CanCopy => Pdf.Permissions.HasFlag(PdfPermissions.Copy);

    /// <summary>The selected text, as it should be pasted. Reads every page of it, so not for the interface's thread.</summary>
    /// <param name="isWord">Whether a dictionary has the word, for hyphens at line ends. Null when there is none.</param>
    /// <exception cref="ObjectDisposedException"/>
    public string CopyText(TextSelection selection, Func<string, bool>? isWord = null) => Pdf.CopyText(Spans(selection), isWord);

    /// <summary>The selected text as it is in the file, with the line breaks and hyphens of the page. Not for the interface's thread either.</summary>
    /// <exception cref="ObjectDisposedException"/>
    public string RawText(TextSelection selection) =>
        string.Join('\n', Spans(selection).Select(span => Pdf.Pages[span.PageIndex].Text.TextIn(span.Range)));

    /// <summary>What to search for to find a selection again.</summary>
    /// <returns>
    /// The words, on one line, and whether they were on several. A search goes
    /// page by page, so they end with the first page, or when they are too many for the find field.
    /// </returns>
    /// <exception cref="ObjectDisposedException"/>
    public (string Words, bool WereOnSeveralLines) WordsToFind(TextSelection selection)
    {
        const int most = 200;
        string words = Spans(selection).Select(span => Pdf.Pages[span.PageIndex].Text.TextIn(span.Range).Trim()).FirstOrDefault(text => text.Length > 0) ?? "";
        if (words.Length > most) words = words[..(char.IsHighSurrogate(words[most - 1]) ? most - 1 : most)].TrimEnd();
        return (words.Replace('\n', ' '), words.Contains('\n'));
    }

    private IEnumerable<PdfTextSpan> Spans(TextSelection selection)
    {
        for (int page = selection.FirstPage; page <= selection.LastPage; page++)
            if (LengthOf(page) is { } length && selection.RangeOn(page, length) is { } range) yield return new(page, range);

        int? LengthOf(int page)
        {
            try { return Pdf.Pages[page].Text.Text.Length; }
            catch (PdfException) { return null; } // damaged: it has nothing to copy
        }
    }

    /// <summary>Draws a tile, clear where it reaches past the page. Safe on any thread.</summary>
    /// <param name="pixels">Filled from the start; <see cref="TilePlan.TileBytes"/> of it.</param>
    /// <param name="letters">
    /// As many bytes for the letters on highlights, to be laid over <paramref name="pixels"/>, or empty for
    /// those to be in the tile like the rest. See <see cref="TileLetters"/>.
    /// </param>
    /// <returns>Whether <paramref name="letters"/> was filled: there are highlights here, and the paper is dark.</returns>
    public bool Draw(TileKey tile, byte[] pixels, Span<byte> letters = default)
    {
        const int size = TilePlan.TileSize, stride = 4 * size;
        var page = Pdf.Pages[tile.Page];
        var (pageWidth, pageHeight) = PageLayout.PageSize(PageSizes[tile.Page], tile.Look.Scale);
        int left = tile.Column * size, top = tile.Row * size;
        int width = Math.Min(size, pageWidth - left), height = Math.Min(size, pageHeight - top);
        var target = pixels.AsSpan(0, TilePlan.TileBytes);
        if (width < size || height < size) target.Clear();
        if (width <= 0 || height <= 0) return false;
        page.Render(new(left, top, width, height), tile.Look.Scale, target, stride);
        if (tile.Look.Paper is not { } paper) return false;
        using var marks = HighlightMap.Make(Dark(paper), Highlights.DrawnOn(tile.Page), page, tile.Look.Scale, left, top);
        if (marks is null)
        {
            Dark(paper).Apply(target);
            return false;
        }
        letters.Clear();
        Dark(paper).Apply(target, marks, letters);
        return !letters.IsEmpty;
    }

    /// <summary>The parts of a page that are tinted on dark paper: its highlights, less any that are grey.</summary>
    public IEnumerable<PdfRect> TintedOn(int page) => Highlights.DrawnOn(page)
        .Where(highlight => highlight.Color is { } color && Dark(DarkPaper.Black).Highlight(HighlightMap.AsDrawn(color, highlight.Opacity)) is not null)
        .SelectMany(highlight => highlight.Rects);

    private static readonly DarkPixels[] dark = [.. Enum.GetValues<DarkPaper>().Select(paper => new DarkPixels(paper))];

    private static DarkPixels Dark(DarkPaper paper) => dark[(int)paper];

    /// <summary>The colour of blank paper, as 0xRRGGBB.</summary>
    public static uint PaperColor(DarkPaper? paper) => paper is { } level ? Dark(level).Apply(0xFF_FFFF) : 0xFF_FFFF;

    /// <summary>Where a destination is on its page as displayed: points from its top and left, null where the destination leaves them open.</summary>
    public static (int Page, double? Top, double? Left) PlaceOf(PdfDocument pdf, PdfDestination destination)
    {
        var geometry = pdf.Pages[destination.PageIndex].Geometry;
        var shown = geometry.ToDisplay(new PdfPoint(destination.X ?? geometry.Box.MinX, destination.Y ?? geometry.Box.MaxY));
        // Turned a quarter, the page's height is what its x runs along.
        bool sideways = geometry.Rotation is 90 or 270;
        return (destination.PageIndex, (sideways ? destination.X : destination.Y) is null ? null : Math.Max(0, shown.Y),
            (sideways ? destination.Y : destination.X) is null ? null : Math.Max(0, shown.X));
    }

    private static List<OutlineRow> Flatten(PdfDocument pdf)
    {
        List<OutlineRow> rows = [];
        Add(pdf.ReadOutline(), 1);
        return rows;

        void Add(IReadOnlyList<PdfOutlineItem> items, int level)
        {
            foreach (var item in items)
            {
                rows.Add(item.Target.Destination is { } destination && PlaceOf(pdf, destination) is var place
                    ? new(level, item.Title, place.Page, place.Top, place.Left) : new(level, item.Title, null, null));
                Add(item.Children, level + 1);
            }
        }
    }

    public void Dispose() => Pdf.Dispose();
}
