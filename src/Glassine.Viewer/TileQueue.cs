using System.Buffers;

namespace Glassine.Viewer;

/// <summary>
/// Draws tiles on a thread of its own, always the most wanted next. One thread,
/// because PDFium does one thing at a time.
/// </summary>
/// <param name="draw">
/// Fills a buffer of at least twice <see cref="TilePlan.TileBytes"/>, the second
/// half for <see cref="TileLetters"/>, called on the queue's thread. What it throws is passed on, and the tile is not asked for again.
/// </param>
/// <param name="drawn">
/// Takes the finished tile, on the queue's thread. The buffer is lent: hand it
/// back with <see cref="Return"/>. Null when drawing failed.
/// </param>
public sealed class TileQueue : IDisposable
{
    private readonly Action<TileKey, byte[]> draw;
    private readonly Action<TileKey, byte[]?, Exception?> drawn;
    private readonly Lock gate = new();
    private readonly SemaphoreSlim work = new(0);
    private readonly Thread thread;
    private readonly HashSet<TileKey> taken = []; // being drawn, or drawn and not yet returned
    private readonly HashSet<TileKey> failed = [];
    private List<TileKey> wanted = [];
    private volatile bool stopping;

    public TileQueue(Action<TileKey, byte[]> draw, Action<TileKey, byte[]?, Exception?> drawn)
    {
        this.draw = draw;
        this.drawn = drawn;
        thread = new(Run) { IsBackground = true, Name = "Glassine tiles" };
        thread.Start();
    }

    /// <summary>Replaces what is waiting. A tile already being drawn is finished either way.</summary>
    /// <param name="tiles">Most wanted first.</param>
    public void Want(IReadOnlyList<TileKey> tiles)
    {
        lock (gate) wanted = [.. tiles];
        work.Release();
    }

    /// <summary>Every visible tile has either arrived or failed. Missing tiles in view come first.</summary>
    public bool Settled(TilePlan plan)
    {
        if (plan.MissingInView == 0) return true;
        lock (gate)
        {
            for (int i = 0; i < plan.MissingInView; i++)
                if (!failed.Contains(plan.Missing[i])) return false;
            return true;
        }
    }

    /// <summary>Only failures in the visible area need a warning. Prefetch can wait.</summary>
    public int? FailedPage(TilePlan plan)
    {
        if (plan.MissingInView == 0) return null;
        lock (gate)
        {
            if (failed.Count == 0) return null;
            for (int i = 0; i < plan.MissingInView; i++)
                if (failed.Contains(plan.Missing[i])) return plan.Missing[i].Page;
            return null;
        }
    }

    /// <summary>Let the next request try previously failed tiles again.</summary>
    public void Retry()
    {
        lock (gate) failed.Clear();
    }

    /// <summary>Gives back a buffer once its pixels have been copied.</summary>
    public void Return(TileKey key, byte[] buffer)
    {
        ArrayPool<byte>.Shared.Return(buffer);
        lock (gate) taken.Remove(key);
    }

    private void Run()
    {
        while (true)
        {
            work.Wait();
            while (!stopping && Next() is { } key)
            {
                byte[] buffer = ArrayPool<byte>.Shared.Rent(2 * TilePlan.TileBytes);
                try
                {
                    draw(key, buffer);
                }
                catch (Exception e)
                {
                    lock (gate) failed.Add(key);
                    Return(key, buffer);
                    if (!stopping) drawn(key, null, e);
                    continue;
                }
                drawn(key, buffer, null);
            }
            if (stopping) return;
        }
    }

    private TileKey? Next()
    {
        lock (gate)
        {
            for (int index = 0; index < wanted.Count; index++)
            {
                var key = wanted[index];
                if (failed.Contains(key) || !taken.Add(key)) continue;
                wanted.RemoveRange(0, index + 1);
                return key;
            }
            return null;
        }
    }

    /// <summary>Stops, and waits for a tile being drawn, so that the document can then be closed.</summary>
    public void Dispose()
    {
        if (stopping) return;
        stopping = true;
        work.Release();
        thread.Join();
    }
}
