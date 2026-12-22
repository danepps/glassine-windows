using Glassine.Markdown;

namespace Glassine.Typeset;

/// <summary>How the typesetter runs its browser.</summary>
public sealed record TypesetterOptions
{
    /// <summary>
    /// Where the browser keeps its own files. It must belong to the typesetter
    /// alone: WebView2 refuses to share a folder between different settings.
    /// </summary>
    public string UserDataFolder { get; init; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Glassine", "Typesetter");

    /// <summary>A folder holding a fixed-version WebView2 runtime. Null uses the installed one.</summary>
    public string? BrowserFolder { get; init; }

    /// <summary>
    /// The longest one document may take, and the longest the browser may take
    /// to start. A document that takes longer is tried once more.
    /// </summary>
    public TimeSpan Timeout { get; init; } = TimeSpan.FromSeconds(60);

    /// <summary>
    /// How long the browser stays when it has nothing to do. The Mac's time is
    /// the default; <see cref="System.Threading.Timeout.InfiniteTimeSpan"/> keeps it for good.
    /// </summary>
    public TimeSpan IdleTime { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>For tests: waited for before each attempt at a document, with the attempt's number from 1.</summary>
    internal Func<int, Task>? BeforeAttempt { get; init; }

    /// <summary>For tests: told how long each start and close of the browser took.</summary>
    internal Action<string>? Trace { get; init; }
}

/// <summary>Points between the edge of the paper and the text.</summary>
public readonly record struct PageMargins(double Left, double Top, double Right, double Bottom)
{
    public PageMargins(double all) : this(all, all, all, all) { }
}

/// <summary>The page to typeset onto. Lengths are in points; the defaults are the Mac app's.</summary>
public sealed record TypesetOptions
{
    /// <summary>
    /// The Mac prints 1.25 CSS pixels to the point and Chromium 4/3. This
    /// brings type out at the Mac's size.
    /// </summary>
    public const double MacScale = 0.8 / 0.75;

    /// <summary>The tallest page Chromium will print; past it the print fails.</summary>
    public const double TallestPage = 65535;

    /// <summary>
    /// Must be the layout the HTML was rendered for, because the stylesheets
    /// differ: a continuous page has its margins inside the document.
    /// </summary>
    public MarkdownLayout Layout { get; init; } = MarkdownLayout.Pages;

    /// <summary>US Letter.</summary>
    public double PageWidth { get; init; } = 612;

    /// <summary>US Letter. A continuous page is as tall as its content instead, unless that cannot be measured.</summary>
    public double PageHeight { get; init; } = 792;

    /// <summary>Not used for a continuous page, unless its content cannot be measured.</summary>
    public PageMargins Margins { get; init; } = new(72);

    public double Scale { get; init; } = MacScale;

    /// <summary>
    /// The folder the document is in, which its relative links count from.
    /// When null they lead nowhere and are left out of the PDF.
    /// </summary>
    public string? BaseDirectory { get; init; }

    /// <summary>
    /// Names the document this is a version of. A newer call with the same
    /// name ends an older one still waiting or running, with
    /// <see cref="TypesetFailure.Superseded"/>. Give an export or a print a
    /// name of its own, so that the next save does not end it. Null never ends another.
    /// </summary>
    public string? DocumentId { get; init; }

    /// <summary>Content taller than this goes on several tall pages. Tests raise it to make a print fail.</summary>
    internal double ContinuousLimit { get; init; } = 65000;

    /// <summary>Gives the height of the content in CSS pixels. Tests replace it to make measuring fail.</summary>
    internal string HeightScript { get; init; } = "document.documentElement.scrollHeight";

    internal void Validate()
    {
        Check(double.IsFinite(PageWidth) && PageWidth is > 0 and <= TallestPage, nameof(PageWidth));
        Check(double.IsFinite(PageHeight) && PageHeight is > 0 and <= TallestPage, nameof(PageHeight));
        Check(Scale is >= 0.1 and <= 2, nameof(Scale)); // the range WebView2 accepts
        Check(Margins is { Left: >= 0, Top: >= 0, Right: >= 0, Bottom: >= 0 }
              && Margins.Left + Margins.Right < PageWidth && Margins.Top + Margins.Bottom < PageHeight, nameof(Margins));
        Check(BaseDirectory is null || Path.IsPathFullyQualified(BaseDirectory), nameof(BaseDirectory));

        static void Check(bool valid, string name)
        {
            if (!valid) throw new ArgumentException($"{name} is out of range.", name);
        }
    }
}
