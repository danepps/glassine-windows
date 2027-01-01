using Glassine.Core;
using Glassine.Pdf;

namespace Glassine.Viewer.Tests;

/// <summary>What leaves the app: exported files, and pages on paper.</summary>
public class OutputTests
{
    private static readonly PrintPaper letter = new(612, 792, (18, 18, 576, 756)), onItsSide = new(792, 612, (18, 18, 756, 576));

    [Theory]
    [InlineData("memo.md", "memo")]
    [InlineData("memo.v2.markdown", "memo.v2")]
    [InlineData("chart.pdf", "chart copy")]
    public void AnExportIsNamedAfterItsDocument(string document, string name) => Assert.Equal(name, PdfExport.SuggestedName(document));

    [Fact]
    public void TheDocumentItselfIsKnownByAnyOfItsNames()
    {
        var folder = Directory.CreateTempSubdirectory("glassine-viewer-");
        try
        {
            string path = Path.Combine(folder.FullName, "memo.pdf"), link = Path.Combine(folder.FullName, "link.pdf");
            File.WriteAllText(path, "x");
            Assert.True(PdfExport.IsDocument(path, path));
            Assert.True(PdfExport.IsDocument(Path.Combine(folder.FullName, "sub", "..", "MEMO.pdf"), path));
            Assert.False(PdfExport.IsDocument(Path.Combine(folder.FullName, "memo copy.pdf"), path));
            Assert.False(PdfExport.IsDocument(path, null));
            string real = Path.Combine(folder.FullName, "real"), alias = Path.Combine(folder.FullName, "alias");
            Directory.CreateDirectory(real);
            File.WriteAllText(Path.Combine(real, "memo.pdf"), "x");
            LinkFolder(alias, real);
            Assert.True(PdfExport.IsDocument(Path.Combine(alias, "memo.pdf"), Path.Combine(real, "memo.pdf")));
            Assert.True(PdfExport.IsDocument(Path.Combine(real, "memo.pdf"), Path.Combine(alias, "memo.pdf")));
            Assert.False(PdfExport.IsDocument(Path.Combine(alias, "memo.pdf"), path));
            Assert.False(PdfExport.IsDocument(Path.Combine(alias, "new.pdf"), Path.Combine(real, "memo.pdf")));
            Directory.Delete(alias);
            if (OperatingSystem.IsWindows()) return; // where making a link takes a right that tests may not have
            File.CreateSymbolicLink(link, path);
            Assert.True(PdfExport.IsDocument(link, path));
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    /// <summary>On Windows by a junction, which anyone may make.</summary>
    private static void LinkFolder(string link, string target)
    {
        if (!OperatingSystem.IsWindows())
        {
            Directory.CreateSymbolicLink(link, target);
            return;
        }
        using var made = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", ["/c", "mklink", "/J", link, target]) { CreateNoWindow = true })!;
        made.WaitForExit();
        Assert.Equal(0, made.ExitCode);
    }

    [Fact]
    public async Task RecoveryThroughADirectoryAliasStillChecksTheOriginal()
    {
        using var copy = new Copy();
        string real = Directory.CreateDirectory(copy.In("real")).FullName, alias = copy.In("alias");
        string path = Path.Combine(real, "memo.pdf");
        File.Copy(copy.Path, path);
        LinkFolder(alias, real);
        using var shown = new ViewerDocument(PdfDocument.Open(path), "memo.pdf", file: new(path, FileStamp.Of(path)));
        Assert.Single(shown.Highlights.Add(copy.Selection("harbour board"), HighlightColor.Yellow.Color, AnnotationAuthor.NoName));
        File.AppendAllText(path, "\n% another revision\n");
        byte[] theirs = File.ReadAllBytes(path);
        await Assert.ThrowsAsync<FileChangedException>(() => shown.File!.SaveAsAsync(shown, Path.Combine(alias, "memo.pdf")));
        Assert.True(shown.Highlights.IsEdited);
        Assert.Equal(path, shown.Path);
        Assert.Equal(theirs, File.ReadAllBytes(path));
        Directory.Delete(alias);
    }

    [Fact]
    public void ExportedHighlightsCannotReplaceTheSourceByAnotherName()
    {
        using var copy = new Copy();
        string link = copy.In("alias.md"), target = copy.In("notes.md");
        const string markdown = "> A reader’s note — 港\n";
        byte[] original = File.ReadAllBytes(copy.Path);
        if (OperatingSystem.IsWindows())
        {
            using var made = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", ["/c", "mklink", "/H", link, copy.Path]) { CreateNoWindow = true })!;
            made.WaitForExit();
            Assert.Equal(0, made.ExitCode);
        }
        else File.CreateSymbolicLink(link, copy.Path);

        Assert.Throws<PdfException>(() => PdfExport.WriteHighlights(link, copy.Path, markdown));
        Assert.Throws<PdfException>(() => PdfExport.WriteCopy(link, copy.Path, [1, 2, 3]));
        Assert.Equal(original, File.ReadAllBytes(copy.Path));
        Assert.Equal(original, File.ReadAllBytes(link));
        File.WriteAllText(target, "old notes");
        PdfExport.WriteHighlights(target, copy.Path, markdown);
        Assert.Equal(System.Text.Encoding.UTF8.GetBytes(markdown), File.ReadAllBytes(target));
    }

    [Fact]
    public void AnUnchangedPdfLeavesAsTheBytesItCameIn()
    {
        using var copy = new Copy();
        byte[] original = File.ReadAllBytes(copy.Path);
        Assert.Equal(original, copy.Edits.Current());
        copy.Mark("harbour board");
        Assert.NotEqual(original, copy.Edits.Current());
        copy.Edits.Undo();
        Assert.Equal(original, copy.Edits.Current());
    }

    [Fact]
    public async Task AHighlightLeavesWithThePdfWhetherOrNotItIsSaved()
    {
        using var copy = new Copy();
        copy.Mark("harbour board");
        using (var unsaved = PdfDocument.Open(copy.Edits.Current())) Assert.Single(unsaved.ReadHighlights());
        await copy.Save();
        Assert.False(copy.Edits.IsEdited);
        using var saved = PdfDocument.Open(copy.Edits.Current());
        Assert.Single(saved.ReadHighlights());
    }

    [Fact]
    public void AProtectedPdfLeavesProtected()
    {
        using var document = new ViewerDocument(PdfDocument.Open(Fixture.Path("locked.pdf"), "reader"), "locked.pdf");
        Assert.Throws<PdfPasswordException>(() => PdfDocument.Open(document.Highlights.Current()));
        using var again = document.Pdf.OpenAgain(document.Highlights.Current()); // as printing does
        Assert.Equal(document.Pdf.PageCount, again.PageCount);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void OnlyAContinuousPageIsTypesetAgain(bool isContinuous)
    {
        using var pdf = PdfDocument.Open(Fixture.Path("almanac.pdf"));
        var look = MarkdownLook.Default with { IsContinuous = isContinuous };
        using var document = new ViewerDocument(pdf, "memo.md", source: new(look, "Could not add bookmarks.", isContinuous ? new("<body>Tides</body>", [], 1) : null));
        Assert.Equal("Could not add bookmarks.", document.Source!.Problem);
        Assert.Equal(isContinuous, document.NeedsPages);
        using var other = Fixture.Open("almanac.pdf");
        Assert.False(other.NeedsPages);
    }

    [Fact]
    public void PrintingIsOfferedForADocumentThatAllowsIt()
    {
        var model = new ReaderModel();
        Assert.False(model.CanPrint);
        using var document = Fixture.Open("almanac.pdf");
        model.Offer(document, canEdit: false, hasSelection: false);
        Assert.True(model.CanPrint);
        model.Offer(null, canEdit: false, hasSelection: false);
        Assert.False(model.CanPrint);
    }

    // Where PDFKit puts these pages on Letter paper, with the settings the Mac app gives it.

    [Fact]
    public void APageKeepsItsSizeInTheMiddleOfTheSheet()
    {
        Assert.Equal(new(false, 300 / 72.0, new(0, 0, 2550, 3300), 0, 0, 612, 792), PrintSheet.Place((612, 792), letter, 300, fits: false));
        Assert.Equal(new(false, 2, new(0, 0, 600, 800), 156, 196, 300, 400), PrintSheet.Place((300, 400), letter, 144, fits: false));
    }

    [Fact]
    public void APageLargerThanTheSheetIsCutToItsMiddle() =>
        Assert.Equal(new(false, 1, new(194, 304, 612, 792), 0, 0, 612, 792), PrintSheet.Place((1000, 1400), letter, 72, fits: false));

    [Fact]
    public void APageIsTurnedToLieAsTheSheetDoes()
    {
        Assert.Equal(new(true, 1, new(0, 0, 792, 612), 0, 0, 612, 792), PrintSheet.Place((792, 612), letter, 72, fits: false));
        Assert.Equal(new(true, 1, new(0, 0, 300, 400), 196, 156, 400, 300), PrintSheet.Place((300, 400), onItsSide, 72, fits: false));
        Assert.Equal(new(true, 1, new(304, 194, 792, 612), 0, 0, 612, 792), PrintSheet.Place((1400, 1000), letter, 72, fits: false));
        Assert.False(PrintSheet.Place((500, 500), onItsSide, 72, fits: false).IsTurned);
    }

    [Fact]
    public void AFittedPageFillsWhatThePrinterReaches()
    {
        var small = PrintSheet.Place((288, 300), letter, 72, fits: true);
        Assert.Equal((2.0, 18.0, 96.0, 576.0, 600.0), (small.Scale, small.Left, small.Top, small.Width, small.Height));
        var large = PrintSheet.Place((1512, 1152), letter, 72, fits: true);
        Assert.Equal(new(true, 0.5, new(0, 0, 756, 576), 18, 18, 576, 756), large);
    }

    [Fact]
    public void APosterIsDrawnMoreCoarselyThanThereIsMemoryFor()
    {
        var poster = PrintSheet.Place((2384, 3370), new(2384, 3370, (0, 0, 2384, 3370)), 300, fits: false);
        Assert.InRange(poster.Tile.Width * (double)poster.Tile.Height, 20e6, 24.1e6);
        Assert.Equal((2384.0, 3370.0), (Math.Round(poster.Width), Math.Round(poster.Height)));
    }

    [Fact]
    public void ATurnedPictureHasItsTopAlongTheLeft()
    {
        // 1 2 3        3 6
        // 4 5 6   to   2 5
        //              1 4
        byte[] turned = PrintSheet.Turned([.. new[] { 1, 2, 3, 4, 5, 6 }.SelectMany(BitConverter.GetBytes)], 3, 2);
        Assert.Equal([3, 6, 2, 5, 1, 4], Enumerable.Range(0, 6).Select(at => BitConverter.ToInt32(turned, 4 * at)));
    }

    /// <summary>On paper a page has its own colours, and its highlights, whatever paper the window shows it on.</summary>
    [Fact]
    public void ASheetHasThePageAndItsHighlights()
    {
        using var copy = new Copy();
        var page = copy.Document.Pdf.Pages[0];
        var sheet = PrintSheet.Place(copy.Document.PageSizes[0], letter, 72, fits: false);
        var (before, width, height) = sheet.Draw(page);
        Assert.Equal(4 * width * height, before.Length);
        Assert.Equal([255, 255, 255, 255], before[..4]);
        copy.Document.Draw(new(0, 0, 0, new(1, DarkPaper.Black)), new byte[TilePlan.TileBytes]);
        Assert.Equal(before, sheet.Draw(page).Pixels);
        copy.Mark("harbour board");
        byte[] marked = sheet.Draw(page).Pixels;
        Assert.Contains(Enumerable.Range(0, marked.Length / 4), at => marked[4 * at] < 150 && marked[4 * at + 2] > 220);
    }

    [Fact]
    public void ThePagesAskedForArePrintedInTheirOrder()
    {
        Assert.Equal([0, 1, 2], PrintRange.Pages([], 3));
        Assert.Equal([1, 2, 0], PrintRange.Pages([(2, 3), (1, 1)], 5));
        Assert.Equal([3, 4], PrintRange.Pages([(4, 9)], 5));
        Assert.Equal([2, 2], PrintRange.Pages([(3, 3), (3, 3)], 5));
        Assert.Empty(PrintRange.Pages([(7, 8)], 5));
        Assert.Empty(PrintRange.Pages([(4, 2)], 5));
    }
}
