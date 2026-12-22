using Glassine.Markdown;

namespace Glassine.Typeset;

/// <summary>
/// Turns Markdown, or the HTML made from it, into a PDF with an offscreen
/// WebView2. Safe to call from any thread. Documents are done one at a time,
/// and nothing is ever shown on screen or fetched from a network.
/// </summary>
public sealed class MarkdownTypesetter(TypesetterOptions? options = null) : IAsyncDisposable
{
    private readonly TypesetterOptions options = options ?? new();
    private readonly SemaphoreSlim turn = new(1, 1);
    private readonly CancellationTokenSource disposal = new();
    private readonly Lazy<MessageLoop> loop = new(() => new MessageLoop());
    private Browser? browser; // used on the loop's thread only
    private int disposed;

    /// <summary>Starts the browser, which is the slow part of the first document.</summary>
    /// <exception cref="TypesetException"/>
    public Task WarmUpAsync(CancellationToken cancellation = default) =>
        TakeTurnAsync(async _ => { await BrowserAsync(); return true; }, cancellation);

    /// <summary>Renders Markdown and typesets it. <paramref name="page"/> decides the layout and, if set, the base directory.</summary>
    /// <exception cref="MarkdownRenderException"/>
    /// <exception cref="TypesetException"/>
    public async Task<TypesetResult> TypesetAsync(string markdown, MarkdownOptions style, TypesetOptions? page = null, CancellationToken cancellation = default)
    {
        ArgumentNullException.ThrowIfNull(markdown);
        ArgumentNullException.ThrowIfNull(style);
        page ??= new();
        page = page with { BaseDirectory = page.BaseDirectory ?? style.BaseDirectory };
        style = style with { Layout = page.Layout, BaseDirectory = page.BaseDirectory, Output = MarkdownOutput.Reader };
        var rendered = await Task.Run(() => MarkdownRenderer.Render(markdown, style), cancellation).ConfigureAwait(false);
        return await TypesetAsync(rendered, page, cancellation).ConfigureAwait(false);
    }

    /// <summary>Typesets a page already rendered as <see cref="MarkdownOutput.Reader"/> HTML for the same layout.</summary>
    /// <remarks>
    /// Cancelling returns at once. A print that has started still runs to its
    /// end before the next document's turn.
    /// </remarks>
    /// <exception cref="TypesetException"/>
    public async Task<TypesetResult> TypesetAsync(MarkdownResult rendered, TypesetOptions? page = null, CancellationToken cancellation = default)
    {
        ArgumentNullException.ThrowIfNull(rendered);
        page ??= new();
        page.Validate();
        var address = new PageAddress(page.BaseDirectory);
        var printed = await TakeTurnAsync(token => PrintAsync(rendered.Html, address, page, token), cancellation).ConfigureAwait(false);
        return await Task.Run(() => PrintedPdf.Read(printed, rendered.Headings, page, address), cancellation).ConfigureAwait(false);
    }

    private async Task<byte[]> PrintAsync(string html, PageAddress address, TypesetOptions page, CancellationToken cancellation)
    {
        var current = await BrowserAsync();
        try
        {
            return await current.PrintAsync(html, address, page, cancellation).WaitAsync(options.Timeout);
        }
        catch (OperationCanceledException) when (!current.HasFailed)
        {
            throw;
        }
        catch (Exception e)
        {
            // Whatever state it is in, do not give it to the next document.
            browser = null;
            await current.CloseAsync();
            if (e is TimeoutException) throw new TypesetException(TypesetFailure.TimedOut, "Typesetting took too long.", e);
            throw;
        }
    }

    private async Task<Browser> BrowserAsync()
    {
        if (browser is { HasFailed: true } failed)
        {
            browser = null;
            await failed.CloseAsync();
        }
        return browser ??= await Browser.StartAsync(options, TestHostWindow ?? loop.Value.HostWindow);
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
            _ = running.ContinueWith(t => { _ = t.Exception; turn.Release(); }, CancellationToken.None,
                TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            return await running.WaitAsync(either.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (disposal.IsCancellationRequested && !cancellation.IsCancellationRequested)
        {
            throw new ObjectDisposedException(nameof(MarkdownTypesetter));
        }
    }

    /// <summary>Abandons any work, closes the browser and waits for its processes to end.</summary>
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0) return;
        await disposal.CancelAsync().ConfigureAwait(false);
        if (loop.IsValueCreated)
            loop.Value.Post(_ => browser?.Abandon(new OperationCanceledException()), null);
        await turn.WaitAsync().ConfigureAwait(false); // never released: nothing may follow
        if (!loop.IsValueCreated) return;
        await loop.Value.InvokeAsync(async () =>
        {
            if (browser is { } last) await last.CloseAsync();
            browser = null;
            return true;
        }).ConfigureAwait(false);
        await loop.Value.StopAsync().ConfigureAwait(false);
    }

    internal static nint? TestHostWindow; // TEMPORARY

    /// <summary>For tests.</summary>
    internal Task<int[]> BrowserProcessIdsAsync() =>
        TakeTurnAsync(_ => Task.FromResult(browser is { HasFailed: false } live ? live.ProcessIds() : []), default);
}
