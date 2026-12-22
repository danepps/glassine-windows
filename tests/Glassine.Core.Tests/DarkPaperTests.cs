namespace Glassine.Core.Tests;

/// <summary>
/// The Mac tests these levels through its rendered filters. This is the
/// arithmetic of those tests, without the rendering.
/// </summary>
public class DarkPaperTests
{
    /// <summary>
    /// Every paper keeps its background as the content dims. The Mac's filter
    /// maps an inverted level v in linear light to lift + (top - lift) * v.
    /// </summary>
    [Theory]
    [InlineData(DarkPaper.Black)]
    [InlineData(DarkPaper.Charcoal)]
    [InlineData(DarkPaper.Gray)]
    public void RenderedEndpoints(DarkPaper paper)
    {
        static double Screen(double linear) =>
            linear <= 0.0031308 ? linear * 12.92 : 1.055 * Math.Pow(linear, 1 / 2.4) - 0.055;

        foreach (double brightness in (double[])[0.35, 0.65, 1.0])
        {
            double top = paper.Lift() + brightness * (paper.Top() - paper.Lift());
            Assert.Equal(top, paper.Top(brightness), 12);
            double bias = DarkPaperLevels.LinearLight(paper.Lift());
            double span = DarkPaperLevels.LinearLight(paper.Top(brightness)) - bias;
            Assert.True(Math.Abs(Screen(bias) - paper.Lift()) < 0.009);
            Assert.True(Math.Abs(Screen(bias + span) - top) < 0.009);
        }
    }

    [Fact]
    public void Levels()
    {
        Assert.Equal((0.0, 1.0, "Black Paper"), (DarkPaper.Black.Lift(), DarkPaper.Black.Top(), DarkPaper.Black.Title()));
        Assert.Equal((0.11, 0.93, "Charcoal Paper"), (DarkPaper.Charcoal.Lift(), DarkPaper.Charcoal.Top(), DarkPaper.Charcoal.Title()));
        Assert.Equal((0.17, 0.90, "Gray Paper"), (DarkPaper.Gray.Lift(), DarkPaper.Gray.Top(), DarkPaper.Gray.Title()));
    }

    /// <summary>The screen-value form lands on the same two ends.</summary>
    [Theory]
    [InlineData(DarkPaper.Black)]
    [InlineData(DarkPaper.Charcoal)]
    [InlineData(DarkPaper.Gray)]
    public void ContrastAndBrightnessMapToTheSameEnds(DarkPaper paper)
    {
        double Mapped(double v) => (v - 0.5) * paper.Contrast() + 0.5 + paper.Brightness();
        Assert.Equal(paper.Lift(), Mapped(0), 12);
        Assert.Equal(paper.Top(), Mapped(1), 12);
    }

    /// <summary>A C# enum holds any number; the Mac's reads an unknown one as black.</summary>
    [Fact]
    public void AnUnknownStoredValueIsBlack()
    {
        Assert.Equal(DarkPaper.Charcoal, DarkPaperLevels.FromStored(1));
        Assert.Equal(DarkPaper.Gray, DarkPaperLevels.FromStored(2));
        Assert.Equal(DarkPaper.Black, DarkPaperLevels.FromStored(3));
        Assert.Equal(DarkPaper.Black, DarkPaperLevels.FromStored(-1));
    }
}
