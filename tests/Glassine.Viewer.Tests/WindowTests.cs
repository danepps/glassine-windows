namespace Glassine.Viewer.Tests;

public class WindowTests
{
    private static readonly PixelRect screen = new(0, 0, 2560, 1400); // without the taskbar

    [Theory]
    [InlineData(1, 1100, 900)]
    [InlineData(1.5, 1650, 1350)]
    [InlineData(2, 2200, 1416)] // no taller than the screen, and the border below that
    public void ItOpensAsLargeToTheEyeAtAnyScale(double scale, double width, double height)
    {
        var bounds = WindowPlacement.First(100, 0).On(screen, scale);
        Assert.Equal((width, height), (bounds.Width, bounds.Height));
    }

    [Fact]
    public void ItComesBackWhereItWas()
    {
        foreach (double scale in (double[])[1, 1.25, 1.5, 1.75])
            foreach (var bounds in (PixelRect[])[new(301, 57, 1003, 907), new(-8, 0, 1296, 1408), new(1272, 0, 1296, 1408)]) // the last two fill half the screen
                Assert.Equal(bounds, WindowPlacement.Of(bounds, scale, false).On(screen, scale));
    }

    [Fact]
    public void OnAnotherDisplayItIsWithinThat()
    {
        var kept = new WindowPlacement(4000, 1200, 1100, 900);
        Assert.Equal(new(1468, 508, 1100, 900), kept.On(screen, 1));
        Assert.Equal(new(-8, 0, 816, 568), kept.On(new(0, 0, 800, 560), 1)); // smaller than the window
        Assert.Equal(new(-1920, 300, 1100, 900), new WindowPlacement(-1920, 300, 1100, 900).On(new(-1920, 200, 1920, 1040), 1)); // left of the main one
    }

    [Fact]
    public void NonsenseIsPutRight()
    {
        Assert.Equal(new(0, 0, 1100, 900), new WindowPlacement(0, 0, -5, 0).On(screen, 1));
        Assert.Equal(new(0, 0, 480, 360), new WindowPlacement(0, 0, 3, 3).On(screen, 1));
        Assert.Equal((800, 560), WindowPlacement.Least(new(0, 0, 800, 560), 2));
    }
}
