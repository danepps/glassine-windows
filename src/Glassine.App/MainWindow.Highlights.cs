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
public sealed partial class MainWindow
{
    /// <summary>From a change to its being saved, as on the Mac.</summary>
    private static readonly TimeSpan savingPause = TimeSpan.FromSeconds(1.5);

    private readonly SettingsStore settings;
    private readonly AuthorQuestion question = new();
    private readonly DispatcherTimer savingSoon = new() { Interval = savingPause };
    private Dialogs dialogs = null!; // from StartHighlighting, once there is content to show them over
    private bool canEdit, looked, leaving, mayClose;
    private int listings;
    private int[]? toSelect;

    private void StartHighlighting()
    {
        dialogs = new(Root);
        SettingsItem.KeyboardAccelerators.Add(new() { Key = (VirtualKey)188, Modifiers = VirtualKeyModifiers.Control }); // the comma, which has no name
        foreach (var color in HighlightColor.All) HighlightInMenu.Items.Add(ColorItem(color, () => HighlightIn(color.Color)));

        savingSoon.Tick += (_, _) => Save();
        Pages.MenuAsked += OpenPageMenu;
        HighlightList.Chosen += highlight =>
        {
            Pages.ClearSelection();
            Pages.BringIntoSight(highlight.PageIndex, highlight.Bounds.InsetBy(-16, -24));
        };
        HighlightList.RecolorAsked += Recolor;
        HighlightList.DeleteAsked += Delete;
        HighlightList.NoteAsked += OpenNote;
        HighlightList.CopyAsked += CopyAsMarkdown;
        HighlightList.ExportAsked += ExportHighlights;
        AppWindow.Closing += (_, e) =>
        {
            if (mayClose || Pages.Document is not { Highlights.IsEdited: true }) return;
            e.Cancel = true;
            CloseWindow();
        };
    }

    /// <summary>Readies the window for a document that has just been shown.</summary>
    private async void BeginHighlighting(ViewerDocument document)
    {
        savingSoon.Stop();
        canEdit = looked = false;
        toSelect = null;
        document.Highlights.Changed += pages =>
        {
            if (document != Pages.Document) return;
            Pages.Redraw(pages);
            Offer();
            ListHighlights();
            if (looked) LookAtWhole();
            savingSoon.Stop();
            savingSoon.Start();
        };
        Offer();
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

    private void Offer() => Model.Offer(Pages.Document, canEdit, Pages.Selection is not null);

    /// <summary>A menu has opened with an item that depends on every page. It takes a moment in a long document, and then the item wakes.</summary>
    private void OnWholeItemLoaded(object sender, RoutedEventArgs e)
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

    /// <summary>Before anything in the window has the key.</summary>
    private void OnKey(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key is not (VirtualKey.Z or VirtualKey.Y) || !PdfView.IsDown(VirtualKey.Control) || PdfView.IsDown(VirtualKey.Menu)) return;
        if (FocusManager.GetFocusedElement(Root.XamlRoot) is TextBox) return; // it has an undo of its own
        if (e.Key == VirtualKey.Y || PdfView.IsDown(VirtualKey.Shift)) Redo();
        else Undo();
        e.Handled = true;
    }

    private void Undo() => Try(document => document.Highlights.Undo());

    private void Redo() => Try(document => document.Highlights.Redo());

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
            await dialogs.AskAsync("The PDF could not be changed.", error.Message, null, null, "OK");
        }
    }

    // Making and changing

    private void HighlightSelection() => HighlightIn(HighlightColor.Yellow.Color);

    private void HighlightIn(PdfColor color) => Try(document =>
    {
        if (Pages.Selection is not { } selection) return;
        toSelect = null;
        var added = document.Highlights.Add(selection, color, settings.Author);
        if (added.Count == 0) return;
        Pages.ClearSelection();
        toSelect = [added[0].Id];
        ListHighlights();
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
        await dialogs.EditNoteAsync(HighlightRow.PassageOf(highlight), highlight.Annotation.Contents, editable, note =>
        {
            try { return document == Pages.Document && document.Highlights.SetNote(annotation, note); }
            catch (PdfException) { return false; }
        });
    }

    private async void CopyAsMarkdown(IReadOnlyList<PdfHighlight> highlights)
    {
        if (Pages.Document is { CanCopy: true } document && !await TextClipboard.SetAsync(document.Highlights.Markdown(highlights))) Beep();
    }

    private void OpenPageMenu(PagePoint? at, Windows.Foundation.Point position)
    {
        if (Pages.Document is not { } document) return;
        var menu = new MenuFlyout();
        if (at is { } point && document.Highlights.At(point) is { } highlight)
        {
            var annotation = highlight.Annotation;
            bool can = document.Highlights.CanChange(annotation);
            var colors = new MenuFlyoutSubItem { Text = "Highlight Color", IsEnabled = can };
            foreach (var color in HighlightColor.All)
                colors.Items.Add(ColorItem(color, () => Recolor(annotation, color.Color), isChosen: HighlightColor.TitleOf(annotation.Color) == color.Title));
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
        Add("Copy", CopyItem.IsEnabled, Copy);
        menu.ShowAt(Pages, position);

        void Add(string text, bool enabled, Action work)
        {
            var item = new MenuFlyoutItem { Text = text, IsEnabled = enabled };
            item.Click += (_, _) => work();
            menu.Items.Add(item);
        }
    }

    private static MenuFlyoutItem ColorItem(HighlightColor color, Action work, bool? isChosen = null)
    {
        var item = isChosen is { } chosen ? new RadioMenuFlyoutItem { IsChecked = chosen, GroupName = "Highlight" } : new MenuFlyoutItem();
        item.Text = color.Title;
        item.Icon = HighlightStyle.Icon(color.Color);
        item.Click += (_, _) => work();
        return item;
    }

    // The list

    private void ShowHighlights() => Model.ShowPane(SidebarPane.Highlights);

    /// <summary>Fills the list if it is to be seen. Until it is, no page is read for it.</summary>
    private async void ListHighlights()
    {
        if (!Model.ShowsHighlights || Pages.Document is not { } document) return;
        int listing = ++listings;
        try
        {
            var (rows, status) = await Task.Run(() =>
            {
                var read = HighlightRow.Read(document);
                return (read, HighlightRow.Status(document, read.Count));
            });
            if (listing != listings || document != Pages.Document) return;
            HighlightList.Show(rows, status, document.CanCopy, toSelect);
            toSelect = null;
        }
        catch (ObjectDisposedException)
        {
            // Closed meanwhile.
        }
    }

    private async void ExportHighlights()
    {
        if (Pages.Document is not { CanCopy: true } document) return;
        var highlights = await Task.Run(document.Highlights.ReadAll);
        if (highlights.Count == 0) return;
        string markdown = document.Highlights.Markdown(highlights); // before the picker, so that it is of one moment
        string name = Path.GetFileNameWithoutExtension(document.Name) + " \u2014 Highlights";
        if (await PickNewFileAsync(document, name, "Markdown", ".md") is not { } path) return;
        try
        {
            await File.WriteAllTextAsync(path, markdown);
        }
        catch (Exception error) when (DocumentOpener.IsExpected(error))
        {
            await dialogs.AskAsync("The highlights could not be exported.", DocumentOpener.SaveReason(error), null, null, "OK");
        }
    }

    // The author

    private async void AskAuthor(ViewerDocument document, IReadOnlyList<PdfAnnotation> added)
    {
        // Looked at again: another window can have asked, or Settings answered. One with a dialog open leaves it for next time.
        if (document != Pages.Document || dialogs.IsOpen || !question.ShouldAsk(settings.Author)) return;
        question.MarkAsked();
        var author = await dialogs.AskAuthorAsync();
        Pages.Focus(FocusState.Programmatic);
        if (author is null) return;
        bool kept = settings.SetAuthor(author);
        if (document == Pages.Document)
        {
            Try(_ => document.Highlights.Stamp(added, author));
            Save();
        }
        if (!kept) await SayNotKept();
    }

    private Task SayNotKept() =>
        dialogs.AskAsync("Your settings could not be saved.", "What you chose holds until you close this window.", null, null, "OK");

    private async void ShowSettings()
    {
        if (dialogs.IsOpen) return;
        bool kept = true;
        await dialogs.ShowSettingsAsync(settings.Author, author => kept = settings.SetAuthor(author));
        Pages.Focus(FocusState.Programmatic);
        if (!kept) await SayNotKept();
    }

    private async void RemoveAuthorNames()
    {
        if (Pages.Document is not { } document || dialogs.IsOpen) return;
        int count = document.Highlights.CountAuthors();
        if (!canEdit || count == 0) return;
        var answer = await dialogs.AskAsync(AuthorQuestion.RemovalQuestion(count), AuthorQuestion.RemovalDetail(count), "Remove Names", null, "Cancel");
        Pages.Focus(FocusState.Programmatic);
        if (answer == ContentDialogResult.Primary && document == Pages.Document) Try(_ => document.Highlights.RemoveAuthors());
    }

    // Saving

    private async void Save()
    {
        if (Pages.Document is not { File: not null } document || await TrySaveAsync(document) is not { } error) return;
        if (document != Pages.Document || leaving) return; // whoever is leaving is told
        bool changed = error is FileChangedException;
        var (heading, text) = Explain(document, error);
        switch (await dialogs.AskAsync(heading, text, "Save As\u2026", changed ? "Copy as Markdown" : null, changed ? "Cancel" : "OK"))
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
    }

    private async void SaveAs()
    {
        if (Pages.Document is { File: not null } document) await SaveAsAsync(document);
    }

    /// <returns>Whether it was saved.</returns>
    private async Task<bool> SaveAsAsync(ViewerDocument document)
    {
        if (await PickNewFileAsync(document, Path.GetFileNameWithoutExtension(document.Name), "PDF", ".pdf") is not { } path) return false;
        try
        {
            await document.File!.SaveAsAsync(document, path);
            if (document == Pages.Document) Model.Renamed();
            return true;
        }
        catch (Exception error) when (DocumentOpener.IsExpected(error))
        {
            await dialogs.AskAsync($"\u201C{Path.GetFileName(path)}\u201D could not be saved.", DocumentOpener.SaveReason(error), null, null, "OK");
            return false;
        }
    }

    /// <summary>Asks where to put a new file, beginning beside the document.</summary>
    private async Task<string?> PickNewFileAsync(ViewerDocument document, string name, string kind, string extension)
    {
        var picker = new FileSavePicker(AppWindow.Id) { SuggestedFileName = name, DefaultFileExtension = extension };
        picker.FileTypeChoices.Add(kind, [extension]);
        if (Path.GetDirectoryName(document.File?.Path) is { } folder && Directory.Exists(folder)) picker.SuggestedFolder = folder;
        return (await picker.PickSaveFileAsync())?.Path;
    }

    /// <summary>Saves what is unsaved, so that the document can go; if that fails, the reader decides.</summary>
    /// <returns>False when the reader would rather keep it open.</returns>
    private async Task<bool> LeaveAsync()
    {
        if (leaving) return false;
        leaving = true;
        try
        {
            while (Pages.Document is { Highlights.IsEdited: true } document && await TrySaveAsync(document) is { } error)
            {
                var (heading, text) = Explain(document, error);
                switch (await dialogs.AskAsync(heading, text, "Save As\u2026", "Don\u2019t Save", "Cancel"))
                {
                    case ContentDialogResult.Primary:
                        await SaveAsAsync(document);
                        break; // and look again
                    case ContentDialogResult.Secondary:
                        return true;
                    default:
                        return false;
                }
            }
            return true;
        }
        finally
        {
            leaving = false;
        }
    }

    private async void CloseWindow()
    {
        if (!await LeaveAsync()) return;
        mayClose = true;
        Close();
    }
}
