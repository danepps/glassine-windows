using System.Text;
using FlaUI.Core.WindowsAPI;
using Glassine.App.Automation;
using Glassine.Pdf;

namespace Glassine.App.SmokeTests;

/// <summary>Exporting a PDF, of Markdown and of a PDF. What was written is read with the app's own PDF library.</summary>
public class ExportTests
{
    private const string Export = "Export as PDF\u2026";

    private static readonly string exe = Environment.GetEnvironmentVariable("GLASSINE_APP")
        ?? throw new InvalidOperationException("Set GLASSINE_APP to the path of Glassine.exe.");

    private readonly string folder = Directory.CreateTempSubdirectory("glassine-smoke-").FullName;

    private string In(string name) => Path.Combine(folder, name);

    private AppSession Open(string document, string settings = """{ "annotationAuthor": "" }""")
    {
        Directory.CreateDirectory(In("Kept"));
        string kept = In(Path.Combine("Kept", "settings.json"));
        File.WriteAllText(kept, settings);
        var app = new AppSession(exe, document, new Dictionary<string, string> { ["SETTINGS"] = kept });
        app.WaitForText("PageReadout", text => text.StartsWith("Page 1 of ") || text.EndsWith('%'), "first page or reading progress");
        app.Settle();
        return app;
    }

    /// <summary>A memo of several pages, with headings of three levels and links of both kinds.</summary>
    private string Memo()
    {
        var text = new StringBuilder("# Harbour Log\n\nSee [the tides](#tides) and [a page](https://example.com/tides).\n\n");
        foreach (string part in (string[])["Tides", "Moorings", "Lanterns"])
        {
            text.Append($"## {part}\n\n");
            for (int entry = 1; entry <= 14; entry++) text.Append($"Entry {entry} on {part.ToLowerInvariant()}: the keeper walked the length of the quay with a lantern and a lead line, and wrote down what there was to see before the ferry came in again.\n\n");
            text.Append($"### {part} in winter\n\nNothing to report.\n\n");
        }
        string path = In("log.md");
        File.WriteAllText(path, text.ToString());
        return path;
    }

    private static readonly string[] headings = ["1 Harbour Log", "2 Tides", "3 Tides in winter", "2 Moorings", "3 Moorings in winter", "2 Lanterns", "3 Lanterns in winter"];

    private static IEnumerable<string> Flat(IReadOnlyList<PdfOutlineItem> items, int level = 1) =>
        items.SelectMany(item => Flat(item.Children, level + 1).Prepend($"{level} {item.Title}"));

    private static PdfDocument WaitForPdf(string path)
    {
        PdfDocument? pdf = null;
        AppSession.WaitFor("the exported file", () =>
        {
            try { return File.Exists(path) && new FileInfo(path).Length > 0 ? pdf = PdfDocument.Open(path) : null; }
            catch (IOException) { return null; } // held by a virus scanner
        });
        return pdf!;
    }

    [Theory]
    [InlineData("pages")]
    [InlineData("continuous")]
    public void ExportUsesTheFigureThatWasShown(string layout)
    {
        string image = In("exhibit.png"), memo = In("exhibit.md"), output = In("copy.pdf");
        Figure.Write(image, System.Drawing.Color.Red);
        File.WriteAllText(memo, "# Report\n\n![Exhibit](exhibit.png)\n");
        using var app = Open(memo, $$"""{ "annotationAuthor": "", "markdownLayout": "{{layout}}" }""");
        Figure.Write(image, System.Drawing.Color.Blue); // No Markdown save or display refresh.
        app.Press(VirtualKeyShort.KEY_E, VirtualKeyShort.CONTROL, VirtualKeyShort.SHIFT);
        app.SaveInPicker(output);
        using var pdf = WaitForPdf(output);
        Figure.CheckRed(pdf);
        Assert.Equal(0, app.Quit());
    }

    /// <summary>In pages, whether or not they are what is on screen, with the headings as bookmarks where the headings are.</summary>
    [Theory]
    [InlineData("pages")]
    [InlineData("continuous")]
    public void MarkdownIsExportedInPagesWithItsHeadings(string layout)
    {
        string memo = Memo(), exported = In("exported.pdf");
        string before = File.ReadAllText(memo);
        using var app = Open(memo, $$"""{ "annotationAuthor": "", "markdownLayout": "{{layout}}" }""");
        string shown = app.Text("PageReadout");
        app.Press(VirtualKeyShort.KEY_E, VirtualKeyShort.CONTROL, VirtualKeyShort.SHIFT);
        Assert.Equal("log", Path.GetFileNameWithoutExtension(app.NameInPicker()));
        app.SaveInPicker(exported);

        using (var pdf = WaitForPdf(exported))
        {
            Assert.True(pdf.PageCount > 2, $"It has {pdf.PageCount} pages.");
            Assert.Equal(layout == "pages" ? $"Page 1 of {pdf.PageCount}" : "0%", shown);
            Assert.All(pdf.ReadPageSizes(), size => Assert.Equal((612, 792), (Math.Round(size.Width), Math.Round(size.Height))));
            string text = string.Join('\n', pdf.Pages.Select(page => page.Text.Text));
            Assert.Contains("Entry 14 on lanterns", text);
            Assert.Equal(headings, Flat(pdf.ReadOutline()));
            foreach (var part in pdf.ReadOutline()[0].Children)
            {
                int page = Assert.NotNull(part.Target.Destination).PageIndex;
                Assert.Contains(part.Title, pdf.Pages[page].Text.Text);
            }
            var links = pdf.Pages[0].ReadLinks().Select(link => link.Target).ToList();
            Assert.Contains(links, link => link.Address == "https://example.com/tides");
            Assert.Contains(links, link => link.Destination is not null);
            Assert.DoesNotContain(pdf.Pages.SelectMany(page => page.ReadLinks()), link => link.Target.Address?.StartsWith("glassine") == true);
        }
        Assert.Equal(before, File.ReadAllText(memo));
        Assert.Equal(["exported.pdf", "log.md"], Directory.GetFiles(folder).Select(Path.GetFileName).Order()); // and nothing half written
        Assert.Equal(shown, app.Text("PageReadout")); // what is on screen stays as it was
        Assert.Equal(0, app.Quit());
    }

    [Fact]
    public void ClosingTheLastWindowWaitsForAnAcceptedContinuousExport()
    {
        string memo = Memo(), exported = In("copy.pdf");
        using var app = Open(memo, """{ "annotationAuthor": "", "markdownLayout": "continuous" }""");
        app.Press(VirtualKeyShort.KEY_E, VirtualKeyShort.CONTROL, VirtualKeyShort.SHIFT);
        app.SaveInPicker(exported);
        AppSession.WaitFor("the picker to let go of the window", () => app.Window.IsEnabled ? app : null);
        Assert.Equal(0, app.Quit()); // deliberately do not wait for the PDF
        using var pdf = PdfDocument.Open(exported);
        Assert.True(pdf.PageCount > 2);
        Assert.Contains("Nothing to report", pdf.Pages[pdf.PageCount - 1].Text.Text);
        Assert.Equal(headings, Flat(pdf.ReadOutline()));
    }

    [Fact]
    public void APdfIsExportedAsItIsAndNeverOverItself()
    {
        string path = In("wharf.pdf"), exported = In("exported.pdf");
        SamplePdf.Write(path, 3);
        byte[] original = File.ReadAllBytes(path);
        using var app = Open(path);
        app.OpenMenu("FileMenu");
        app.Pick(Export);
        Assert.Equal("wharf copy", Path.GetFileNameWithoutExtension(app.NameInPicker()));
        app.SaveInPicker(exported);
        WaitForPdf(exported).Dispose();
        Assert.Equal(original, File.ReadAllBytes(exported));

        var written = File.GetLastWriteTimeUtc(path);
        app.Press(VirtualKeyShort.KEY_E, VirtualKeyShort.CONTROL, VirtualKeyShort.SHIFT);
        app.NameInPicker();
        app.SaveInPicker(path);
        app.ReplaceInPicker();
        app.Named("\u201Cwharf.pdf\u201D is the document itself.");
        app.Answer("OK");
        Assert.Equal(written, File.GetLastWriteTimeUtc(path));
        Assert.Equal(original, File.ReadAllBytes(path));
        Assert.Equal(0, app.Quit());
    }

    [Fact]
    public void WithoutADocumentThereIsNothingToExportOrPrint()
    {
        using var app = new AppSession(exe);
        app.OpenMenu("FileMenu");
        Assert.Contains($"({Export})", app.MenuNow());
        Assert.Contains("(Print\u2026)", app.MenuNow());
        app.DismissMenu();
        Assert.Equal(0, app.Quit());
    }

    [Theory]
    [InlineData("Save As\u2026")]
    [InlineData(Export)]
    public void AnotherTabsDocumentCannotBeReplaced(string command)
    {
        string first = In("first.pdf"), second = In("second.pdf");
        SamplePdf.Write(first, 3);
        SamplePdf.Write(second, 5);
        byte[] beforeFirst = File.ReadAllBytes(first), beforeSecond = File.ReadAllBytes(second);
        using var app = Open(first);
        app.Press(VirtualKeyShort.KEY_O, VirtualKeyShort.CONTROL);
        app.SaveInPicker(second);
        app.WaitForText("PageReadout", text => text == "Page 1 of 5", "the second document");
        app.WaitForTabs("first.pdf", "second.pdf");

        TryReplacingFirst();
        app.Answer("Cancel");
        Assert.Equal("second.pdf", app.FrontTab());
        Assert.Equal(beforeFirst, File.ReadAllBytes(first));
        Assert.Equal(beforeSecond, File.ReadAllBytes(second));

        TryReplacingFirst();
        app.Answer("Choose Another Name\u2026");
        string copy = Path.Combine(Directory.CreateDirectory(In("Copies")).FullName, "first.pdf");
        app.SaveInPicker(copy); // same name, different folder
        using (var pdf = WaitForPdf(copy)) Assert.Equal(5, pdf.PageCount);
        app.WaitForTabs("first.pdf", command == Export ? "second.pdf" : "first.pdf");
        Assert.Equal(0, app.Quit());
        Assert.Equal(beforeFirst, File.ReadAllBytes(first));
        Assert.Equal(beforeSecond, File.ReadAllBytes(second));

        void TryReplacingFirst()
        {
            app.Choose("FileMenu", command);
            app.SaveInPicker(first);
            app.ReplaceInPicker();
            app.Named("\u201Cfirst.pdf\u201D is in use by another tab.");
        }
    }
}

internal static class Figure
{
    public static void Write(string path, System.Drawing.Color color)
    {
        using var bitmap = new System.Drawing.Bitmap(160, 160);
        using (var canvas = System.Drawing.Graphics.FromImage(bitmap)) canvas.Clear(color);
        bitmap.Save(path, System.Drawing.Imaging.ImageFormat.Png);
    }

    public static void CheckRed(PdfDocument pdf)
    {
        byte[] pixels = pdf.Pages[0].Render(new(0, 0, 612, 792), 1, new PdfRenderOptions { ForPrinting = true });
        int red = 0, blue = 0;
        for (int i = 0; i + 3 < pixels.Length; i += 4)
        {
            if (pixels[i + 2] > 200 && pixels[i] < 50) red++;
            if (pixels[i] > 200 && pixels[i + 2] < 50) blue++;
        }
        Assert.True(red > 1000 && blue < 100, $"Expected the original red image. Red pixels {red}, blue pixels {blue}.");
    }
}
