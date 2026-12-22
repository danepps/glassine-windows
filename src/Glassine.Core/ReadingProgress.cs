namespace Glassine.Core;

/// <summary>
/// How far through a continuous document the reader has got, expressed purely
/// as scroll geometry so it can be computed from whatever scroll view there is.
/// </summary>
/// <remarks>
/// The fraction is how far the <em>top</em> of the visible area has travelled
/// through the scrollable range: 0 at the top of the document, 1 once its
/// bottom edge is at the bottom of the view. A page shorter than the view is
/// entirely on screen, so it reads 100%. Finding the two ends of the range
/// stays with the shell.
/// </remarks>
public static class ReadingProgress
{
    /// <summary>A span this small means everything fits: nothing to scroll, all read.</summary>
    private const double MinimumSpan = 0.5;

    /// <summary><paramref name="travelled"/> and <paramref name="span"/> in the same units; the result is clamped to 0...1.</summary>
    public static double Fraction(double travelled, double span) =>
        span > MinimumSpan ? Math.Min(Math.Max(travelled / span, 0), 1) : 1;

    /// <summary>
    /// The inverse: how far to travel to sit at <paramref name="fraction"/>.
    /// Null when there is nothing to scroll, which is the caller's cue to do
    /// nothing at all.
    /// </summary>
    public static double? Offset(double fraction, double span) =>
        span > MinimumSpan ? span * Math.Min(Math.Max(fraction, 0), 1) : null;
}
