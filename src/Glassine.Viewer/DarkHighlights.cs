using System.Buffers;
using System.Numerics;
using Glassine.Core;
using Glassine.Pdf;

namespace Glassine.Viewer;

/// <summary>
/// A highlight on dark paper: its own colour, darkened until the light letters
/// on it are easy to read. The file keeps the colour it has.
/// </summary>
/// <remarks>
/// The Mac has no rule for this. Its filters turn a highlight to a pale colour,
/// with the letters on it hardly lighter: 1.5 to 1 for green, blue and pink.
/// </remarks>
/// <param name="Light">The highlight's luminance before the page is turned dark.</param>
/// <param name="Hue">Its colour less its grey, scaled so that its product with that of the highlight itself is 1.</param>
/// <param name="Change">From what the filters make of the highlight to its tint, in linear light.</param>
/// <param name="Ground">The tint as it is on screen, 0xRRGGBB.</param>
public sealed record DarkHighlight(float Light, Vector3 Hue, Vector3 Change, uint Ground)
{
    /// <summary>Ink to highlight. The accessibility rules ask for 4.5; the rest is for rounding, and thin letters.</summary>
    public const double Contrast = 5;

    /// <summary>What a highlight looks like on a paper, as 0xRRGGBB.</summary>
    public static uint On(PdfColor color, DarkPaper paper)
    {
        var tint = Tint(color, paper);
        return Level(tint.X) << 16 | Level(tint.Y) << 8 | Level(tint.Z);

        static uint Level(double light) => (uint)Math.Round(255 * (light <= 0.0031308 ? light * 12.92 : 1.055 * Math.Pow(light, 1 / 2.4) - 0.055));
    }

    /// <summary>In linear light. All colours come to one luminance, and differ by hue; one that is deeper to begin with can come out darker.</summary>
    internal static Vector3 Tint(PdfColor color, DarkPaper paper)
    {
        double r = DarkPaperLevels.LinearLight(color.R / 255.0), g = DarkPaperLevels.LinearLight(color.G / 255.0), b = DarkPaperLevels.LinearLight(color.B / 255.0);
        double wanted = (DarkPaperLevels.LinearLight(paper.Top()) + 0.05) / Contrast - 0.05;
        double by = wanted / Math.Max(0.2126 * r + 0.7152 * g + 0.0722 * b, 1e-6);
        return new((float)Math.Min(1, r * by), (float)Math.Min(1, g * by), (float)Math.Min(1, b * by));
    }

    /// <summary>
    /// How much of a pixel is highlighted paper, 0 to 1: none of a letter, part
    /// of a letter's edge or of the highlight's own, and none of the bare page.
    /// By hue, so that grey is left alone, and by light, so that coloured ink is.
    /// </summary>
    internal float Share(Vector3 seen, float light) =>
        Math.Clamp(Math.Min(Vector3.Dot(seen - new Vector3(light), Hue), light / Light), 0, 1);
}

/// <summary>
/// A tile with highlights on dark paper comes in two: the page without the
/// letters on its highlights, and those letters by themselves, clear elsewhere.
/// </summary>
/// <remarks>
/// What is selected and found is marked with translucent colours. Over the
/// letters, they take from a highlight's 5 to 1 whatever their colour is, since
/// both sides are drawn to it: down to 2.7. So on highlights they go between the
/// two, as the Mac's do everywhere, and the letters stay as light as they were.
/// Without marks, one over the other is the tile as it is in one piece.
/// </remarks>
public static class TileLetters
{
    /// <summary>What to lay over a ground for it to come out in a colour: as little as will do, so that the most shows of what is put between.</summary>
    /// <param name="ink">The level of the lightest letters.</param>
    /// <returns>As a tile's pixels are: 0xAARRGGBB, the colours already multiplied by the alpha.</returns>
    internal static uint Over(uint ground, uint color, uint ink)
    {
        if (color == ground) return 0;
        uint alpha = Math.Max(Needed(16), Math.Max(Needed(8), Needed(0)));
        return alpha << 24 | Rest(16) | Rest(8) | Rest(0);

        uint Needed(int shift)
        {
            uint under = ground >> shift & 255, wanted = color >> shift & 255;
            if (wanted == under) return 0;
            var (part, whole) = wanted < under ? (under - wanted, under) : (wanted - under, Math.Max(ink, wanted) - under);
            return (255 * part + whole - 1) / whole;
        }

        uint Rest(int shift)
        {
            int rest = (int)(color >> shift & 255) - (int)(((ground >> shift & 255) * (255 - alpha) + 127) / 255);
            return (uint)Math.Clamp(rest, 0, (int)alpha) << shift;
        }
    }
}

/// <summary>Which highlights lie on each pixel of a tile.</summary>
internal sealed class HighlightMap : IDisposable
{
    private const int Size = TilePlan.TileSize;

    /// <param name="Last">The last highlight laid on.</param>
    /// <param name="IsAround">It is beside a highlight, where only a rounded end may reach; the letters there are other lines'.</param>
    private sealed record Layers(PdfColor Color, int Last, DarkHighlight? Mark, bool IsAround);

    private readonly record struct Area(int Left, int Top, int Right, int Bottom)
    {
        public bool IsEmpty => Left >= Right || Top >= Bottom;
    }

    private readonly DarkPixels dark;
    private readonly ushort[] map = ArrayPool<ushort>.Shared.Rent(Size * Size);
    private readonly List<Layers> layers = [new(new(255, 255, 255), -1, null, false)]; // the first is none
    private readonly Dictionary<(int Under, int Highlight, bool IsAround), ushort> known = [];

    private HighlightMap(DarkPixels dark)
    {
        this.dark = dark;
        Array.Clear(map);
    }

    public int this[int pixel] => map[pixel];

    public DarkHighlight? Of(int index) => layers[index].Mark;

    /// <summary>The letters here go into a tile's <see cref="TileLetters"/>.</summary>
    public bool TakesLetters(int index) => !layers[index].IsAround;

    /// <param name="left">Of the tile, in pixels from the left of the page; and <paramref name="top"/> from its top.</param>
    /// <returns>Null when no highlight reaches the tile.</returns>
    public static HighlightMap? Make(DarkPixels dark, IEnumerable<PdfAnnotation> highlights, PdfPage page, double scale, int left, int top)
    {
        List<(int Highlight, PdfColor Color, Area Core, Area Around)> areas = [];
        foreach (var (index, highlight) in highlights.Index())
        {
            if (highlight.Color is not { } color) continue;
            foreach (var rect in highlight.Rects)
            {
                var shown = page.Geometry.ToDisplay(rect);
                // Some programs round a highlight's ends outwards.
                double bulge = Math.Min(shown.Width, shown.Height) * scale / 3 + 1;
                var around = Within(shown, bulge);
                if (!around.IsEmpty) areas.Add((index, AsDrawn(color, highlight.Opacity), Within(shown, 0), around));
            }
        }
        if (areas.Count == 0) return null;
        var made = new HighlightMap(dark);
        foreach (var (highlight, color, core, _) in areas) made.Lay(core, highlight, color);
        foreach (var (highlight, color, _, around) in areas) made.Lay(around, highlight, color, onlyBare: true);
        return made;

        Area Within(PdfRect rect, double more) => new(
            (int)Math.Clamp(Math.Round(rect.MinX * scale - more) - left, 0, Size), (int)Math.Clamp(Math.Round(rect.MinY * scale - more) - top, 0, Size),
            (int)Math.Clamp(Math.Round(rect.MaxX * scale + more) - left, 0, Size), (int)Math.Clamp(Math.Round(rect.MaxY * scale + more) - top, 0, Size));
    }

    /// <summary>A highlight's colour on white paper.</summary>
    public static PdfColor AsDrawn(PdfColor color, double opacity)
    {
        return new(Fade(color.R), Fade(color.G), Fade(color.B));
        byte Fade(byte level) => (byte)Math.Round(255 - (255 - level) * Math.Clamp(opacity, 0, 1));
    }

    private void Lay(Area area, int highlight, PdfColor color, bool onlyBare = false)
    {
        for (int y = area.Top; y < area.Bottom; y++)
            foreach (ref ushort at in map.AsSpan(y * Size + area.Left, area.Right - area.Left))
                if (at == 0 || !onlyBare && layers[at].Last != highlight) at = Over(at, highlight, color, onlyBare);
    }

    /// <summary>One highlight over others: multiplied, as they are drawn. The lines of one highlight are not laid on each other.</summary>
    private ushort Over(ushort under, int highlight, PdfColor color, bool isAround)
    {
        if (known.TryGetValue((under, highlight, isAround), out ushort index)) return index;
        var below = layers[under].Color;
        var both = new PdfColor((byte)(below.R * color.R / 255), (byte)(below.G * color.G / 255), (byte)(below.B * color.B / 255));
        index = (ushort)layers.Count;
        layers.Add(new(both, highlight, dark.Highlight(both), isAround));
        return known[(under, highlight, isAround)] = index;
    }

    public void Dispose() => ArrayPool<ushort>.Shared.Return(map);
}
