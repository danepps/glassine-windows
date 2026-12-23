using Glassine.Core;
using Glassine.Pdf;

namespace Glassine.Viewer;

/// <param name="Text">Null when the page is damaged.</param>
/// <param name="Links">The later is on top.</param>
public sealed record PageContent(PdfPageText? Text, PdfPageGeometry Geometry, IReadOnlyList<PdfLink> Links)
{
    /// <summary>What there is to follow at a point of the page: a link, or failing one an address in the text.</summary>
    public PageLink? LinkAt(PdfPoint point)
    {
        if (Text is null) return null;
        if (Links.LastOrDefault(link => link.Contains(point)) is { Target: var target })
            return target.Destination is null && string.IsNullOrEmpty(target.Address) ? null : new(target, false);
        return Text.AddressAt(point) is { } address ? new(new(null, address), true) : null;
    }
}

/// <summary>
/// The text and links of the pages lately asked about. Reading a page's text waits for
/// whatever else PDFium is doing, so the interface's thread asks with
/// <see cref="Ready"/>, which never waits.
/// </summary>
/// <param name="arrived">Told, on some other thread, when a page that was not ready is.</param>
public sealed class PageTexts(PdfDocument pdf, Action<int> arrived)
{
    private readonly Lock gate = new();
    private readonly Dictionary<int, (PageContent Content, long Used)> kept = [];
    private readonly HashSet<int> reading = [];
    private long clock;

    /// <summary>The most pages kept. It must exceed the number on screen at once.</summary>
    public int Capacity { get; set; } = 64;

    /// <summary>The page's text if it is at hand; otherwise null, and it is being read.</summary>
    public PageContent? Ready(int page)
    {
        lock (gate)
        {
            if (Find(page) is { } known) return known;
            if (!reading.Add(page)) return null;
        }
        Task.Run(() =>
        {
            try
            {
                Get(page);
            }
            catch (ObjectDisposedException)
            {
                return;
            }
            lock (gate) reading.Remove(page);
            arrived(page);
        });
        return null;
    }

    /// <summary>The page's text, read now if need be.</summary>
    /// <exception cref="ObjectDisposedException"/>
    public PageContent Get(int page)
    {
        lock (gate)
            if (Find(page) is { } known) return known;

        PageContent read;
        try
        {
            var text = pdf.Pages[page].Text;
            _ = text.Map; // made here, and not when the pointer first moves
            read = new(text, pdf.Pages[page].Geometry, pdf.Pages[page].ReadLinks());
        }
        catch (PdfException)
        {
            read = new(null, default, []);
        }

        lock (gate)
        {
            kept[page] = (read, ++clock);
            while (kept.Count > Capacity) kept.Remove(kept.MinBy(entry => entry.Value.Used).Key);
        }
        return read;
    }

    private PageContent? Find(int page)
    {
        if (!kept.TryGetValue(page, out var entry)) return null;
        kept[page] = (entry.Content, ++clock);
        return entry.Content;
    }
}
