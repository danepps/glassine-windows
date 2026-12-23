using Glassine.Core;
using Glassine.Pdf;

namespace Glassine.Viewer;

/// <summary>A line of the sidebar.</summary>
/// <param name="Level">1 for the top level.</param>
/// <param name="Page">From 0; null when the entry leads outside the document.</param>
/// <param name="Top">Points from the top of the page as displayed; null for the top itself.</param>
public sealed record OutlineRow(int Level, string Title, int? Page, double? Top);

/// <summary>A document ready to be shown: the PDF, and what the window needs to know about it.</summary>
public sealed class ViewerDocument : IDisposable
{
    /// <param name="outline">The outline when it is known from elsewhere, as for Markdown; otherwise the file's own is read.</param>
    /// <param name="file">Where the PDF is kept; null when it is not the reader's file, as for typeset Markdown, and so cannot be changed.</param>
    public ViewerDocument(PdfDocument pdf, string name, IReadOnlyList<OutlineRow>? outline = null, PdfFile? file = null)
    {
        Pdf = pdf;
        this.name = name;
        File = file;
        Highlights = new(this);
        PageSizes = pdf.ReadPageSizes();
        _ = pdf.PageLabels; // read here, on whatever thread is opening it, not later on the interface's
        this.outline = new(() => outline ?? Flatten(pdf));
    }

    private readonly string name;
    private readonly Lazy<IReadOnlyList<OutlineRow>> outline;

    public PdfDocument Pdf { get; }

    /// <summary>The file's name, for the window's title.</summary>
    public string Name => File?.Name ?? name;

    public PdfFile? File { get; }

    public HighlightEditor Highlights { get; }

    /// <summary>In points, as displayed.</summary>
    public IReadOnlyList<(double Width, double Height)> PageSizes { get; }

    /// <summary>Read on first use, because the first page can be shown without it.</summary>
    public IReadOnlyList<OutlineRow> Outline => outline.Value;

    public string Readout(int page) => PageReadout.Text(page, Pdf.PageCount, Pdf.PageLabels[page]).String;

    /// <summary>Whether the file lets its text be copied.</summary>
    public bool CanCopy => Pdf.Permissions.HasFlag(PdfPermissions.Copy);

    /// <summary>The selected text, as it should be pasted. Reads every page of it, so not for the interface's thread.</summary>
    /// <param name="isWord">Whether a dictionary has the word, for hyphens at line ends. Null when there is none.</param>
    /// <exception cref="ObjectDisposedException"/>
    public string CopyText(TextSelection selection, Func<string, bool>? isWord = null)
    {
        return Pdf.CopyText(Spans(), isWord);

        IEnumerable<PdfTextSpan> Spans()
        {
            for (int page = selection.FirstPage; page <= selection.LastPage; page++)
                if (LengthOf(page) is { } length && selection.RangeOn(page, length) is { } range) yield return new(page, range);
        }

        int? LengthOf(int page)
        {
            try { return Pdf.Pages[page].Text.Text.Length; }
            catch (PdfException) { return null; } // damaged: it has nothing to copy
        }
    }

    /// <summary>Draws a tile, clear where it reaches past the page. Safe on any thread.</summary>
    /// <param name="pixels">Filled from the start; <see cref="TilePlan.TileBytes"/> of it.</param>
    public void Draw(TileKey tile, byte[] pixels)
    {
        const int size = TilePlan.TileSize, stride = 4 * size;
        var page = Pdf.Pages[tile.Page];
        var (pageWidth, pageHeight) = PageLayout.PageSize(PageSizes[tile.Page], tile.Look.Scale);
        int left = tile.Column * size, top = tile.Row * size;
        int width = Math.Min(size, pageWidth - left), height = Math.Min(size, pageHeight - top);
        var target = pixels.AsSpan(0, TilePlan.TileBytes);
        if (width < size || height < size) target.Clear();
        if (width <= 0 || height <= 0) return;
        page.Render(new(left, top, width, height), tile.Look.Scale, target, stride);
        if (tile.Look.Paper is { } paper) Dark(paper).Apply(target);
    }

    private static readonly DarkPixels[] dark = [.. Enum.GetValues<DarkPaper>().Select(paper => new DarkPixels(paper))];

    private static DarkPixels Dark(DarkPaper paper) => dark[(int)paper];

    /// <summary>The colour of blank paper, as 0xRRGGBB.</summary>
    public static uint PaperColor(DarkPaper? paper) => paper is { } level ? Dark(level).Apply(0xFF_FFFF) : 0xFF_FFFF;

    private static List<OutlineRow> Flatten(PdfDocument pdf)
    {
        List<OutlineRow> rows = [];
        Add(pdf.ReadOutline(), 1);
        return rows;

        void Add(IReadOnlyList<PdfOutlineItem> items, int level)
        {
            foreach (var item in items)
            {
                double? top = null;
                if (item.Target.Destination is { } place)
                {
                    var geometry = pdf.Pages[place.PageIndex].Geometry;
                    // Turned a quarter, the page's height is what its x runs along.
                    if (geometry.Rotation is 90 or 270 ? place.X is not null : place.Y is not null)
                        top = Math.Max(0, geometry.ToDisplay(new PdfPoint(place.X ?? geometry.Box.MinX, place.Y ?? geometry.Box.MaxY)).Y);
                }
                rows.Add(new(level, item.Title, item.Target.Destination?.PageIndex, top));
                Add(item.Children, level + 1);
            }
        }
    }

    public void Dispose() => Pdf.Dispose();
}
