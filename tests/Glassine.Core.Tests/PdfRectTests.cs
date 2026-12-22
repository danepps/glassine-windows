namespace Glassine.Core.Tests;

/// <summary>The Core Graphics behaviour the ported geometry relies on.</summary>
public class PdfRectTests
{
    [Fact]
    public void ANegativeSizeIsTurnedRound() => Assert.Equal(new PdfRect(4, 0, 6, 10), new PdfRect(10, 10, -6, -10));

    [Fact]
    public void UnionLeavesOutNullButNotZero()
    {
        var rect = new PdfRect(10, 20, 5, 5);
        Assert.Equal(rect, PdfRect.Null.Union(rect));
        Assert.Equal(rect, rect.Union(PdfRect.Null));
        Assert.Equal(new PdfRect(0, 0, 15, 25), rect.Union(default));
    }

    [Fact]
    public void ContainsItsLowerEdgesOnly()
    {
        var rect = new PdfRect(0, 0, 10, 10);
        Assert.True(rect.Contains(new(0, 0)));
        Assert.False(rect.Contains(new(10, 5)));
        Assert.False(rect.Contains(new(5, 10)));
        Assert.False(new PdfRect(0, 0, 10, 0).Contains(new(0, 0)));
        Assert.False(PdfRect.Null.Contains(new(double.PositiveInfinity, double.PositiveInfinity)));
    }

    [Fact]
    public void InsetPastNothingIsNull()
    {
        Assert.Equal(new PdfRect(-2, -1, 14, 12), new PdfRect(0, 0, 10, 10).InsetBy(-2, -1));
        Assert.True(new PdfRect(0, 0, 10, 10).InsetBy(6, 0).IsNull);
        Assert.True(PdfRect.Null.InsetBy(-2, -1).IsNull);
    }
}
