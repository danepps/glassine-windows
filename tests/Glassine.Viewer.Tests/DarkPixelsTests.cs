using Glassine.Core;

namespace Glassine.Viewer.Tests;

/// <summary>
/// Against Core Image itself: every expected colour is what the Mac app's filter
/// chain (CIColorInvert, CIHueAdjust by half a turn, CIColorMatrix, set as in
/// <c>makeDarkFilters()</c>) gave for that input on a Mac, rendered to sRGB bytes.
/// </summary>
public class DarkPixelsTests
{
    [Theory]
    [InlineData(DarkPaper.Black, 1.0, 0xFFFFFF, 0x000000)]
    [InlineData(DarkPaper.Black, 1.0, 0x000000, 0xFFFFFF)]
    [InlineData(DarkPaper.Black, 1.0, 0x808080, 0xE5E5E5)]
    [InlineData(DarkPaper.Black, 1.0, 0xFF0000, 0xFFC8C8)]
    [InlineData(DarkPaper.Black, 1.0, 0x00FF00, 0x00C700)]
    [InlineData(DarkPaper.Black, 1.0, 0x0000FF, 0xEEEEFF)]
    [InlineData(DarkPaper.Black, 1.0, 0xFFFF00, 0x6A6A00)]
    [InlineData(DarkPaper.Black, 1.0, 0x0066CC, 0xDDEEFF)]
    [InlineData(DarkPaper.Black, 1.0, 0x1F497D, 0xF1F8FF)]
    [InlineData(DarkPaper.Black, 1.0, 0xC0504D, 0xFFDEDD)]
    [InlineData(DarkPaper.Black, 1.0, 0xFAF0C8, 0x816700)]
    [InlineData(DarkPaper.Black, 1.0, 0x112233, 0xFCFDFF)]
    [InlineData(DarkPaper.Black, 0.65, 0xFFFFFF, 0x000000)]
    [InlineData(DarkPaper.Black, 0.65, 0x000000, 0xA6A6A6)]
    [InlineData(DarkPaper.Black, 0.65, 0x808080, 0x949494)]
    [InlineData(DarkPaper.Black, 0.65, 0xFF0000, 0xCB8181)]
    [InlineData(DarkPaper.Black, 0.65, 0x00FF00, 0x008000)]
    [InlineData(DarkPaper.Black, 0.65, 0x0000FF, 0x9A9ADB)]
    [InlineData(DarkPaper.Black, 0.65, 0xFFFF00, 0x424200)]
    [InlineData(DarkPaper.Black, 0.65, 0x0066CC, 0x8F9ABC)]
    [InlineData(DarkPaper.Black, 0.65, 0x1F497D, 0x9DA1AB)]
    [InlineData(DarkPaper.Black, 0.65, 0xC0504D, 0xB2908F)]
    [InlineData(DarkPaper.Black, 0.65, 0xFAF0C8, 0x524000)]
    [InlineData(DarkPaper.Black, 0.65, 0x112233, 0xA4A5A6)]
    [InlineData(DarkPaper.Black, 0.35, 0xFFFFFF, 0x000000)]
    [InlineData(DarkPaper.Black, 0.35, 0x000000, 0x595959)]
    [InlineData(DarkPaper.Black, 0.35, 0x808080, 0x4F4F4F)]
    [InlineData(DarkPaper.Black, 0.35, 0xFF0000, 0x6F4444)]
    [InlineData(DarkPaper.Black, 0.35, 0x00FF00, 0x004400)]
    [InlineData(DarkPaper.Black, 0.35, 0x0000FF, 0x535378)]
    [InlineData(DarkPaper.Black, 0.35, 0xFFFF00, 0x202000)]
    [InlineData(DarkPaper.Black, 0.35, 0x0066CC, 0x4C5366)]
    [InlineData(DarkPaper.Black, 0.35, 0x1F497D, 0x54565C)]
    [InlineData(DarkPaper.Black, 0.35, 0xC0504D, 0x614D4C)]
    [InlineData(DarkPaper.Black, 0.35, 0xFAF0C8, 0x291F00)]
    [InlineData(DarkPaper.Black, 0.35, 0x112233, 0x585959)]
    [InlineData(DarkPaper.Charcoal, 1.0, 0xFFFFFF, 0x1C1C1C)]
    [InlineData(DarkPaper.Charcoal, 1.0, 0x000000, 0xEDEDED)]
    [InlineData(DarkPaper.Charcoal, 1.0, 0x808080, 0xD5D5D5)]
    [InlineData(DarkPaper.Charcoal, 1.0, 0xFF0000, 0xFFBABA)]
    [InlineData(DarkPaper.Charcoal, 1.0, 0x00FF00, 0x00B900)]
    [InlineData(DarkPaper.Charcoal, 1.0, 0x0000FF, 0xDEDEFF)]
    [InlineData(DarkPaper.Charcoal, 1.0, 0xFFFF00, 0x666600)]
    [InlineData(DarkPaper.Charcoal, 1.0, 0x0066CC, 0xCEDEFF)]
    [InlineData(DarkPaper.Charcoal, 1.0, 0x1F497D, 0xE1E6F5)]
    [InlineData(DarkPaper.Charcoal, 1.0, 0xC0504D, 0xFFCFCE)]
    [InlineData(DarkPaper.Charcoal, 1.0, 0xFAF0C8, 0x7A6300)]
    [InlineData(DarkPaper.Charcoal, 1.0, 0x112233, 0xEBECED)]
    [InlineData(DarkPaper.Charcoal, 0.65, 0xFFFFFF, 0x1C1C1C)]
    [InlineData(DarkPaper.Charcoal, 0.65, 0x000000, 0xA4A4A4)]
    [InlineData(DarkPaper.Charcoal, 0.65, 0x808080, 0x939393)]
    [InlineData(DarkPaper.Charcoal, 0.65, 0xFF0000, 0xC88181)]
    [InlineData(DarkPaper.Charcoal, 0.65, 0x00FF00, 0x008000)]
    [InlineData(DarkPaper.Charcoal, 0.65, 0x0000FF, 0x9999D7)]
    [InlineData(DarkPaper.Charcoal, 0.65, 0xFFFF00, 0x474700)]
    [InlineData(DarkPaper.Charcoal, 0.65, 0x0066CC, 0x8E99BA)]
    [InlineData(DarkPaper.Charcoal, 0.65, 0x1F497D, 0x9B9FA9)]
    [InlineData(DarkPaper.Charcoal, 0.65, 0xC0504D, 0xB08F8E)]
    [InlineData(DarkPaper.Charcoal, 0.65, 0xFAF0C8, 0x554500)]
    [InlineData(DarkPaper.Charcoal, 0.65, 0x112233, 0xA2A3A4)]
    [InlineData(DarkPaper.Charcoal, 0.35, 0xFFFFFF, 0x1C1C1C)]
    [InlineData(DarkPaper.Charcoal, 0.35, 0x000000, 0x656565)]
    [InlineData(DarkPaper.Charcoal, 0.35, 0x808080, 0x5B5B5B)]
    [InlineData(DarkPaper.Charcoal, 0.35, 0xFF0000, 0x7B5050)]
    [InlineData(DarkPaper.Charcoal, 0.35, 0x00FF00, 0x005000)]
    [InlineData(DarkPaper.Charcoal, 0.35, 0x0000FF, 0x5F5F85)]
    [InlineData(DarkPaper.Charcoal, 0.35, 0xFFFF00, 0x2F2F00)]
    [InlineData(DarkPaper.Charcoal, 0.35, 0x0066CC, 0x585F72)]
    [InlineData(DarkPaper.Charcoal, 0.35, 0x1F497D, 0x606268)]
    [InlineData(DarkPaper.Charcoal, 0.35, 0xC0504D, 0x6D5858)]
    [InlineData(DarkPaper.Charcoal, 0.35, 0xFAF0C8, 0x372E00)]
    [InlineData(DarkPaper.Charcoal, 0.35, 0x112233, 0x646565)]
    [InlineData(DarkPaper.Gray, 1.0, 0xFFFFFF, 0x2B2B2B)]
    [InlineData(DarkPaper.Gray, 1.0, 0x000000, 0xE5E5E5)]
    [InlineData(DarkPaper.Gray, 1.0, 0x808080, 0xCFCFCF)]
    [InlineData(DarkPaper.Gray, 1.0, 0xFF0000, 0xFFB5B5)]
    [InlineData(DarkPaper.Gray, 1.0, 0x00FF00, 0x00B400)]
    [InlineData(DarkPaper.Gray, 1.0, 0x0000FF, 0xD7D7FF)]
    [InlineData(DarkPaper.Gray, 1.0, 0xFFFF00, 0x676700)]
    [InlineData(DarkPaper.Gray, 1.0, 0x0066CC, 0xC8D7FF)]
    [InlineData(DarkPaper.Gray, 1.0, 0x1F497D, 0xDADFED)]
    [InlineData(DarkPaper.Gray, 1.0, 0xC0504D, 0xF6C9C8)]
    [InlineData(DarkPaper.Gray, 1.0, 0xFAF0C8, 0x796400)]
    [InlineData(DarkPaper.Gray, 1.0, 0x112233, 0xE3E4E6)]
    [InlineData(DarkPaper.Gray, 0.65, 0xFFFFFF, 0x2B2B2B)]
    [InlineData(DarkPaper.Gray, 0.65, 0x000000, 0xA4A4A4)]
    [InlineData(DarkPaper.Gray, 0.65, 0x808080, 0x949494)]
    [InlineData(DarkPaper.Gray, 0.65, 0xFF0000, 0xC78282)]
    [InlineData(DarkPaper.Gray, 0.65, 0x00FF00, 0x008200)]
    [InlineData(DarkPaper.Gray, 0.65, 0x0000FF, 0x9A9AD6)]
    [InlineData(DarkPaper.Gray, 0.65, 0xFFFF00, 0x4D4D00)]
    [InlineData(DarkPaper.Gray, 0.65, 0x0066CC, 0x8F9AB9)]
    [InlineData(DarkPaper.Gray, 0.65, 0x1F497D, 0x9CA0A9)]
    [InlineData(DarkPaper.Gray, 0.65, 0xC0504D, 0xB09090)]
    [InlineData(DarkPaper.Gray, 0.65, 0xFAF0C8, 0x594C00)]
    [InlineData(DarkPaper.Gray, 0.65, 0x112233, 0xA3A3A5)]
    [InlineData(DarkPaper.Gray, 0.35, 0xFFFFFF, 0x2B2B2B)]
    [InlineData(DarkPaper.Gray, 0.35, 0x000000, 0x6D6D6D)]
    [InlineData(DarkPaper.Gray, 0.35, 0x808080, 0x636363)]
    [InlineData(DarkPaper.Gray, 0.35, 0xFF0000, 0x825858)]
    [InlineData(DarkPaper.Gray, 0.35, 0x00FF00, 0x005800)]
    [InlineData(DarkPaper.Gray, 0.35, 0x0000FF, 0x66668B)]
    [InlineData(DarkPaper.Gray, 0.35, 0xFFFF00, 0x3A3A00)]
    [InlineData(DarkPaper.Gray, 0.35, 0x0066CC, 0x60667A)]
    [InlineData(DarkPaper.Gray, 0.35, 0x1F497D, 0x676A70)]
    [InlineData(DarkPaper.Gray, 0.35, 0xC0504D, 0x746060)]
    [InlineData(DarkPaper.Gray, 0.35, 0xFAF0C8, 0x413A0E)]
    [InlineData(DarkPaper.Gray, 0.35, 0x112233, 0x6B6C6D)]
    public void MatchesTheMacsFilters(DarkPaper paper, double brightness, uint color, uint expected)
    {
        uint actual = new DarkPixels(paper, brightness).Apply(color);
        for (int shift = 0; shift < 24; shift += 8)
            Assert.True(Math.Abs((int)(actual >> shift & 0xFF) - (int)(expected >> shift & 0xFF)) <= 1, $"{color:X6} became {actual:X6}, not {expected:X6}");
    }

    /// <summary>The Mac's own test, 'Every paper keeps its background as text, images, and highlights dim', with its tolerance.</summary>
    [Theory]
    [InlineData(DarkPaper.Black)]
    [InlineData(DarkPaper.Charcoal)]
    [InlineData(DarkPaper.Gray)]
    public void PaperAndInkLandOnTheirLevels(DarkPaper paper)
    {
        foreach (double brightness in (double[])[0.35, 0.65, 1])
        {
            var dark = new DarkPixels(paper, brightness);
            Assert.True(Math.Abs((dark.Apply(0xFFFFFF) & 0xFF) / 255.0 - paper.Lift()) < 0.009);
            Assert.True(Math.Abs((dark.Apply(0x000000) & 0xFF) / 255.0 - paper.Top(brightness)) < 0.009);
        }
    }

    [Fact]
    public void ChangesPixelsInPlaceAndLeavesClearOnesClear()
    {
        byte[] pixels = [255, 255, 255, 255, 0, 0, 0, 0, 0xCC, 0x66, 0, 255];
        new DarkPixels(DarkPaper.Black).Apply(pixels);
        Assert.Equal([0, 0, 0, 255, 0, 0, 0, 0, 255, 238, 221, 255], pixels);
    }
}
