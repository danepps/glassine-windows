using System.Diagnostics;
using System.Drawing;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Web.WebView2.Core;

namespace TypesetProbe;

/// <summary>One offscreen WebView2 that loads HTML and prints it.</summary>
internal sealed class Typesetter
{
    public const string ServedAddress = "https://glassine-typeset.invalid/document.html";
    private static readonly nint MessageOnly = -3; // HWND_MESSAGE
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(180);

    private readonly CoreWebView2Environment environment;
    private readonly CoreWebView2Controller controller;
    private ulong? ownNavigation;
    private bool expectsOwnNavigation;
    private byte[]? served;
    private string servedAddress = ServedAddress;
    private TaskCompletionSource<bool>? loaded;

    public CoreWebView2 View { get; }
    public double EnvironmentMs { get; private init; }
    public double ControllerMs { get; private init; }

    /// <summary>Everything the page asked for: WebResourceRequested, navigations, and the DevTools network log.</summary>
    public List<string> Requests { get; } = [];

    /// <summary>Answer every request but the document's own with an empty 403, so none reaches the network.</summary>
    public bool RefuseRequests { get; set; }

    private Typesetter(CoreWebView2Environment environment, CoreWebView2Controller controller)
    {
        this.environment = environment;
        this.controller = controller;
        View = controller.CoreWebView2;
    }

    public static async Task<Typesetter> CreateAsync(string dataFolder, string? browserArguments = null)
    {
        var clock = Stopwatch.StartNew();
        var environment = await CoreWebView2Environment.CreateAsync(null, dataFolder,
            new CoreWebView2EnvironmentOptions(browserArguments));
        var environmentMs = clock.Elapsed.TotalMilliseconds;
        clock.Restart();
        var controller = await environment.CreateCoreWebView2ControllerAsync(MessageOnly).WaitAsync(Limit);
        var setter = new Typesetter(environment, controller)
        {
            EnvironmentMs = environmentMs,
            ControllerMs = clock.Elapsed.TotalMilliseconds,
        };
        await setter.PrepareAsync();
        return setter;
    }

    private async Task PrepareAsync()
    {
        controller.Bounds = new Rectangle(0, 0, 816, 1056);
        View.Settings.IsScriptEnabled = false;
        View.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All, CoreWebView2WebResourceRequestSourceKinds.All);
        View.WebResourceRequested += (_, e) =>
        {
            Requests.Add($"resource {Short(e.Request.Uri)}");
            if (served is not null && e.Request.Uri == servedAddress)
                e.Response = environment.CreateWebResourceResponse(new MemoryStream(served), 200, "OK", "Content-Type: text/html; charset=utf-8");
            else if (RefuseRequests)
                e.Response = environment.CreateWebResourceResponse(null, 403, "Refused", "");
        };
        View.NavigationStarting += (_, e) =>
        {
            if (expectsOwnNavigation)
            {
                expectsOwnNavigation = false;
                ownNavigation = e.NavigationId;
                Requests.Add($"own-navigation {Short(e.Uri)}");
                return;
            }
            Requests.Add($"navigation-cancelled {Short(e.Uri)}");
            e.Cancel = true;
        };
        View.FrameNavigationStarting += (_, e) =>
        {
            Requests.Add($"frame-navigation-cancelled {Short(e.Uri)}");
            e.Cancel = true;
        };
        View.NavigationCompleted += (_, e) =>
        {
            if (e.NavigationId != ownNavigation) return;
            if (e.IsSuccess) loaded?.TrySetResult(true);
            else loaded?.TrySetException(new InvalidOperationException($"Navigation failed: {e.WebErrorStatus}"));
        };
        View.ProcessFailed += (_, e) =>
        {
            Requests.Add($"process-failed {e.ProcessFailedKind} {e.Reason}");
            loaded?.TrySetException(new InvalidOperationException($"Process failed: {e.ProcessFailedKind}"));
        };
        View.GetDevToolsProtocolEventReceiver("Network.requestWillBeSent").DevToolsProtocolEventReceived += (_, e) =>
            Requests.Add($"devtools-request {Short(JsonNode.Parse(e.ParameterObjectAsJson)!["request"]!["url"]!.ToString())}");
        View.GetDevToolsProtocolEventReceiver("Network.loadingFailed").DevToolsProtocolEventReceived += (_, e) =>
        {
            var node = JsonNode.Parse(e.ParameterObjectAsJson)!;
            Requests.Add($"devtools-failed {node["type"]} {node["errorText"]} blocked={node["blockedReason"]}");
        };
        await View.CallDevToolsProtocolMethodAsync("Network.enable", "{}");
        // Must be set before a load: otherwise the scroll bar narrows the layout
        // and a measured height does not match the print.
        await DevToolsAsync("Emulation.setScrollbarsHidden", new() { ["hidden"] = true });
    }

    private static string Short(string uri) => uri.Length > 120 ? uri[..120] + "…" : uri;

    public async Task LoadAsync(string html, bool scripts = false, string? address = null)
    {
        Requests.Clear();
        View.Settings.IsScriptEnabled = scripts;
        loaded = new(TaskCreationOptions.RunContinuationsAsynchronously);
        ownNavigation = null;
        expectsOwnNavigation = true;
        served = address is null ? null : Encoding.UTF8.GetBytes(html);
        servedAddress = address ?? ServedAddress;
        try
        {
            if (address is not null) View.Navigate(address);
            else View.NavigateToString(html);
        }
        catch
        {
            expectsOwnNavigation = false;
            throw;
        }
        await loaded.Task.WaitAsync(Limit);
    }

    /// <summary>Runs a host script and returns its value.</summary>
    public async Task<JsonNode?> EvalAsync(string script) =>
        JsonNode.Parse(await View.ExecuteScriptAsync(script).WaitAsync(Limit));

    public async Task<JsonNode?> DevToolsAsync(string method, JsonObject arguments) =>
        JsonNode.Parse(await View.CallDevToolsProtocolMethodAsync(method, arguments.ToJsonString()).WaitAsync(Limit));

    /// <summary>The ordinary print call. Sizes are in points.</summary>
    public async Task<bool> PrintAsync(string path, double width = 612, double height = 792, double margin = 72, double scale = 1)
    {
        var settings = environment.CreatePrintSettings();
        settings.Orientation = CoreWebView2PrintOrientation.Portrait;
        settings.PageWidth = width / 72;
        settings.PageHeight = height / 72;
        settings.MarginTop = settings.MarginBottom = settings.MarginLeft = settings.MarginRight = margin / 72;
        settings.ShouldPrintBackgrounds = true;
        settings.ShouldPrintHeaderAndFooter = false;
        settings.ScaleFactor = scale;
        return await View.PrintToPdfAsync(path, settings).WaitAsync(Limit);
    }

    /// <summary>The same print through DevTools, which has outline and tagging switches.</summary>
    public async Task<byte[]> DevToolsPrintAsync(bool outline, bool tagged, double width = 612, double height = 792, double margin = 72)
    {
        var result = await DevToolsAsync("Page.printToPDF", new()
        {
            ["paperWidth"] = width / 72, ["paperHeight"] = height / 72,
            ["marginTop"] = margin / 72, ["marginBottom"] = margin / 72, ["marginLeft"] = margin / 72, ["marginRight"] = margin / 72,
            ["printBackground"] = true, ["displayHeaderFooter"] = false, ["preferCSSPageSize"] = false,
            ["generateDocumentOutline"] = outline, ["generateTaggedPDF"] = tagged,
        });
        return Convert.FromBase64String(result!["data"]!.GetValue<string>());
    }

    /// <summary>The width, in CSS pixels, that a height measurement is taken at.</summary>
    public void SetWidth(int pixels) => controller.Bounds = new Rectangle(0, 0, pixels, 1056);

    public void Close() => controller.Close();
}
