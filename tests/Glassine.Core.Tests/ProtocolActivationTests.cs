namespace Glassine.Core.Tests;

public class ProtocolActivationTests
{
    [Theory]
    [InlineData("GLASSINE:///c:/Papers/My%20Memo.md", "C:/Papers/My Memo.md")]
    [InlineData("glassine://open?path=C%3A%5CPapers%5CCaf%C3%A9%20%231.PDF", "C:/Papers/Café #1.PDF")]
    [InlineData("glassine://open?url=file:///D:/My%2520Memo.markdown", "D:/My Memo.markdown")]
    public void ALocalDocumentWithItsOwnDrive(string address, string path) =>
        Assert.Equal(path, GlassineUrl.DocumentToOpen(address));

    [Theory]
    [InlineData("file:///C:/memo.pdf")]
    [InlineData("C:/memo.pdf")]
    [InlineData("https://example.org/memo.pdf")]
    [InlineData("ms-settings:defaultapps")]
    [InlineData("glassine://open")]
    [InlineData("glassine:///Papers/memo.pdf")]
    [InlineData("glassine://open?path=relative.pdf")]
    [InlineData("glassine://open?url=https://example.org/memo.pdf")]
    [InlineData("glassine://open?url=file://server/share/memo.pdf")]
    [InlineData("glassine://open?path=%5C%5Cserver%5Cshare%5Cmemo.md")]
    [InlineData("glassine:////server/share/memo.md")]
    [InlineData("glassine:///C:/Papers/NUL.pdf")]
    [InlineData("glassine:///C:/Papers/file%3Asecret.md")]
    [InlineData("glassine:///C:/Papers/memo.pdf.lnk")]
    [InlineData("glassine:///C:/Papers/program.exe")]
    [InlineData("glassine:///C:/Papers/file.txt")]
    public void NoShellActionsOrImplicitDrive(string address) => Assert.Null(GlassineUrl.DocumentToOpen(address));
}
