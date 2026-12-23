using Glassine.Core;

namespace Glassine.Viewer;

/// <summary>Whether the app is light or dark. System follows Windows.</summary>
public enum Appearance { System, Light, Dark }

/// <summary>How Markdown is typeset.</summary>
/// <param name="Style">A built-in style's id.</param>
/// <param name="Size">Of the text, in points.</param>
/// <param name="IsContinuous">One long page in place of many.</param>
public sealed record MarkdownLook(string Style, int Size, bool IsContinuous)
{
    /// <summary>The Mac's, in its order.</summary>
    public static IReadOnlyList<(string Id, string Title)> Styles { get; } =
        [("manuscript", "Manuscript"), ("modern", "Modern"), ("github", "GitHub"), ("antique", "Antique"), ("ink", "Ink"), ("academic", "Academic")];

    public static IReadOnlyList<int> Sizes { get; } = [10, 11, 12, 13, 14, 15, 16, 18, 20, 24];

    public static MarkdownLook Default { get; } = new("manuscript", 11, false);
}

/// <summary>What the settings mean for how things look. The rules and the defaults are the Mac's Prefs.</summary>
public static class Look
{
    extension(AppSettings settings)
    {
        public Appearance ChosenAppearance => Named<Appearance>(settings.Appearance);

        public DarkPaper ChosenPaper => Named<DarkPaper>(settings.DarkPaper);

        public bool InvertsPages => settings.InvertInDarkMode ?? true;

        public bool IsDark(bool systemIsDark) => settings.ChosenAppearance switch
        {
            Appearance.Light => false,
            Appearance.Dark => true,
            _ => systemIsDark,
        };

        /// <summary>The dark paper pages are shown on, or null for their own colours.</summary>
        public DarkPaper? PaperInUse(bool systemIsDark) => settings.IsDark(systemIsDark) && settings.InvertsPages ? settings.ChosenPaper : null;

        public MarkdownLook Markdown => new(
            MarkdownLook.Styles.Any(style => style.Id == settings.MarkdownStyle) ? settings.MarkdownStyle! : MarkdownLook.Default.Style,
            settings.MarkdownFontSize is { } size && MarkdownLook.Sizes.Contains(size) ? size : MarkdownLook.Default.Size,
            settings.MarkdownLayout == "continuous");

        public AppSettings With(Appearance appearance) => settings with { Appearance = Word(appearance) };

        public AppSettings With(DarkPaper paper) => settings with { DarkPaper = Word(paper) };

        public AppSettings With(MarkdownLook look) =>
            settings with { MarkdownStyle = look.Style, MarkdownFontSize = look.Size, MarkdownLayout = look.IsContinuous ? "continuous" : "pages" };

        /// <summary>
        /// The View menu's choice of a paper, which is to be seen at once
        /// whatever the appearance. The Mac offers one only while the app is dark.
        /// </summary>
        /// <param name="paper">Null for the pages' own colours.</param>
        public AppSettings Showing(DarkPaper? paper, bool systemIsDark)
        {
            if (paper is { } wanted)
            {
                var chosen = settings.With(wanted) with { InvertInDarkMode = true };
                return chosen.IsDark(systemIsDark) ? chosen : chosen.With(Appearance.Dark);
            }
            // Back to how it was before a paper was chosen in a light app. In a dark one only the pages change.
            return settings.ChosenAppearance == Appearance.Dark && !systemIsDark ? settings.With(Appearance.System) : settings with { InvertInDarkMode = false };
        }
    }

    private static string Word<T>(T value) where T : struct, Enum => value.ToString().ToLowerInvariant();

    /// <summary>The first of them for a word that names none.</summary>
    private static T Named<T>(string? word) where T : struct, Enum => Enum.GetValues<T>().FirstOrDefault(value => Word(value) == word);
}
