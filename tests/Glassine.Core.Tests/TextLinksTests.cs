namespace Glassine.Core.Tests;

public class TextLinksTests
{
    /// <summary>A page of a memo, as a PDF engine extracts it.</summary>
    private const string Politico = "(June 10, 2022 at 04:30 ET),\nhttps://www.politico.com/news/magazine/2022/06/10/ruth-bader-ginsburg-\nretire-legacy-00038638.\n3. “Consider first";
    private const string Full = "https://www.politico.com/news/magazine/2022/06/10/ruth-bader-ginsburg-retire-legacy-00038638";

    private static string? Url(string text, string clicking, Func<TextRange, TextRange, bool>? joins = null) =>
        TextLinks.Url(text, text.IndexOf(clicking, StringComparison.Ordinal), joins);

    [Fact]
    public void JoinsAddressWrappedAfterHyphen() => Assert.Equal(Full, Url(Politico, "politico"));

    [Fact]
    public void ClickOnSecondLineFindsWholeAddress() => Assert.Equal(Full, Url(Politico, "legacy"));

    [Fact]
    public void JoinsAcrossSeveralLines() =>
        Assert.Equal("https://example.com/a-long-path/end", Url("See https://example.com/a-\nlong-\npath/\nend for more.", "long"));

    [Fact]
    public void AddressOnOneLineIsUnchanged() =>
        Assert.Equal("https://example.com/page", Url("Read https://example.com/page. Then\nmore.", "example"));

    [Fact]
    public void PeriodAtLineEndIsASentenceEnd() =>
        Assert.Equal("https://example.com", Url("Read https://example.com.\nNext sentence.", "example"));

    [Fact]
    public void SpaceOnTheSameLineIsNotJoined() =>
        Assert.Equal("https://example.com/a-", Url("https://example.com/a- b", "example"));

    [Fact]
    public void HyphenatedProseIsNotALink()
    {
        Assert.Null(Url("a well-\nknown fact", "known"));
        Assert.Null(Url("a well-\nknown fact", "well"));
    }

    /// <summary>
    /// An address that ends in <c>/</c> at the end of a list item, and the next
    /// item. The text alone reads as one wrapped address.
    /// </summary>
    private const string Turley = "Turley, Nov. 9, 2026: https://jonathanturley.org/2026/11/09/the-reverse-ginsburg-\nscenario-democrats-may-only-need-to-wait-rather-than-pack-the-court/\nMarquette Law School Poll";
    private const string TurleyFull = "https://jonathanturley.org/2026/11/09/the-reverse-ginsburg-scenario-democrats-may-only-need-to-wait-rather-than-pack-the-court/";

    [Fact]
    public void RefusedJoinStopsAtTheParagraphBreak()
    {
        // Refuse only the pair that crosses into "Marquette".
        static bool Refuse(TextRange previous, TextRange next) => next.In(Turley) != "Marquette";
        Assert.Equal(TurleyFull, Url(Turley, "jonathanturley", Refuse));
        Assert.Equal(TurleyFull, Url(Turley, "scenario", Refuse));
        // Clicking the next paragraph's first word does not reach back into it.
        static bool RefuseBack(TextRange previous, TextRange next) => !previous.In(Turley).EndsWith("the-court/", StringComparison.Ordinal);
        Assert.Null(Url(Turley, "Marquette", RefuseBack));
    }

    [Fact]
    public void AllowedJoinsMatchTheOldBehaviour()
    {
        Assert.Equal(TurleyFull + "Marquette", Url(Turley, "scenario", (_, _) => true));
        Assert.Equal(TurleyFull + "Marquette", Url(Turley, "scenario"));
    }

    [Fact]
    public void PredicateIsAskedAboutTheRunsOnEachSideOfABreak()
    {
        var pairs = new List<string>();
        Url(Politico, "legacy", (previous, next) =>
        {
            pairs.Add(previous.In(Politico) + " | " + next.In(Politico));
            return true;
        });
        Assert.Contains("https://www.politico.com/news/magazine/2022/06/10/ruth-bader-ginsburg- | retire-legacy-00038638.", pairs);
    }

    [Fact]
    public void ClickOffTheAddressFindsNothing()
    {
        Assert.Null(Url(Politico, "June"));
        Assert.Null(TextLinks.Url(Politico, -1));
        Assert.Null(TextLinks.Url(Politico, 10_000));
    }

    // The detector that stands in for NSDataDetector. Every expected value is
    // what the Mac gives for the same text, except where noted.

    [Theory]
    [InlineData("(https://example.com/page),", "https://example.com/page")]
    [InlineData("<https://example.com/page>", "https://example.com/page")]
    [InlineData("“https://example.com/page.”", "https://example.com/page")]
    [InlineData("[https://example.com/page]", "https://example.com/page")]
    [InlineData("'https://example.com/page'", "https://example.com/page")]
    [InlineData("https://example.com/page_(x)", "https://example.com/page_(x)")]
    [InlineData("https://example.com/a,b;c", "https://example.com/a,b;c")]
    [InlineData("https://example.com/a...", "https://example.com/a")]
    [InlineData("https://example.com/é|x", "https://example.com/%C3%A9%7Cx")]
    [InlineData("https://example.com/a%20b%", "https://example.com/a%20b%25")]
    [InlineData("https://é.example.com:8080/x", "https://xn--9ca.example.com:8080/x")]
    [InlineData("see:HTTP://Example.COM/X", "HTTP://Example.COM/X")]
    [InlineData("ftp://ftp.example.com/x", "ftp://ftp.example.com/x")]
    [InlineData("www.example.com/a-b.", "https://www.example.com/a-b")]
    [InlineData("example.gov/opinions/19-1392_6j37.pdf", "https://example.gov/opinions/19-1392_6j37.pdf")]
    [InlineData("(example.co.uk:80/x)", "https://example.co.uk:80/x")]
    [InlineData("someone@example.com,", "mailto:someone@example.com")]
    [InlineData("mailto:first.last+tag@law.example.edu?subject=x", "mailto:first.last+tag@law.example.edu?subject=x")]
    [InlineData("example.pdf", null)]
    [InlineData("example.Next", null)]
    [InlineData("See.In", null)] // two sentences with a space missing
    [InlineData("example@localhost", null)]
    [InlineData("smb://example/x", null)]
    [InlineData("xhttps://example.com/x", null)]
    [InlineData("example.com.x", null)]
    // Here the Mac keeps the last bracket, and the address does not open.
    [InlineData("(https://example.com/page_(x))", "https://example.com/page_(x)")]
    public void AddressesAsTheMacFindsThem(string text, string? expected) =>
        Assert.Equal(expected, Url(text, text.Contains("xample") ? "xample" : text[..1]));

    [Theory]
    [InlineData("https://")]
    [InlineData("https://.")]
    [InlineData("www.")]
    [InlineData("@")]
    [InlineData("%")]
    public void FragmentsAreNotAddresses(string text) => Assert.Null(TextLinks.Url(text, 0));

    /// <summary>A click on the punctuation around an address is not a click on it.</summary>
    [Fact]
    public void ClickOnTheBracketFindsNothing()
    {
        Assert.Null(TextLinks.Url("(https://example.com/page)", 0));
        Assert.Null(Url("(https://example.com/page)", ")"));
    }

    /// <summary>A page of text without a space in it, which the pattern must not go quadratic on.</summary>
    [Fact]
    public void ALongRunIsQuick()
    {
        string run = string.Concat(Enumerable.Repeat("abc-def_ghi.", 5_000));
        var clock = System.Diagnostics.Stopwatch.StartNew();
        Assert.Null(TextLinks.Url(run, run.Length - 2));
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(5), $"{clock.Elapsed}");
    }
}
