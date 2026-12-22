using System.Drawing;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using Glassine.Markdown;
using Microsoft.Web.WebView2.Core;

namespace Glassine.Typeset;

/// <summary>
/// One hidden WebView2 that loads a page from memory and prints it. Used on
/// the message loop's thread only. After any exception it is thrown away.
/// </summary>
internal sealed class Browser
{
    private const nint MessageOnlyParent = -3; // HWND_MESSAGE: a window that can never be shown
    private static readonly TimeSpan ExitLimit = TimeSpan.FromSeconds(10);

    /// <summary>
    /// Refusing requests one by one is not enough: Chromium opens connections
    /// ahead of a navigation that is then refused. With no name or numeric
    /// address resolving, there is nothing it can connect to.
    /// </summary>
    private const string Arguments = "--host-resolver-rules=\"MAP * ~NOTFOUND\"";

    // The renderer's page has no hook for Windows-only CSS in the C interface,
    // so this is added to the HTML. Chromium draws a collapsed table's outer
    // border half outside its box, where the edge of the page area clips it.
    private const string TableFix = "<style>table { max-width: calc(100% - 2px); }</style>";

    private readonly CoreWebView2Environment environment;
    private readonly CoreWebView2Controller controller;
    private readonly CoreWebView2 view;
    private readonly TaskCompletionSource exited = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource failure = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private TaskCompletionSource? loaded;
    private Page? page;
    private ulong? ownNavigation;

    private sealed record Page(byte[] Html, PageAddress Address);

    public bool HasFailed => failure.Task.IsCompleted;

    private Browser(CoreWebView2Environment environment, CoreWebView2Controller controller)
    {
        this.environment = environment;
        this.controller = controller;
        view = controller.CoreWebView2;
        _ = failure.Task.ContinueWith(t => t.Exception, TaskContinuationOptions.OnlyOnFaulted); // may fail with no one waiting
    }

    public static async Task<Browser> StartAsync(TypesetterOptions options)
    {
        try
        {
            var environment = await CoreWebView2Environment.CreateAsync(options.BrowserFolder, options.UserDataFolder,
                new CoreWebView2EnvironmentOptions(Arguments)
                {
                    // Keeps crash dumps, which can hold a document's text, from being sent to Microsoft.
                    IsCustomCrashReportingEnabled = true,
                }).WaitAsync(options.Timeout);
            var controllerOptions = environment.CreateCoreWebView2ControllerOptions();
            controllerOptions.IsInPrivateModeEnabled = true; // no history, cache or other trace on disk
            var controller = await environment.CreateCoreWebView2ControllerAsync(MessageOnlyParent, controllerOptions)
                .WaitAsync(options.Timeout);
            var browser = new Browser(environment, controller);
            try
            {
                await browser.PrepareAsync().WaitAsync(options.Timeout);
                return browser;
            }
            catch
            {
                await browser.CloseAsync();
                throw;
            }
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
        {
            throw new TypesetException(TypesetFailure.RuntimeMissing, "The WebView2 runtime was not found.", e);
        }
        catch (TimeoutException e)
        {
            throw new TypesetException(TypesetFailure.TimedOut, "The browser took too long to start.", e);
        }
        catch (Exception e) when (e is not TypesetException)
        {
            throw new TypesetException(TypesetFailure.BrowserFailed, "The browser could not start.", e);
        }
    }

    private async Task PrepareAsync()
    {
        environment.BrowserProcessExited += (_, _) => exited.TrySetResult();
        controller.ShouldDetectMonitorScaleChanges = false;
        controller.RasterizationScale = 1; // so that Bounds is in CSS pixels on any display

        var settings = view.Settings;
        settings.IsScriptEnabled = false; // ExecuteScriptAsync still works
        settings.AreHostObjectsAllowed = false;
        settings.IsWebMessageEnabled = false;
        settings.AreDefaultScriptDialogsEnabled = false;
        settings.AreDefaultContextMenusEnabled = false;
        settings.AreDevToolsEnabled = false;
        settings.AreBrowserAcceleratorKeysEnabled = false;
        settings.IsZoomControlEnabled = false;
        settings.IsPinchZoomEnabled = false;
        settings.IsStatusBarEnabled = false;
        settings.IsBuiltInErrorPageEnabled = false;
        settings.IsGeneralAutofillEnabled = false;
        settings.IsPasswordAutosaveEnabled = false;
        settings.IsReputationCheckingRequired = false; // SmartScreen would send addresses to Microsoft

        view.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All, CoreWebView2WebResourceRequestSourceKinds.All);
        view.WebResourceRequested += OnRequest;
        view.NavigationStarting += (_, e) =>
        {
            // The address holds a fresh random name, so no page can ask for it.
            if (page?.Address.IsDocument(e.Uri) == true && ownNavigation is null) ownNavigation = e.NavigationId;
            else e.Cancel = true;
        };
        view.FrameNavigationStarting += (_, e) => e.Cancel = true;
        view.NavigationCompleted += (_, e) =>
        {
            if (e.NavigationId != ownNavigation) return;
            if (e.IsSuccess) loaded?.TrySetResult();
            else loaded?.TrySetException(new TypesetException(TypesetFailure.LoadFailed, $"The page did not load ({e.WebErrorStatus})."));
        };
        view.NewWindowRequested += (_, e) => e.Handled = true;
        view.DownloadStarting += (_, e) => e.Cancel = true;
        view.LaunchingExternalUriScheme += (_, e) => e.Cancel = true;
        view.PermissionRequested += (_, e) => e.State = CoreWebView2PermissionState.Deny;
        view.ProcessFailed += (_, e) =>
        {
            // The browser replaces its other processes, such as the graphics one, by itself.
            if (e.ProcessFailedKind is CoreWebView2ProcessFailedKind.BrowserProcessExited
                or CoreWebView2ProcessFailedKind.RenderProcessExited or CoreWebView2ProcessFailedKind.RenderProcessUnresponsive)
                failure.TrySetException(new TypesetException(TypesetFailure.BrowserFailed, $"The browser failed ({e.ProcessFailedKind}, {e.Reason})."));
        };

        // A scroll bar would narrow the layout, and the height measured would
        // not match the print. This only works if set before a load.
        await view.CallDevToolsProtocolMethodAsync("Emulation.setScrollbarsHidden", """{"hidden":true}""");
    }

    private void OnRequest(object? sender, CoreWebView2WebResourceRequestedEventArgs e)
    {
        if (page?.Address.IsDocument(e.Request.Uri) == true)
            e.Response = environment.CreateWebResourceResponse(new MemoryStream(page.Html, writable: false), 200, "OK", "Content-Type: text/html; charset=utf-8");
        else if (!e.Request.Uri.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
            e.Response = environment.CreateWebResourceResponse(null, 403, "Refused", "");
    }

    /// <summary>The printed file, just as Chromium wrote it.</summary>
    public async Task<byte[]> PrintAsync(string html, PageAddress address, TypesetOptions options, CancellationToken cancellation)
    {
        try
        {
            var continuous = options.Layout == MarkdownLayout.Continuous;
            // CSS pixels to the point is 4/3 over the scale. Chromium lays the
            // print out afresh, but a measured height is only right at its width.
            // The height is the Mac's too: it is the least a page can measure.
            var width = (int)Math.Round(options.PageWidth * 4 / 3 / options.Scale);
            controller.Bounds = new Rectangle(0, 0, width, (int)Math.Round(options.PageHeight));

            html = NameUntitled(continuous ? html : AddTableFix(html));
            await LoadAsync(html, address, cancellation);
            cancellation.ThrowIfCancellationRequested();
            var height = continuous ? await ContinuousHeightAsync(options) : options.PageHeight;
            cancellation.ThrowIfCancellationRequested();
            return await PrintLoadedAsync(options, height, continuous ? default : options.Margins);
        }
        catch (Exception e) when (e is COMException or InvalidOperationException)
        {
            // What calls into a dead browser throw, when they beat its ProcessFailed event.
            throw new TypesetException(TypesetFailure.BrowserFailed, "The browser stopped answering.", e);
        }
    }

    private static string AddTableFix(string html)
    {
        var at = html.IndexOf("</head>", StringComparison.OrdinalIgnoreCase);
        return at < 0 ? html + TableFix : html.Insert(at, TableFix);
    }

    /// <summary>
    /// Chromium names an untitled PDF after the page's address, which would
    /// put the document's folder in a file that may be sent to someone.
    /// </summary>
    private static string NameUntitled(string html) =>
        html.Replace("<title></title>", "<title>Untitled</title>", StringComparison.Ordinal);

    private async Task LoadAsync(string html, PageAddress address, CancellationToken cancellation)
    {
        page = new(Encoding.UTF8.GetBytes(html), address);
        ownNavigation = null;
        loaded = new(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            view.Navigate(address.Document);
            await OrFailure(loaded.Task).WaitAsync(cancellation);
        }
        catch (OperationCanceledException)
        {
            if (!HasFailed) view.Stop();
            throw;
        }
        finally
        {
            page = null; // the only request it answers is that one
            loaded = null;
        }
    }

    private async Task<double> ContinuousHeightAsync(TypesetOptions options)
    {
        var text = await OrFailure(view.ExecuteScriptAsync("document.documentElement.scrollHeight"));
        if (!double.TryParse(text, CultureInfo.InvariantCulture, out var pixels) || pixels <= 0)
            throw new TypesetException(TypesetFailure.LoadFailed, "The page could not be measured.");
        return ContinuousPageHeight(pixels * 0.75 * options.Scale, options.ContinuousLimit);
    }

    /// <summary>
    /// The page for content this tall: all of it, plus the Mac's two points
    /// so that rounding cannot spill onto a second page. Past the limit, an
    /// equal share on each of several pages.
    /// </summary>
    internal static double ContinuousPageHeight(double content, double limit)
    {
        const double tallPage = 28800; // a size known to print well
        const double spill = 72;       // lines that move to the next page rather than be cut
        var whole = Math.Ceiling(content) + 2;
        if (whole <= limit) return whole;
        var pages = Math.Ceiling(content / (tallPage - spill));
        return Math.Ceiling(content / pages + spill);
    }

    private async Task<byte[]> PrintLoadedAsync(TypesetOptions options, double height, PageMargins margins)
    {
        var settings = environment.CreatePrintSettings();
        settings.Orientation = CoreWebView2PrintOrientation.Portrait;
        settings.PageWidth = options.PageWidth / 72;
        settings.PageHeight = height / 72;
        settings.MarginLeft = margins.Left / 72;
        settings.MarginTop = margins.Top / 72;
        settings.MarginRight = margins.Right / 72;
        settings.MarginBottom = margins.Bottom / 72;
        settings.ShouldPrintBackgrounds = true;
        settings.ShouldPrintHeaderAndFooter = false;
        settings.ScaleFactor = options.Scale;

        // To memory rather than a file, so that no copy of the document is left on disk.
        try
        {
            using var printed = await OrFailure(view.PrintToPdfStreamAsync(settings));
            var bytes = new MemoryStream();
            if (printed is not null) await printed.CopyToAsync(bytes);
            if (bytes.Length > 0) return bytes.ToArray();
            throw new TypesetException(TypesetFailure.PrintFailed, "The browser could not print the page.");
        }
        catch (Exception e) when (e is COMException or InvalidOperationException or ArgumentException)
        {
            // Either the print was refused or the browser died, and news of a death can come second.
            await Task.WhenAny(failure.Task, Task.Delay(500));
            if (HasFailed) await failure.Task;
            throw new TypesetException(TypesetFailure.PrintFailed, "The browser could not print the page.", e);
        }
    }

    private async Task<T> OrFailure<T>(Task<T> work)
    {
        await OrFailure((Task)work);
        return await work;
    }

    private async Task OrFailure(Task work)
    {
        if (await Task.WhenAny(work, failure.Task) == failure.Task)
        {
            _ = work.ContinueWith(t => t.Exception, TaskContinuationOptions.OnlyOnFaulted);
            await failure.Task;
        }
        await work;
    }

    /// <summary>Makes whatever is waiting on this browser give up at once.</summary>
    public void Abandon(Exception reason) => failure.TrySetException(reason);

    /// <summary>Closes the browser and gives its processes a while to end.</summary>
    public async Task CloseAsync()
    {
        try { controller.Close(); }
        catch (Exception e) when (e is COMException or InvalidOperationException) { } // already gone
        // Another typesetter on the same folder shares the process and keeps it alive.
        await Task.WhenAny(exited.Task, Task.Delay(ExitLimit));
    }

    /// <summary>The ids of the browser's processes, the main one first. For tests.</summary>
    internal int[] ProcessIds() => [.. environment.GetProcessInfos()
        .OrderBy(p => p.Kind == CoreWebView2ProcessKind.Browser ? 0 : 1).Select(p => (int)p.ProcessId)];
}
