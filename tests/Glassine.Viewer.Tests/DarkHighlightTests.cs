using System.Text;
using System.Text.RegularExpressions;
using Glassine.Core;
using Glassine.Pdf;

namespace Glassine.Viewer.Tests;

/// <summary>Highlights on dark paper, by the colours they come out in.</summary>
public class DarkHighlightTests
{
    private const uint Amber = MarkColors.Current;

    public static TheoryData<DarkPaper> Papers => [.. Enum.GetValues<DarkPaper>()];

    private static double Linear(uint color, int shift) => DarkPaperLevels.LinearLight((color >> shift & 255) / 255.0);

    private static double Light(uint color) => 0.2126 * Linear(color, 16) + 0.7152 * Linear(color, 8) + 0.0722 * Linear(color, 0);

    private static double Contrast(uint one, uint other) =>
        (Math.Max(Light(one), Light(other)) + 0.05) / (Math.Min(Light(one), Light(other)) + 0.05);

    /// <summary>How far apart two colours look: about 2 can just be told apart side by side, and 10 at a glance.</summary>
    private static double Apart(uint one, uint other)
    {
        var (a, b) = (Lab(one), Lab(other));
        return Math.Sqrt(Math.Pow(a.L - b.L, 2) + Math.Pow(a.A - b.A, 2) + Math.Pow(a.B - b.B, 2));

        static (double L, double A, double B) Lab(uint color)
        {
            double r = Linear(color, 16), g = Linear(color, 8), b = Linear(color, 0);
            double x = F((0.4124 * r + 0.3576 * g + 0.1805 * b) / 0.95047), y = F(0.2126 * r + 0.7152 * g + 0.0722 * b), z = F((0.0193 * r + 0.1192 * g + 0.9505 * b) / 1.08883);
            return (116 * y - 16, 500 * (x - y), 200 * (y - z));
        }

        static double F(double t) => t > 0.008856 ? Math.Cbrt(t) : 7.787 * t + 16 / 116.0;
    }

    private static uint Under(uint color, params IEnumerable<Veil> veils) => veils.Aggregate(color, (under, veil) => veil.Over(under));

    /// <summary>In every order. Which of two marks is uppermost depends on which was there first.</summary>
    private static IEnumerable<Veil[]> Orders(Veil[] veils) => veils.Length < 2 ? [veils]
        : veils.Index().SelectMany(first => Orders([.. veils[..first.Index], .. veils[(first.Index + 1)..]]).Select(rest => (Veil[])[first.Item, .. rest]));

    /// <summary>What a highlight can be marked with; all of it goes under the letters. The current match is one that is also ringed.</summary>
    private static (string Name, Veil[] Ground, Veil[] Marks)[] States(MarkColors marks) =>
    [
        ("plain", [], []),
        ("selected", [], [marks.Selection]),
        ("found", [marks.MatchOnHighlight], [marks.Match]),
        ("current", [marks.MatchOnHighlight], [marks.Match, marks.Ring]),
        ("found and selected", [marks.MatchOnHighlight], [marks.Match, marks.Selection]),
        ("current and selected", [marks.MatchOnHighlight], [marks.Match, marks.Ring, marks.Selection]),
    ];

    private static uint Ink(DarkPaper paper) => new DarkPixels(paper).Apply(0);

    /// <summary>4.5 to 1, as the accessibility rules have it.</summary>
    [Theory, MemberData(nameof(Papers))]
    public void LettersCanBeReadOnEveryHighlight(DarkPaper paper)
    {
        uint blank = ViewerDocument.PaperColor(paper);
        foreach (var color in HighlightColor.All)
        {
            uint tint = DarkHighlight.On(color.Color, paper);
            Assert.True(Contrast(Ink(paper), tint) >= 4.5, $"{color.Title}, {tint:X6}: {Contrast(Ink(paper), tint):0.00}");
            Assert.True(Contrast(tint, blank) >= 2, $"{color.Title}, {tint:X6}, hardly shows: {Contrast(tint, blank):0.00}");
        }
    }

    [Theory, MemberData(nameof(Papers))]
    public void HighlightsAreToldFromEachOtherAndFromWhatIsSelectedAndFound(DarkPaper paper)
    {
        uint blank = ViewerDocument.PaperColor(paper);
        var marks = MarkColors.On(paper);
        uint[] tints = [.. HighlightColor.All.Select(color => DarkHighlight.On(color.Color, paper))];
        foreach (var (index, tint) in tints.Index())
        {
            foreach (uint other in tints[(index + 1)..]) Assert.True(Apart(tint, other) > 30, $"{tint:X6} and {other:X6}: {Apart(tint, other):0}");
            foreach (var veil in (Veil[])[marks.Selection, marks.Match])
            {
                Assert.True(Apart(tint, Under(blank, veil)) > 10, $"{tint:X6} and {veil} on paper: {Apart(tint, Under(blank, veil)):0}");
                Assert.True(Apart(tint, Under(tint, veil)) > 10, $"{tint:X6} and itself under {veil}: {Apart(tint, Under(tint, veil)):0}");
            }
            // The ring needs 3 to 1 by the same rules, but it is also two pixels of another hue.
            Assert.True(Contrast(Amber, tint) >= 2 && Apart(Amber, tint) > 40, $"{tint:X6} and the ring: {Contrast(Amber, tint):0.00}, {Apart(Amber, tint):0}");
        }
    }

    /// <summary>What another program chose is as easy to read, though a deep blue comes out as it can.</summary>
    [Theory, MemberData(nameof(Papers))]
    public void SoAreColoursOfOtherPrograms(DarkPaper paper)
    {
        for (int r = 0; r <= 255; r += 51)
            for (int g = 0; g <= 255; g += 51)
                for (int b = 0; b <= 255; b += 51)
                {
                    uint tint = DarkHighlight.On(new((byte)r, (byte)g, (byte)b), paper);
                    Assert.True(Contrast(Ink(paper), tint) >= 4.5, $"{r}, {g}, {b}: {tint:X6}");
                }
    }

    /// <summary>4.5 to 1 again, however a highlight is marked; by itself it keeps its 5, less the rounding.</summary>
    [Theory, MemberData(nameof(Papers))]
    public void LettersCanBeReadOnEveryHighlightHoweverItIsMarked(DarkPaper paper)
    {
        foreach (var color in HighlightColor.All)
            foreach (var (name, ground, marks) in States(MarkColors.On(paper)))
                foreach (var order in Orders(marks))
                {
                    uint under = Under(DarkHighlight.On(color.Color, paper), [.. ground, .. order]);
                    Assert.True(Contrast(Ink(paper), under) >= (marks.Length == 0 ? 4.9 : 4.5), $"{color.Title}, {name}, {under:X6}: {Contrast(Ink(paper), under):0.00}");
                }
    }

    /// <summary>Here the marks lie over the letters, too.</summary>
    [Theory, MemberData(nameof(Papers))]
    public void LettersCanBeReadOnBarePaperSelectedOrFoundOrCurrent(DarkPaper paper)
    {
        uint blank = ViewerDocument.PaperColor(paper);
        var marks = MarkColors.On(paper);
        foreach (var veils in (Veil[][])[[marks.Selection], [marks.Match], [marks.Match, marks.Ring], [marks.Ring, marks.Match]])
        {
            double contrast = Contrast(Under(Ink(paper), veils), Under(blank, veils));
            Assert.True(contrast >= 4.5, $"{string.Join(", ", veils)}: {contrast:0.00}");
        }
    }

    [Theory, MemberData(nameof(Papers))]
    public void WhatIsMarkedOnAHighlightIsToldFromTheRestOfIt(DarkPaper paper)
    {
        var marks = MarkColors.On(paper);
        uint[] tints = [.. HighlightColor.All.Select(color => DarkHighlight.On(color.Color, paper))];
        foreach (uint tint in tints)
        {
            uint selected = Under(tint, marks.Selection), found = Under(tint, marks.MatchOnHighlight, marks.Match);
            Assert.True(Apart(tint, selected) > 25, $"{tint:X6} selected, {selected:X6}: {Apart(tint, selected):0}");
            Assert.True(Apart(selected, found) > 30, $"{selected:X6} selected and {found:X6} found: {Apart(selected, found):0}");
            // Green is the closest. A match can also lie next to a highlight of another colour.
            foreach (uint other in tints) Assert.True(Apart(other, found) > 17, $"{other:X6} and {tint:X6} found, {found:X6}: {Apart(other, found):0}");
            foreach (var order in Orders([marks.Match, marks.Selection]))
            {
                uint both = Under(tint, [marks.MatchOnHighlight, .. order]);
                Assert.True(Apart(both, selected) > 10 && Apart(both, found) > 20, $"{both:X6}, found and selected: {Apart(both, selected):0}, {Apart(both, found):0}");
            }
        }
    }

    /// <summary>The Mac's colours, as they were before dark paper had its own.</summary>
    [Fact]
    public void OnWhitePaperTheMarksAreTheMacs() =>
        Assert.Equal(new(new(76, 0, 121, 255), new(89, 52, 199, 89), new(31, 255, 166, 20), default), MarkColors.On(null));

    /// <summary>With nothing between them, a tile and its letters come to the tile in one piece. With a mark there, only the ground takes its colour.</summary>
    [Theory, MemberData(nameof(Papers))]
    public void TheLettersOnHighlightsLieOverTheMarks(DarkPaper paper)
    {
        using var copy = new Copy();
        foreach (var color in HighlightColor.All)
        {
            var made = Assert.Single(copy.Edits.Add(copy.Selection("harbour board"), color.Color, AnnotationAuthor.NoName));
            foreach (double scale in (double[])[1, 1.37, 3])
            {
                var key = new TileKey(0, 0, 0, new(scale, paper));
                byte[] whole = new byte[TilePlan.TileBytes], below = new byte[TilePlan.TileBytes], above = new byte[TilePlan.TileBytes];
                Array.Fill(above, (byte)7); // what was in a buffer before
                Assert.False(copy.Document.Draw(key, whole));
                Assert.True(copy.Document.Draw(key, below, above));
                var area = copy.Document.Pdf.Pages[0].Geometry.ToDisplay(made.Rects[0]);
                uint tint = DarkHighlight.On(color.Color, paper), ink = Ink(paper);
                var mark = MarkColors.On(paper).Selection;
                int letters = 0;
                for (int at = 0; at < whole.Length; at += 4)
                {
                    uint one = BitConverter.ToUInt32(whole, at), ground = BitConverter.ToUInt32(below, at), letter = BitConverter.ToUInt32(above, at);
                    uint both = Laid(letter, ground);
                    for (int shift = 0; shift < 24; shift += 8)
                    {
                        Assert.InRange((int)(both >> shift & 255) - (int)(one >> shift & 255), -1, 1);
                        Assert.True((letter >> shift & 255) <= letter >> 24, $"{letter:X8} is not a premultiplied colour");
                    }
                    Assert.Equal(one >> 24, ground >> 24);
                    if (letter == 0) continue;
                    double x = at / 4 % TilePlan.TileSize / scale, y = at / 4 / TilePlan.TileSize / scale;
                    double pixel = 1 / scale; // letters of the lines above and below are not taken, even in part
                    Assert.True(x > area.MinX - pixel && x < area.MaxX + pixel && y > area.MinY - pixel && y < area.MaxY + pixel, $"a letter at {x:0.0}, {y:0.0}");
                    if ((one & 0xFF_FFFF) != ink) continue;
                    letters++;
                    uint marked = Laid(letter, Under(ground & 0xFF_FFFF, mark)), wanted = Under(tint, mark);
                    Assert.True(Apart(ink, marked) < 2, $"{marked:X6}, not {ink:X6}");
                    Assert.True(Apart(ground & 0xFF_FFFF, tint) < 2 && Contrast(marked, wanted) >= 4.5);
                }
                if (scale == 3) Assert.True(letters > 50, $"{letters} pixels of ink"); // smaller ones have none that is only ink
            }
            copy.Edits.Undo();
        }

        static uint Laid(uint letter, uint ground)
        {
            return Channel(16) | Channel(8) | Channel(0);
            uint Channel(int shift) => (uint)Math.Min(255, (letter >> shift & 255) + Math.Round((ground >> shift & 255) * (255 - (letter >> 24)) / 255.0)) << shift;
        }
    }

    /// <summary>Where nothing is tinted, tiles are in one piece, as they were.</summary>
    [Fact]
    public void OtherTilesAreInOnePiece()
    {
        using var copy = new Copy();
        byte[] tile = new byte[TilePlan.TileBytes], letters = new byte[TilePlan.TileBytes];
        Assert.False(copy.Document.Draw(new(0, 0, 0, new(1, DarkPaper.Gray)), tile, letters));
        copy.Mark("harbour board");
        Assert.False(copy.Document.Draw(new(0, 0, 0, new(1, null)), tile, letters));
        Assert.All(letters, level => Assert.Equal(0, level));
        Assert.Single(copy.Document.TintedOn(0));
        copy.Edits.Undo();
        copy.Edits.Add(copy.Selection("harbour board"), new(200, 200, 200), AnnotationAuthor.NoName);
        Assert.Empty(copy.Document.TintedOn(0));
    }

    /// <summary>The page as it is drawn: the tint around the letters, the letters as light as elsewhere, and nothing changed beside them.</summary>
    [Theory, MemberData(nameof(Papers))]
    public void ATileHasTheTintAndItsLettersStayAsTheyWere(DarkPaper paper)
    {
        using var copy = new Copy();
        const double scale = 3;
        var before = Drawn(copy.Document, scale, paper);
        foreach (var color in HighlightColor.All)
        {
            var made = Assert.Single(copy.Edits.Add(copy.Selection("harbour board"), color.Color, AnnotationAuthor.NoName));
            var after = Drawn(copy.Document, scale, paper);
            var rect = copy.Document.Pdf.Pages[0].Geometry.ToDisplay(made.Rects[0]);
            uint tint = DarkHighlight.On(color.Color, paper), blank = ViewerDocument.PaperColor(paper), ink = Ink(paper);
            int papers = 0, inks = 0;
            foreach (var ((x, y), was) in before)
            {
                uint now = after[(x, y)];
                bool inside = x > rect.MinX * scale + 1 && x < rect.MaxX * scale - 2 && y > rect.MinY * scale + 1 && y < rect.MaxY * scale - 2;
                bool outside = x < rect.MinX * scale - 2 || x > rect.MaxX * scale + 2 || y < rect.MinY * scale - 2 || y > rect.MaxY * scale + 2;
                if (outside) Assert.Equal(was, now);
                if (!inside) continue;
                if (was == blank)
                {
                    Assert.True(Apart(tint, now) < 2, $"{now:X6} at {x}, {y}, not {tint:X6}");
                    papers++;
                }
                else if (was == ink)
                {
                    Assert.True(Apart(ink, now) < 2, $"{now:X6} at {x}, {y}, not {ink:X6}");
                    inks++;
                }
                else Assert.InRange(Light(now), Light(tint) - 0.01, Light(ink) + 0.01);
            }
            Assert.True(papers > 500 && inks > 50, $"{papers} of paper and {inks} of ink");
            copy.Edits.Undo();
        }
    }

    /// <summary>How the page is drawn is no part of the file.</summary>
    [Fact]
    public void DrawingChangesNothingInTheFile()
    {
        using var copy = new Copy();
        var made = copy.Mark("harbour board");
        string before = Written();
        foreach (var paper in Enum.GetValues<DarkPaper>()) Drawn(copy.Document, 1, paper);
        Assert.Equal(before, Written());
        Assert.Equal(made.Color, Assert.Single(copy.Edits.ReadAll()).Annotation.Color);

        // Less the number that every writing of a PDF has of its own.
        string Written() => Regex.Replace(Encoding.Latin1.GetString(copy.Edits.ToBytes().Bytes), @"/ID\s*\[[^\]]*\]", "");
    }

    /// <summary>On white paper it is left to PDFium, as it was.</summary>
    [Fact]
    public void OnWhitePaperTheHighlightIsItsOwnColour()
    {
        using var copy = new Copy();
        var made = copy.Mark("harbour board");
        var rect = copy.Document.Pdf.Pages[0].Geometry.ToDisplay(made.Rects[0]);
        Assert.Equal(0xFFD400u, Drawn(copy.Document, 3, null)[((int)(rect.MinX * 3) + 2, (int)(rect.MinY * 3) + 2)]);
    }

    /// <summary>A highlight that cannot be told from grey is left as the filters make it.</summary>
    [Fact]
    public void AGreyHighlightIsNotTinted()
    {
        using var copy = new Copy();
        copy.Edits.Add(copy.Selection("harbour board"), new(200, 200, 200), AnnotationAuthor.NoName);
        var dark = new DarkPixels(DarkPaper.Gray);
        var (light, drawn) = (Drawn(copy.Document, 1, null), Drawn(copy.Document, 1, DarkPaper.Gray));
        Assert.Contains(0xC8C8C8u, light.Values);
        Assert.All(light, pixel => Assert.Equal(dark.Apply(pixel.Value), drawn[pixel.Key]));
    }

    /// <summary>The colours of the pixels of the first tile, by their place on the page.</summary>
    private static Dictionary<(int X, int Y), uint> Drawn(ViewerDocument document, double scale, DarkPaper? paper)
    {
        byte[] tile = new byte[TilePlan.TileBytes];
        document.Draw(new(0, 0, 0, new(scale, paper)), tile);
        Dictionary<(int, int), uint> pixels = [];
        for (int y = 0; y < TilePlan.TileSize; y++)
            for (int x = 0; x < TilePlan.TileSize; x++)
                pixels[(x, y)] = BitConverter.ToUInt32(tile, 4 * (y * TilePlan.TileSize + x)) & 0xFF_FFFF;
        return pixels;
    }
}
