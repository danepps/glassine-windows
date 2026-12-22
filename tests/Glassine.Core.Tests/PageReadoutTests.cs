using System.Globalization;
using LabelRange = Glassine.Core.PageReadout.LabelRange;

namespace Glassine.Core.Tests;

public class PageReadoutTests
{
    /// <summary>A label of its own leads; the physical place follows in brackets.</summary>
    [Fact]
    public void Labelled()
    {
        var text = PageReadout.Text(1, 20, "ii");
        Assert.Equal(new PageReadout.Readout("", "ii", " (2 of 20)", IsLabelled: true), text);
        Assert.Equal("ii (2 of 20)", text.String);
        Assert.Equal("A-1 (3 of 4)", PageReadout.Text(2, 4, " A-1 ").String);
        // A numeric label offset from the physical page is still a label.
        Assert.Equal("1 (5 of 6)", PageReadout.Text(4, 6, "1").String);
    }

    /// <summary>No label, a blank one, or the page's own number keeps the plain readout.</summary>
    [Fact]
    public void Plain()
    {
        var expected = new PageReadout.Readout("Page ", "2", " of 20", IsLabelled: false);
        Assert.Equal(expected, PageReadout.Text(1, 20, null));
        Assert.Equal(expected, PageReadout.Text(1, 20, ""));
        Assert.Equal(expected, PageReadout.Text(1, 20, "  "));
        Assert.Equal(expected, PageReadout.Text(1, 20, "2"));
        Assert.Equal(expected, PageReadout.Text(1, 20, " 2 "));
        Assert.Equal("Page 2 of 20", expected.String);
    }

    /// <summary>Sizing samples: unchanged without labels, an allowance with them.</summary>
    [Fact]
    public void Sizing()
    {
        Assert.Equal(["Page 312 of 312"], PageReadout.SizingSamples(312, labelled: false));
        Assert.Equal(["Page 1 of 1"], PageReadout.SizingSamples(0, labelled: false));
        Assert.Equal(["Page 312 of 312", "XXVIII (312 of 312)"], PageReadout.SizingSamples(312, labelled: true));
    }

    /// <summary>One unit per character, so the arithmetic is visible.</summary>
    private static double Count(string text) => new StringInfo(text).LengthInTextElements;

    /// <summary>A label that fits is left alone.</summary>
    [Fact]
    public void Fits()
    {
        Assert.Equal("A-12", PageReadout.Fitted("A-12", 4, Count));
        Assert.Equal("", PageReadout.Fitted("", 0, Count));
    }

    /// <summary>A long label gives way in the middle, keeping both ends.</summary>
    [Fact]
    public void Shortened()
    {
        const string label = "Appendix Table S-12"; // 19 characters
        string fitted = PageReadout.Fitted(label, 9, Count);
        Assert.Equal("Appe\u2026S-12", fitted);
        Assert.Equal(9, Count(fitted));
        Assert.Equal(18, Count(PageReadout.Fitted(label, 18, Count)));
        Assert.Equal("A\u2026", PageReadout.Fitted(label, 2, Count));
        // No room at all: the ellipsis alone, never an overflowing label.
        Assert.Equal("\u2026", PageReadout.Fitted(label, 0, Count));
    }

    /// <summary>Shortening is measured, so wide characters cost more.</summary>
    [Fact]
    public void Measured()
    {
        static double Wide(string text) => text.Sum(c => c == 'W' ? 3 : 1);
        string fitted = PageReadout.Fitted("WWWWiiii", 7, Wide);
        Assert.True(Wide(fitted) <= 7);
        Assert.Equal("W\u2026i", fitted);
        // Counting characters instead would have kept six and overflowed.
        Assert.Equal("WWW\u2026iii", PageReadout.Fitted("WWWWiiii", 7, Count));
    }

    /// <summary>The field opens with the label when typing it back lands on this page.</summary>
    [Fact]
    public void PrefillLabel()
    {
        string[] labels = ["i", "ii", "A-1", "A-2"];
        var jump = new PageJump(labels);
        for (int index = 0; index < labels.Length; index++)
        {
            string prefill = PageReadout.Prefill(index, labels[index], jump);
            Assert.Equal(labels[index], prefill);
            Assert.Equal(index, jump.Resolve(prefill));
        }
    }

    /// <summary>A repeated label opens the later page with its number instead.</summary>
    [Fact]
    public void PrefillDuplicate()
    {
        var jump = new PageJump(["A-1", "A-2", "A-1", "A-2"]);
        Assert.Equal("A-1", PageReadout.Prefill(0, "A-1", jump));
        Assert.Equal("3", PageReadout.Prefill(2, "A-1", jump));
        Assert.Equal("4", PageReadout.Prefill(3, "A-2", jump));
        Assert.Equal(2, jump.Resolve("3"));
        Assert.Equal(3, jump.Resolve("4"));
    }

    /// <summary>A whole-number label opens with the label, which leads back to it.</summary>
    [Fact]
    public void PrefillNumeric()
    {
        // Front matter, then the body numbered from 1 again.
        var jump = new PageJump(["i", "ii", "1", "2", "3"]);
        Assert.Equal("1", PageReadout.Prefill(2, "1", jump));
        Assert.Equal("3", PageReadout.Prefill(4, "3", jump));
        Assert.Equal(2, jump.Resolve("1"));
        Assert.Equal(4, jump.Resolve("3"));
        Assert.Equal("ii", PageReadout.Prefill(1, "ii", jump));
        var late = new PageJump(["10", "11", "12"]);
        Assert.Equal("11", PageReadout.Prefill(1, "11", late));
        Assert.Equal(1, late.Resolve("11"));
    }

    /// <summary>Two parts numbered from 1: the second part's pages open with their number.</summary>
    [Fact]
    public void PrefillRestartedNumbering()
    {
        var jump = new PageJump(["1", "2", "1", "2"]);
        Assert.Equal("3", PageReadout.Prefill(2, "1", jump));
        Assert.Equal(2, jump.Resolve("3"));
        // The number can itself be an earlier page's label; the field treats
        // an unchanged prefill as staying put, so this cannot jump.
        var clash = new PageJump(["3", "A", "A"]);
        Assert.Equal("3", PageReadout.Prefill(2, "A", clash));
        Assert.Equal(0, clash.Resolve("3"));
    }

    /// <summary>No label worth showing: the number, as before.</summary>
    [Fact]
    public void PrefillPlain()
    {
        var jump = new PageJump([null, "2", ""]);
        Assert.Equal("1", PageReadout.Prefill(0, null, jump));
        Assert.Equal("2", PageReadout.Prefill(1, "2", jump));
        Assert.Equal("3", PageReadout.Prefill(2, "", jump));
    }

    /// <summary>Ranges that only restate the page numbers need no label read.</summary>
    [Fact]
    public void RestatingRanges()
    {
        Assert.True(PageReadout.OnlyRestatesPageNumbers([]));
        Assert.True(PageReadout.OnlyRestatesPageNumbers([new LabelRange(0, "D")]));
        Assert.True(PageReadout.OnlyRestatesPageNumbers([new LabelRange(0, "D"), new LabelRange(10, "D", FirstNumber: 11)]));
        // No style and no prefix labels every page with nothing.
        Assert.True(PageReadout.OnlyRestatesPageNumbers([new LabelRange(0, null)]));

        Assert.False(PageReadout.OnlyRestatesPageNumbers([new LabelRange(0, "r")]));
        Assert.False(PageReadout.OnlyRestatesPageNumbers([new LabelRange(0, "r"), new LabelRange(4, "D")]));
        Assert.False(PageReadout.OnlyRestatesPageNumbers([new LabelRange(0, "D", Prefix: "A-")]));
        Assert.False(PageReadout.OnlyRestatesPageNumbers([new LabelRange(0, null, Prefix: "Cover")]));
        Assert.False(PageReadout.OnlyRestatesPageNumbers([new LabelRange(0, "D", FirstNumber: 5)]));
    }

    // Where C# strings and numbers differ from Swift's

    /// <summary>Cutting between code units would leave half an emoji or drop an accent.</summary>
    [Fact]
    public void ShortensBetweenWholeCharacters() =>
        Assert.Equal("e\u0301👩‍🚀\u2026🌊", PageReadout.Fitted("e\u0301👩‍🚀abc🌊", 4, Count));

    [Fact]
    public void ARangeAtTheLargestPageDoesNotOverflow() =>
        Assert.False(new LabelRange(int.MaxValue, "D", FirstNumber: int.MinValue).RestatesPageNumbers);
}
