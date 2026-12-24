using Glassine.Core;

namespace Glassine.Viewer;

/// <summary>A translucent colour to lay over a page.</summary>
public readonly record struct Veil(byte Alpha, byte Red, byte Green, byte Blue)
{
    /// <summary>The colour, 0xRRGGBB, of something under it.</summary>
    public uint Over(uint color)
    {
        var veil = this;
        return Mix(16, veil.Red) | Mix(8, veil.Green) | Mix(0, veil.Blue);
        uint Mix(int shift, byte over) => (uint)Math.Round(((color >> shift & 255) * (255 - veil.Alpha) + over * veil.Alpha) / 255.0) << shift;
    }
}

/// <summary>What selected and found text is marked with.</summary>
/// <param name="Ring">What the outline of the current match is filled with, over <paramref name="Match"/>.</param>
/// <param name="MatchOnHighlight">
/// Goes under <paramref name="Match"/> where that lies on a highlight whose
/// letters are above the marks (see <see cref="TileLetters"/>). Nothing on white paper.
/// </param>
public sealed record MarkColors(Veil Selection, Veil Match, Veil Ring, Veil MatchOnHighlight)
{
    /// <summary>The outline of the match the reader is at, 0xRRGGBB: the Mac's amber, on any paper.</summary>
    public const uint Current = 0xFFA614;

    // White paper comes out the Mac's selection blue, B3D7FF, and its system green at 35%.
    private static readonly MarkColors light = new(new(76, 0, 121, 255), new(89, 52, 199, 89), new(31, 255, 166, 20), default);

    // Not the Mac's colours, which are drawn into the page before it is turned
    // dark and so leave the letters white. These lie over the letters too, and
    // had to be darker for them to stay easy to read. On gray paper that leaves
    // nothing for the ring to be filled with.
    //
    // On a highlight they lie under the letters. The selection can then be as it
    // is elsewhere, but green over the highlight's own colour would be too light,
    // and on a green one hardly show: it goes on a dark ground of its own.
    private static readonly MarkColors dark = new(new(100, 0, 90, 255), new(92, 0, 170, 30), default, new(220, 0, 40, 60));

    public static MarkColors On(DarkPaper? paper) => paper is null ? light : dark;
}
