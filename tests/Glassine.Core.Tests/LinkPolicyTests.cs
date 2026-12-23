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
    [InlineData("shortcuts://run-shortcut?name=Example", Confirm, "shortcuts://run-shortcut?name=Example")]
    [InlineData("ftp://ftp.example.com/pub/file.txt", Confirm, "ftp://ftp.example.com/pub/file.txt")]
    [InlineData("example-app:open?item=4", Confirm, "example-app:open?item=4")]
    [InlineData("tel:+15550100", Confirm, "tel:+15550100")]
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
    // This computer, by its own name.
    [InlineData("file://localhost/C:/Papers/Other.md", OpenInGlassine, "C:/Papers/Other.md")]
    // The document itself, however it is spelled.
    [InlineData("READING.md#none", Ignore, null)]
    // No full path, so no file.
    [InlineData("file:Memo.md", Ignore, null)]
    [InlineData("file:https://example.com/Memo.md", Ignore, null)]
    // A program is shown and not run, whatever its name looks like.
    [InlineData("setup.exe", RevealInExplorer, "C:/Papers/Docs/setup.exe")]
    [InlineData("Paper.pdf.exe", RevealInExplorer, "C:/Papers/Docs/Paper.pdf.exe")]
    [InlineData("run.bat", RevealInExplorer, "C:/Papers/Docs/run.bat")]
    [InlineData("page.hta", RevealInExplorer, "C:/Papers/Docs/page.hta")]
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

    /// <summary>What Windows would do with these is not what they seem to say. The Mac has no such rule.</summary>
    [Theory]
    // Looking at a server's file makes Windows sign in to it.
    [InlineData("file://server/share/setup.exe", LinkRefusal.Network)]
    [InlineData("file://server/share/Other.md", LinkRefusal.Network)]
    [InlineData("file://192.0.2.7/share/Other.pdf", LinkRefusal.Network)]
    [InlineData("file://server.invalid@80/share/Other.pdf", LinkRefusal.Network)]
    [InlineData("file://server", LinkRefusal.Network)]
    [InlineData("file:////server/share/Other.md", LinkRefusal.Network)]
    [InlineData("file://///server/share/Other.md", LinkRefusal.Network)]
    [InlineData("file://localhost//server/share/Other.md", LinkRefusal.Network)]
    [InlineData(@"file:\\server\share\Other.md", LinkRefusal.Network)]
    [InlineData(@"file:/\server\share\Other.md", LinkRefusal.Network)]
    [InlineData("file:///%5C%5Cserver/share/Other.md", LinkRefusal.Network)]
    [InlineData("FILE://%73erver/share/Other.md", LinkRefusal.Network)]
    [InlineData(@"\\server\share\Other.md", LinkRefusal.Network)]
    [InlineData("//server/share/Other.md", LinkRefusal.Network)]
    [InlineData("%5C%5Cserver%5Cshare%5COther.md", LinkRefusal.Network)]
    [InlineData("/%5Cserver/share/Other.md", LinkRefusal.Network)]
    [InlineData("glassine:////server/share/Other.md", LinkRefusal.Network)]
    [InlineData(@"glassine://open?path=\\server\share\Other.md", LinkRefusal.Network)]
    [InlineData("glassine://open?url=file://server/share/Other.md", LinkRefusal.Network)]
    [InlineData("smb://files.example.com/share", LinkRefusal.Network)]
    [InlineData("ldap://files.example.com/", LinkRefusal.Network)]
    // Device paths.
    [InlineData(@"\\?\C:\Papers\Other.md", LinkRefusal.Network)]
    [InlineData("file:///%5C%5C%3F%5CC:%5CPapers%5COther.md", LinkRefusal.Network)]
    [InlineData(@"\\.\pipe\example.pdf", LinkRefusal.Network)]
    [InlineData("file:////./C:/Papers/Other.md", LinkRefusal.Network)]
    [InlineData("file://./pipe/example.pdf", LinkRefusal.Network)]
    [InlineData("NUL", LinkRefusal.NotAFile)]
    [InlineData("guide/con.md", LinkRefusal.NotAFile)]
    [InlineData("file:///C:/Papers/COM1.pdf", LinkRefusal.NotAFile)]
    [InlineData("aux%20.tar.pdf", LinkRefusal.NotAFile)]
    // Streams hidden in files, and what cannot be a name.
    [InlineData("./Other.txt:hidden.pdf", LinkRefusal.NotAFile)]
    [InlineData("file:///C:/Papers/Other.md::$DATA", LinkRefusal.NotAFile)]
    [InlineData("Reading.md%3Ahidden.md", LinkRefusal.NotAFile)]
    [InlineData("c:hidden.md", LinkRefusal.NotAFile)]
    [InlineData("%2A.pdf", LinkRefusal.NotAFile)]
    [InlineData("Other%0A.pdf", LinkRefusal.NotAFile)]
    // Shortcuts, which stand for something else.
    [InlineData("Other.lnk", LinkRefusal.Shortcut)]
    [InlineData("Paper.pdf.LNK", LinkRefusal.Shortcut)]
    [InlineData("Other.lnk.%20.", LinkRefusal.Shortcut)]
    [InlineData("file:///C:/Papers/Site.url", LinkRefusal.Shortcut)]
    [InlineData("Papers.library-ms", LinkRefusal.Shortcut)]
    [InlineData("Papers.search-ms", LinkRefusal.Shortcut)]
    // Schemes that reach into Windows, and scripts.
    [InlineData("ms-settings:privacy", LinkRefusal.Scheme)]
    [InlineData("MS-Appinstaller:?source=https://example.com/a.msix", LinkRefusal.Scheme)]
    [InlineData("ms-msdt:/id", LinkRefusal.Scheme)]
    [InlineData("ms-word:ofe|u|https://example.com/a.docx", LinkRefusal.Scheme)]
    [InlineData("ms-its:C:/x.chm", LinkRefusal.Scheme)]
    [InlineData("microsoft-edge:https://example.com", LinkRefusal.Scheme)]
    [InlineData("windowsdefender:", LinkRefusal.Scheme)]
    [InlineData("search-ms:query=x&crumb=location:%5C%5Cserver%5Cshare", LinkRefusal.Scheme)]
    [InlineData("search:query=x", LinkRefusal.Scheme)]
    [InlineData("explorer.assocprotocol.search-ms:query=x", LinkRefusal.Scheme)]
    [InlineData("shell:startup", LinkRefusal.Scheme)]
    [InlineData("javascript:alert(1)", LinkRefusal.Scheme)]
    [InlineData("vbscript:x", LinkRefusal.Scheme)]
    [InlineData("data:text/html,x", LinkRefusal.Scheme)]
    public void WindowsRefuses(string link, LinkRefusal refusal)
    {
        Assert.Equal(new LinkDecision(Refuse, link, refusal), LinkPolicy.Decide(link, @"C:\Papers\Docs\Reading.md"));
        Assert.Null(LinkPolicy.Decide(link, @"C:\Papers\Docs\Reading.md").ToLaunch());
    }

    /// <summary>A Markdown document on a share has its relative links made whole, with the server's name in them.</summary>
    [Fact]
    public void WholeLinksReachTheDocumentsOwnShareAndNoOther()
    {
        const string document = @"\\server\share\Docs\Reading.md";
        Assert.Equal(new LinkDecision(OpenInGlassine, "//Server/Share/Other.md"), LinkPolicy.Decide("file://Server/Share/Other.md", document));
        Assert.Equal(new LinkDecision(OpenInGlassine, "//server/share/Other.md"), LinkPolicy.Decide("file://server/share/../../../Other.md", document));
        Assert.Equal(new LinkDecision(Ignore), LinkPolicy.Decide("file://server/share/Docs/Reading.md#none", document));
        Assert.Equal(LinkRefusal.Shortcut, LinkPolicy.Decide("file://server/share/Other.lnk", document).Refusal);
        foreach (string link in (string[])["file://server/private/Other.md", "file://other/share/Other.md", "file://server/../share/Other.md", "//other/share/Other.md"])
            Assert.Equal(LinkRefusal.Network, LinkPolicy.Decide(link, document).Refusal);
    }

    [Theory]
    [InlineData("https://example.com/a b?c=\u202Ed", "https://example.com/a%20b?c=%E2%80%AEd")]
    [InlineData("HTTP://example.com", "http://example.com/")]
    [InlineData("mailto:someone@example.com", "mailto:someone@example.com")]
    [InlineData("example-app:open?item=4", "example-app:open?item=4")]
    [InlineData("https://", null)]
    [InlineData("https:///x", null)]
    [InlineData("http://exa mple.com/", null)]
    [InlineData("file:///x/Other.md", null)]
    [InlineData("setup.exe", null)]
    public void WhatIsHandedToWindows(string link, string? expected) =>
        Assert.Equal(expected, LinkPolicy.Decide(link, Document).ToLaunch()?.OriginalString);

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
