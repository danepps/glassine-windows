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

    /// <summary>The longest one document may take, and the longest the browser may take to start.</summary>
    public TimeSpan Timeout { get; init; } = TimeSpan.FromSeconds(60);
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

    /// <summary>US Letter. A continuous page is as tall as its content instead.</summary>
    public double PageHeight { get; init; } = 792;

    /// <summary>Not used for a continuous page.</summary>
    public PageMargins Margins { get; init; } = new(72);

    public double Scale { get; init; } = MacScale;

    /// <summary>
    /// The folder the document is in, which its relative links count from.
    /// When null they lead nowhere and are left out of the PDF.
    /// </summary>
    public string? BaseDirectory { get; init; }

    /// <summary>Content taller than this goes on several tall pages. Tests raise it to make a print fail.</summary>
    internal double ContinuousLimit { get; init; } = 65000;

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
