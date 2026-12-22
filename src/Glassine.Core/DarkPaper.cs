namespace Glassine.Core;

/// <summary>
/// How dark the paper gets in inverted dark mode. <see cref="Black"/> is the
/// plain inversion; the other two add a tone-compression stage that lifts the
/// page off pure black. Only meaningful while pages are being inverted. The
/// numbers are what is stored in settings.
/// </summary>
public enum DarkPaper
{
    Black = 0,
    Charcoal = 1,
    Gray = 2,
}

/// <summary>
/// The levels of each paper. <c>Lift</c> and <c>Top</c> are written as
/// <strong>screen sRGB</strong> levels, what you want to see, because that is
/// the only form a person can re-tune. The renderer converts them for the
/// space its filter works in:
/// <list type="bullet">
/// <item>A colour matrix in linear light takes both ends through
/// <see cref="LinearLight"/> first, as the Mac's does.</item>
/// <item>A filter on screen values takes <see cref="Contrast"/> and
/// <see cref="Brightness"/> as they are, as on iOS.</item>
/// </list>
/// </summary>
public static class DarkPaperLevels
{
    /// <summary>
    /// The paper stored as <paramref name="value"/>, or black for a number
    /// that names none. A C# cast would let any number through.
    /// </summary>
    public static DarkPaper FromStored(int value) => value switch
    {
        1 => DarkPaper.Charcoal,
        2 => DarkPaper.Gray,
        _ => DarkPaper.Black,
    };

    public static string Title(this DarkPaper paper) => paper switch
    {
        DarkPaper.Charcoal => "Charcoal Paper",
        DarkPaper.Gray => "Gray Paper",
        _ => "Black Paper",
    };

    /// <summary>
    /// The on-screen grey that paper (inverted black) rises to. The window's
    /// tinted chrome uses it as its base brightness. Tuned by eye against a
    /// text-heavy PDF.
    /// </summary>
    public static double Lift(this DarkPaper paper) => paper switch
    {
        DarkPaper.Charcoal => 0.11,
        DarkPaper.Gray => 0.17,
        _ => 0,
    };

    /// <summary>The on-screen grey that ink (inverted white) falls to.</summary>
    public static double Top(this DarkPaper paper) => paper switch
    {
        DarkPaper.Charcoal => 0.93,
        DarkPaper.Gray => 0.90,
        _ => 1,
    };

    /// <summary>
    /// <see cref="Top(DarkPaper)"/> dimmed by the reader's brightness setting
    /// (0...1). It moves the content end only, leaving the paper unchanged,
    /// and in screen sRGB so the slider feels even.
    /// </summary>
    public static double Top(this DarkPaper paper, double brightness) =>
        paper.Lift() + brightness * (paper.Top() - paper.Lift());

    /// <summary>The slope of <c>v -> (v - 0.5) * contrast + 0.5</c> on screen values.</summary>
    public static double Contrast(this DarkPaper paper) => paper.Top() - paper.Lift();

    /// <summary>The offset added after <see cref="Contrast"/>, so the two together map 0...1 to lift...top.</summary>
    public static double Brightness(this DarkPaper paper) => paper.Lift() - 0.5 * (1 - paper.Contrast());

    /// <summary>A screen sRGB level in linear light.</summary>
    public static double LinearLight(double level) =>
        level <= 0.04045 ? level / 12.92 : Math.Pow((level + 0.055) / 1.055, 2.4);
}
