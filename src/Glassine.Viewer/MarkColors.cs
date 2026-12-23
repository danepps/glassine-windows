using Glassine.Core;

namespace Glassine.Viewer;

/// <summary>A translucent colour to lay over a page.</summary>
public readonly record struct Veil(byte Alpha, byte Red, byte Green, byte Blue);

/// <summary>What selected and found text is marked with.</summary>
public sealed record MarkColors(Veil Selection, Veil Match)
{
    /// <summary>The outline of the match the reader is at, 0xRRGGBB: the Mac's amber, on any paper.</summary>
    public const uint Current = 0xFFA614;

    // White paper comes out the Mac's selection blue, B3D7FF, and its system green at 35%.
    private static readonly MarkColors light = new(new(76, 0, 121, 255), new(89, 52, 199, 89));

    // Not the Mac's colours, which are drawn into the page before it is turned
    // dark and so leave the letters white. These lie over the letters too, and
    // had to be darker for them to stay easy to read.
    private static readonly MarkColors dark = new(new(100, 0, 90, 255), new(92, 0, 170, 30));

    public static MarkColors On(DarkPaper? paper) => paper is null ? light : dark;
}
