using System.Diagnostics;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Glassine.Markdown;
using Microsoft.Web.WebView2.Core;
using TypesetProbe;

var json = new JsonSerializerOptions { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

switch (args)
{
    case ["run", var folder]:
        return Pump.Run(() => new Probe(Path.GetFullPath(folder), json).RunAsync());
    case ["html", var folder]:
        // The fixtures as HTML and Markdown, to look at without WebView2.
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "memo.md"), Fixture.Memo());
        File.WriteAllText(Path.Combine(folder, "memo.html"), Probe.Render(Fixture.Memo()).Html);
        File.WriteAllText(Path.Combine(folder, "stress.md"), Fixture.HeadingStress());
        return 0;
    case ["analyze", var file]:
        using (var pdf = new PdfFile(file))
            Console.WriteLine(new JsonObject
            {
                ["file"] = Analysis.Pages(pdf), ["links"] = Analysis.Links(pdf, Probe.Render(Fixture.Memo()).Headings),
                ["stranded"] = Analysis.Stranded(pdf, Probe.Render(Fixture.Memo()).Headings),
                ["table"] = Analysis.Table(pdf), ["fonts"] = Analysis.Fonts(pdf), ["outline"] = Analysis.Outline(pdf),
            }.ToJsonString(json));
        return 0;
    case ["highlight", var file, var folder]:
        Console.WriteLine(Highlights.Run(file, folder, "highlight", Fixture.BodyPhrase, true).ToJsonString(json));
        return 0;
    default:
        Console.Error.WriteLine("run <folder> | html <folder> | analyze <pdf> | highlight <pdf> <folder>");
        return 2;
}

internal sealed partial class Probe(string folder, JsonSerializerOptions json)
{
    private readonly JsonObject results = [];
    private Typesetter setter = null!;
    private int failures;

    [GeneratedRegex("""(<a class="fh" href="[^"]*")[^>]*>&#160;</a>(.*?)(</h\d>)""", RegexOptions.Singleline)]
    private static partial Regex HeadingMarker();

    public static MarkdownResult Render(string markdown, MarkdownLayout layout = MarkdownLayout.Pages, string? style = null) =>
        MarkdownRenderer.Render(markdown, new() { Layout = layout, StyleId = style, Title = "Typeset probe" });

    private string At(string name) => Path.Combine(folder, name);

    private async Task Step(string name, Func<JsonObject, Task> body)
    {
        var node = new JsonObject();
        results[name] = node;
        var clock = Stopwatch.StartNew();
        try { await body(node); }
        catch (Exception e)
        {
            failures++;
            node["exception"] = $"{e.GetType().Name}: {e.Message}";
        }
        node["ms"] = Math.Round(clock.Elapsed.TotalMilliseconds);
        Console.WriteLine($"=== {name}\n{node.ToJsonString(json)}");
        File.WriteAllText(At("results.json"), results.ToJsonString(json));
    }

    public async Task<int> RunAsync()
    {
        Directory.CreateDirectory(folder);
        var memo = Render(Fixture.Memo());

        await Step("start", async r =>
        {
            r["os"] = Environment.OSVersion.VersionString;
            r["runtime"] = CoreWebView2Environment.GetAvailableBrowserVersionString();
            setter = await Typesetter.CreateAsync(At("../webview-data"));
            r["parent"] = "HWND_MESSAGE";
            r["environmentMs"] = Math.Round(setter.EnvironmentMs);
            r["controllerMs"] = Math.Round(setter.ControllerMs);
        });
        if (setter is null) return 1;

        await Step("paginated", async r =>
        {
            await setter.LoadAsync(memo.Html);
            r["printed"] = await setter.PrintAsync(At("paginated.pdf"));
            using var pdf = new PdfFile(At("paginated.pdf"));
            r["file"] = Analysis.Pages(pdf);
            r["links"] = Analysis.Links(pdf, memo.Headings);
            r["stranded"] = Analysis.Stranded(pdf, memo.Headings);
            r["table"] = Analysis.Table(pdf);
            r["charactersPerPage"] = Analysis.CharactersPerPage(pdf);
            r["outline"] = Analysis.Outline(pdf);
            r["requests"] = Requests();
        });

        // The marker is a separate one-point link today. This is the other form,
        // with the link around the heading's words, to see how a wrap is reported.
        await Step("wrappingLinks", async r =>
        {
            await setter.LoadAsync(HeadingMarker().Replace(memo.Html, "$1>$2</a>$3"));
            await setter.PrintAsync(At("wrapping-links.pdf"));
            using var pdf = new PdfFile(At("wrapping-links.pdf"));
            r["links"] = Analysis.Links(pdf, memo.Headings);
        });

        foreach (var (name, outline, tagged) in new[] { ("devtools-plain", false, false), ("devtools-tagged", false, true), ("devtools-outline", true, true), ("devtools-outline-untagged", true, false) })
            await Step(name, async r =>
            {
                await setter.LoadAsync(memo.Html);
                File.WriteAllBytes(At(name + ".pdf"), await setter.DevToolsPrintAsync(outline, tagged));
                using var pdf = new PdfFile(At(name + ".pdf"));
                r["file"] = Analysis.Pages(pdf);
                var links = Analysis.Links(pdf, memo.Headings);
                links.Remove("marks");
                links.Remove("others");
                r["links"] = links;
                r["outline"] = Analysis.Outline(pdf);
            });

        await Step("headingStress", async r =>
        {
            var stress = Render(Fixture.HeadingStress());
            var bare = Regex.Replace(stress.Html, @"h1::after, h2::after.*?\}", "", RegexOptions.Singleline);
            var none = Regex.Replace(bare, @"h1, h2, h3, h4, h5, h6 \{\s*break-after.*?\}", "", RegexOptions.Singleline);
            foreach (var (name, html) in new[] { ("asShipped", stress.Html), ("breakAfterAvoidOnly", bare), ("noRules", none) })
            {
                await setter.LoadAsync(html);
                await setter.PrintAsync(At($"stress-{name}.pdf"));
                using var pdf = new PdfFile(At($"stress-{name}.pdf"));
                var found = Analysis.Stranded(pdf, stress.Headings);
                found["htmlLength"] = html.Length;
                found["file"] = Analysis.Pages(pdf);
                r[name] = found;
            }
        });

        await Step("continuous", async r =>
        {
            var tall = Render(Fixture.Memo(), MarkdownLayout.Continuous);
            await setter.LoadAsync(tall.Html);
            r["scriptWithScriptsDisabled"] = await setter.EvalAsync("[document.title, document.scripts.length, 6 * 7].join('|')");
            var measured = await setter.EvalAsync(Metrics);
            r["measure"] = measured!.DeepClone();
            var height = measured["scroll"]!.GetValue<double>() * 0.75;
            r["heightPt"] = height;
            foreach (var extra in new[] { 0, 2 })
            {
                var path = At($"continuous-plus{extra}.pdf");
                await setter.PrintAsync(path, 612, Math.Ceiling(height) + extra, 0);
                using var pdf = new PdfFile(path);
                var node = Analysis.Pages(pdf);
                var links = Analysis.Links(pdf, tall.Headings);
                links.Remove("marks");
                node["links"] = links;
                node["table"] = Analysis.Table(pdf);
                Analysis.End(pdf, "volume is missing", node, At($"continuous-plus{extra}-foot.png"));
                r[$"plus{extra}"] = node;
            }
        });

        await Step("tall", async r =>
        {
            var limit = await TallestPageAsync(612);
            r["tallestPagePt_612wide"] = limit;
            r["tallestPagePt_306wide"] = await TallestPageAsync(306);
            foreach (var inches in new[] { 200, 400, (int)(limit / 72) - 3, 1000, 2000 })
                r[$"{inches}in"] = await TallAsync(inches);
            // Past the limit: the same long content on several very tall pages.
            var paragraphs = 1250;
            var document = Render(Fixture.Tall(paragraphs), MarkdownLayout.Continuous);
            await setter.LoadAsync(document.Html);
            r["contentInches"] = (await setter.EvalAsync(Metrics))!["scroll"]!.GetValue<double>() / 96;
            r["splitPrinted"] = await setter.PrintAsync(At("tall-split.pdf"), 612, 28800, 0);
            using var pdf = new PdfFile(At("tall-split.pdf"));
            r["split"] = Analysis.Tall(pdf, paragraphs, At("tall-split-foot.png"));
        });

        await Step("safety", async r =>
        {
            var hostile = memo.Html.Replace("<body>", "<body>" + Fixture.RawHostile);
            var open = Regex.Replace(hostile, "<meta http-equiv=\"Content-Security-Policy\"[^>]*>", "");
            r["cspRemovedInOpenVariant"] = open.Length < hostile.Length;
            foreach (var (name, html, scripts) in new[]
                     {
                         ("asRendered", memo.Html, false), ("rawHostile_csp_scriptsOff", hostile, false), ("rawHostile_csp_scriptsOn", hostile, true),
                         ("rawHostile_noCsp_scriptsOff", open, false), ("rawHostile_noCsp_scriptsOn_control", open, true),
                     })
            {
                var node = new JsonObject();
                r[name] = node;
                try { await setter.LoadAsync(html, scripts); }
                catch (Exception e) { node["load"] = e.Message; }
                await Task.Delay(1500);
                node["title"] = await setter.EvalAsync("document.title");
                node["elementsAddedByContent"] = await setter.EvalAsync("document.querySelectorAll('#owned, #owned-onerror').length");
                await setter.PrintAsync(At("safety-scratch.pdf"));
                node["requests"] = Requests();
            }
        });

        // Counts real connections, on a listener on this machine, so a request that
        // WebView2 starts and then cancels still shows.
        await Step("network", async r =>
        {
            using var listener = new LocalListener();
            var hostile = memo.Html.Replace("<body>", "<body>" + Fixture.RawHostile).Replace("https://tracker.invalid", listener.Address);
            var open = Regex.Replace(hostile, "<meta http-equiv=\"Content-Security-Policy\"[^>]*>", "");
            var asRendered = memo.Html.Replace("https://tracker.invalid", listener.Address).Replace("https://example.com", listener.Address);
            // A browser that can resolve nothing, not even an address written as numbers.
            var sealedOff = await Typesetter.CreateAsync(At("../webview-data-sealed"), "--host-resolver-rules=\"MAP * ~NOTFOUND\"");
            foreach (var (name, html, refuse, view) in new[]
                     {
                         ("asRendered", asRendered, false, setter), ("csp", hostile, false, setter), ("csp_refuse", hostile, true, setter),
                         ("noCsp_control", open, false, setter), ("noCsp_refuse", open, true, setter),
                         ("noCsp_noResolver", open, false, sealedOff), ("noCsp_refuse_noResolver", open, true, sealedOff),
                     })
            {
                listener.Take();
                view.RefuseRequests = refuse;
                await view.LoadAsync(html);
                await view.PrintAsync(At("network-scratch.pdf"));
                await Task.Delay(2500);
                r[name] = new JsonObject
                {
                    ["connections"] = new JsonArray([.. listener.Take().Select(h => (JsonNode)h)]),
                    ["cancelled"] = view.Requests.Count(q => q.Contains("cancelled")),
                };
            }
            setter.RefuseRequests = false;
            sealedOff.Close();
        });

        // The Mac's print is 1.25 CSS pixels to the point; Chromium's is 4/3. This
        // scale should make the type the Mac's size.
        await Step("macScale", async r =>
        {
            await setter.LoadAsync(memo.Html);
            await setter.PrintAsync(At("mac-scale.pdf"), scale: 0.8 / 0.75);
            using var pdf = new PdfFile(At("mac-scale.pdf"));
            r["file"] = Analysis.Pages(pdf);
            r["fonts"] = Analysis.Fonts(pdf);
            r["stranded"] = Analysis.Stranded(pdf, memo.Headings);
            r["links"] = Analysis.Links(pdf, memo.Headings);

            // The continuous page at the same scale: 612 pt is then 765 pixels wide.
            var tall = Render(Fixture.Memo(), MarkdownLayout.Continuous);
            setter.SetWidth(765);
            await setter.LoadAsync(tall.Html);
            var measured = await setter.EvalAsync(Metrics);
            await setter.PrintAsync(At("mac-scale-continuous.pdf"), 612, Math.Ceiling(measured!["scroll"]!.GetValue<double>() * 0.8) + 2, 0, 0.8 / 0.75);
            setter.SetWidth(816);
            using var one = new PdfFile(At("mac-scale-continuous.pdf"));
            var node = Analysis.Pages(one);
            node["measure"] = measured.DeepClone();
            Analysis.End(one, "volume is missing", node, At("mac-scale-continuous-foot.png"));
            r["continuous"] = node;
        });

        // A collapsed table's outer border straddles its box, and the page clips the outer half.
        await Step("tableEdges", async r =>
        {
            foreach (var (name, css) in new[] { ("asShipped", ""), ("onePixelNarrower", "table { width: calc(100% - 1px); margin-left: 0.5px; }"), ("twoPixelsNarrower", "table { width: calc(100% - 2px); }"), ("pagePadding", "body { padding-right: 1px; }") })
            {
                await setter.LoadAsync(memo.Html.Replace("</head>", $"<style>{css}</style></head>"));
                await setter.PrintAsync(At($"table-{name}.pdf"));
                using var pdf = new PdfFile(At($"table-{name}.pdf"));
                r[name] = Analysis.TableEdges(pdf, 4);
            }
        });

        await Step("halfInchMargins", async r =>
        {
            await setter.LoadAsync(memo.Html);
            await setter.PrintAsync(At("half-inch-margins.pdf"), margin: 36);
            using var pdf = new PdfFile(At("half-inch-margins.pdf"));
            r["links"] = Analysis.Links(pdf, memo.Headings);
        });

        // A file address that need not exist, answered from memory: do relative links then name real files?
        await Step("servedAsFile", async r =>
        {
            await setter.LoadAsync(memo.Html, address: "file:///C:/Invented/Notes/memo.html");
            await setter.PrintAsync(At("served-as-file.pdf"));
            using var pdf = new PdfFile(At("served-as-file.pdf"));
            r["file"] = Analysis.Pages(pdf);
            r["links"] = Analysis.Links(pdf, memo.Headings);
            r["requests"] = Requests();
        });

        await Step("fonts", async r =>
        {
            foreach (var style in new[] { "manuscript", "modern", "github", "antique", "ink", "academic" })
            {
                await setter.LoadAsync(Render(Fixture.Memo(), style: style).Html);
                await setter.PrintAsync(At($"style-{style}.pdf"));
                using var pdf = new PdfFile(At($"style-{style}.pdf"));
                var node = Analysis.Fonts(pdf);
                node["pages"] = pdf.PageCount;
                r[style] = node;
            }
        });

        // NavigateToString has a documented size limit, and inlined images can pass it.
        await Step("largeDocuments", async r =>
        {
            foreach (var megabytes in new[] { 1, 3, 30 })
                foreach (var viaRequest in new[] { false, true })
                {
                    var node = new JsonObject();
                    r[$"{megabytes}MB_{(viaRequest ? "served" : "string")}"] = node;
                    try
                    {
                        var clock = Stopwatch.StartNew();
                        await setter.LoadAsync(memo.Html.Replace("<body>", $"<body><!--{new string('x', megabytes << 20)}-->"), address: viaRequest ? Typesetter.ServedAddress : null);
                        node["loadMs"] = Math.Round(clock.Elapsed.TotalMilliseconds);
                        await setter.PrintAsync(At("large-scratch.pdf"));
                        using var pdf = new PdfFile(At("large-scratch.pdf"));
                        node["pages"] = pdf.PageCount;
                        var links = Analysis.Links(pdf, memo.Headings);
                        links.Remove("marks");
                        node["links"] = links;
                        if (!viaRequest) links.Remove("others");
                    }
                    catch (Exception e) { node["exception"] = $"{e.GetType().Name}: {e.Message}"; }
                    node["requests"] = Requests();
                }
        });

        await Step("timing", async r =>
        {
            var tall = Render(Fixture.Memo(), MarkdownLayout.Continuous);
            foreach (var continuous in new[] { false, true })
            {
                var runs = new JsonArray();
                for (var i = 0; i < 3; i++)
                {
                    var clock = Stopwatch.StartNew();
                    await setter.LoadAsync((continuous ? tall : memo).Html);
                    var load = clock.Elapsed.TotalMilliseconds;
                    if (continuous)
                    {
                        var height = (await setter.EvalAsync(Metrics))!["scroll"]!.GetValue<double>() * 0.75;
                        await setter.PrintAsync(At("timing-scratch.pdf"), 612, Math.Ceiling(height) + 2, 0);
                    }
                    else await setter.PrintAsync(At("timing-scratch.pdf"));
                    runs.Add($"load {load:0} ms, total {clock.Elapsed.TotalMilliseconds:0} ms");
                }
                r[continuous ? "continuous" : "paginated"] = runs;
            }
            var again = await Typesetter.CreateAsync(At("../webview-data-second"));
            r["secondColdStart"] = $"environment {again.EnvironmentMs:0} ms, controller {again.ControllerMs:0} ms";
            again.Close();
            await Task.Delay(5000); // let its browser process exit
            var third = await Typesetter.CreateAsync(At("../webview-data-second"));
            r["startWithExistingProfile"] = $"environment {third.EnvironmentMs:0} ms, controller {third.ControllerMs:0} ms";
            third.Close();
        });

        await Step("highlights", r =>
        {
            r["notDrawnFirst"] = Highlights.Run(At("paginated.pdf"), folder, "highlight", Fixture.BodyPhrase, false);
            r["drawnFirst"] = Highlights.Run(At("paginated.pdf"), folder, "highlight-drawn", Fixture.BodyPhrase, true);
            r["wholeLines"] = Highlights.Run(At("paginated.pdf"), folder, "highlight-lines", Fixture.BodyPhrase, true, wholeLines: true);
            return Task.CompletedTask;
        });

        setter.Close();
        Console.WriteLine($"Steps that threw: {failures}");
        return failures == 0 ? 0 : 1;
    }

    private JsonArray Requests() => new([.. setter.Requests.Select(u => (JsonNode)u)]);

    private const string Metrics = """
        ({ scroll: document.documentElement.scrollHeight, exact: document.documentElement.getBoundingClientRect().height,
           client: document.documentElement.clientWidth, inner: innerWidth, ratio: devicePixelRatio })
        """;

    /// <summary>The tallest page, in points, that a short document prints on at this width.</summary>
    private async Task<double> TallestPageAsync(double width)
    {
        await setter.LoadAsync(Render("# Short\n\nOne line.", MarkdownLayout.Continuous).Html);
        double good = 28800, bad = 288000;
        while (bad - good > 1)
        {
            var middle = Math.Round((good + bad) / 2);
            if (await setter.PrintAsync(At("limit-scratch.pdf"), width, middle, 0)) good = middle; else bad = middle;
        }
        return good;
    }

    private async Task<JsonObject> TallAsync(int inches)
    {
        var node = new JsonObject();
        try
        {
            // Two trial lengths give the height of a paragraph; then aim for the target.
            async Task<double> HeightAsync(string html)
            {
                await setter.LoadAsync(html);
                return (await setter.EvalAsync(Metrics))!["scroll"]!.GetValue<double>();
            }
            var a = await HeightAsync(Render(Fixture.Tall(100), MarkdownLayout.Continuous).Html);
            var b = await HeightAsync(Render(Fixture.Tall(200), MarkdownLayout.Continuous).Html);
            var paragraphs = (int)(100 + (inches * 96 - a) / ((b - a) / 100));
            var document = Render(Fixture.Tall(paragraphs), MarkdownLayout.Continuous);
            var height = Math.Ceiling(await HeightAsync(document.Html) * 0.75) + 2;
            node["askedPt"] = height;
            node["askedInches"] = Math.Round(height / 72, 1);
            foreach (var devTools in new[] { false, true })
            {
                var part = new JsonObject();
                node[devTools ? "devTools" : "printToPdf"] = part;
                var name = $"tall-{inches}in{(devTools ? "-devtools" : "")}";
                try
                {
                    var clock = Stopwatch.StartNew();
                    if (devTools) File.WriteAllBytes(At(name + ".pdf"), await setter.DevToolsPrintAsync(false, false, 612, height, 0));
                    else part["printed"] = await setter.PrintAsync(At(name + ".pdf"), 612, height, 0);
                    part["printMs"] = Math.Round(clock.Elapsed.TotalMilliseconds);
                    using var pdf = new PdfFile(At(name + ".pdf"));
                    foreach (var (key, value) in Analysis.Tall(pdf, paragraphs, At(name + "-foot.png")).ToList()) part[key] = value?.DeepClone();
                    var links = Analysis.Links(pdf, document.Headings);
                    links.Remove("marks");
                    part["links"] = links;
                    part["userUnitInFile"] = Analysis.CountRaw(pdf.Bytes, "/UserUnit");
                }
                catch (Exception e) { part["exception"] = $"{e.GetType().Name}: {e.Message}"; }
            }
        }
        catch (Exception e) { node["exception"] = $"{e.GetType().Name}: {e.Message}"; }
        return node;
    }
}
