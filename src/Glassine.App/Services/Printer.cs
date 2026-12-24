using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using Glassine.App.Diagnostics;
using Glassine.Pdf;
using Glassine.Typeset;
using Glassine.Viewer;
using Microsoft.UI;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Printing;
using Windows.Graphics.Printing;
using Windows.Graphics.Printing.OptionDetails;

namespace Glassine.App.Services;

/// <summary>
/// Prints by Windows' own print dialog, which shows the pages, asks for the printer and
/// paper, and sends them on. The pages are drawn by PDFium, so they are pictures on paper: no other
/// program is given the file.
/// </summary>
internal sealed partial class Printer(Window window)
{
    private const string NotStarted = "Windows could not open its print dialog.", Broken = "The printer or its program reported an error.",
        Elevated = "Windows does not show its print dialog to a program that runs as administrator. Close Glassine, open it in the ordinary way, and print again.";

    private bool busy;

    /// <summary>Kept with its handler for as long as the window: the dialog goes on asking after it is said to be shown.</summary>
    private PrintManager? manager;

    /// <summary>What the dialog is to be told of when it asks.</summary>
    private PrintJob? next;

    private readonly HashSet<PrintJob> jobs = [];

    /// <summary>Windows' dialog is over the window, which must not close beneath it: the app would not end.</summary>
    public bool IsAsking => jobs.Any(job => job.IsAsking);

    /// <summary>Pages are still to go to a printer, and will not if the app ends.</summary>
    public bool IsPrinting => jobs.Any(job => job.IsPrinting);

    /// <summary>Asks about the printer, and prints. Does nothing while it is asking already.</summary>
    /// <param name="open">Gives a copy of the document for this alone. It is closed here.</param>
    /// <returns>Why it could not be printed; null when all went well, or the reader thought better of it.</returns>
    public async Task<string?> PrintAsync(string name, Func<Task<PdfDocument>> open)
    {
        if (busy || IsAsking) return null;
        busy = true;
        PrintJob? job = null;
        try
        {
            if (IsElevated()) return Elevated; // it would say that it is shown, and not be
            Probe.Printing($"asked; supported: {PrintManager.IsSupported()}");
            if (!PrintManager.IsSupported()) return NotStarted;
            var pdf = await open();
            nint handle = WinRT.Interop.WindowNative.GetWindowHandle(window);
            if (manager is null)
            {
                manager = PrintManagerInterop.GetForWindow(handle);
                manager.PrintTaskRequested += (_, e) => Interlocked.Exchange(ref next, null)?.Begin(e.Request);
            }
            jobs.Add(job = next = new PrintJob(pdf, name, window.DispatcherQueue));
            Probe.Printing("showing");
            try
            {
                bool shown = await PrintManagerInterop.ShowPrintUIForWindowAsync(handle);
                Probe.Printing($"shown: {shown}");
                if (!shown) job.Abandon();
            }
            catch (Exception error)
            {
                Probe.Printing($"not shown: {error.GetType().Name} 0x{error.HResult:X8}");
                job.Abandon();
                throw;
            }
            busy = false; // the rest is the printer's business, and another document can be next
            return await job.Ended == PrintTaskCompletion.Failed ? Broken : null;
        }
        catch (ObjectDisposedException)
        {
            return null; // closed meanwhile
        }
        catch (Exception error) when (error is TypesetException || DocumentOpener.IsExpected(error))
        {
            return DocumentOpener.Reason(error);
        }
        catch (Exception error) when (error is COMException or InvalidOperationException)
        {
            return NotStarted;
        }
        finally
        {
            busy = false;
            if (job is not null) jobs.Remove(job);
        }
    }

    /// <summary>Whether the app runs at the level of an administrator's programs, or above. Notepad shows its old dialog there.</summary>
    private static unsafe bool IsElevated()
    {
        const uint query = 8;
        const int integrityLevel = 25, high = 0x3000;
        if (!OpenProcessToken(GetCurrentProcess(), query, out nint token)) return false;
        try
        {
            nint* label = stackalloc nint[16]; // a pointer to an identifier, its attributes, and the identifier
            if (!GetTokenInformation(token, integrityLevel, label, 16 * sizeof(nint), out _)) return false;
            return *GetSidSubAuthority(label[0], (uint)(*GetSidSubAuthorityCount(label[0]) - 1)) >= high;
        }
        finally
        {
            CloseHandle(token);
        }
    }

    [LibraryImport("kernel32")]
    private static partial nint GetCurrentProcess();

    [LibraryImport("kernel32")]
    private static partial int CloseHandle(nint handle);

    [LibraryImport("advapi32")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool OpenProcessToken(nint process, uint access, out nint token);

    [LibraryImport("advapi32")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool GetTokenInformation(nint token, int kind, void* information, int length, out int needed);

    [LibraryImport("advapi32")]
    private static unsafe partial byte* GetSidSubAuthorityCount(nint sid);

    [LibraryImport("advapi32")]
    private static unsafe partial int* GetSidSubAuthority(nint sid, uint index);
}

/// <summary>One document on its way to a printer. Made and, but for <see cref="Begin"/>, used on the interface's thread.</summary>
internal sealed class PrintJob
{
    private const string Scaling = "GlassinePageScaling", ActualSize = "Actual", FitToPaper = "Fit";

    /// <summary>Dots to the inch of the pages in the dialog, which shows them smaller than paper.</summary>
    private const double PreviewDots = 120;

    /// <summary>Points to a device-independent pixel.</summary>
    private const double Point = 72.0 / 96;

    private readonly PdfDocument pdf;
    private readonly string name;
    private readonly DispatcherQueue queue;
    private readonly IReadOnlyList<(double Width, double Height)> sizes;
    private readonly PrintDocument pages = new();
    private readonly IPrintDocumentSource source;
    private readonly TaskCompletionSource<PrintTaskCompletion> ended = new();
    private PrintPaper? paper;
    private bool fits, adding, failed;
    private volatile bool isAsked, isSent;

    public PrintJob(PdfDocument pdf, string name, DispatcherQueue queue)
    {
        (this.pdf, this.name, this.queue) = (pdf, name, queue);
        sizes = pdf.ReadPageSizes();
        source = pages.DocumentSource;
        pages.Paginate += LayOut;
        pages.GetPreviewPage += Preview;
        pages.AddPages += Print;
        ended.Task.ContinueWith(_ => CloseWhenDone(), TaskScheduler.FromCurrentSynchronizationContext());
    }

    /// <summary>What became of it, once it is known.</summary>
    public Task<PrintTaskCompletion> Ended => ended.Task;

    /// <summary>The dialog is there: it has asked for the pages, and nothing has been chosen in it yet.</summary>
    public bool IsAsking => isAsked && !isSent && !ended.Task.IsCompleted;

    /// <summary>The reader has pressed Print, and not all has gone.</summary>
    public bool IsPrinting => isSent && !ended.Task.IsCompleted;

    /// <summary>The dialog never came, so nothing will be heard of it.</summary>
    public void Abandon() => ended.TrySetResult(PrintTaskCompletion.Abandoned);

    private void CloseWhenDone()
    {
        if (ended.Task.IsCompleted && !adding) pdf.Dispose();
    }

    /// <summary>Windows asks what there is to print. On a thread of its own.</summary>
    public void Begin(PrintTaskRequest asked)
    {
        Probe.Printing("task requested");
        PrintTask? task = null;
        task = asked.CreatePrintTask(name, request =>
        {
            Probe.Printing("source requested");
            isAsked = true;
            Offer(task!.Options);
            request.SetSource(source);
        });
        // Before it asks for the pages, or a dialog closed at once would never be heard of again.
        task.Completed += (_, end) =>
        {
            Probe.Printing($"completed: {end.Completion}");
            queue.TryEnqueue(() => ended.TrySetResult(failed ? PrintTaskCompletion.Failed : end.Completion));
        };
    }

    /// <summary>Says what the dialog is to ask. It leaves out what the printer cannot do.</summary>
    private void Offer(PrintTaskOptions options)
    {
        options.PageRangeOptions.AllowAllPages = options.PageRangeOptions.AllowCurrentPage = options.PageRangeOptions.AllowCustomSetOfPages = true;
        var details = PrintTaskOptionDetails.GetFromPrintTaskOptions(options);
        var scaling = details.CreateItemListOption(Scaling, "Page size");
        scaling.AddItem(ActualSize, "Actual size");
        scaling.AddItem(FitToPaper, "Fit to paper");
        scaling.TrySetValue(ActualSize);
        var shown = details.DisplayedOptions;
        shown.Clear();
        foreach (string option in (string[])[StandardPrintTaskOptions.Copies, StandardPrintTaskOptions.CustomPageRanges, StandardPrintTaskOptions.Orientation,
            StandardPrintTaskOptions.ColorMode, StandardPrintTaskOptions.Duplex, StandardPrintTaskOptions.MediaSize, Scaling]) shown.Add(option);
        details.OptionChanged += (_, changed) =>
        {
            // Windows asks again by itself about its own options, but not about this one.
            if (changed.OptionId as string == Scaling) queue.TryEnqueue(pages.InvalidatePreview);
        };
    }

    /// <summary>The paper has been chosen, or chosen again.</summary>
    private void LayOut(object sender, PaginateEventArgs e)
    {
        ReadOptions(e.PrintTaskOptions);
        Probe.Printing($"laid out {sizes.Count} pages on {paper}");
        pages.SetPreviewPageCount(sizes.Count, PreviewPageCountType.Final);
    }

    private void ReadOptions(PrintTaskOptions options)
    {
        var sheet = options.GetPageDescription(1);
        var reach = sheet.ImageableRect;
        paper = new(sheet.PageSize.Width * Point, sheet.PageSize.Height * Point, (reach.X * Point, reach.Y * Point, reach.Width * Point, reach.Height * Point));
        fits = PrintTaskOptionDetails.GetFromPrintTaskOptions(options).Options.TryGetValue(Scaling, out var chosen) && chosen.Value as string == FitToPaper;
    }

    private async void Preview(object sender, GetPreviewPageEventArgs e)
    {
        if (paper is not { } wanted) return;
        bool fitted = fits;
        try
        {
            var sheet = await DrawAsync(e.PageNumber - 1, wanted, PreviewDots);
            if (wanted == paper && fitted == fits) pages.SetPreviewPage(e.PageNumber, sheet); // or it has been asked for again on other paper
        }
        catch (Exception error) when (error is ObjectDisposedException or COMException)
        {
            // The dialog has gone, or Windows will not have this page. Printing is still to be tried.
        }
    }

    /// <summary>The reader has pressed Print. One page is drawn at a time, while the window goes on answering.</summary>
    private async void Print(object sender, AddPagesEventArgs e)
    {
        adding = isSent = true;
        try
        {
            ReadOptions(e.PrintTaskOptions);
            var chosen = PrintRange.Pages(e.PrintTaskOptions.CustomPageRanges.Select(range => (range.FirstPageNumber, range.LastPageNumber)).ToList(), sizes.Count);
            foreach (var (count, page) in chosen.Index())
            {
                string way = Environment.GetEnvironmentVariable("GLASSINE_PRINTWAY") ?? "";
                var sheet = await DrawAsync(page, paper!, PrintSheet.Finest);
                pages.AddPage(sheet);
                if (way != "") { foreach (var image in ((Canvas)sheet).Children.OfType<Image>()) image.Source = null; ((Canvas)sheet).Children.Clear(); }
                sheet = null;
                if (way == "slow") await Task.Delay(1000);
                if (way == "" ? count % 4 == 3 : true) GC.Collect();
                if (way != "") { await Task.Run(GC.WaitForPendingFinalizers); await Task.Yield(); }
                using var self = System.Diagnostics.Process.GetCurrentProcess();
                if (count % 5 == 4) Probe.Printing($"page {page + 1}: private {self.PrivateMemorySize64 >> 20} MB, working {self.WorkingSet64 >> 20} MB, managed {GC.GetTotalMemory(false) >> 20} MB");
            }
        }
        catch (Exception error)
        {
            Probe.Printing($"stopped: {error.GetType().Name} 0x{error.HResult:X8}");
            // The rest of the pages are lacking, and the reader is told.
            failed = true;
        }
        finally
        {
            adding = false;
            try
            {
                pages.AddPagesComplete();
                Probe.Printing("all added");
            }
            catch (COMException)
            {
                ended.TrySetResult(PrintTaskCompletion.Failed);
            }
            CloseWhenDone();
        }
    }

    /// <summary>A sheet with a page on it, for XAML to print. A page that cannot be drawn is left blank, as it is in the window.</summary>
    private async Task<UIElement> DrawAsync(int page, PrintPaper on, double dots)
    {
        var place = PrintSheet.Place(sizes[page], on, dots, fits);
        var sheet = new Canvas { Width = on.Width / Point, Height = on.Height / Point, Background = new SolidColorBrush(Colors.White), UseLayoutRounding = false };
        try
        {
            var (pixels, width, height) = await Task.Run(() => place.Draw(pdf.Pages[page]));
            var picture = new WriteableBitmap(width, height);
            pixels.CopyTo(picture.PixelBuffer);
            picture.Invalidate();
            var image = new Image { Source = picture, Stretch = Stretch.Fill, Width = place.Width / Point, Height = place.Height / Point, UseLayoutRounding = false };
            Canvas.SetLeft(image, place.Left / Point);
            Canvas.SetTop(image, place.Top / Point);
            sheet.Children.Add(image);
        }
        catch (PdfException)
        {
            // Damaged.
        }
        return sheet;
    }
}
