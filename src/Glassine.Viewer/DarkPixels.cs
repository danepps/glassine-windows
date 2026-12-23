using System.Numerics;
using Glassine.Core;
using Glassine.Pdf;

namespace Glassine.Viewer;

/// <summary>
/// Turns a page dark as the Mac's filters do: inverted, then hues turned half
/// round so that blue stays blue, then pressed between the paper's two levels.
/// </summary>
/// <remarks>
/// The Mac's filters are Core Image's, and work in linear light. Its half turn of
/// hue comes to <c>2Y - c</c> for each channel, where Y is the luminance, so after
/// inverting, a channel is <c>1 + c - 2Y</c>. Nothing is clamped until the end,
/// which is also what Core Image does.
/// </remarks>
public sealed class DarkPixels
{
    // Core Image's own luminance weights for a hue turn, read off its output.
    private const float RedWeight = 0.2125f, GreenWeight = 0.7154f, BlueWeight = 0.0721f;

    // Fine enough that the darkest levels, the closest together, are told apart.
    private const int Steps = 1 << 14;

    private static readonly float[] linear = [.. Enumerable.Range(0, 256).Select(level => (float)DarkPaperLevels.LinearLight(level / 255.0))];
    private static readonly byte[] screen = [.. Enumerable.Range(0, Steps + 1).Select(step => ToScreen(step / (double)Steps))];

    private readonly DarkPaper paper;
    private readonly float lift, span;
    private readonly uint[] grays = new uint[256];

    /// <param name="brightness">0 to 1, the reader's dimming of what is on the paper. The paper keeps its level.</param>
    public DarkPixels(DarkPaper paper, double brightness = 1)
    {
        this.paper = paper;
        lift = (float)DarkPaperLevels.LinearLight(paper.Lift());
        span = (float)DarkPaperLevels.LinearLight(paper.Top(brightness)) - lift;
        for (int level = 0; level < 256; level++)
        {
            uint gray = Screen(1 - linear[level]);
            grays[level] = gray | gray << 8 | gray << 16;
        }
    }

    private static byte ToScreen(double value) =>
        (byte)Math.Round(255 * (value <= 0.0031308 ? value * 12.92 : 1.055 * Math.Pow(value, 1 / 2.4) - 0.055));

    private uint Screen(float inverted) => Shown(lift + span * inverted);

    private static uint Shown(float light) => screen[(int)(Math.Clamp(light, 0, 1) * Steps + 0.5f)];

    /// <summary>One colour, as 0xRRGGBB.</summary>
    public uint Apply(uint color)
    {
        uint red = color >> 16 & 0xFF, green = color >> 8 & 0xFF, blue = color & 0xFF;
        if (red == green && green == blue) return grays[blue];
        float r = linear[red], g = linear[green], b = linear[blue];
        float turned = 1 - 2 * (RedWeight * r + GreenWeight * g + BlueWeight * b);
        return Screen(turned + r) << 16 | Screen(turned + g) << 8 | Screen(turned + b);
    }

    /// <summary>What a highlight is changed by to have its tint in place of what the filters make of it.</summary>
    /// <param name="color">The highlight as it is on white paper.</param>
    /// <returns>Null for one without a hue, which cannot be told from the page.</returns>
    internal DarkHighlight? Highlight(PdfColor color)
    {
        float r = linear[color.R], g = linear[color.G], b = linear[color.B];
        float light = RedWeight * r + GreenWeight * g + BlueWeight * b;
        var hue = new Vector3(r, g, b) - new Vector3(light);
        if (light == 0 || hue.LengthSquared() < 1e-4f) return null;
        var turned = new Vector3(lift) + span * (new Vector3(1 - 2 * light) + new Vector3(r, g, b));
        return new(light, hue / hue.LengthSquared(), DarkHighlight.Tint(color, paper) - turned);
    }

    private uint Apply(uint color, DarkHighlight mark)
    {
        float r = linear[color >> 16 & 0xFF], g = linear[color >> 8 & 0xFF], b = linear[color & 0xFF];
        float light = RedWeight * r + GreenWeight * g + BlueWeight * b;
        var seen = new Vector3(r, g, b);
        var tinted = new Vector3(lift) + span * (new Vector3(1 - 2 * light) + seen) + mark.Share(seen, light) * mark.Change;
        return Shown(tinted.X) << 16 | Shown(tinted.Y) << 8 | Shown(tinted.Z);
    }

    /// <summary>As <see cref="Apply(Span{byte})"/>, with highlights in their tints.</summary>
    internal void Apply(Span<byte> pixels, HighlightMap marks)
    {
        uint last = 0, lastResult = 0;
        int lastMark = 0;
        var all = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, uint>(pixels);
        for (int at = 0; at < all.Length; at++)
        {
            uint pixel = all[at];
            int mark = marks[at];
            if (pixel != last || mark != lastMark)
            {
                (last, lastMark) = (pixel, mark);
                lastResult = pixel < 0x0100_0000 ? pixel
                    : (marks.Of(mark) is { } highlight ? Apply(pixel & 0xFF_FFFF, highlight) : Apply(pixel & 0xFF_FFFF)) | pixel & 0xFF00_0000;
            }
            all[at] = lastResult;
        }
    }

    /// <summary>Opaque pixels, four bytes each: blue, green, red, alpha. Clear ones are left clear.</summary>
    public void Apply(Span<byte> pixels)
    {
        // Most of a page is one colour after another of the same: paper, then ink.
        uint last = 0, lastResult = 0;
        foreach (ref uint pixel in System.Runtime.InteropServices.MemoryMarshal.Cast<byte, uint>(pixels))
        {
            if (pixel != last)
            {
                last = pixel;
                lastResult = pixel < 0x0100_0000 ? pixel : Apply(pixel & 0xFF_FFFF) | pixel & 0xFF00_0000;
            }
            pixel = lastResult;
        }
    }
}
