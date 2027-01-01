using Glassine.App.Diagnostics;
using Glassine.App.Services;
using Glassine.App.Viewing;
using Glassine.Pdf;
using Glassine.Viewer;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.Windows.Storage.Pickers;
using Windows.System;
using DispatcherQueuePriority = Microsoft.UI.Dispatching.DispatcherQueuePriority;

namespace Glassine.App;

/// <summary>Highlights: making and changing them, their author's name, and saving them.</summary>
public sealed partial class ReaderView
{
    /// <summary>From a change to its being saved, as on the Mac.</summary>
    private static readonly TimeSpan savingPause = TimeSpan.FromSeconds(1.5);

    private readonly DispatcherTimer savingSoon = new() { Interval = savingPause };
    private bool canEdit, looked, leaving;
    private ViewerDocument? listed; // whose highlights are in the list
    private int listings;
    private int[]? toSelect;

    private void StartHighlighting()
    {
        savingSoon.Tick += (_, _) => Save();
        Pages.MenuAsked += OpenPageMenu;
        HighlightList.Chosen += highlight =>
        {
            if (!IsListed) return;
            Pages.ClearSelection();
            Pages.BringIntoSight(highlight.PageIndex, highlight.Bounds.InsetBy(-16, -24));
        };
        HighlightList.RecolorAsked += (highlight, color) => { if (IsListed) Recolor(highlight, color); };
        HighlightList.DeleteAsked += highlights => { if (IsListed) Delete(highlights); };
        HighlightList.NoteAsked += highlight => { if (IsListed) OpenNote(highlight); };
        HighlightList.CopyAsked += highlights => { if (IsListed) CopyAsMarkdown(highlights); };
        HighlightList.ExportAsked += selected => { if (IsListed) ExportHighlights(selected); };
    }

    /// <summary>False for a moment after the file has been read again: the list still has the highlights of the version before.</summary>
    private bool IsListed => listed is not null && listed == Pages.Document;

    /// <summary>Readies the tab for a document that has just been shown.</summary>
    /// <param name="again">It is another version of the one before.</param>
    private async void BeginHighlighting(ViewerDocument document, bool again)
    {
        savingSoon.Stop();
        canEdit = looked = false;
        listed = null;
        toSelect = again ? [] : null; // what was selected is not in this version by the same number
        window.MarkUnsaved(this, false);
        document.Highlights.Changed += pages =>
        {
            if (document != Pages.Document) return;
            window.MarkUnsaved(this, HasUnsaved);
            Pages.Redraw(pages);
            Offer();
            ListHighlights();
            if (looked) LookAtWhole();
            savingSoon.Stop();
            savingSoon.Start();
        };
        Offer();
        if (again) ListHighlights();
        try
        {
            bool allowed = await Task.Run(() => document.Highlights.CanEdit); // a form has to be looked through
            if (document != Pages.Document) return;
            canEdit = allowed;
            Offer();
        }
        catch (ObjectDisposedException)
        {
            // Closed meanwhile.
        }
    }

    /// <summary>Empties the list: the document is no longer to be seen.</summary>
    private void ForgetHighlights()
    {
        window.MarkUnsaved(this, false);
        listings++; // whatever is being read for it comes too late
        (listed, canEdit, looked) = (null, false, false);
        HighlightList.Show([], "", canCopy: false, []);
        Offer();
    }

    private void Offer() => Model.Offer(Pages.Document, canEdit, Pages.Selection is not null);

    /// <summary>A menu has opened with an item that depends on every page. It takes a moment in a long document, and then the item wakes.</summary>
    internal void OfferWhole()
    {
        if (!looked) LookAtWhole();
    }

    private async void LookAtWhole()
    {
        if (Pages.Document is not { } document) return;
        looked = true;
        try
        {
            var (authors, highlights) = await Task.Run(() => (document.Highlights.CountAuthors(), document.Highlights.ReadAll().Count));
            if (document == Pages.Document) Model.OfferWhole(document, authors > 0, highlights > 0);
        }
        catch (ObjectDisposedException)
        {
            // Closed meanwhile.
        }
    }

    internal void Undo() => Try(document => document.Highlights.Undo());

    internal void Redo() => Try(document => document.Highlights.Redo());

    /// <summary>Makes a change, and says so if it cannot be made.</summary>
    private async void Try(Action<ViewerDocument> change)
    {
        if (Pages.Document is not { } document) return;
        try
        {
            change(document);
        }
        catch (PdfException error)
        {
            await Dialogs.AskAsync("The PDF could not be changed.", error.Message, null, null, "OK");
        }
    }

    // Making and changing

    internal void HighlightSelection() => HighlightIn(HighlightColor.Yellow.Color);

    internal void HighlightIn(PdfColor color) => Try(document =>
    {
        if (Pages.Selection is not { } selection) return;
        toSelect = null;
        var added = document.Highlights.Add(selection, color, app.Settings.Author);
        if (added.Count == 0) return;
        Pages.ClearSelection();
        toSelect = [added[0].Id];
        // Once the menu it may have been chosen from has closed.
        DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () => AskAuthor(document, added));
    });

    private void Recolor(PdfAnnotation highlight, PdfColor color) => Try(document => document.Highlights.SetColor(highlight, color));

    private void Delete(IReadOnlyList<PdfAnnotation> highlights) => Try(document => document.Highlights.Remove(highlights));

    private async void OpenNote(PdfAnnotation annotation)
    {
        if (Pages.Document is not { } document) return;
        var highlight = document.Highlights.ReadOn(annotation.PageIndex).FirstOrDefault(known => known.Annotation.Id == annotation.Id);
        if (highlight is null) return;
        bool editable = document.Highlights.CanChange(highlight.Annotation);
        if (!editable && highlight.Annotation.Contents.Length == 0) return;
        await Dialogs.EditNoteAsync(HighlightRow.PassageOf(highlight), highlight.Annotation.Contents, editable, note =>
        {
            try { return document == Pages.Document && document.Highlights.SetNote(annotation, note); }
            catch (PdfException) { return false; }
        });
    }

    private async void CopyAsMarkdown(IReadOnlyList<PdfHighlight> highlights)
    {
        if (Pages.Document is { CanCopy: true } document && !await TextClipboard.SetAsync(document.Highlights.Markdown(highlights)))
            ShowNotice("Couldn't copy highlights. Please try again.");
    }

    private void OpenPageMenu(PagePoint? at, Windows.Foundation.Point position)
    {
        if (Pages.Document is not { } document) return;
        bool Still() => document == Pages.Document; // the file can be read again while the menu is open
        var menu = new MenuFlyout();
        if (at is { } point && document.Highlights.At(point) is { } highlight)
        {
            var annotation = highlight.Annotation;
            bool can = document.Highlights.CanChange(annotation);
            var colors = new MenuFlyoutSubItem { Text = "Highlight Color", IsEnabled = can };
            foreach (var color in HighlightColor.All)
                colors.Items.Add(ColorItem(color, () => { if (Still()) Recolor(annotation, color.Color); }, isChosen: HighlightColor.TitleOf(annotation.Color) == color.Title));
            menu.Items.Add(colors);
            Add("Delete Highlight", can, () => Delete((PdfAnnotation[])[annotation]));
            Add(!can ? "View Note\u2026" : annotation.Contents.Length > 0 ? "Edit Note\u2026" : "Add Note\u2026",
                can || annotation.Contents.Length > 0, () => OpenNote(annotation));
            Add("Copy Highlight as Markdown", document.CanCopy, () => CopyAsMarkdown((PdfHighlight[])[highlight]));
        }
        else
        {
            var colors = new MenuFlyoutSubItem { Text = "Highlight", IsEnabled = Model.CanHighlight };
            foreach (var color in HighlightColor.All) colors.Items.Add(ColorItem(color, () => HighlightIn(color.Color)));
            menu.Items.Add(colors);
        }
        menu.Items.Add(new MenuFlyoutSeparator());
        if (at is { } place && Pages.LinkAt(place) is { Target.Address: { Length: > 0 } address })
        {
            Add("Open Link", true, () => Follow(address));
            Add("Copy Link", true, () => CopyLink(address));
        }
        Add("Copy", Model.CanCopy, () => Copy(isRaw: false));
        if (Model.HasSelection)
        {
            Add("Copy Without Cleanup", Model.CanCopy, () => Copy(isRaw: true));
            Add("Use Selection for Find", true, FindSelection);
        }
        Add("Select All", true, Pages.SelectAll);
        menu.ShowAt(Pages, position);

        void Add(string text, bool enabled, Action work) => menu.Add(text, enabled, () =>
        {
            if (Still()) work();
        });
    }

    internal static MenuFlyoutItem ColorItem(HighlightColor color, Action work, bool? isChosen = null)
    {
        var item = isChosen is { } chosen ? new RadioMenuFlyoutItem { IsChecked = chosen, GroupName = "Highlight" } : new MenuFlyoutItem();
        item.Text = color.Title;
        item.Icon = HighlightStyle.Icon(color.Color);
        item.Click += (_, _) => work();
        return item;
    }

    // The list

    internal void ShowHighlights() => Model.ShowPane(SidebarPane.Highlights);

    /// <summary>Fills the list if it is to be seen. Until it is, no page is read for it.</summary>
    private async void ListHighlights()
    {
        if (!Model.ShowsHighlights || Pages.Document is not { } document) return;
        int listing = ++listings;
        // Let the change that requested the list finish choosing what to select.
        await Task.Yield();
        if (listing != listings || document != Pages.Document || !Model.ShowsHighlights) return;
        try
        {
            var (rows, status) = await Task.Run(() =>
            {
                var read = HighlightRow.Read(document);
                return (read, HighlightRow.Status(document, read.Count));
            });
            if (listing != listings || document != Pages.Document) return;
            listed = document;
            HighlightList.Show(rows, status, document.CanCopy, toSelect);
            toSelect = null;
        }
        catch (ObjectDisposedException)
        {
            // Closed meanwhile.
        }
    }

    private static string HighlightsName(ViewerDocument document, bool selected = false) =>
        Path.GetFileNameWithoutExtension(document.Name) + (selected ? " \u2014 Selected Highlights" : " \u2014 Highlights");

    internal async void ExportHighlights(IReadOnlyList<PdfHighlight>? selected = null)
    {
        if (leaving || Pages.Document is not { CanCopy: true } document || Dialogs.IsOpen) return;
        await DuringOutputAsync(() => ExportHighlightsAsync(document, selected));
    }

    private async Task ExportHighlightsAsync(ViewerDocument document, IReadOnlyList<PdfHighlight>? selected)
    {
        string markdown;
        try
        {
            var highlights = selected ?? await Task.Run(document.Highlights.ReadAll);
            if (highlights.Count == 0) return;
            markdown = document.Highlights.Markdown(highlights); // before the picker, so that it is of one moment
        }
        catch (ObjectDisposedException)
        {
            return; // its tab was closed meanwhile
        }
        if (await PickNewFileAsync(document, HighlightsName(document, selected is not null), "Markdown", ".md") is not { } path) return;
        string? source = document.Path;
        try
        {
            await Task.Run(() => PdfExport.WriteHighlights(path, source, markdown));
        }
        catch (Exception error) when (DocumentOpener.IsExpected(error))
        {
            await Dialogs.AskAsync("The highlights could not be exported.", DocumentOpener.SaveReason(error), null, null, "OK");
        }
    }

    // The author

    private async void AskAuthor(ViewerDocument document, IReadOnlyList<PdfAnnotation> added)
    {
        // Looked at again: another tab can have asked, or Settings answered. With a dialog open it is left for next time.
        if (document != Pages.Document || Dialogs.IsOpen || !app.Question.ShouldAsk(app.Settings.Author)) return;
        app.Question.MarkAsked();
        var author = await Dialogs.AskAuthorAsync();
        Pages.Focus(FocusState.Programmatic);
        if (author is null) return;
        bool kept = app.Settings.SetAuthor(author);
        if (document == Pages.Document)
        {
            Try(_ => document.Highlights.Stamp(added, author));
            Save();
        }
        if (!kept) await window.SayNotKept();
    }

    internal async void RemoveAuthorNames()
    {
        if (Pages.Document is not { } document || Dialogs.IsOpen) return;
        int count = document.Highlights.CountAuthors();
        if (!canEdit || count == 0) return;
        var answer = await Dialogs.AskAsync(AuthorQuestion.RemovalQuestion(count), AuthorQuestion.RemovalDetail(count), "Remove Names", null, "Cancel");
        Pages.Focus(FocusState.Programmatic);
        if (answer == ContentDialogResult.Primary && document == Pages.Document) Try(_ => document.Highlights.RemoveAuthors());
    }

    // Saving

    private HighlightEditor.SavePoint? letGo; // what the reader would not have saved

    private bool HasUnsaved => Pages.Document is { Highlights.IsEdited: true };

    /// <summary>
    /// The document cannot be closed yet: it has something unsaved, or is being saved. In the second case
    /// what is written can have been undone since, and then has to be written once more.
    /// </summary>
    private bool NeedsSave => Pages.Document is { File: { } file, Highlights: var edits } && (file.IsSaving || edits.IsEdited && edits.Point != letGo);

    internal bool HoldsUpClosing => !output.IsCompleted || NeedsSave;

    /// <summary>It stays open after all, so what the reader would not have saved is asked about again.</summary>
    internal void Stay() => letGo = null;

    internal async void Save()
    {
        if (Pages.Document is not { File: not null } document || await TrySaveAsync(document) is not { } error) return;
        if (document != Pages.Document || leaving) return; // whoever is leaving is told
        // As on the Mac the file wins: it is read again, and what is lost by that is offered.
        if (error is FileChangedException && follower is not null) follower.Stir();
        else await TellNotSavedAsync(document, error);
    }

    private async Task TellNotSavedAsync(ViewerDocument document, Exception error)
    {
        bool changed = error is FileChangedException;
        var (heading, text) = Explain(document, error);
        switch (await Dialogs.AskAsync(heading, text, "Save As\u2026", changed ? "Copy as Markdown" : null, changed ? "Cancel" : "OK"))
        {
            case ContentDialogResult.Primary:
                await SaveAsAsync(document);
                break;
            case ContentDialogResult.Secondary:
                CopyAsMarkdown(document.Highlights.ReadAll());
                break;
        }
    }

    private static (string Heading, string Text) Explain(ViewerDocument document, Exception error) => error is FileChangedException
        ? ($"\u201C{document.Name}\u201D was changed by another program.",
            "Your latest changes to highlights and notes have not been saved, so as not to write over the new version.")
        : ($"\u201C{document.Name}\u201D could not be saved.",
            DocumentOpener.SaveReason(error) + " Your latest changes to highlights and notes are not in the file.");

    /// <returns>What went wrong, or null.</returns>
    private async Task<Exception?> TrySaveAsync(ViewerDocument document)
    {
        savingSoon.Stop();
        try
        {
            if (document.File is { } file) await file.SaveAsync(document);
            return null;
        }
        catch (Exception error) when (DocumentOpener.IsExpected(error))
        {
            return error;
        }
        finally
        {
            if (document == Pages.Document) window.MarkUnsaved(this, HasUnsaved);
            LookAtFile();
        }
    }

    internal async void SaveAs()
    {
        if (!leaving && !Dialogs.IsOpen && Pages.Document is { File: not null } document) await SaveAsAsync(document);
    }

    private Task SaveAsAsync(ViewerDocument document) => DuringOutputAsync(async () =>
    {
        if (document != Pages.Document) return;
        if (await PickNewFileAsync(document, Path.GetFileNameWithoutExtension(document.Name), "PDF", ".pdf") is not { } path) return;
        try
        {
            await document.File!.SaveAsAsync(document, path);
            if (document == Pages.Document)
            {
                if (latest is { } opening) latest = (path, opening.Look); // or a password would open the old file
                Model.Renamed();
                window.MarkUnsaved(this, HasUnsaved);
                FollowFile(document);
            }
            app.History.Opened(path, document.Pdf.PageCount);
            KeepPlace();
            app.SaveHistory();
        }
        catch (Exception error) when (DocumentOpener.IsExpected(error))
        {
            string reason = error is FileChangedException
                ? "Another program changed the original file. Choose another name or folder to save your copy."
                : DocumentOpener.SaveReason(error);
            await Dialogs.AskAsync($"\u201C{Path.GetFileName(path)}\u201D could not be saved.", reason, null, null, "OK");
        }
    });

    /// <summary>Asks where to put a new file, beginning beside the document.</summary>
    private async Task<string?> PickNewFileAsync(ViewerDocument document, string name, string kind, string extension)
    {
        while (true)
        {
            var file = await Dialogs.PickAsync(async () =>
            {
                var picker = new FileSavePicker(window.AppWindow.Id) { SuggestedFileName = name, DefaultFileExtension = extension };
                picker.FileTypeChoices.Add(kind, [extension]);
                if (Path.GetDirectoryName(document.Path) is { } folder && Directory.Exists(folder)) picker.SuggestedFolder = folder;
                return await picker.PickSaveFileAsync();
            });
            if (file is null) return null;
            OutputPath = file.Path;
            var choice = await window.CheckDestinationAsync(this, file.Path);
            if (choice == MainWindow.Destination.Available) return file.Path;
            OutputPath = null;
            if (choice == MainWindow.Destination.Cancel) return null;
        }
    }

    /// <summary>Saves what is unsaved, so that the document can go; if that fails, the reader decides.</summary>
    /// <returns>False when the reader would rather keep it open.</returns>
    internal async Task<bool> LeaveAsync()
    {
        if (leaving) return false;
        leaving = true;
        try
        {
            while (HoldsUpClosing)
            {
                if (!output.IsCompleted)
                {
                    await output;
                    continue;
                }
                if (Pages.Document is not { } document) break;
                if (await TrySaveAsync(document) is not { } error) continue; // and look again: it can have changed since
                var (heading, text) = Explain(document, error);
                switch (await Dialogs.AskAsync(heading, text, "Save As\u2026", "Don\u2019t Save", "Cancel"))
                {
                    case ContentDialogResult.Primary:
                        await SaveAsAsync(document);
                        break; // and look again
                    case ContentDialogResult.Secondary:
                        letGo = document.Highlights.Point;
                        break;
                    default:
                        return false;
                }
            }
            return true;
        }
        finally
        {
            leaving = false;
            LookAtFile();
        }
    }
}
