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

    private static uint Under(uint color, Veil veil)
    {
        return Mix(16, veil.Red) | Mix(8, veil.Green) | Mix(0, veil.Blue);
        uint Mix(int shift, byte over) => (uint)Math.Round(((color >> shift & 255) * (255 - veil.Alpha) + over * veil.Alpha) / 255.0) << shift;
    }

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
