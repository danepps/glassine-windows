using System.Collections.ObjectModel;
using System.ComponentModel;

namespace Glassine.Viewer;

/// <summary>An entry of the sidebar's contents.</summary>
public sealed class OutlineEntry : INotifyPropertyChanged
{
    private readonly OutlineTree tree;

    internal OutlineEntry(OutlineTree tree, OutlineRow row, OutlineEntry? parent, int index)
    {
        this.tree = tree;
        (Row, Parent, Index) = (row, parent, index);
        Depth = parent is null ? 0 : parent.Depth + 1;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public OutlineRow Row { get; }
    public string Title => Row.Title;
    public OutlineEntry? Parent { get; }

    /// <summary>0 at the top.</summary>
    public int Depth { get; }

    /// <summary>Its place in the whole outline, and that of the first entry after it that is not under it.</summary>
    internal int Index { get; }
    internal int End { get; set; }

    public bool HasChildren => End > Index + 1;

    public bool IsExpanded
    {
        get;
        internal set
        {
            if (field == value) return;
            field = value;
            PropertyChanged?.Invoke(this, new(nameof(IsExpanded)));
        }
    } = true;

    public void Toggle()
    {
        if (IsExpanded) tree.Collapse(this);
        else tree.Expand(this);
    }

    /// <summary>What a list with no words of its own for an entry says of it.</summary>
    public override string ToString() => Title;
}

/// <summary>
/// The outline as the sidebar shows it: a tree, laid out as the list of the
/// entries that are in sight. As on the Mac all of it is open at first,
/// whatever the file says.
/// </summary>
public sealed class OutlineTree
{
    private readonly List<OutlineEntry> all = [];

    /// <param name="rows">In order. An entry is under the nearest one before it with a lower level.</param>
    public OutlineTree(IReadOnlyList<OutlineRow> rows)
    {
        OutlineEntry? last = null;
        foreach (var row in rows)
        {
            var parent = last;
            for (; parent is not null && parent.Row.Level >= row.Level; parent = parent.Parent) parent.End = all.Count;
            all.Add(last = new(this, row, parent, all.Count));
        }
        for (; last is not null; last = last.Parent) last.End = all.Count;
        Visible = new(all);
    }

    /// <summary>The outline of another version of the document, with what was closed in this one closed.</summary>
    public OutlineTree With(IReadOnlyList<OutlineRow> rows)
    {
        if (rows.SequenceEqual(all.Select(entry => entry.Row))) return this; // and the list stays where it is
        var tree = new OutlineTree(rows);
        var closed = all.Where(entry => !entry.IsExpanded).Select(PlaceOf).ToHashSet();
        if (closed.Count > 0)
            foreach (var entry in tree.all.Where(entry => closed.Contains(PlaceOf(entry)))) tree.Collapse(entry);
        return tree;

        // The titles it is under, and its own.
        static string PlaceOf(OutlineEntry entry) => entry.Parent is { } parent ? $"{PlaceOf(parent)}\n{entry.Title}" : entry.Title;
    }

    /// <summary>The entries in sight: those with nothing closed above them.</summary>
    public ObservableCollection<OutlineEntry> Visible { get; }

    public bool IsEmpty => all.Count == 0;

    public void Collapse(OutlineEntry entry)
    {
        if (!entry.HasChildren || !entry.IsExpanded) return;
        entry.IsExpanded = false;
        int at = Visible.IndexOf(entry);
        if (at < 0) return; // itself out of sight
        int end = at + 1;
        while (end < Visible.Count && Visible[end].Index < entry.End) end++;
        while (--end > at) Visible.RemoveAt(end);
    }

    /// <summary>Entries under it that were closed stay closed.</summary>
    public void Expand(OutlineEntry entry)
    {
        if (!entry.HasChildren || entry.IsExpanded) return;
        entry.IsExpanded = true;
        int at = Visible.IndexOf(entry);
        if (at < 0) return;
        for (int index = entry.Index + 1; index < entry.End; index = all[index].IsExpanded ? index + 1 : all[index].End) Visible.Insert(++at, all[index]);
    }

    /// <summary>What the left arrow does: closes the entry, or goes to the one it is under.</summary>
    /// <returns>The entry to select.</returns>
    public OutlineEntry Left(OutlineEntry entry)
    {
        if (!entry.HasChildren || !entry.IsExpanded) return entry.Parent ?? entry;
        Collapse(entry);
        return entry;
    }

    /// <summary>What the right arrow does: opens the entry, or goes to the first under it.</summary>
    /// <inheritdoc cref="Left"/>
    public OutlineEntry Right(OutlineEntry entry)
    {
        if (!entry.HasChildren) return entry;
        if (entry.IsExpanded) return all[entry.Index + 1];
        Expand(entry);
        return entry;
    }

    /// <summary>
    /// The entry the reader is in: of those in sight, the one with the latest
    /// beginning at or before a place. An outline need not be in page order (a
    /// list of figures after the chapters leads back into them), so it is not
    /// simply the last such row; of several that begin together it is the last.
    /// </summary>
    /// <param name="top">Points from the top of the page.</param>
    /// <returns>Its index in <see cref="Visible"/>, or -1 above the first.</returns>
    public int IndexAt(int page, double top) => IndexAt(Visible.Select(entry => entry.Row), page, top);

    internal static int IndexAt(IEnumerable<OutlineRow> rows, int page, double top)
    {
        int best = -1;
        (int Page, double Top) latest = (-1, 0);
        foreach (var (index, row) in rows.Index())
        {
            if (row.Page is not { } onPage) continue;
            var start = (onPage, row.Top ?? 0);
            if (start.CompareTo((page, top)) > 0 || start.CompareTo(latest) < 0) continue;
            (best, latest) = (index, start);
        }
        return best;
    }
}
