using System.Collections.Concurrent;
using Glassine.Core;

namespace Glassine.Viewer.Tests;

public class TileTests
{
    private const int Side = TilePlan.TileSize;
    private static readonly PageLayout layout = new([.. Enumerable.Repeat((612.0, 792.0), 20)], 2, 1300, 20); // pages of 1224 by 1584

    private static TilePlan Plan(double top, Func<TileKey, bool> has, TileLook? earlier = null, double margin = 0, PageLayout? at = null) =>
        TilePlan.Make(at ?? layout, new(0, top, 1300, 800), margin, null, earlier, has);

    [Fact]
    public void AsksOnlyForWhatIsInTheWindow()
    {
        var plan = Plan(0, _ => false);
        Assert.Equal([0], plan.Pages.Select(page => page.Page));
        Assert.Equal(6, plan.Missing.Count); // three across, two down
        Assert.Equal(6, plan.MissingInView);
        Assert.Equal(1, plan.BareShare);
        Assert.All(plan.Missing, key => Assert.InRange(key.Column, 0, 2));
    }

    [Fact]
    public void TheNumberOfTilesDoesNotGrowWithTheDocument()
    {
        for (double top = 0; top < layout.Height - 800; top += 97)
            Assert.InRange(Plan(top, _ => false, margin: 400).Missing.Count, 1, 15);
    }

    [Fact]
    public void DrawsTheWindowFirstThenAheadFromTheMiddleOut()
    {
        var plan = Plan(1700, _ => false, margin: 800);
        var places = plan.Missing.Select(key => (layout[key.Page].Offset(key.Column * Side, key.Row * Side) with { Width = Side, Height = Side })
            .Intersect(layout[key.Page])).ToList();
        var inView = places.Select(place => !place.Intersect(new(0, 1700, 1300, 800)).IsEmpty).ToList();
        Assert.Equal(plan.MissingInView, inView.Count(seen => seen));
        Assert.All(inView.Take(plan.MissingInView), Assert.True);
        Assert.True(plan.Missing.Count > plan.MissingInView);
    }

    [Fact]
    public void TilesCoverEachPageWithoutOverlap()
    {
        var plan = Plan(1500, _ => true);
        Assert.Empty(plan.Missing);
        Assert.Equal(0, plan.BareShare);
        Assert.Equal([0, 1], plan.Pages.Select(page => page.Page));
        foreach (var page in plan.Pages)
        {
            var seen = page.Bounds.Intersect(new(0, 1500, 1300, 800));
            double covered = plan.Tiles.Where(tile => tile.Key.Page == page.Page)
                .Select(tile => tile.Bounds.Intersect(seen)).Sum(part => part.Width * part.Height);
            Assert.Equal(seen.Width * seen.Height, covered, 6);
        }
    }

    /// <summary>After a zoom the old tiles, stretched, stand in for the new until those are drawn.</summary>
    [Fact]
    public void OldTilesStandInAfterAZoom()
    {
        var old = new TileLook(1, null);
        var plan = Plan(0, key => key.Look == old, old);
        Assert.Equal(0, plan.BareShare, 9);
        Assert.Equal(6, plan.MissingInView);
        Assert.All(plan.StandIns, tile => Assert.Equal(2 * Side, tile.Bounds.Width));
        Assert.Equal((38, 20), (plan.StandIns[0].Bounds.X, plan.StandIns[0].Bounds.Y));

        // Once the new ones are there, the old are let go.
        Assert.Empty(Plan(0, _ => true, old).StandIns);
    }

    [Fact]
    public void ATileOfAnotherPaperIsAnotherTile()
    {
        var plain = new TileLook(2, null);
        var plan = TilePlan.Make(layout, new(0, 0, 1300, 800), 0, DarkPaper.Gray, plain, key => key.Look == plain);
        Assert.Equal(6, plan.Missing.Count);
        Assert.Equal(6, plan.StandIns.Count);
        Assert.All(plan.Missing, key => Assert.Equal(DarkPaper.Gray, key.Look.Paper));
    }

    private static TileKey Key(int page) => new(page, 0, 0, new(1, null));

    [Fact]
    public void LoweringCapacityReleasesExcessUnpinnedTiles()
    {
        var cache = new TileCache<string>(12);
        for (int i = 0; i < 12; i++) cache.Add(Key(i), $"tile {i}");
        cache.Capacity = 3;
        for (int i = 12; i < 40; i++)
        {
            string? tile = cache.Recycle(key => key.Page == 0);
            cache.Add(Key(i), tile ?? $"tile {i}");
        }
        Assert.True(cache.Contains(Key(0)));
        Assert.True(cache.Contains(Key(39)));
        Assert.InRange(cache.Count, 2, cache.Capacity);
    }

    [Fact]
    public void AResizeKeepsVisibleTilesUntilTheyLeaveTheScreenEvenWithoutAMiss()
    {
        var cache = new TileCache<string>(5);
        for (int i = 0; i < 5; i++) cache.Add(Key(i), $"tile {i}");
        cache.Capacity = 2;
        cache.TrimToCapacity(key => key.Page < 3);
        Assert.Equal(3, cache.Count);
        Assert.Equal("tile 0", cache.Get(Key(0)));
        cache.TrimToCapacity(_ => false);
        Assert.Equal(2, cache.Count);
        Assert.False(cache.Contains(Key(1)));
        Assert.True(cache.Contains(Key(2)));
        Assert.True(cache.Contains(Key(0)));
    }

    [Fact]
    public void TheCacheReusesTheOldestTileNotInUse()
    {
        var cache = new TileCache<string>(3);
        for (int page = 0; page < 3; page++)
        {
            Assert.Null(cache.Recycle(_ => false));
            cache.Add(Key(page), $"tile {page}");
        }
        Assert.Equal("tile 0", cache.Get(Key(0))); // now the newest
        Assert.Equal("tile 2", cache.Recycle(key => key.Page == 1));
        Assert.False(cache.Contains(Key(2)));
        cache.Add(Key(3), "tile 3");
        Assert.Equal(3, cache.Count);
        Assert.Null(cache.Recycle(_ => true)); // all on screen: grow rather than spoil one
        Assert.Null(cache.Get(Key(9)));
    }

    [Fact]
    public void TheTilesUnderAnAreaAreThoseItTouches()
    {
        var layout = new PageLayout([new(612, 792)], 2, 1500, 24);
        var page = layout[0];
        IEnumerable<(int, int)> Under(double x, double y, double width, double height) =>
            TilePlan.Under(layout, 0, DarkPaper.Gray, new(page.X + x, page.Y + y, width, height)).Select(tile => (tile.Column, tile.Row));
        Assert.Equal([(0, 0)], Under(0, 0, 512, 512));
        Assert.Equal([(0, 0), (1, 0), (0, 1), (1, 1)], Under(511, 511, 2, 2));
        Assert.Empty(Under(-20, 0, 10, 10));
        Assert.Equal(new TileKey(0, 1, 2, new(2, DarkPaper.Gray)), Assert.Single(TilePlan.Under(layout, 0, DarkPaper.Gray, new(page.X + 600, page.Y + 1100, 9, 9))));
    }

    [Fact]
    public async Task TheQueueDrawsTheLatestWantsInOrder()
    {
        using var started = new ManualResetEventSlim();
        using var proceed = new ManualResetEventSlim();
        var drawn = new ConcurrentQueue<int>();
        var done = new TaskCompletionSource();
        TileQueue queue = null!;
        queue = new((key, _) =>
        {
            if (key.Page != 0) return;
            started.Set();
            proceed.Wait();
        }, (key, buffer, _) =>
        {
            drawn.Enqueue(key.Page);
            queue.Return(key, buffer!);
            if (key.Page == 5) done.SetResult();
        });
        queue.Want([Key(0), Key(1), Key(2)]);
        started.Wait();
        queue.Want([Key(4), Key(5)]); // scrolled on while the first was being drawn
        proceed.Set();
        await done.Task.WaitAsync(TimeSpan.FromSeconds(10));
        queue.Dispose();
        Assert.Equal([0, 4, 5], drawn);
    }

    [Fact]
    public async Task ATileThatFailsWaitsForAnExplicitRetry()
    {
        int tries = 0;
        var reports = new BlockingCollection<Exception?>();
        using var queue = new TileQueue((_, _) => { tries++; throw new InvalidOperationException("damaged"); },
            (_, buffer, error) => { Assert.Null(buffer); reports.Add(error); });
        var plan = TilePlan.Empty with { Missing = [Key(1), Key(2)], MissingInView = 1 };
        Assert.False(queue.Settled(plan));
        queue.Want([Key(1)]);
        Assert.Equal("damaged", reports.Take()?.Message);
        Assert.True(queue.Settled(plan)); // an off-screen tile does not hold up first draw
        Assert.False(queue.Settled(plan with { MissingInView = 2 }));
        queue.Want([Key(1)]);
        await Task.Delay(50);
        Assert.Equal(1, tries);
        Assert.Equal(Key(1).Page, queue.FailedPage(plan));
        Assert.Null(queue.FailedPage(plan with { MissingInView = 0 }));
        queue.Retry();
        Assert.Null(queue.FailedPage(plan));
        queue.Want([Key(1)]);
        Assert.True(reports.TryTake(out var retried, TimeSpan.FromSeconds(5)));
        Assert.Equal("damaged", retried?.Message);
        Assert.Equal(2, tries);
    }

    [Fact]
    public void DisposingWaitsForTheTileBeingDrawn()
    {
        using var started = new ManualResetEventSlim();
        bool finished = false;
        var queue = new TileQueue((_, _) => { started.Set(); Thread.Sleep(100); finished = true; }, (_, _, _) => { });
        queue.Want([Key(1)]);
        started.Wait();
        queue.Dispose();
        Assert.True(finished);
        queue.Dispose();
    }
}
