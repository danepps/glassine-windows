namespace Glassine.Viewer;

/// <summary>
/// Counts the changes to each page, so that a tile drawn before one is known
/// from a tile drawn after. An old tile stays in sight until the new one is there.
/// </summary>
public sealed class PageRevisions(int pageCount)
{
    private readonly int[] revisions = new int[pageCount];

    /// <summary>Ask before drawing and not after: a page that changes meanwhile must be drawn again.</summary>
    public int Of(int page) => Volatile.Read(ref revisions[page]);

    /// <summary>Tell once the change is made.</summary>
    public void Changed(int page) => Interlocked.Increment(ref revisions[page]);

    /// <summary>What to draw, most wanted first: what the window lacks, what is out of date, and what is near the window.</summary>
    /// <param name="drawn">The revision a tile was drawn at.</param>
    public IReadOnlyList<TileKey> Wanted(TilePlan plan, Func<TileKey, int> drawn)
    {
        var old = plan.Tiles.Select(tile => tile.Key).Where(key => drawn(key) != Of(key.Page)).ToList();
        return old.Count == 0 ? plan.Missing : [.. plan.Missing.Take(plan.MissingInView), .. old, .. plan.Missing.Skip(plan.MissingInView)];
    }
}
