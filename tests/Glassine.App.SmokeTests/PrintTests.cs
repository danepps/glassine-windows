using System.Diagnostics;
using FlaUI.Core.WindowsAPI;
using Glassine.App.Automation;
using Glassine.Core;
using Glassine.Pdf;
using PrintDialog = Glassine.App.Automation.PrintDialog;

namespace Glassine.App.SmokeTests;

/// <summary>For a machine with a printer that prints into the file GLASSINE_PRINTED names, and that Windows prints to unless told otherwise.</summary>
internal sealed class PrinterFactAttribute : FactAttribute
{
    public PrinterFactAttribute()
    {
        if (PrintTests.Printed is null) Skip = "GLASSINE_PRINTED names no file that a printer prints to.";
    }
}

/// <summary>Printing, by Windows' own dialog. What came out of the printer is read with the app's own PDF library.</summary>
public class PrintTests
{
    public static string? Printed { get; } = Environment.GetEnvironmentVariable("GLASSINE_PRINTED") is { Length: > 0 } path ? path : null;

    private static readonly string exe = Environment.GetEnvironmentVariable("GLASSINE_APP")
        ?? throw new InvalidOperationException("Set GLASSINE_APP to the path of Glassine.exe.");

    private readonly string folder = Directory.CreateTempSubdirectory("glassine-smoke-").FullName;

    private string In(string name) => Path.Combine(folder, name);

    private AppSession Open(string document, string settings = """{ "annotationAuthor": "" }""", bool asStandardUser = true)
    {
        Directory.CreateDirectory(In("Kept"));
        string kept = In(Path.Combine("Kept", "settings.json"));
        File.WriteAllText(kept, settings);
        var app = new AppSession(exe, document, new Dictionary<string, string> { ["SETTINGS"] = kept, ["PRINT"] = In("trace.txt") }, asStandardUser);
        app.WaitForText("PageReadout", text => text.StartsWith("Page 1 of ") || text.EndsWith('%'), "first page or reading progress");
        app.Settle();
        return app;
    }

    private PrintDialog Ask(AppSession app, string document)
    {
        app.Press(VirtualKeyShort.KEY_P, VirtualKeyShort.CONTROL);
        try
        {
            return new(app, Path.GetFileName(document));
        }
        catch (TimeoutException error)
        {
            if (Environment.GetEnvironmentVariable("GLASSINE_PICTURES") is { Length: > 0 } pictures)
            {
                Directory.CreateDirectory(pictures);
                using var picture = Glassine.App.Automation.Screen.Capture(System.Windows.Forms.Screen.PrimaryScreen!.Bounds);
                picture.Save(Path.Combine(pictures, $"print-dialog-{DateTime.Now:HHmmss}.png"));
            }
            throw new TimeoutException($"{error.Message}\nThe app wrote:\n{Trace()}");
        }
    }

    /// <summary>What the app has written down of its printing. It goes on writing meanwhile, and must not find the file taken: that would end the printing.</summary>
    private string Trace()
    {
        if (!File.Exists(In("trace.txt"))) return "";
        using var reader = new StreamReader(new FileStream(In("trace.txt"), FileMode.Open, FileAccess.Read, FileShare.ReadWrite));
        return reader.ReadToEnd();
    }

    /// <summary>Waits until Windows has all the pages, and then for the printer to be done with the file.</summary>
    private PdfDocument WaitForPrinted(int seconds = 30)
    {
        AppSession.WaitFor("the pages to be sent", () => Trace().Contains("completed: ") ? this : null, TimeSpan.FromSeconds(seconds));
        string trace = Trace();
        Assert.True(trace.Contains("completed: Submitted") && !trace.Contains("stopped: "), $"Not all was printed. It ended with:\n{string.Join('\n', trace.Split('\n').TakeLast(8))}");
        PdfDocument? pdf = null;
        AppSession.WaitFor("the printed file", () =>
        {
            try { return new FileInfo(Printed!) is { Exists: true, Length: > 0 } ? pdf = PdfDocument.Open(Printed!) : null; }
            catch (Exception e) when (e is IOException or PdfException or UnauthorizedAccessException) { return null; } // it is still being written
        }, TimeSpan.FromSeconds(seconds));
        return pdf!;
    }

    private static void EmptyPrinter()
    {
        if (File.Exists(Printed)) File.Delete(Printed);
    }

    private static byte[] Draw(PdfDocument pdf, int page) => pdf.Pages[page].Render(new(0, 0, 612, 792), 1, new PdfRenderOptions { ForPrinting = true });

    /// <summary>How far two pictures are apart on average, of 255.</summary>
    private static double Difference(byte[] one, byte[] other) => one.Zip(other, (a, b) => Math.Abs(a - b)).Average();

    [Fact]
    public void TheDialogShowsThePagesAndEscapeLeavesTheAppAsItWas()
    {
        string path = In("wharf.pdf");
        SamplePdf.Write(path, 5);
        using var app = Open(path);
        for (int time = 0; time < 2; time++)
        {
            var dialog = Ask(app, path);
            Assert.Equal(5, dialog.PageCount);
            dialog.WaitForPreview();
            dialog.Escape();
        }
        AppSession.WaitFor("both to be called off", () => Trace().Split("completed: Canceled").Length == 3 ? this : null);
        app.Press(VirtualKeyShort.DOWN);
        app.WaitForText("PageReadout", text => text == "Page 2 of 5", "page 2");
        Assert.Equal(0, app.Quit());
    }

    /// <summary>A continuous page is one long one on the screen, and Letter pages on paper.</summary>
    [Fact]
    public void ContinuousMarkdownIsPrintedInPages()
    {
        string path = In("log.md");
        File.WriteAllText(path, "# Harbour Log\n\n" + string.Join("\n\n", Enumerable.Range(1, 60).Select(entry => $"Entry {entry}: the keeper walked the length of the quay with a lantern and a lead line.")));
        using var app = Open(path, """{ "annotationAuthor": "", "markdownLayout": "continuous" }""");
        Assert.Equal("0%", app.Text("PageReadout"));
        app.Press(VirtualKeyShort.KEY_G, VirtualKeyShort.CONTROL);
        AppSession.WaitFor("the percentage field", () => app.Value("PageField") == "0%" ? app : null);
        app.Type("60\n");
        app.WaitForText("PageReadout", text => text == "60%", "the requested reading position");
        var dialog = Ask(app, path);
        Assert.InRange(dialog.PageCount, 2, 10);
        dialog.Escape();
        Assert.Equal("60%", app.Text("PageReadout"));
        Assert.Equal(0, app.Quit());
    }

    [PrinterFact]
    public void PrintingKeepsADeletedFigureFromTheDisplayedContinuousPage()
    {
        EmptyPrinter();
        string image = In("exhibit.png"), memo = In("exhibit.md");
        Figure.Write(image, System.Drawing.Color.Red);
        File.WriteAllText(memo, "# Report\n\n![Exhibit](exhibit.png)\n");
        using var app = Open(memo, """{ "annotationAuthor": "", "markdownLayout": "continuous" }""");
        File.Delete(image);
        Ask(app, memo).Print();
        using var printed = WaitForPrinted();
        Figure.CheckRed(printed);
        Assert.Equal(0, app.Quit());
    }

    /// <summary>The window has black paper; the printed page has the colours of the file, and its highlight, at the size of the page.</summary>
    [PrinterFact]
    public void ThePrintedPagesAreThoseOfTheFile()
    {
        EmptyPrinter();
        string path = In("wharf.pdf");
        SamplePdf.Write(path, 3);
        using (var pdf = PdfDocument.Open(path))
        {
            pdf.Pages[1].AddMarkup(new(PdfAnnotationKind.Highlight, [new(100, 400, 400, 440)], HighlightColor.Yellow.Color));
            AtomicFile.Write(path, pdf.ToBytes());
        }
        using var app = Open(path, """{ "annotationAuthor": "", "appearance": "dark", "darkPaper": "black" }""");
        Ask(app, path).Print();
        using var printed = WaitForPrinted();
        using var source = PdfDocument.Open(path);
        Assert.Equal(3, printed.PageCount);
        Assert.All(printed.ReadPageSizes(), size => Assert.Equal((612, 792), (Math.Round(size.Width), Math.Round(size.Height))));
        for (int page = 0; page < 3; page++) Assert.InRange(Difference(Draw(source, page), Draw(printed, page)), 0, 4);
        // The same comparison does tell one page, and a page without its highlight, from another.
        Assert.True(Difference(Draw(source, 1), Draw(printed, 0)) > 6, "Two pages look the same to this test.");
        byte[] marked = Draw(printed, 1);
        int at = 4 * ((792 - 420) * 612 + 380);
        Assert.True(marked[at] < 120 && marked[at + 2] > 220, $"There is no yellow where the highlight is, but {marked[at + 2]}, {marked[at + 1]}, {marked[at]}.");
        Assert.Equal(0, app.Quit());
    }

    [PrinterFact]
    public void OnlyThePagesAskedForArePrinted()
    {
        EmptyPrinter();
        string path = In("wharf.pdf");
        SamplePdf.Write(path, 6);
        using var app = Open(path);
        var dialog = Ask(app, path);
        dialog.Choose("com.microsoft.JobCustomPageRange_ItemList", "Custom");
        dialog.TypeRange("2-3,5");
        dialog.Print();
        using var printed = WaitForPrinted();
        using var source = PdfDocument.Open(path);
        Assert.Equal(3, printed.PageCount);
        foreach (var (at, page) in ((int, int)[])[(0, 1), (1, 2), (2, 4)]) Assert.InRange(Difference(Draw(source, page), Draw(printed, at)), 0, 4);
        Assert.Equal(0, app.Quit());
    }

    /// <summary>Pages larger than Letter paper, made to fit on it, and in the middle.</summary>
    [PrinterFact]
    public void ALargePageCanBeFittedToThePaper()
    {
        EmptyPrinter();
        string path = In("chart.pdf");
        SamplePdf.Write(path, 1);
        string file = File.ReadAllText(path, System.Text.Encoding.Latin1);
        Assert.Contains("[0 0 612 792]", file);
        File.WriteAllText(path, file.Replace("[0 0 612 792]", "[0 0 918 990]"), System.Text.Encoding.Latin1);
        using var app = Open(path);
        var dialog = Ask(app, path);
        dialog.Choose("GlassinePageScaling_ItemList", "Fit to paper");
        dialog.WaitForPreview();
        dialog.Print();
        using var printed = WaitForPrinted();
        using var source = PdfDocument.Open(path);
        Assert.Equal(1, printed.PageCount);
        // Two thirds of 918 by 990 points is 612 by 660, which leaves 66 above.
        byte[] fitted = source.Pages[0].Render(new(0, 0, 612, 660), 2.0 / 3, new PdfRenderOptions { ForPrinting = true });
        byte[] sheet = Draw(printed, 0);
        Assert.InRange(Difference(fitted, sheet[(4 * 612 * 66)..(4 * 612 * 726)]), 0, 4);
        Assert.True(Difference(fitted, sheet[..(4 * 612 * 660)]) > 6, "This test cannot tell where the page is.");
        Assert.Equal(0, app.Quit());
    }

    [PrinterFact]
    public void ClosingWhileItPrintsAsksFirst()
    {
        EmptyPrinter();
        string path = In("wharf.pdf");
        SamplePdf.Write(path, 200);
        using var app = Open(path);
        Ask(app, path).Print();
        app.Press(VirtualKeyShort.KEY_W, VirtualKeyShort.CONTROL); // the only tab, and the window with it
        app.Named("Glassine is still printing.");
        app.Answer("Keep Open");
        app.Window.Patterns.Window.Pattern.Close();
        app.Named("Glassine is still printing.");
        app.Answer("Keep Open");
        var clock = Stopwatch.StartNew();
        using var printed = WaitForPrinted(240);
        app.Process.Refresh();
        Assert.Contains("page 200, ", Trace());
        Console.WriteLine($"200 pages: {clock.Elapsed.TotalSeconds:F0} s, at most {app.Process.PeakWorkingSet64 >> 20} MB");
        Assert.Equal(200, printed.PageCount);
        Assert.InRange(app.Process.PeakWorkingSet64 >> 20, 0, 1500);
        Assert.Equal(0, app.Quit());
    }

    /// <summary>The dialog is over the window, but other programs, and the taskbar, can ask it to close.</summary>
    [Fact]
    public void TheWindowDoesNotCloseBeneathTheDialog()
    {
        string path = In("wharf.pdf");
        SamplePdf.Write(path, 2);
        using var app = Open(path);
        var dialog = Ask(app, path);
        dialog.WaitForPreview();
        app.Window.Patterns.Window.Pattern.Close();
        Thread.Sleep(1000);
        Assert.False(app.Process.HasExited);
        Assert.Equal(2, dialog.PageCount);
        dialog.Escape();
        AppSession.WaitFor("it to be called off", () => Trace().Contains("completed: Canceled") ? this : null);
        Assert.Equal(0, app.Quit());
    }

    /// <summary>A dialog that breaks down must not leave a window that cannot be closed.</summary>
    [Fact]
    public void TheAppCanCloseIfTheDialogBreaksDown()
    {
        string path = In("wharf.pdf");
        SamplePdf.Write(path, 2);
        using var app = Open(path);
        var dialog = Ask(app, path);
        dialog.WaitForPreview();
        KillDialog(dialog);
        dialog = Ask(app, path); // and printing works again
        Assert.Equal(2, dialog.PageCount);
        KillDialog(dialog);
        Assert.Equal(0, app.Quit());

        static void KillDialog(PrintDialog dialog)
        {
            foreach (var process in Process.GetProcessesByName("PrintDialog")) process.Kill();
            dialog.WaitUntilGone();
        }
    }

    /// <summary>Windows says that it shows the dialog, and does not.</summary>
    [Fact]
    public void AsAdministratorItSaysWhyItCannotPrint()
    {
        if (!Environment.IsPrivilegedProcess) return; // nor is the app then
        string path = In("wharf.pdf");
        SamplePdf.Write(path, 2);
        using var app = Open(path, asStandardUser: false);
        app.Press(VirtualKeyShort.KEY_P, VirtualKeyShort.CONTROL);
        app.Named("\u201Cwharf.pdf\u201D could not be printed.");
        app.Answer("OK");
        Assert.Equal(0, app.Quit());
    }
}
