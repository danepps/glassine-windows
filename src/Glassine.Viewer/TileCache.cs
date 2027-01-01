namespace Glassine.Viewer;

/// <summary>
/// Drawn tiles, the least recently used dropped first. Not safe to use from two
/// threads: it belongs to the interface's.
/// </summary>
/// <remarks>
/// It counts tiles rather than bytes because every tile is the same size. That
/// also lets a dropped tile's bitmap be used again for the next one, which
/// matters: Windows' bitmaps are freed only when .NET gets round to it, so
/// making new ones while scrolling grows without limit.
/// </remarks>
public sealed class TileCache<TTile>(int capacity) where TTile : class
{
    private readonly Dictionary<TileKey, LinkedListNode<(TileKey Key, TTile Tile)>> index = [];
    private readonly LinkedList<(TileKey Key, TTile Tile)> byAge = new(); // the last used at the end

    /// <summary>The most tiles kept. Lowering it takes effect on the next trim or recycle.</summary>
    public int Capacity { get; set; } = capacity;

    public int Count => index.Count;

    public bool Contains(TileKey key) => index.ContainsKey(key);

    /// <summary>The tile, now the most recently used, or null.</summary>
    public TTile? Get(TileKey key)
    {
        if (!index.TryGetValue(key, out var node)) return null;
        byAge.Remove(node);
        byAge.AddLast(node);
        return node.Value.Tile;
    }

    /// <summary>Releases excess tiles after a resize or when tiles leave the screen.</summary>
    public void TrimToCapacity(Func<TileKey, bool> inUse) => ReduceTo(Capacity, inUse);

    /// <summary>Releases room for one more tile, returning the oldest released tile to draw over, if any.</summary>
    public TTile? Recycle(Func<TileKey, bool> inUse) => ReduceTo(Capacity - 1, inUse);

    private TTile? ReduceTo(int limit, Func<TileKey, bool> inUse)
    {
        TTile? oldest = null;
        for (var node = byAge.First; node is not null && index.Count > limit;)
        {
            var current = node;
            node = node.Next;
            if (inUse(current.Value.Key)) continue;
            byAge.Remove(current);
            index.Remove(current.Value.Key);
            oldest ??= current.Value.Tile;
        }
        return oldest;
    }

    public void Add(TileKey key, TTile tile)
    {
        if (index.Remove(key, out var old)) byAge.Remove(old);
        index[key] = byAge.AddLast((key, tile));
    }

    /// <summary>Drops every tile but some.</summary>
    public void Trim(Func<TileKey, bool> keep)
    {
        foreach (var key in index.Keys.Where(key => !keep(key)).ToList())
            if (index.Remove(key, out var node)) byAge.Remove(node);
    }

    /// <returns>What it held, to be drawn over if nothing else shows it.</returns>
    public IReadOnlyList<TTile> Clear()
    {
        TTile[] held = [.. byAge.Select(entry => entry.Tile)];
        index.Clear();
        byAge.Clear();
        return held;
    }
}
