namespace Glassine.Core.Tests;

public class ReadingProgressTests
{
    /// <summary>0 at the top, 1 at the bottom, linear in between.</summary>
    [Fact]
    public void FractionAcrossTheRange()
    {
        // A 13,757 pt page in a 1,000 pt window: 12,757 pt of travel.
        const double span = 12_757;
        Assert.Equal(0, ReadingProgress.Fraction(0, span));
        Assert.Equal(1, ReadingProgress.Fraction(span, span));
        Assert.True(Math.Abs(ReadingProgress.Fraction(span / 2, span) - 0.5) < 0.0001);
    }

    /// <summary>Overscroll in either direction is clamped.</summary>
    [Fact]
    public void FractionIsClamped()
    {
        Assert.Equal(0, ReadingProgress.Fraction(-50, 100));
        Assert.Equal(1, ReadingProgress.Fraction(150, 100));
    }

    /// <summary>A page shorter than the view is entirely on screen, so it reads 1.</summary>
    [Fact]
    public void ShortPageReadsFullyRead()
    {
        Assert.Equal(1, ReadingProgress.Fraction(0, 0));
        Assert.Equal(1, ReadingProgress.Fraction(0, -200));
        // The span guard is 0.5 pt, so a hair of slack still counts as read.
        Assert.Equal(1, ReadingProgress.Fraction(0, 0.4));
        Assert.Equal(0, ReadingProgress.Fraction(0, 0.6));
    }

    /// <summary>Offset is the inverse, and null when there is nothing to scroll.</summary>
    [Fact]
    public void OffsetIsTheInverse()
    {
        const double span = 12_757;
        Assert.Equal(0, ReadingProgress.Offset(0, span));
        Assert.Equal(span, ReadingProgress.Offset(1, span));
        Assert.Equal(span / 2, ReadingProgress.Offset(0.5, span));
        // Out-of-range fractions are clamped, exactly as Go to Percent's 0-100 is.
        Assert.Equal(0, ReadingProgress.Offset(-1, span));
        Assert.Equal(span, ReadingProgress.Offset(4, span));

        Assert.Null(ReadingProgress.Offset(0.5, 0));
        Assert.Null(ReadingProgress.Offset(0.5, 0.4));
    }

    /// <summary>A round trip through both returns the fraction it started with.</summary>
    [Fact]
    public void RoundTrip()
    {
        const double span = 9_000;
        for (int percent = 0; percent <= 100; percent += 7)
        {
            double fraction = percent / 100.0;
            double travelled = ReadingProgress.Offset(fraction, span)!.Value;
            Assert.True(Math.Abs(ReadingProgress.Fraction(travelled, span) - fraction) < 0.0001);
        }
    }
}
