using Glassine.Markdown;

namespace Glassine.Typeset;

/// <summary>
/// Turns Markdown, or the HTML made from it, into a PDF with an offscreen
/// WebView2. Safe to call from any thread. Documents are done one at a time,
/// and nothing is ever shown on screen or fetched from a network.
/// </summary>
/// <remarks>
/// The browser starts when first needed, closes when it has had nothing to do
/// for <see cref="TypesetterOptions.IdleTime"/>, and starts again on demand. A
/// document that crashes it, or that it never finishes, is tried once more in
/// a new one.
/// </remarks>
public sealed class MarkdownTypesetter : IAsyncDisposable
{
    private const int Attempts = 2;

    /// <summary>One call. Its token stops it, whether the caller cancelled or a newer call took its place.</summary>
    private sealed class Request
    {
        // Not disposed, because work in the browser can outlast the call. It holds nothing that needs it.
        public CancellationTokenSource Stop { get; } = new();
        public volatile bool IsSuperseded;
    }

    private readonly TypesetterOptions options;
    private readonly SemaphoreSlim turn = new(1, 1);
    private readonly CancellationTokenSource disposal = new();
    private readonly Lazy<MessageLoop> loop = new(() => new MessageLoop());
    private readonly Dictionary<string, Request> newest = new(StringComparer.Ordinal); // by document, and its own lock
    private readonly Timer idle;
    private long lastUsed;    // written by whoever has the turn
    private Browser? browser; // used on the loop's thread only
    private int disposed;

    public MarkdownTypesetter(TypesetterOptions? options = null)
    {
        this.options = options ?? new();
        idle = new(_ => _ = CloseIdleBrowserAsync());
    }

    /// <summary>Starts the browser, which is the slow part of the first document.</summary>
    /// <exception cref="TypesetException"/>
    public Task WarmUpAsync(CancellationToken cancellation = default) =>
        TakeTurnAsync(async _ => { await BrowserAsync(); return true; }, cancellation);

    /// <summary>Renders Markdown and typesets it. <paramref name="page"/> decides the layout and, if set, the base directory.</summary>
    /// <exception cref="MarkdownRenderException"/>
    /// <exception cref="TypesetException"/>
    public Task<TypesetResult> TypesetAsync(string markdown, MarkdownOptions style, TypesetOptions? page = null, CancellationToken cancellation = default)
    {
        ArgumentNullException.ThrowIfNull(markdown);
        ArgumentNullException.ThrowIfNull(style);
        page ??= new();
        page = page with { BaseDirectory = page.BaseDirectory ?? style.BaseDirectory };
        style = style with { Layout = page.Layout, BaseDirectory = page.BaseDirectory, Output = MarkdownOutput.Reader };
        return RequestAsync(page, async stop =>
        {
            var rendered = await Task.Run(() => MarkdownRenderer.Render(markdown, style), stop).ConfigureAwait(false);
            return await PrintAndFinishAsync(rendered, page, stop).ConfigureAwait(false);
        }, cancellation);
    }

    /// <summary>Typesets a page already rendered as <see cref="MarkdownOutput.Reader"/> HTML for the same layout.</summary>
    /// <remarks>
    /// Cancelling returns at once. A print that has started still runs to its
    /// end before the next document's turn.
    /// </remarks>
    /// <exception cref="TypesetException"/>
    public Task<TypesetResult> TypesetAsync(MarkdownResult rendered, TypesetOptions? page = null, CancellationToken cancellation = default)
    {
        ArgumentNullException.ThrowIfNull(rendered);
        page ??= new();
        return RequestAsync(page, stop => PrintAndFinishAsync(rendered, page, stop), cancellation);
    }

    private async Task<TypesetResult> PrintAndFinishAsync(MarkdownResult rendered, TypesetOptions page, CancellationToken stop)
    {
        var address = new PageAddress(page.BaseDirectory);
        var html = WindowsStyle.Apply(rendered);
        var (printed, layout) = await TakeTurnAsync(token => PrintAsync(html, address, page, token), stop).ConfigureAwait(false);
        return await Task.Run(() => PrintedPdf.Finish(printed, layout, rendered.Headings, page, address) with { HashOfHtml = rendered.HashOfHtml() }, stop).ConfigureAwait(false);
    }

    /// <summary>Runs a call so that a newer one for the same document ends it.</summary>
    private async Task<TypesetResult> RequestAsync(TypesetOptions page, Func<CancellationToken, Task<TypesetResult>> work, CancellationToken cancellation)
    {
        page.Validate();
        cancellation.ThrowIfCancellationRequested();
        var request = new Request();
        if (page.DocumentId is { } document)
        {
            Request? older;
            lock (newest)
            {
                newest.Remove(document, out older);
                newest.Add(document, request);
            }
            if (older is not null)
            {
                older.IsSuperseded = true;
                _ = older.Stop.CancelAsync();
            }
        }
        try
        {
            await using var registration = cancellation.UnsafeRegister(static state => ((Request)state!).Stop.Cancel(), request).ConfigureAwait(false);
            return await work(request.Stop.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException e) when (request.Stop.IsCancellationRequested)
        {
            cancellation.ThrowIfCancellationRequested();
            if (request.IsSuperseded) throw new TypesetException(TypesetFailure.Superseded, "A newer version of the document took this one's place.", e);
            throw;
        }
        finally
        {
            if (page.DocumentId is { } id)
            {
                lock (newest)
                {
                    if (newest.GetValueOrDefault(id) == request) newest.Remove(id);
                }
            }
        }
    }

    private async Task<Print> PrintAsync(string html, PageAddress address, TypesetOptions page, CancellationToken cancellation)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return await TryPrintAsync(html, address, page, attempt, cancellation);
            }
            catch (TypesetException e) when (e.Reason is TypesetFailure.BrowserFailed or TypesetFailure.TimedOut
                && attempt < Attempts && !cancellation.IsCancellationRequested && !disposal.IsCancellationRequested)
            {
                // Once more, in a new browser.
            }
        }
    }

    private async Task<Print> TryPrintAsync(string html, PageAddress address, TypesetOptions page, int attempt, CancellationToken cancellation)
    {
        var current = await BrowserAsync();
        disposal.Token.ThrowIfCancellationRequested(); // it was not there for DisposeAsync to abandon
        try
        {
            return await Work().WaitAsync(options.Timeout);
        }
        catch (OperationCanceledException) when (!current.HasFailed)
        {
            throw;
        }
        catch (Exception e)
        {
            // Whatever state it is in, do not give it to the next document.
            browser = null;
            await CloseAsync(current);
            if (e is TimeoutException) throw new TypesetException(TypesetFailure.TimedOut, "Typesetting took too long.", e);
            throw;
        }

        async Task<Print> Work()
        {
            if (options.BeforeAttempt is { } wait) await wait(attempt);
            return await current.PrintAsync(html, address, page, cancellation);
        }
    }

    private async Task<Browser> BrowserAsync()
    {
        if (browser is { HasFailed: true } failed)
        {
            browser = null;
            await CloseAsync(failed);
        }
        if (browser is { } ready) return ready;
        BrowsersStarted++;
        var start = Environment.TickCount64;
        browser = await Browser.StartAsync(options, loop.Value.HostWindow);
        options.Trace?.Invoke($"started in {Environment.TickCount64 - start} ms");
        return browser;
    }

    private async Task<T> TakeTurnAsync<T>(Func<CancellationToken, Task<T>> work, CancellationToken cancellation)
    {
        ObjectDisposedException.ThrowIf(disposed != 0, this);
        using var either = CancellationTokenSource.CreateLinkedTokenSource(cancellation, disposal.Token);
        try
        {
            await turn.WaitAsync(either.Token).ConfigureAwait(false);
            // The turn lasts until the work ends, which can be after a cancelled caller has left.
            var running = loop.Value.InvokeAsync(() => work(cancellation));
            _ = running.ContinueWith(t => { _ = t.Exception; EndTurn(); }, CancellationToken.None,
                TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            return await running.WaitAsync(either.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (disposal.IsCancellationRequested && !cancellation.IsCancellationRequested)
        {
            throw new ObjectDisposedException(nameof(MarkdownTypesetter));
        }
    }

    private void EndTurn()
    {
        lastUsed = Environment.TickCount64;
        idle.Change(options.IdleTime, Timeout.InfiniteTimeSpan); // from now, whatever it was set to
        turn.Release();
    }

    /// <summary>Its processes take well over 100 MB, which a session with no Markdown open should not pay for.</summary>
    private async Task CloseIdleBrowserAsync()
    {
        if (!turn.Wait(0)) return; // in use, and the end of that turn sets the timer again
        try
        {
            // The timer can have gone off just before a turn that is over by now.
            const int tolerance = 50; // the two clocks tick differently
            if (Environment.TickCount64 - lastUsed < options.IdleTime.TotalMilliseconds - tolerance) return;
            await loop.Value.InvokeAsync(CloseBrowserAsync).ConfigureAwait(false);
        }
        finally
        {
            turn.Release();
        }
    }

    private async Task<bool> CloseBrowserAsync()
    {
        if (browser is not { } last) return false;
        browser = null;
        await CloseAsync(last);
        return true;
    }

    private async Task CloseAsync(Browser old)
    {
        var start = Environment.TickCount64;
        await old.CloseAsync();
        options.Trace?.Invoke($"closed in {Environment.TickCount64 - start} ms");
    }

    /// <summary>Abandons any work, closes the browser and waits for its processes to end.</summary>
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0) return;
        await disposal.CancelAsync().ConfigureAwait(false);
        if (loop.IsValueCreated)
            loop.Value.Post(_ => browser?.Abandon(new OperationCanceledException()), null);
        await turn.WaitAsync().ConfigureAwait(false); // never released: nothing may follow
        await idle.DisposeAsync().ConfigureAwait(false);
        if (!loop.IsValueCreated) return;
        await loop.Value.InvokeAsync(CloseBrowserAsync).ConfigureAwait(false);
        await loop.Value.StopAsync().ConfigureAwait(false);
    }

    /// <summary>For tests: the file as Chromium writes it, from the page as rendered.</summary>
    internal Task<Print> PrintOnlyAsync(MarkdownResult rendered, TypesetOptions page) =>
        TakeTurnAsync(token => PrintAsync(rendered.Html, new(page.BaseDirectory), page, token), default);

    /// <summary>For tests.</summary>
    internal int BrowsersStarted { get; private set; }

    /// <summary>For tests. Does not wait for a turn, nor count as one. Empty when there is no browser.</summary>
    internal Task<int[]> BrowserProcessIdsAsync() =>
        loop.Value.InvokeAsync(() => Task.FromResult(browser is { HasFailed: false } live ? live.ProcessIds() : []));
}
