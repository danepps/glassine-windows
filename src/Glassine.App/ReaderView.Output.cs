using Glassine.App.Services;
using Glassine.Pdf;
using Glassine.Typeset;
using Glassine.Viewer;

namespace Glassine.App;

/// <summary>What leaves the app: a PDF, and paper.</summary>
public sealed partial class ReaderView
{
    // An accepted export belongs to the tab until the write (or the error dialog) finishes.
    private readonly HashSet<Task> pendingExports = [];

    private async Task DuringExportAsync(Func<Task> write)
    {
        var finished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        pendingExports.Add(finished.Task);
        try
        {
            await write();
        }
        finally
        {
            pendingExports.Remove(finished.Task);
            finished.SetResult();
        }
    }

    /// <summary>
    /// Saves a PDF of the document: of Markdown the pages it is typeset in, with its headings
    /// as bookmarks; of a PDF the file itself, with the highlights as they are now.
    /// </summary>
    internal async void ExportAsPdf()
    {
        if (leaving || Pages.Document is not { } document || Dialogs.IsOpen) return;
        await DuringExportAsync(() => ExportAsPdfAsync(document));
    }

    private async Task ExportAsPdfAsync(ViewerDocument document)
    {
        using var hold = Hold();
        if (await PickNewFileAsync(document, PdfExport.SuggestedName(document.Name), "PDF", ".pdf") is not { } path) return;
        string name = Path.GetFileName(path);
        string? source = document.Path;
        if (PdfExport.IsDocument(path, source))
        {
            await Dialogs.AskAsync($"\u201C{name}\u201D is the document itself.", "Choose another name or folder for the PDF you export.", null, null, "OK");
            return;
        }
        try
        {
            var pdf = await app.Opener.ForOutputAsync(document);
            await Task.Run(() => PdfExport.WriteCopy(path, source, pdf));
        }
        catch (Exception error) when (DocumentOpener.IsExpected(error))
        {
            await Dialogs.AskAsync($"\u201C{name}\u201D could not be exported.", DocumentOpener.SaveReason(error), null, null, "OK");
        }
        catch (TypesetException error)
        {
            await Dialogs.AskAsync($"\u201C{name}\u201D could not be exported.", DocumentOpener.Reason(error), null, null, "OK");
        }
        catch (ObjectDisposedException)
        {
            await Dialogs.AskAsync($"\u201C{name}\u201D could not be exported.", "The document changed. Please export it again.", null, null, "OK");
        }
    }

    internal async void Print()
    {
        if (Pages.Document is not { CanPrint: true } document || Dialogs.IsOpen) return;
        // Of this moment: the document can be changed, read again or closed while Windows asks about the printer.
        if (await window.Printer.PrintAsync(document.Name, async () =>
        {
            var bytes = await app.Opener.ForOutputAsync(document, forPrinting: true).ConfigureAwait(false);
            return document.Pdf.OpenAgain(bytes);
        }) is { } problem)
            await Dialogs.AskAsync($"\u201C{document.Name}\u201D could not be printed.", problem, null, null, "OK");
    }
}
