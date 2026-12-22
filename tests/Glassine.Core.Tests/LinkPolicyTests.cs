using static Glassine.Core.LinkAction;

namespace Glassine.Core.Tests;

/// <summary>One rule for every link a reader clicks, whether it was read from a link annotation or from the page's text.</summary>
public class LinkPolicyTests
{
    /// <summary>An invented document location; nothing is read from it.</summary>
    private const string Document = "/x/Docs/Reading.md";

    /// <summary>Each kind of link gets its action.</summary>
    [Theory]
    [InlineData("https://example.com/a?b=c", Open, "https://example.com/a?b=c")]
    [InlineData("HTTP://example.com/", Open, "HTTP://example.com/")]
    [InlineData("mailto:someone@example.com", Open, "mailto:someone@example.com")]
    // Files Glassine reads open in Glassine, without the fragment.
    [InlineData("file:///x/Other.md#background", OpenInGlassine, "/x/Other.md")]
    [InlineData("file:///x/Paper.PDF", OpenInGlassine, "/x/Paper.PDF")]
    [InlineData("file:///x/Notes.markdown", OpenInGlassine, "/x/Notes.markdown")]
    // Anything else on disk is shown, never opened.
    [InlineData("file:///x/setup.command", RevealInExplorer, "/x/setup.command")]
    [InlineData("file:///x/Tool.app/", RevealInExplorer, "/x/Tool.app")]
    [InlineData("file:///x/script.sh", RevealInExplorer, "/x/script.sh")]
    [InlineData("file:///x/folder/", RevealInExplorer, "/x/folder")]
    // A fragment that matched no heading in this document.
    [InlineData("file:///x/Docs/Reading.md#no-such-heading", Ignore, null)]
    // Other schemes ask first, ftp included.
    [InlineData("smb://files.example.com/share", Confirm, "smb://files.example.com/share")]
    [InlineData("shortcuts://run-shortcut?name=Example", Confirm, "shortcuts://run-shortcut?name=Example")]
    [InlineData("ftp://ftp.example.com/pub/file.txt", Confirm, "ftp://ftp.example.com/pub/file.txt")]
    [InlineData("javascript:alert(1)", Confirm, "javascript:alert(1)")]
    [InlineData("x-apple.systempreferences:com.apple.preference", Confirm, "x-apple.systempreferences:com.apple.preference")]
    // Glassine's own scheme is the file it names.
    [InlineData("glassine:///x/Other.md", OpenInGlassine, "/x/Other.md")]
    [InlineData("glassine:///x/setup.command", RevealInExplorer, "/x/setup.command")]
    [InlineData("glassine://open?page=3", Ignore, null)]
    // A relative link is resolved against the document's folder.
    [InlineData("guide/setup.command", RevealInExplorer, "/x/Docs/guide/setup.command")]
    [InlineData("../Other.md", OpenInGlassine, "/x/Other.md")]
    public void Decision(string link, LinkAction action, string? target) =>
        Assert.Equal(new LinkDecision(action, target), LinkPolicy.Decide(link, Document));

    /// <summary>A relative link with no document to resolve it against does nothing.</summary>
    [Fact]
    public void RelativeWithoutDocument() =>
        Assert.Equal(new LinkDecision(Ignore), LinkPolicy.Decide("guide/setup.command", null));

    /// <summary>
    /// The Mac's remote go-to links reach the policy as a file address. Its test
    /// clicks them in a view; this is the decision.
    /// </summary>
    [Fact]
    public void RemoteGoTo()
    {
        Assert.Equal(new LinkDecision(OpenInGlassine, "/x/Other.pdf"), LinkPolicy.Decide("file:///x/Other.pdf", null));
        Assert.Equal(new LinkDecision(RevealInExplorer, "/x/setup.command"), LinkPolicy.Decide("file:///x/setup.command", null));
    }

    // Windows paths

    [Theory]
    [InlineData("file:///C:/Papers/Other.md#top", OpenInGlassine, "C:/Papers/Other.md")]
    [InlineData("file://C:/Papers/setup.exe", RevealInExplorer, "C:/Papers/setup.exe")]
    [InlineData("guide/setup.exe", RevealInExplorer, "C:/Papers/Docs/guide/setup.exe")]
    [InlineData(@"..\Other.pdf", OpenInGlassine, "C:/Papers/Other.pdf")]
    [InlineData("..%5CMy%20Notes.md", OpenInGlassine, "C:/Papers/My Notes.md")]
    [InlineData("/Tools/setup.exe", RevealInExplorer, "C:/Tools/setup.exe")]
    [InlineData("../../../../setup.exe", RevealInExplorer, "C:/setup.exe")]
    [InlineData("file:///c:/Papers/Docs/Reading.md#none", Ignore, null)]
    // A drive is not a scheme: confirming one would run the file.
    [InlineData(@"C:\Tools\setup.exe", RevealInExplorer, "C:/Tools/setup.exe")]
    [InlineData("d:/Papers/Other.md", OpenInGlassine, "D:/Papers/Other.md")]
    // No form of a link reaches a server.
    [InlineData("file://server/share/setup.exe", RevealInExplorer, "/share/setup.exe")]
    [InlineData("file:////server/share/Other.md", OpenInGlassine, "/server/share/Other.md")]
    [InlineData("file:///%5C%5Cserver/share/Other.md", OpenInGlassine, "/server/share/Other.md")]
    [InlineData(@"\\server\share\Other.md", OpenInGlassine, "C:/server/share/Other.md")]
    [InlineData("//server/share/Other.md", OpenInGlassine, "C:/share/Other.md")]
    public void WindowsDecision(string link, LinkAction action, string? target) =>
        Assert.Equal(new LinkDecision(action, target), LinkPolicy.Decide(link, @"C:\Papers\Docs\Reading.md"));

    /// <summary>The reader opened this one from a share, so its neighbours are there too.</summary>
    [Fact]
    public void RelativeLinksStayOnTheDocumentsShare()
    {
        const string document = @"\\server\share\Docs\Reading.md";
        Assert.Equal(new LinkDecision(OpenInGlassine, "//server/share/Other.md"), LinkPolicy.Decide("../Other.md", document));
        Assert.Equal(new LinkDecision(OpenInGlassine, "//server/share/Other.md"), LinkPolicy.Decide("../../../Other.md", document));
        Assert.Equal(new LinkDecision(Ignore), LinkPolicy.Decide("Reading.md#none", document));
    }

    [Theory]
    [InlineData("")]
    [InlineData(":")]
    [InlineData("1a:b")]
    [InlineData(" https://example.com/")]
    [InlineData("file:")]
    [InlineData("file:///x/%FF.md")]
    public void WhatIsNoAddressDoesNothing(string link) =>
        Assert.Equal(new LinkDecision(Ignore), LinkPolicy.Decide(link, Document));

    [Theory]
    [InlineData("/x/Paper.pdf", true)]
    [InlineData(@"C:\x\Notes.MKDN", true)]
    [InlineData("/x/.pdf", false)] // a name, not an extension
    [InlineData("/x.md/setup", false)]
    [InlineData("/x/Paper.pdf.exe", false)]
    [InlineData("/x/Paper.pdf ", false)]
    public void CanOpen(string path, bool expected) => Assert.Equal(expected, LinkPolicy.CanOpen(path));
}
