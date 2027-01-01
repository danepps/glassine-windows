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

    /// <summary>Pages are still to go to a printer, and will not if the app ends.</summary>
    public bool IsPrinting => busy || jobs.Any(job => job.IsPrinting);

    /// <summary>Asks about the printer, and prints. Does nothing while it is asking already.</summary>
    /// <param name="open">Gives a copy of the document for this alone. It is closed here.</param>
    /// <returns>Why it could not be printed; null when all went well, or the reader thought better of it.</returns>
    public async Task<string?> PrintAsync(string name, Func<Task<PdfDocument>> open)
    {
        if (busy) return null;
        busy = true;
        PrintJob job;
        try
        {
            if (IsElevated()) return Elevated; // it would say that it is shown, and not be
            Probe.Printing($"asked; supported: {PrintManager.IsSupported()}");
            if (!PrintManager.IsSupported()) return NotStarted;
            nint handle = WinRT.Interop.WindowNative.GetWindowHandle(window);
            if (manager is null)
            {
                manager = PrintManagerInterop.GetForWindow(handle);
                manager.PrintTaskRequested += (_, e) => Interlocked.Exchange(ref next, null)?.Begin(e.Request);
            }
            var pdf = await open();
            try
            {
                var sizes = await Task.Run(pdf.ReadPageSizes);
                job = new PrintJob(pdf, name, window.DispatcherQueue, sizes);
            }
            catch
            {
                pdf.Dispose();
                throw;
            }
            // While the dialog is there the window takes no keys. Of one that broke down nothing more is heard.
            foreach (var lost in jobs.Where(other => !other.IsPrinting).ToList()) lost.Abandon();
            jobs.Add(job);
            next = job;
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
                Interlocked.CompareExchange(ref next, null, job);
                jobs.Remove(job);
                throw;
            }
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
        }

        // Finishing an earlier job must never release a later job's dialog.
        try
        {
            return await job.Ended == PrintTaskCompletion.Failed ? job.FailureReason ?? Broken : null;
        }
        finally
        {
            jobs.Remove(job);
            Interlocked.CompareExchange(ref next, null, job);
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

    /// <summary>
    /// How many pages may wait for Windows, which takes them more slowly than they are
    /// drawn. Each is some 34 MB, and a long document would fill the memory.
    /// </summary>
    private const int MostWaiting = 6;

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
    private bool fits, adding, isSent;

    public string? FailureReason { get; private set; }

    /// <summary>Set whenever Windows has taken more of the pages.</summary>
    private readonly AutoResetEvent moved = new(false);

    /// <summary>How many it has taken.</summary>
    private volatile int taken;

    public PrintJob(PdfDocument pdf, string name, DispatcherQueue queue, IReadOnlyList<(double Width, double Height)> sizes)
    {
        (this.pdf, this.name, this.queue, this.sizes) = (pdf, name, queue, sizes);
        source = pages.DocumentSource;
        pages.Paginate += LayOut;
        pages.GetPreviewPage += Preview;
        pages.AddPages += Print;
        ended.Task.ContinueWith(_ => CloseWhenDone(), TaskScheduler.FromCurrentSynchronizationContext());
    }

    /// <summary>What became of it, once it is known.</summary>
    public Task<PrintTaskCompletion> Ended => ended.Task;

    /// <summary>The reader has pressed Print, and not all has gone.</summary>
    public bool IsPrinting => isSent && !ended.Task.IsCompleted;

    /// <summary>The dialog never came, so nothing will be heard of it.</summary>
    public void Abandon() => Finish(PrintTaskCompletion.Abandoned);

    private void Finish(PrintTaskCompletion completion)
    {
        moved.Set();
        ended.TrySetResult(FailureReason is null ? completion : PrintTaskCompletion.Failed);
    }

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
            Offer(task!.Options);
            request.SetSource(source);
        });
        task.Progressing += (_, progress) =>
        {
            taken = (int)progress.DocumentPageCount;
            moved.Set();
        };
        // Before it asks for the pages, or a dialog closed at once would never be heard of again.
        task.Completed += (_, end) =>
        {
            Probe.Printing($"completed: {end.Completion}");
            var completion = end.Completion;
            queue.TryEnqueue(() => Finish(completion));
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
            var sheet = await DrawAsync(e.PageNumber - 1, wanted, preview: true);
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
        int? drawing = null;
        try
        {
            ReadOptions(e.PrintTaskOptions);
            var chosen = PrintRange.Pages(e.PrintTaskOptions.CustomPageRanges.Select(range => (range.FirstPageNumber, range.LastPageNumber)).ToList(), sizes.Count);
            foreach (var (count, page) in chosen.Index())
            {
                // Should it say nothing for a while, go on all the same.
                while (!Ended.IsCompleted && count - taken >= MostWaiting && await Task.Run(() => moved.WaitOne(5000))) { }
                if (Ended.IsCompleted) break;
                drawing = page + 1;
                var sheet = await DrawAsync(page, paper!);
                if (Ended.IsCompleted) break;
                pages.AddPage(sheet);
                drawing = null;
                sheet.Children.Clear();
                if (count % 4 == 3) GC.Collect(); // .NET does not know how large the pictures it holds are
                Probe.Printing($"page {page + 1}, {taken} taken");
            }
        }
        catch (Exception error)
        {
            Probe.Printing($"stopped: {error.GetType().Name} 0x{error.HResult:X8}");
            // The rest of the pages are lacking, and the reader is told.
            FailureReason = drawing is { } number
                ? $"Page {number} could not be printed. Some pages may be missing."
                : "Printing stopped before all pages were sent.";
        }
        finally
        {
            adding = false;
            try
            {
                pages.AddPagesComplete();
            }
            catch (COMException)
            {
                Finish(PrintTaskCompletion.Failed);
            }
            CloseWhenDone();
        }
    }

    /// <summary>A sheet with a page on it. Only the preview may substitute a blank for a damaged page.</summary>
    private async Task<Canvas> DrawAsync(int page, PrintPaper on, bool preview = false)
    {
        var place = PrintSheet.Place(sizes[page], on, preview ? PreviewDots : PrintSheet.Finest, fits);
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
        catch (PdfException) when (preview)
        {
            // Damaged.
        }
        return sheet;
    }
}
