using System.Diagnostics;
using System.Text;
using Glassine.Core;

namespace Glassine.Pdf.Tests;

public class PostProcessorTests
{
    /// <summary>A PDF of these objects, numbered from 1, the first of which is the catalog.</summary>
    private static byte[] Build(params string[] objects)
    {
        var file = new StringBuilder("%PDF-1.4\n");
        var offsets = new List<int>();
        for (int index = 0; index < objects.Length; index++)
        {
            offsets.Add(file.Length);
            file.Append($"{index + 1} 0 obj\n{objects[index]}\nendobj\n");
        }
        int table = file.Length;
        file.Append($"xref\n0 {objects.Length + 1}\n0000000000 65535 f \n");
        foreach (int offset in offsets) file.Append($"{offset:0000000000} 00000 n \n");
        file.Append($"trailer\n<< /Size {objects.Length + 1} /Root 1 0 R >>\nstartxref\n{table}\n%%EOF");
        return Encoding.Latin1.GetBytes(file.ToString());
    }

    private const string Letter = "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Resources << >>";

    /// <summary>Two pages, the first with these link annotations.</summary>
    internal static byte[] Linked(string catalog, string annotations, params string[] more) => Build(
    [
        $"<< /Type /Catalog /Pages 2 0 R {catalog} >>",
        "<< /Type /Pages /Count 2 /Kids [3 0 R 4 0 R] >>",
        $"{Letter} /Annots {annotations} >>",
        $"{Letter} >>",
        .. more,
    ]);

    private static string Link(string where) => $"<< /Type /Annot /Subtype /Link /Rect [72 700 172 712] {where} >>";

    private static PdfPoint Shift(int page, PdfPoint at) => new(at.X + 72, at.Y - 50 - page);

    private static PdfDestination?[] Targets(byte[] file)
    {
        using var document = PdfDocument.Open(file);
        return [.. document.Pages[0].ReadLinks().Select(link => link.Target.Destination)];
    }

    private static List<(int Depth, string Title, PdfDestination? Place, bool IsOpen)> Outline(byte[] file)
    {
        var all = new List<(int, string, PdfDestination?, bool)>();
        using var document = PdfDocument.Open(file);
        Visit(document.ReadOutline(), 0);
        return all;

        void Visit(IReadOnlyList<PdfOutlineItem> items, int depth)
        {
            foreach (var item in items)
            {
                all.Add((depth, item.Title, item.Target.Destination, item.IsOpen));
                Visit(item.Children, depth + 1);
            }
        }
    }

    /// <summary>qpdf reads the file by the letter of the standard. Where it is not installed there is only PDFium's word.</summary>
    internal static void CheckWithQpdf(byte[] file)
    {
        using var scratch = new ScratchFolder();
        File.WriteAllBytes(scratch.File("file.pdf"), file);
        Process qpdf;
        try
        {
            qpdf = Process.Start(new ProcessStartInfo("qpdf", ["--check", scratch.File("file.pdf")]) { RedirectStandardOutput = true, RedirectStandardError = true })!;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return;
        }
        using (qpdf)
        {
            string said = qpdf.StandardOutput.ReadToEnd() + qpdf.StandardError.ReadToEnd();
            qpdf.WaitForExit();
            Assert.True(qpdf.ExitCode == 0, said);
        }
    }

    // The outline

    private static readonly PdfOutlineEntry[] Chapters =
    [
        new(1, "One (first) \\ last", new(0, 0, 700)),
        new(3, "Straight to three", new(0, 0, 650.5)),
        new(2, "Tides – 潮汐 \U0001F6A2", new(1, 0, 600)),
        new(3, "Under two", new(1, 0, 500)),
        new(1, "", new(1, null, null)),
        new(2, "Tab\there", new(1, 0, 90.1234)),
    ];

    [Fact]
    public void AnOutlineIsNestedAsOnTheMac()
    {
        byte[] original = Fixture.Bytes("columns");
        var result = PdfPostProcessor.Finish(original, Chapters);
        Assert.True(result.IsChanged);
        Assert.Null(result.Problem);
        Assert.True(result.Bytes.AsSpan().StartsWith(original));
        CheckWithQpdf(result.Bytes);
        Assert.Equal(
        [
            (0, Chapters[0].Title, Chapters[0].Destination, false),
            (1, Chapters[1].Title, Chapters[1].Destination, false),
            (1, Chapters[2].Title, Chapters[2].Destination, false),
            (2, Chapters[3].Title, Chapters[3].Destination, false),
            (0, "", new PdfDestination(1), false),
            (1, "Tab here", new PdfDestination(1, 0, 90.123), false), // PDFium shows control characters as spaces
        ], Outline(result.Bytes).Select(item => (item.Depth, item.Title, Rounded(item.Place), item.IsOpen)));

        static PdfDestination? Rounded(PdfDestination? place) =>
            place is { Y: { } y } known ? known with { Y = Math.Round(y, 3) } : place;
    }

    [Fact]
    public void AnOutlineReplacesTheOneThereWasAndTheRestStays()
    {
        byte[] original = Fixture.Bytes("almanac");
        var result = PdfPostProcessor.Finish(original, [new(1, "Only this", new(2, 0, 100))]);
        Assert.Null(result.Problem);
        CheckWithQpdf(result.Bytes);
        Assert.Equal([(0, "Only this", new PdfDestination(2, 0, 100), false)], Outline(result.Bytes));
        using var before = PdfDocument.Open(original);
        using var after = PdfDocument.Open(result.Bytes);
        Assert.Equal(before.ReadMetadata(), after.ReadMetadata());
        Assert.Equal(before.ReadNamedDestinations(), after.ReadNamedDestinations());
        Assert.Equal(before.Pages.Select(page => page.Text.Text), after.Pages.Select(page => page.Text.Text));
        // PDFium can write the file again with nothing lost.
        Assert.Equal(Outline(result.Bytes), Outline(after.ToBytes()));
    }

    [Fact]
    public void AnOutlineOfThousands()
    {
        var many = Enumerable.Range(0, 5000).Select(n => new PdfOutlineEntry(1 + n % 6, $"Heading {n}", new(n % 2, 0, n % 700))).ToList();
        var result = PdfPostProcessor.Finish(Fixture.Bytes("columns"), many);
        Assert.Null(result.Problem);
        Assert.Equal(many.Select(entry => (entry.Title, entry.Level - 1, (PdfDestination?)entry.Destination)),
            Outline(result.Bytes).Select(item => (item.Title, item.Depth, item.Place)));
    }

    // Links

    public static TheoryData<string, byte[]> WaysToLink => new()
    {
        { "a dictionary of names", Linked("/Dests << /caf#C3#A9 [4 0 R /XYZ 10 700 0] /other [3 0 R /XYZ 10 600 0] >>",
            $"[{Link("/Dest /caf#C3#A9")} {Link("/Dest /other")}]") },
        { "the same, all by reference", Linked("/Dests 5 0 R", "6 0 R",
            "<< /first 7 0 R /second << /D 8 0 R >> >>", "[9 0 R 10 0 R]", "[4 0 R /XYZ 10 700 0]", "[3 0 R /XYZ 10 600 0]",
            Link("/Dest /first"), Link("/Dest /second")) },
        { "a tree of names", Linked("/Names << /Dests 5 0 R >>", $"[{Link("/Dest (first)")} {Link("/A << /S /GoTo /D (second) >>")}]",
            "<< /Kids [6 0 R 7 0 R] >>", "<< /Limits [(first) (first)] /Names [(first) [4 0 R /XYZ 10 700 0]] >>",
            "<< /Limits [(second) (second)] /Names [(second) << /D [3 0 R /XYZ 10 600 0] >>] >>") },
        { "places of their own", Linked("", $"[{Link("/Dest [4 0 R /XYZ 10 700 0]")} {Link("/A 5 0 R")}]",
            "<< /S /GoTo /D [3 0 R /XYZ 10 600 0] >>") },
    };

    [Theory, MemberData(nameof(WaysToLink))]
    public void EveryKindOfInternalLinkIsMoved(string name, byte[] file)
    {
        Assert.NotEmpty(name);
        Assert.Equal([new(1, 10, 700), new(0, 10, 600)], Targets(file));
        var result = PdfPostProcessor.Finish(file, [], Shift);
        Assert.Null(result.Problem);
        CheckWithQpdf(result.Bytes);
        Assert.Equal([new(1, 82, 649), new(0, 82, 550)], Targets(result.Bytes));
        // The names still work after PDFium has written the file.
        using var document = PdfDocument.Open(result.Bytes);
        Assert.Equal([new(1, 82, 649), new(0, 82, 550)], Targets(document.ToBytes()));
    }

    [Fact]
    public void APlaceSharedByLinksIsMovedOnce()
    {
        byte[] file = Linked("/Dests << /a 5 0 R /b 5 0 R >>", $"[{Link("/Dest 5 0 R")} {Link("/Dest /a")} {Link("/Dest /b")}]", "[4 0 R /XYZ 10 700 0]");
        Assert.All(Targets(PdfPostProcessor.Finish(file, [], Shift).Bytes), place => Assert.Equal(new PdfDestination(1, 82, 649), place));
    }

    [Fact]
    public void WhatHasNoPointIsLeftAlone()
    {
        byte[] file = Linked("", $"[{Link("/Dest [4 0 R /Fit]")} {Link("/Dest [4 0 R /XYZ null null null]")} {Link("/Dest /nowhere")} {Link("/A << /S /URI /URI (https://example.com/a) >>")} null 99 0 R]");
        var result = PdfPostProcessor.Finish(file, [], Shift);
        Assert.Null(result.Problem);
        Assert.Equal(Targets(file), Targets(result.Bytes));

        byte[] plain = Fixture.Bytes("columns");
        var untouched = PdfPostProcessor.Finish(plain, [], Shift);
        Assert.Equal((false, null), (untouched.IsChanged, untouched.Problem));
        Assert.Same(plain, untouched.Bytes);
    }

    // Files it should not touch

    private static void LeftAlone(byte[] file)
    {
        byte[] before = file.ToArray();
        var result = PdfPostProcessor.Finish(file, Chapters, Shift);
        Assert.NotNull(result.Problem);
        Assert.False(result.IsChanged);
        Assert.Same(file, result.Bytes);
        Assert.Equal(before, file);
    }

    [Theory]
    [InlineData("damaged")]
    [InlineData("locked")]
    [InlineData("compressed")]
    public void AFileInAnotherFormIsLeftAlone(string name) => LeftAlone(Fixture.Bytes(name));

    [Fact]
    public void ADamagedFileIsLeftAlone()
    {
        byte[] good = Linked("", "[]");
        string text = Encoding.Latin1.GetString(good);
        LeftAlone([]);
        LeftAlone([.. "junk\n"u8, .. good]);
        LeftAlone(good[..^20]);
        foreach (var (from, to) in new[]
        {
            ("2 0 obj", "7 0 obj"), ("/Pages 2 0 R", "/Pages 9 0 R"), ("/Kids [3 0 R 4 0 R]", "/Kids [3 0 R 2 0 R]"),
            ("[3 0 R 4 0 R]", "[3 0 R 4 0 R"), ("/Size 5", "/Size 5 /Prev 9"), ("xref\n0 5", "xref\n0 9"), ("%%EOF", "startxref 7"),
            ("/Size 5", "/Size 5 /XRefStm 9"), ("[0 0 612 792] ", "[0 0 612 (792] "), ("/Root 1 0 R", "/Root 3 0 R"),
        })
        {
            Assert.Contains(from, text);
            LeftAlone(Encoding.Latin1.GetBytes(text.Replace(from, to)));
        }
        LeftAlone(Linked("", new string('[', 5000)));
        // A page that is not there.
        Assert.NotNull(PdfPostProcessor.Finish(good, [new(1, "Beyond", new(2))]).Problem);
    }

    /// <summary>Whatever is wrong with a file, it is either left alone or comes out as a PDF with its pages.</summary>
    [Fact]
    public void AnyDamageEndsWell()
    {
        var random = new Random(20260203);
        byte[] good = Linked("/Dests 5 0 R /Names << /Dests << /Names [(x) [4 0 R /XYZ 1 2 0]] >> >>", $"[{Link("/Dest /first")} 6 0 R]",
            "<< /first [4 0 R /XYZ 10 700 0] >>", Link("/A << /S /GoTo /D [3 0 R /XYZ 10 600 0] >>"));
        int changed = 0;
        for (int turn = 0; turn < 4000; turn++)
        {
            byte[] file = good.ToArray();
            for (int hit = random.Next(1, 4); hit > 0; hit--) file[random.Next(file.Length)] = (byte)" 0123456789<>[]()/R\nnull%-."[random.Next(27)];
            if (turn % 10 == 0) file = file[..random.Next(file.Length)];
            var result = PdfPostProcessor.Finish(file, Chapters, Shift);
            Assert.Equal(result.IsChanged, result.Problem is null);
            if (!result.IsChanged)
            {
                Assert.Same(file, result.Bytes);
                continue;
            }
            changed++;
            Assert.Equal(Chapters.Length, Outline(result.Bytes).Count);
        }
        Assert.InRange(changed, 100, 3900); // both outcomes were tried
    }

    // What Preview needs to read a file of Chromium's.

    private static string Map(string entries) => $"/CIDInit /ProcSet findresource begin\nbegincmap\n{entries}\nendcmap\nend";

    private static string Stream(string content, string more = "") => $"<< /Length {content.Length} {more}>>\nstream\n{content}\nendstream";

    /// <summary>One font with a map and a descriptor; objects 5, 6 and 7.</summary>
    private static byte[] Lettered(string kind, string map, string catalog = "") => Linked(catalog, "[]",
        $"<< /Type /Font /Subtype /{kind} /ToUnicode 6 0 R /FontDescriptor 7 0 R >>", map, "<< /Type /FontDescriptor /FontName /AAAAAA+Sample >>");

    private static (string Map, bool HasDescriptor) Font(byte[] file)
    {
        var objects = new PdfObjectFile(file);
        var font = (PdfDictionary)objects.Object(new PdfReference(5, 0))!.Value;
        return (Encoding.Latin1.GetString(objects.Content(objects.Object(font["ToUnicode"])!, 10_000)!), font["FontDescriptor"] is not null);
    }

    [Theory]
    [InlineData("2 beginbfchar\n<01A5> <FB03>\n<0003> <0020>\nendbfchar", "2 beginbfchar\n<01A5> <006600660069>\n<0003> <0020>\nendbfchar")]
    [InlineData("1 beginbfrange\n<10> <12> <FB00>\nendbfrange", "1 beginbfrange\n<10> <12> [<00660066> <00660069> <0066006C>]\nendbfrange")]
    [InlineData("1 beginbfrange\n<10> <11> <FAFF>\nendbfrange", "1 beginbfrange\n<10> <11> [<FAFF> <00660066>]\nendbfrange")]
    public void JoinedLettersAreWrittenOut(string before, string after)
    {
        byte[] file = Lettered("Type0", Stream(Map(before)));
        var result = PdfPostProcessor.Finish(file, [], mendText: true);
        Assert.Null(result.Problem);
        Assert.True(result.IsChanged);
        Assert.Equal((Map(after), true), Font(result.Bytes));
        CheckWithQpdf(result.Bytes);
    }

    [Theory]
    [InlineData("Type3", "<03> <0020>", "", false)]
    [InlineData("Type3", "<F3> <00A3>", "", true)] // without a space it needs its descriptor
    [InlineData("Type0", "<03> <0020>", "", true)]
    [InlineData("Type3", "<03> <0020>", "/MarkInfo << /Marked true >>", true)]
    public void AVariableFontWithASpaceLosesItsDescriptor(string kind, string entry, string catalog, bool keeps)
    {
        byte[] file = Lettered(kind, Stream(Map($"1 beginbfchar\n{entry}\nendbfchar")), catalog);
        var result = PdfPostProcessor.Finish(file, [], mendText: true);
        Assert.Null(result.Problem);
        Assert.Equal(!keeps, result.IsChanged);
        Assert.Equal(keeps, Font(result.Bytes).HasDescriptor);
        if (keeps) Assert.Same(file, result.Bytes);
    }

    [Theory]
    [InlineData("<< /Length 9999 >>\nstream\n1 beginbfchar <03> <FB03> endbfchar\nendstream")]
    [InlineData("<< /Length 35 /Filter /FlateDecode >>\nstream\n1 beginbfchar <03> <FB03> endbfchar\nendstream")]
    [InlineData("<< /Length 35 /Filter /LZWDecode >>\nstream\n1 beginbfchar <03> <FB03> endbfchar\nendstream")]
    [InlineData("<< /Length 9 0 R >>\nstream\n1 beginbfchar <03> <FB03> endbfchar\nendstream")]
    [InlineData("(not a stream)")]
    public void AMapThatCannotBeReadIsLeftAlone(string map)
    {
        byte[] file = Lettered("Type3", map);
        Assert.Same(file, PdfPostProcessor.Finish(file, [], mendText: true).Bytes);
    }

    [Fact]
    public void TextIsLeftAloneUnlessAskedFor()
    {
        byte[] file = Lettered("Type3", Stream(Map("1 beginbfchar\n<03> <0020>\nendbfchar")));
        Assert.Same(file, PdfPostProcessor.Finish(file, []).Bytes);
    }
}
