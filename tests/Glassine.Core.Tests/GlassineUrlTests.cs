namespace Glassine.Core.Tests;

public class GlassineUrlTests
{
    private const string Expected = "/Users/reader/My Memo.md";

    private static string? Parse(string address) => GlassineUrl.FilePath(address);

    [Fact]
    public void PathForms()
    {
        Assert.Equal(Expected, Parse("glassine:///Users/reader/My%20Memo.md"));
        Assert.Equal(Expected, Parse("glassine:///Users/reader/My Memo.md"));
        Assert.Equal(Expected, Parse("GLASSINE:///Users/reader/My%20Memo.md"));
        Assert.Equal(Expected, Parse("glassine:/Users/reader/My%20Memo.md"));
        Assert.Equal(Expected, Parse("glassine://Users/reader/My%20Memo.md"));
        Assert.Equal(Expected, Parse("glassine://open/Users/reader/My%20Memo.md"));
        Assert.Equal(Expected, Parse("glassine:///Users/reader/My%20Memo.md#intro"));
    }

    [Fact]
    public void QueryForms()
    {
        Assert.Equal(Expected, Parse("glassine://open?path=/Users/reader/My%20Memo.md"));
        Assert.Equal(Expected, Parse("glassine://open?file=/Users/reader/My%20Memo.md"));
        Assert.Equal(Expected, Parse("glassine://open?url=file:///Users/reader/My%2520Memo.md"));
    }

    [Fact]
    public void TildeExpands()
    {
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile).Replace('\\', '/') + "/x.md";
        Assert.Equal(home, Parse("glassine:~/x.md"));
        Assert.Equal(home, Parse("glassine://open?path=~/x.md"));
    }

    [Fact]
    public void RejectsOthers()
    {
        Assert.Null(Parse("https:///Users/reader/x.md"));
        Assert.Null(Parse("glassine://"));
        // The verb with nothing to open is not the file "/open".
        Assert.Null(Parse("glassine://open"));
        Assert.Null(Parse("glassine://open?"));
        Assert.Null(Parse("glassine://open/"));
        Assert.Null(Parse("glassine://OPEN"));
        Assert.Null(Parse("glassine://open#top"));
        Assert.Null(Parse("glassine://open?path="));
        Assert.Null(Parse("glassine://open?path=relative/x.md"));
        Assert.Null(Parse("glassine://open?url=https://example.com/x.md"));
    }

    // Windows paths

    [Theory]
    [InlineData("glassine:///C:/Papers/My%20Memo.md")]
    [InlineData("glassine:///c:/Papers/My Memo.md")]
    [InlineData("glassine://C:/Papers/My%20Memo.md")]
    [InlineData(@"glassine:C:\Papers\My Memo.md")]
    [InlineData("glassine://open/C:/Papers/My%20Memo.md")]
    [InlineData(@"glassine://open?path=C:\Papers\My Memo.md")]
    [InlineData("glassine://open?path=C%3A%5CPapers%5CMy%20Memo.md")]
    [InlineData("glassine://open?url=file:///C:/Papers/My%2520Memo.md")]
    public void DrivePaths(string address) => Assert.Equal("C:/Papers/My Memo.md", Parse(address));

    [Fact]
    public void ADriveAloneIsNotAFile()
    {
        Assert.Null(Parse("glassine:///C:/"));
        Assert.Null(Parse("glassine:C:"));
        Assert.Null(Parse("glassine://open?path=C:"));
        Assert.Null(Parse("glassine://open?path=C:x.md"));
    }

    /// <summary>A link must not make Windows sign in to someone else's server.</summary>
    [Theory]
    [InlineData("glassine:////server/share/x.md")]
    [InlineData(@"glassine:///\\server\share\x.md")]
    [InlineData(@"glassine://open?path=\\server\share\x.md")]
    [InlineData("glassine://open?path=//server/share/x.md")]
    [InlineData("glassine://open?url=file:////server/share/x.md")]
    public void NetworkPathsLoseTheirServer(string address) => Assert.Equal("/server/share/x.md", Parse(address));

    /// <summary>.NET's file methods throw on a NUL.</summary>
    [Fact]
    public void ANulNamesNothing() => Assert.Null(Parse("glassine:///Papers/x%00.md"));

    [Fact]
    public void ANameWithAStrayPercentIsReadAsItIs() =>
        Assert.Equal("/Papers/100% done.md", Parse("glassine:///Papers/100% done.md"));
}
