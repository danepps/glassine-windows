using Glassine.App.Services;
using Glassine.Pdf;
using Glassine.Typeset;
using Glassine.Viewer;

namespace Glassine.App;

/// <summary>What leaves the app: a PDF, and paper.</summary>
public sealed partial class ReaderView
{
    /// <summary>
    /// Saves a PDF of the document: of Markdown the pages it is typeset in, with its headings
    /// as bookmarks; of a PDF the file itself, with the highlights as they are now.
    /// </summary>
    internal async void ExportAsPdf()
    {
        if (Pages.Document is not { } document || Dialogs.IsOpen) return;
        using var hold = Hold();
        if (await PickNewFileAsync(document, PdfExport.SuggestedName(document.Name), "PDF", ".pdf") is not { } path) return;
        string name = Path.GetFileName(path);
        if (PdfExport.IsDocument(path, document.Path))
        {
            await Dialogs.AskAsync($"\u201C{name}\u201D is the document itself.", "Choose another name or folder for the PDF you export.", null, null, "OK");
            return;
        }
        try
        {
            var pdf = await app.Opener.ForOutputAsync(document);
            await Task.Run(() => AtomicFile.Write(path, pdf));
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
            // Its tab was closed meanwhile.
        }
    }

    internal async void Print()
    {
        if (Pages.Document is not { CanPrint: true } document || Dialogs.IsOpen) return;
        // Of this moment: the document can be changed, read again or closed while Windows asks about the printer.
        if (await window.Printer.PrintAsync(document.Name, async () => document.Pdf.OpenAgain(await app.Opener.ForOutputAsync(document))) is { } problem)
            await Dialogs.AskAsync($"\u201C{document.Name}\u201D could not be printed.", problem, null, null, "OK");
    }
}
