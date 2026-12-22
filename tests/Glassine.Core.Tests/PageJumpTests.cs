using System.Globalization;

namespace Glassine.Core.Tests;

public class PageJumpTests
{
    /// <summary>Front matter, then an appendix: the shape that prompted the feature.</summary>
    private readonly PageJump fourPages = new(["i", "ii", "A-1", "A-2"]);

    /// <summary>A label finds its page, exactly or by case.</summary>
    [Fact]
    public void Labels()
    {
        Assert.Equal(2, fourPages.Resolve("A-1"));
        Assert.Equal(3, fourPages.Resolve("a-2"));
        Assert.Equal(1, fourPages.Resolve("ii"));
        Assert.Equal(1, fourPages.Resolve("II"));
        Assert.Equal(0, fourPages.Resolve("i"));
    }

    /// <summary>Spaces and dashes are forgiven, the dashes last.</summary>
    [Fact]
    public void Normalised()
    {
        Assert.Equal(2, fourPages.Resolve("A1"));
        Assert.Equal(2, fourPages.Resolve("a1"));
        Assert.Equal(3, fourPages.Resolve(" A - 2 "));
        Assert.Equal(2, fourPages.Resolve("A\u20131")); // en dash
        Assert.Equal(2, fourPages.Resolve("A\u20141")); // em dash
        Assert.Equal(3, fourPages.Resolve("A\u22122")); // minus sign
        // The other way round: a typeset label, a typed hyphen.
        var typeset = new PageJump(["i", "B\u20137"]);
        Assert.Equal(1, typeset.Resolve("b-7"));
        Assert.Equal(1, typeset.Resolve("B7"));
    }

    /// <summary>A whole number in range that is no label is the physical page; out of range, nothing.</summary>
    [Fact]
    public void Physical()
    {
        Assert.Equal(2, fourPages.Resolve("3"));
        Assert.Equal(0, fourPages.Resolve(" 1 "));
        Assert.Null(fourPages.Resolve("9"));
        Assert.Null(fourPages.Resolve("0"));
        Assert.Null(fourPages.Resolve("-1"));
    }

    /// <summary>A whole number that is a label goes to the labelled page.</summary>
    [Fact]
    public void NumericLabels()
    {
        var jump = new PageJump(["i", "ii", "1", "2", "3"]);
        Assert.Equal(2, jump.Resolve("1"));
        Assert.Equal(3, jump.Resolve("2"));
        Assert.Equal(4, jump.Resolve("3"));
        // No page is labelled 4 or 5: those are still physical pages.
        Assert.Equal(3, jump.Resolve("4"));
        Assert.Equal(4, jump.Resolve("5"));
        Assert.Equal(1, jump.Resolve("ii"));
    }

    /// <summary>A repeated numeric label means its first page, even where it is that page's own number.</summary>
    [Fact]
    public void RestartedNumbering()
    {
        var jump = new PageJump(["1", "2", "1", "2", "x"]);
        Assert.Equal(0, jump.Resolve("1"));
        Assert.Equal(1, jump.Resolve("2"));
        Assert.Equal(2, jump.Resolve("3"));
        Assert.Equal(4, jump.Resolve("5"));
        Assert.True(jump.HasLabels);
    }

    /// <summary>Only an exact label beats a physical page; a looser match does not.</summary>
    [Fact]
    public void LooseMatchesYield()
    {
        var jump = new PageJump(["5-", "A", "B", "C", "D", "E"]);
        Assert.Equal(4, jump.Resolve("5"));
        Assert.Equal(0, jump.Resolve("5-"));
        // Past the last page a number can still find a loose match.
        Assert.Equal(0, new PageJump(["9-", "A"]).Resolve("9"));
    }

    /// <summary>A number past the last page can still be a label.</summary>
    [Fact]
    public void NumberBeyondTheEnd()
    {
        var jump = new PageJump(["10", "11", "12"]);
        Assert.Equal(1, jump.Resolve("11"));
        Assert.Equal(1, jump.Resolve("2"));
        Assert.Null(jump.Resolve("13"));
        Assert.Equal(2, jump.Resolve("12"));
    }

    /// <summary>Duplicate labels: the first in the document wins, tier by tier.</summary>
    [Fact]
    public void Duplicates()
    {
        Assert.Equal(1, new PageJump(["i", "A-1", "x", "A-1"]).Resolve("A-1"));
        // An exact match later on beats a looser one earlier.
        var mixed = new PageJump(["a-1", "A1", "A-1"]);
        Assert.Equal(2, mixed.Resolve("A-1"));
        Assert.Equal(1, mixed.Resolve("A1"));
        Assert.Equal(1, mixed.Resolve("a1"));
    }

    /// <summary>Missing labels and labels that repeat the page number add nothing.</summary>
    [Fact]
    public void NullAndPlainLabels()
    {
        var jump = new PageJump([null, "2", null, "A-1"]);
        Assert.True(jump.HasLabels);
        Assert.Equal(3, jump.Resolve("A-1"));
        Assert.Equal(1, jump.Resolve("2"));
        Assert.False(new PageJump(["1", "2", null]).HasLabels);
        Assert.False(new PageJump([]).HasLabels);
        Assert.True(fourPages.HasLabels);
    }

    /// <summary>Empty, blank or unmatched input finds nothing.</summary>
    [Fact]
    public void Nothing()
    {
        Assert.Null(fourPages.Resolve(""));
        Assert.Null(fourPages.Resolve("   "));
        Assert.Null(fourPages.Resolve("-"));
        Assert.Null(fourPages.Resolve("B-1"));
        Assert.Null(fourPages.Resolve("iii"));
        Assert.Null(new PageJump([]).Resolve("1"));
        Assert.Equal(3, PageJump.Resolve("A-2", ["i", "ii", "A-1", "A-2"]));
    }

    // Where C# strings and numbers differ from Swift's

    [Fact]
    public void MatchesCanonicallyEquivalentLabels()
    {
        var jump = new PageJump(["x", "Pre\u0301face"]);
        Assert.Equal(1, jump.Resolve("Pr\u00E9face"));
        Assert.Equal(1, jump.Resolve("PR\u00C9FACE"));
    }

    [Fact]
    public void FoldsLettersThatChangeLength()
    {
        var jump = new PageJump(["x", "\uFB01g-1", "Stra\u00DFe", "\u03C3\u03BF\u03C2"]);
        Assert.Equal(1, jump.Resolve("FIG 1"));
        Assert.Equal(2, jump.Resolve("STRASSE"));
        Assert.Equal(3, jump.Resolve("\u03A3\u039F\u03A3"));
    }

    [Theory]
    [InlineData("99999999999999999999")]
    [InlineData("4294967297")]
    [InlineData("1\0")]
    [InlineData("1,0")]
    [InlineData("\u0661")] // an Arabic-Indic one
    public void OnlyPlainNumbersThatFitAreNumbers(string input) => Assert.Null(fourPages.Resolve(input));

    [Fact]
    public void ReadsASignAndLeadingZerosAsSwiftDoes()
    {
        Assert.Equal(1, fourPages.Resolve("+2"));
        Assert.Equal(1, fourPages.Resolve("002"));
    }

    [Fact]
    public void LabelsThatAreNotValidTextDoNotThrow()
    {
        var jump = new PageJump(["\uD800", "\uFFFE", "A\uDC00"]);
        Assert.Equal(1, jump.Resolve("\uFFFE"));
        Assert.Equal(2, jump.Resolve("a\uDC00"));
    }

    [Fact]
    public void IgnoresTheCurrentCulture()
    {
        var previous = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = new CultureInfo("tr-TR");
        try
        {
            Assert.Equal(1, new PageJump(["x", "i"]).Resolve("I"));
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }
}
