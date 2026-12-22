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
    [LibraryImport("user32")] private static partial nint GetAncestor(nint window, uint flags);
    [LibraryImport("user32")] private static partial nint GetDesktopWindow();
    [LibraryImport("user32")] private static partial nint GetWindowLongPtrW(nint window, int index);
    [LibraryImport("user32")] private static unsafe partial int GetWindowRect(nint window, int* rect);

    private static unsafe string Describe(nint window, uint owner)
    {
        var name = stackalloc char[256];
        var length = GetClassNameW(window, name, 256);
        var r = stackalloc int[4];
        GetWindowRect(window, r);
        return $"{new string(name, 0, length)} of {(owner == Environment.ProcessId ? "ours" : "the browser")} at {r[0]},{r[1]} to {r[2]},{r[3]}, on the desktop {GetAncestor(window, 1) == GetDesktopWindow()}, style {GetWindowLongPtrW(window, -16):X}, extended {GetWindowLongPtrW(window, -20):X}";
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

    private static MarkdownTypesetter NewTypesetter(string? data = null) => new(new() { UserDataFolder = data ?? NewFolder("own") });

    [Fact]
    public async Task TemporaryBareMessageParent()
    {
        MarkdownTypesetter.TestHostWindow = -3;
        try
        {
            await using var typesetter = NewTypesetter();
            await typesetter.WarmUpAsync();
            int[] processes = [Environment.ProcessId, .. await typesetter.BrowserProcessIdsAsync()];
            foreach (var w in VisibleWindows(processes)) output.WriteLine("bare: " + w);
            await typesetter.TypesetAsync("Text.", new());
            foreach (var w in VisibleWindows(processes)) output.WriteLine("bare after: " + w);
        }
        finally { MarkdownTypesetter.TestHostWindow = null; }
    }

    [Fact]
    public async Task ShowsNoWindow()
    {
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

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AKilledBrowserIsAnErrorAndTheNextCallStartsAnother(bool whole)
    {
        await using var typesetter = NewTypesetter();
        await typesetter.WarmUpAsync();
        var ids = await typesetter.BrowserProcessIdsAsync();
        var work = typesetter.TypesetAsync(Long(150));
        await Task.Delay(300);
        Assert.False(work.IsCompleted);
        foreach (var id in whole ? [.. ids.Take(1)] : ids.Skip(1)) // the first is the browser, the rest its helpers
        {
            try { Process.GetProcessById(id).Kill(); }
            catch (ArgumentException) { }
        }
        var error = await Assert.ThrowsAsync<TypesetException>(() => work);
        output.WriteLine($"{error.Reason}: {error.Message}");
        Assert.Equal(TypesetFailure.BrowserFailed, error.Reason);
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
        await using var typesetter = new MarkdownTypesetter(new() { UserDataFolder = NewFolder("slow"), Timeout = TimeSpan.FromSeconds(15) });
        await typesetter.WarmUpAsync();
        var error = await Assert.ThrowsAsync<TypesetException>(() => typesetter.TypesetAsync(Long(1500)));
        Assert.Equal(TypesetFailure.TimedOut, error.Reason);
        Assert.Equal(1, (await typesetter.TypesetAsync("After it.", new())).PageCount);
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
