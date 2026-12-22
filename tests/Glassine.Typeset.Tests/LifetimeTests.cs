using System.Diagnostics;
using System.Runtime.InteropServices;
using Glassine.Markdown;
using static Glassine.Typeset.Tests.TypesetterFixture;

namespace Glassine.Typeset.Tests;

[Collection("typesetter")]
public sealed partial class LifetimeTests(TypesetterFixture shared, ITestOutputHelper output)
{
    [LibraryImport("user32")] private static partial int IsWindowVisible(nint window);
    [LibraryImport("user32")] private static partial uint GetWindowThreadProcessId(nint window, out uint process);
    [LibraryImport("user32")] private static unsafe partial int EnumWindows(delegate* unmanaged<nint, nint, int> visit, nint state);

    private static readonly List<nint> Windows = [];

    [UnmanagedCallersOnly]
    private static int Visit(nint window, nint state)
    {
        Windows.Add(window);
        return 1;
    }

    [LibraryImport("user32")] private static unsafe partial int GetClassNameW(nint window, char* name, int length);
    [LibraryImport("user32")] private static unsafe partial int GetWindowRect(nint window, int* rect);

    private static unsafe string Describe(nint window, uint owner)
    {
        var name = stackalloc char[256];
        var length = GetClassNameW(window, name, 256);
        var r = stackalloc int[4];
        GetWindowRect(window, r);
        return $"{new string(name, 0, length)} of {(owner == Environment.ProcessId ? "ours" : "the browser")} at {r[0]},{r[1]} to {r[2]},{r[3]}";
    }

    private static unsafe List<string> VisibleWindows(int[] processes)
    {
        Windows.Clear();
        EnumWindows(&Visit, 0);
        var found = new List<string>();
        foreach (var window in Windows)
        {
            GetWindowThreadProcessId(window, out var owner);
            if (IsWindowVisible(window) != 0 && processes.Contains((int)owner)) found.Add(Describe(window, owner));
        }
        return found;
    }

    private static bool IsRunning(int id)
    {
        try { return !Process.GetProcessById(id).HasExited; }
        catch (ArgumentException) { return false; }
    }

    private MarkdownTypesetter NewTypesetter(string? data = null) => new(new() { UserDataFolder = data ?? NewFolder("own"), Trace = Trace });

    private void Trace(string what)
    {
        try { output.WriteLine($"  browser {what}"); }
        catch (InvalidOperationException) { } // the test is over
    }

    [Fact]
    public async Task ShowsNoWindow()
    {
        await shared.Typesetter.WarmUpAsync();
        int[] processes = [Environment.ProcessId, .. await shared.Typesetter.BrowserProcessIdsAsync()];
        Assert.True(processes.Length > 2);
        var work = shared.Typesetter.TypesetAsync(Long(20));
        do Assert.Empty(VisibleWindows(processes));
        while (await Task.WhenAny(work, Task.Delay(20)) != work);
        await work;
        Assert.Empty(VisibleWindows(processes));
        output.WriteLine($"{processes.Length} processes, {Windows.Count} top-level windows on the desktop, none of them visible and ours");
    }

    [Fact]
    public async Task CallsFromManyThreadsTakeTurns()
    {
        var results = await Task.WhenAll(Enumerable.Range(1, 12).Select(n => Task.Run(() =>
            shared.Typesetter.TypesetAsync($"# Document {n}\n\nOnly number {n} says so.", new()))));
        for (var i = 0; i < results.Length; i++)
        {
            using var pdf = new PdfReader(results[i].Pdf);
            Assert.Contains($"Only number {i + 1} says so.", pdf.AllText());
            Assert.Equal($"Document {i + 1}", Assert.Single(results[i].Outline).Text);
        }
    }

    [Fact]
    public async Task CancellingMidRenderReturnsAtOnceAndLeavesItUsable()
    {
        await shared.Typesetter.WarmUpAsync();
        var before = await shared.Typesetter.BrowserProcessIdsAsync();
        var tall = Long(60);
        foreach (var delay in new[] { 0, 20, 100, 300, 600, 1000 })
        {
            using var cancel = new CancellationTokenSource();
            var work = shared.Typesetter.TypesetAsync(tall, cancellation: cancel.Token);
            await Task.Delay(delay);
            var ended = work.IsCompleted;
            var clock = Stopwatch.StartNew();
            await cancel.CancelAsync();
            var error = await Record.ExceptionAsync(() => work);
            output.WriteLine($"cancelled after {delay} ms: {(ended ? "had finished" : $"returned in {clock.ElapsedMilliseconds} ms")}");
            if (ended) continue;
            Assert.IsAssignableFrom<OperationCanceledException>(error);
            Assert.True(clock.ElapsedMilliseconds < 1000);
            var next = Stopwatch.StartNew();
            Assert.Equal("Next", (await shared.Typesetter.TypesetAsync("# Next", new())).Outline.Single().Text);
            output.WriteLine($"  the next document took {next.ElapsedMilliseconds} ms");
        }
        Assert.Contains((await shared.Typesetter.BrowserProcessIdsAsync())[0], before); // the same browser throughout
    }

    [Fact]
    public async Task ACancelledCallInTheQueueNeverRuns()
    {
        using var cancel = new CancellationTokenSource();
        var first = shared.Typesetter.TypesetAsync(Long(20));
        var second = shared.Typesetter.TypesetAsync(Render("Second."), cancellation: cancel.Token);
        await cancel.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => second);
        Assert.False(first.IsCompleted);
        Assert.True((await first).PageCount > 1);
    }

    /// <summary>Kills the browser, or only its helpers, of which the first id is not one.</summary>
    private static void Kill(int[] ids, bool whole)
    {
        foreach (var id in whole ? [.. ids.Take(1)] : ids.Skip(1))
        {
            try { Process.GetProcessById(id).Kill(); }
            catch (ArgumentException) { }
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ABrowserKilledOnceIsReplacedAndTheDocumentComesOut(bool whole)
    {
        await using var typesetter = NewTypesetter();
        await typesetter.WarmUpAsync();
        var ids = await typesetter.BrowserProcessIdsAsync();
        var clock = Stopwatch.StartNew();
        var work = typesetter.TypesetAsync(Long(60));
        await Task.Delay(300);
        Assert.False(work.IsCompleted);
        Kill(ids, whole);
        Assert.True((await work).PageCount > 100);
        output.WriteLine($"{clock.ElapsedMilliseconds} ms with one browser lost");
        Assert.Equal(2, typesetter.BrowsersStarted);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ABrowserKilledTwiceIsAnErrorAndTheNextCallStartsAnother(bool whole)
    {
        var second = new TaskCompletionSource();
        await using var typesetter = new MarkdownTypesetter(new()
        {
            UserDataFolder = NewFolder("killed"), Trace = Trace,
            BeforeAttempt = attempt => { if (attempt == 2) second.SetResult(); return Task.CompletedTask; },
        });
        await typesetter.WarmUpAsync();
        var work = typesetter.TypesetAsync(Long(150));
        await Task.Delay(300);
        Assert.False(work.IsCompleted);
        Kill(await typesetter.BrowserProcessIdsAsync(), whole);
        await second.Task.WaitAsync(TimeSpan.FromSeconds(60));
        await Task.Delay(300);
        Assert.False(work.IsCompleted);
        Kill(await typesetter.BrowserProcessIdsAsync(), whole);
        var error = await Assert.ThrowsAsync<TypesetException>(() => work);
        output.WriteLine($"{error.Reason}: {error.Message}");
        Assert.Equal(TypesetFailure.BrowserFailed, error.Reason);
        Assert.Equal(2, typesetter.BrowsersStarted);
        Assert.Equal(12, (await typesetter.TypesetAsync(Render(Fixture.Memo()))).PageCount);
    }

    [Fact]
    public async Task ABrowserThatDiedWhileIdleIsReplaced()
    {
        await using var typesetter = NewTypesetter();
        await typesetter.WarmUpAsync();
        var id = (await typesetter.BrowserProcessIdsAsync())[0];
        Process.GetProcessById(id).Kill();
        await Task.Delay(2000);
        Assert.Equal(1, (await typesetter.TypesetAsync("Still here.", new())).PageCount);
    }

    [Fact]
    public async Task ASlowDocumentTimesOut()
    {
        await using var typesetter = new MarkdownTypesetter(new() { UserDataFolder = NewFolder("slow"), Trace = Trace, Timeout = TimeSpan.FromSeconds(15) });
        await typesetter.WarmUpAsync();
        var error = await Assert.ThrowsAsync<TypesetException>(() => typesetter.TypesetAsync(Long(1500)));
        Assert.Equal(TypesetFailure.TimedOut, error.Reason);
        Assert.Equal(2, typesetter.BrowsersStarted); // it was tried twice
        Assert.Equal(1, (await typesetter.TypesetAsync("After it.", new())).PageCount);
    }

    [Fact]
    public async Task ADocumentThatHangsOnceComesOutOnTheSecondTry()
    {
        var attempts = new List<int>();
        await using var typesetter = new MarkdownTypesetter(new()
        {
            UserDataFolder = NewFolder("hangs"), Trace = Trace, Timeout = TimeSpan.FromSeconds(10),
            BeforeAttempt = attempt => { attempts.Add(attempt); return attempt == 1 ? new TaskCompletionSource().Task : Task.CompletedTask; },
        });
        Assert.Equal(12, (await typesetter.TypesetAsync(Render(Fixture.Memo()))).PageCount);
        Assert.Equal([1, 2], attempts);
        Assert.Equal(2, typesetter.BrowsersStarted);
    }

    [Fact]
    public async Task ACancelledDocumentIsNotTriedAgain()
    {
        var attempts = 0;
        await using var typesetter = new MarkdownTypesetter(new()
        {
            UserDataFolder = NewFolder("cancelled"), Trace = Trace, Timeout = TimeSpan.FromSeconds(5),
            BeforeAttempt = _ => ++attempts == 1 ? new TaskCompletionSource().Task : Task.CompletedTask,
        });
        await typesetter.WarmUpAsync();
        using var cancel = new CancellationTokenSource();
        var work = typesetter.TypesetAsync(Render("Hangs."), cancellation: cancel.Token);
        await Task.Delay(200);
        await cancel.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => work);
        Assert.Equal(1, (await typesetter.TypesetAsync("After it.", new())).PageCount);
        Assert.Equal(2, attempts); // one for each document
    }

    // A newer version of the same document

    private static readonly TypesetOptions Memo = new() { DocumentId = "memo" };

    private static async Task Superseded(Task<TypesetResult> work) =>
        Assert.Equal(TypesetFailure.Superseded, (await Assert.ThrowsAsync<TypesetException>(() => work)).Reason);

    [Fact]
    public async Task ANewerVersionEndsOlderOnesRunningAndWaiting()
    {
        var typesetter = shared.Typesetter;
        await typesetter.WarmUpAsync();
        var before = await typesetter.BrowserProcessIdsAsync();
        var running = typesetter.TypesetAsync(Long(60), Memo);
        await Task.Delay(300);
        Assert.False(running.IsCompleted);
        var another = typesetter.TypesetAsync(Render("Another document."), new() { DocumentId = "another" });
        var nameless = typesetter.TypesetAsync(Render("No name."));
        var clock = Stopwatch.StartNew();
        var waiting = typesetter.TypesetAsync(Render("# Second"), Memo);
        await Superseded(running);
        Assert.True(clock.ElapsedMilliseconds < 1000);
        var last = typesetter.TypesetAsync("# Third", new(), Memo);
        await Superseded(waiting);
        Assert.Equal("Third", (await last).Outline.Single().Text);
        Assert.Equal(1, (await another).PageCount);
        Assert.Equal(1, (await nameless).PageCount);
        Assert.Contains((await typesetter.BrowserProcessIdsAsync())[0], before); // no browser was lost over it
        // One that has finished is no longer in the way.
        Assert.Equal("Fourth", (await typesetter.TypesetAsync("# Fourth", new(), Memo)).Outline.Single().Text);
    }

    [Fact]
    public async Task OnlyTheLastOfAFlurryComesOut()
    {
        var all = Enumerable.Range(1, 20).Select(n => shared.Typesetter.TypesetAsync($"# Version {n}", new(), Memo)).ToList();
        foreach (var older in all.SkipLast(1)) await Superseded(older);
        Assert.Equal("Version 20", (await all[^1]).Outline.Single().Text);
    }

    [Fact]
    public async Task ACallersOwnCancellationIsNotCalledSuperseding()
    {
        using var cancel = new CancellationTokenSource();
        var work = shared.Typesetter.TypesetAsync(Long(60), Memo, cancel.Token);
        await Task.Delay(100);
        await cancel.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => work);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => shared.Typesetter.TypesetAsync("Text.", new(), Memo, cancel.Token));
    }

    // Nothing to do

    [Fact]
    public async Task AnIdleBrowserClosesAndStartsAgainWhenNeeded()
    {
        await using var typesetter = new MarkdownTypesetter(new() { UserDataFolder = NewFolder("idle"), Trace = Trace, IdleTime = TimeSpan.FromSeconds(1.5) });
        await typesetter.TypesetAsync("Text.", new());
        var ids = await typesetter.BrowserProcessIdsAsync();
        Assert.Contains(ids, IsRunning);
        // Work in between puts it off.
        for (var i = 0; i < 4; i++)
        {
            await Task.Delay(800);
            await typesetter.TypesetAsync("More.", new());
        }
        Assert.True(IsRunning(ids[0]));
        Assert.Equal(1, typesetter.BrowsersStarted);

        var clock = Stopwatch.StartNew();
        while (ids.Any(IsRunning) && clock.ElapsedMilliseconds < 15000) await Task.Delay(50);
        output.WriteLine($"{ids.Length} processes gone {clock.ElapsedMilliseconds} ms after the last document");
        Assert.DoesNotContain(ids, IsRunning);
        Assert.InRange(clock.ElapsedMilliseconds, 1300, 15000);
        Assert.Empty(await typesetter.BrowserProcessIdsAsync());

        clock.Restart();
        Assert.Equal(1, (await typesetter.TypesetAsync("Back again.", new())).PageCount);
        output.WriteLine($"the next document took {clock.ElapsedMilliseconds} ms");
        Assert.Equal(2, typesetter.BrowsersStarted);
    }

    [Fact]
    public async Task ABusyBrowserIsNotIdle()
    {
        await using var typesetter = new MarkdownTypesetter(new() { UserDataFolder = NewFolder("busy"), Trace = Trace, IdleTime = TimeSpan.FromMilliseconds(100) });
        await typesetter.WarmUpAsync();
        Assert.True((await typesetter.TypesetAsync(Long(60))).PageCount > 100); // much longer than that
        // Requests that arrive just as it closes wait for it and start another.
        for (var i = 0; i < 6; i++)
        {
            await Task.Delay(85 + 10 * i);
            var clock = Stopwatch.StartNew();
            Assert.Equal(1, (await typesetter.TypesetAsync("Text.", new())).PageCount);
            output.WriteLine($"document {i}: {clock.ElapsedMilliseconds} ms");
        }
        output.WriteLine($"{typesetter.BrowsersStarted} browsers");
    }

    [Fact]
    public async Task DisposingEndsEveryProcess()
    {
        var typesetter = NewTypesetter();
        await typesetter.TypesetAsync("Text.", new());
        var ids = await typesetter.BrowserProcessIdsAsync();
        Assert.NotEmpty(ids);
        var clock = Stopwatch.StartNew();
        await typesetter.DisposeAsync();
        output.WriteLine($"disposed in {clock.ElapsedMilliseconds} ms");
        for (var i = 0; i < 20 && ids.Any(IsRunning); i++) await Task.Delay(100);
        output.WriteLine($"{ids.Length} processes gone after {clock.ElapsedMilliseconds} ms");
        Assert.DoesNotContain(ids, IsRunning);
        await typesetter.DisposeAsync(); // twice is harmless
        await Assert.ThrowsAsync<ObjectDisposedException>(() => typesetter.TypesetAsync("Text.", new()));
    }

    [Fact]
    public async Task DisposingAbandonsWorkInHand()
    {
        var typesetter = NewTypesetter();
        await typesetter.WarmUpAsync();
        var ids = await typesetter.BrowserProcessIdsAsync();
        var running = typesetter.TypesetAsync(Long(150));
        var waiting = typesetter.TypesetAsync(Render("Waiting."));
        await Task.Delay(300);
        Assert.False(running.IsCompleted);
        var clock = Stopwatch.StartNew();
        await typesetter.DisposeAsync();
        output.WriteLine($"disposed in {clock.ElapsedMilliseconds} ms");
        await Assert.ThrowsAsync<ObjectDisposedException>(() => running);
        await Assert.ThrowsAsync<ObjectDisposedException>(() => waiting);
        for (var i = 0; i < 20 && ids.Any(IsRunning); i++) await Task.Delay(100);
        Assert.DoesNotContain(ids, IsRunning);
    }

    [Fact]
    public async Task DisposingAnUnusedTypesetterStartsNothing()
    {
        var data = NewFolder("unused");
        await NewTypesetter(data).DisposeAsync();
        Assert.False(Directory.Exists(data));
    }

    [Fact]
    public async Task AMissingRuntimeSaysSo()
    {
        await using var typesetter = new MarkdownTypesetter(new() { UserDataFolder = NewFolder("missing"), BrowserFolder = @"C:\Invented\NoRuntimeHere" });
        var error = await Assert.ThrowsAsync<TypesetException>(() => typesetter.WarmUpAsync());
        output.WriteLine($"{error.Reason}: {error.InnerException?.GetType().Name}");
        Assert.Equal(TypesetFailure.RuntimeMissing, error.Reason);
        Assert.Equal(TypesetFailure.RuntimeMissing,
            (await Assert.ThrowsAsync<TypesetException>(() => typesetter.TypesetAsync("Text.", new()))).Reason);
    }

    [Fact]
    public async Task FiftyDocumentsDoNotPileUpMemory()
    {
        await using var typesetter = NewTypesetter();
        var memo = Render(Fixture.Memo());
        async Task<(double Ours, double Browser, int Processes)> Memory()
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            var ids = await typesetter.BrowserProcessIdsAsync();
            double Megabytes(int id)
            {
                try { using var p = Process.GetProcessById(id); return p.PrivateMemorySize64 / 1048576.0; }
                catch (ArgumentException) { return 0; }
            }
            return (Megabytes(Environment.ProcessId), ids.Sum(Megabytes), ids.Length);
        }
        (double Ours, double Browser, int Processes) early = default, last = default;
        for (var i = 1; i <= 50; i++)
        {
            Assert.Equal(12, (await typesetter.TypesetAsync(memo, new() { BaseDirectory = @"C:\Invented" })).PageCount);
            if (i % 10 != 0) continue;
            last = await Memory();
            if (i == 10) early = last;
            output.WriteLine($"after {i}: ours {last.Ours:0} MB, browser {last.Browser:0} MB in {last.Processes} processes");
        }
        Assert.True(last.Ours - early.Ours < 60, "This process grew.");
        Assert.True(last.Browser - early.Browser < 150, "The browser grew.");
    }

    [Fact]
    public async Task Timing()
    {
        var data = NewFolder("timing");
        foreach (var paragraphs in new[] { 500, 1000, 2000 })
        {
            var rendering = Stopwatch.StartNew();
            Render(Fixture.Tall(paragraphs));
            output.WriteLine($"Markdown to HTML, {paragraphs} paragraphs: {rendering.ElapsedMilliseconds} ms");
        }
        var memo = Render(Fixture.Memo());
        var tall = Render(Fixture.Memo(), MarkdownLayout.Continuous);
        foreach (var profile in new[] { "new profile", "existing profile" })
        {
            await using var typesetter = NewTypesetter(data);
            async Task<long> Measure(Func<Task> work)
            {
                var clock = Stopwatch.StartNew();
                await work();
                return clock.ElapsedMilliseconds;
            }
            output.WriteLine($"{profile}: warm-up {await Measure(() => typesetter.WarmUpAsync())} ms, "
                + $"first render {await Measure(() => typesetter.TypesetAsync(memo))} ms");
            var steady = new List<long>();
            var continuous = new List<long>();
            for (var i = 0; i < 10; i++)
            {
                steady.Add(await Measure(() => typesetter.TypesetAsync(memo)));
                continuous.Add(await Measure(() => typesetter.TypesetAsync(tall, new() { Layout = MarkdownLayout.Continuous })));
            }
            output.WriteLine($"  steady: pages median {steady.Order().ElementAt(5)} ms, continuous median {continuous.Order().ElementAt(5)} ms");
        }
    }
}
