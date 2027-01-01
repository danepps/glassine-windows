using System.ComponentModel;
using System.Runtime.InteropServices;
using Glassine.App.Diagnostics;
using Glassine.App.Services;
using Glassine.App.Viewing;
using Glassine.Core;
using Glassine.Pdf;
using Glassine.Viewer;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;
using DispatcherQueuePriority = Microsoft.UI.Dispatching.DispatcherQueuePriority; // Windows.System has one too

namespace Glassine.App;

/// <summary>
/// One document in its tab, with everything that is its own: place, zoom,
/// sidebar, selection, finding, undoing and the way back. It joins the model
/// and the page view, and decides nothing itself.
/// </summary>
public sealed partial class ReaderView : UserControl
{
    /// <summary>How long the reader stops typing before the search begins.</summary>
    private static readonly TimeSpan typingPause = TimeSpan.FromMilliseconds(250);

    /// <summary>The longest a scroll goes unsaved, as on the Mac.</summary>
    private static readonly TimeSpan placePause = TimeSpan.FromSeconds(1);

    private readonly MainWindow window;
    private readonly AppServices app;
    private readonly DispatcherTimer typing = new() { Interval = typingPause }, placing = new() { Interval = placePause };
    // Keep the path and style, but never a completed task holding an earlier revision.
    private (string Path, MarkdownLook Look)? latest;
    private Opening? pendingOpen;
    private bool waitingForOutline;
    private Control? asked; // a field that is to have the keys once the menu has given them up
    private bool syncing;

    public ReaderModel Model { get; } = new();

    public FindSession Find { get; }

    internal ReaderView(MainWindow window, AppServices app)
    {
        (this.window, this.app) = (window, app);
        Find = new(work => DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () => work()));
        InitializeComponent();
        Model.PropertyChanged += OnModelChanged;
        SizeChanged += (_, _) => ArrangeTools();
        Pages.DrawingProblem += ReportDrawingProblem;
        Pages.PageChanged += Model.PageChanged;
        Pages.ZoomChanged += Model.ZoomChanged;
        Pages.Find = Find;
        Pages.FirstDrawn += OnFirstDrawn;
        Pages.SelectionChanged += Offer;
        Pages.CopyAsked += () => Copy(isRaw: false);
        Pages.PlaceChanged += () =>
        {
            if (Pages.Document is { NeedsPages: true }) Model.ProgressChanged(Pages.Progress);
            if (!placing.IsEnabled) placing.Start();
        };
        ResultsList.ItemsSource = Find.Hits;
        Find.Shown += hit => SelectResult(hit);
        typing.Tick += (_, _) => FindTyped();
        placing.Tick += (_, _) =>
        {
            placing.Stop();
            KeepPlace();
            app.SaveHistory();
        };
        Loaded += (_, _) =>
        {
            // The document can be shown, or its password asked for, before this, when nothing
            // takes the focus. But a reader who is quick with Ctrl+F is in the find field.
            if (!Dialogs.IsOpen && FocusManager.GetFocusedElement(XamlRoot) is not (TextBox or PasswordBox)) TakeKeys();
        };
        StartHighlighting();
        StartNavigating();
    }

    private Dialogs Dialogs => window.Dialogs;

    /// <summary>The full path of the document, or of what is being opened.</summary>
    internal string FilePath => Pages.Document?.Path ?? latest?.Path ?? "";

    /// <summary>What was to be opened could not be, and the reason is all there is to see.</summary>
    internal bool HasFailed { get; private set; }

    /// <summary>Shows a document once it is open, unless another has been asked for by then.</summary>
    internal async void Show(Opening opening)
    {
        var previous = pendingOpen;
        pendingOpen = opening;
        latest = (opening.Path, opening.Look);
        previous?.Stop.Cancel();
        CancelReload();
        if (!opening.Document.IsCompleted && Pages.Document is null) Model.Opening(opening.Name);
        ViewerDocument document;
        try
        {
            document = await opening.Document;
            if (!ReferenceEquals(pendingOpen, opening))
            {
                document.Dispose();
                return;
            }
        }
        catch (Exception error)
        {
            if (!ReferenceEquals(pendingOpen, opening)) return;
            pendingOpen = null; // closing the error dialog should resume file checks
            if (Pages.Document?.Source is { } displayed) latest = (opening.Path, displayed.Look);
            if (error is PdfPasswordException locked) AskPassword(locked.PasswordWasGiven);
            else if (Pages.Document is not null) await Dialogs.AskAsync($"\u201C{opening.Name}\u201D could not be typeset again.", DocumentOpener.Reason(error), null, null, "OK");
            else window.CouldNotOpen(this, opening.Name, DocumentOpener.Reason(error));
            return;
        }
        finally
        {
            if (ReferenceEquals(pendingOpen, opening)) pendingOpen = null;
            opening.Stop.Dispose();
        }

        Put(document);
    }

    /// <summary>Shows a document that is open, in place of the one there may be, which is then another version of it.</summary>
    private void Put(ViewerDocument document)
    {
        bool again = Pages.Document is not null;
        string path = document.Path!;
        var place = again ? PlaceIn(document) : app.History.PositionIn(path);
        waitingForOutline = !again;
        PasswordField.Password = "";
        Find.SetDocument(document.Pdf, again); // before the page view closes the last one
        if (again) Model.ShowAgain(document);
        else Model.Show(document, place?.Sidebar);
        Pages.Show(document, place);
        BeginHighlighting(document, again);
        // After the first page, so as not to hold it up; or soon, when the tab is out of sight.
        DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () => FollowFile(document));
        if (again)
        {
            if (Model.IsChoosingPage) pageField = new(document, Model.Page);
            return;
        }
        Pages.Focus(FocusState.Programmatic);
        app.History.Opened(path, document.File is null ? null : document.Pdf.PageCount);
        app.SaveHistory();
    }

    // A sleeping tab can reload many times before drawing anything. Only the
    // current revision needs a callback, and reloads already have their outline.
    private async void OnFirstDrawn()
    {
        LaunchTimeline.MarkFrame("page shown", thenWrite: true);
        if (!waitingForOutline || Pages.Document is not { } document) return;
        waitingForOutline = false;
        try
        {
            var outline = await Task.Run(() => document.Outline);
            if (document != Pages.Document) return;
            Model.ShowOutline(document, outline);
            if (!Model.IsFinding && Model.ShowsContents) CloseOverlay();
        }
        catch (ObjectDisposedException)
        {
            return; // closed meanwhile
        }
        if (Probe.ScrollPath is { } results) ScrollProbe.Run(Pages, results);
    }

    /// <summary>Says in the tab itself why the document could not be opened.</summary>
    internal void Fail(string name, string reason)
    {
        HasFailed = true;
        Model.Failed(name, reason);
    }

    /// <summary>Typesets Markdown again if it is to look otherwise.</summary>
    internal void Restyle(MarkdownLook look)
    {
        if (HasFailed || latest is not { } opening || opening.Look == look || !LinkPolicy.IsMarkdown(opening.Path)) return;
        Show(app.Opener.Start(opening.Path, look));
    }

    /// <summary>The reader's place in another version of the document: in Markdown by its heading, and in a PDF, or failing a heading, by its page.</summary>
    private ReadingPosition? PlaceIn(ViewerDocument again)
    {
        if (Pages.Document is not { } before || Pages.Position is not { } here) return null;
        // Place includes a pixel of tolerance for choosing a heading. Never add it to the saved offset.
        if (again.File is null && ReadingAnchor.At(here.Page, here.Top ?? 0, before.Outline, before.PageSizes, Pages.Place?.Top)
            ?.In(again.Outline, again.PageSizes) is var (at, down))
            return here with { Page = at, Top = down };
        return here with { Page = Math.Min(here.Page, again.PageSizes.Count - 1) };
    }

    /// <summary>Notes where the reader is, while the tab is still in front and laid out.</summary>
    internal void KeepPlace()
    {
        if (Pages.Document is not { Path: { } path } || Pages.Position is not { } here) return;
        app.History.Remember(path, here with { Sidebar = Model.SidebarToKeep ?? app.History.PositionIn(path)?.Sidebar });
    }

    /// <summary>Another tab is in front.</summary>
    internal void Rest()
    {
        KeepPlace();
        Visibility = Visibility.Collapsed;
        Pages.Rest();
    }

    internal void Wake()
    {
        Visibility = Visibility.Visible;
        Pages.Wake();
        LookAtFile();
    }

    /// <summary>Gives the keys to the field that has asked for them, or to the page.</summary>
    internal void TakeKeys() => (asked ?? (Model.IsLocked ? PasswordField : Pages)).Focus(FocusState.Programmatic);

    /// <summary>The tab is closing. What is unsaved has been seen to.</summary>
    internal void Close()
    {
        latest = null;
        var previous = pendingOpen;
        pendingOpen = null;
        previous?.Stop.Cancel();
        UnfollowFile();
        typing.Stop();
        placing.Stop();
        savingSoon.Stop();
        Find.SetDocument(null);
        Pages.Close();
    }

    /// <summary>Closes and keeps nothing of the document, for the window goes on and XAML can keep a view for a while after it has gone.</summary>
    internal void LetGo()
    {
        Close();
        ForgetHighlights();
        Model.Release();
        pageField = null;
        PasswordField.Password = "";
    }

    // The password. It is handed to the document's opening and kept nowhere here.

    private void AskPassword(bool wasWrong)
    {
        PasswordField.Password = "";
        Model.AskPassword(wasWrong);
        GiveKeys(PasswordField);
    }

    private void Unlock()
    {
        if (latest is { } opening && PasswordField.Password.Length > 0) Show(app.Opener.Start(opening.Path, opening.Look, PasswordField.Password));
    }

    private void Cancel() => window.CloseTab(this);

    private void OnLockKey(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Escape) Cancel();
        else if (e.Key == VirtualKey.Enter && e.OriginalSource is not Button) Unlock();
        else return;
        e.Handled = true;
    }

    private void OnModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(ReaderModel.WindowTitle):
                window.Rename(this);
                break;
            case nameof(ReaderModel.Outline):
                OutlineList.ItemsSource = Model.Outline.Visible;
                FollowPlace();
                break;
            case nameof(ReaderModel.Pane):
                var button = Model.Pane switch
                {
                    SidebarPane.Results => ResultsPane,
                    SidebarPane.Highlights => HighlightsPane,
                    _ => ContentsPane,
                };
                button.IsChecked = true;
                if (Model.ShowsHighlights) ListHighlights();
                break;
        }
    }

    /// <param name="isRaw">As the text is on the page, line breaks, hyphens and all, and not as <see cref="CopyCleanup"/> makes it.</param>
    internal async void Copy(bool isRaw)
    {
        if (Pages.Document is not { CanCopy: true } document || Pages.Selection is not { } selection) return;
        try
        {
            string text = await Task.Run(() => isRaw ? document.RawText(selection) : document.CopyText(selection, WordList.Find()));
            if (text.Length > 0 && !await TextClipboard.SetAsync(text)) ShowNotice("Couldn’t copy the selection. Please try again.");
        }
        catch (ObjectDisposedException)
        {
            // Closed meanwhile.
        }
    }

    // Finding

    internal void OpenFind()
    {
        if (!Model.HasDocument) return;
        Model.OpenFind(openResults: !Narrow);
        GiveKeys(FindField);
    }

    /// <summary>Searches for what is selected. As on the Mac, the keys stay with the page.</summary>
    internal async void FindSelection()
    {
        if (Pages.Document is not { } document || Pages.Selection is not { } selection) return;
        try
        {
            var (words, _) = await Task.Run(() => document.WordsToFind(selection));
            if (document != Pages.Document) return;
            if (words.Length == 0)
            {
                Beep();
                return;
            }
            Model.OpenFind(openResults: !Narrow);
            FindField.Text = words;
            typing.Stop();
            Find.Search(words, acrossLines: true);
            Model.ShowPane(SidebarPane.Results, open: !Narrow);
        }
        catch (ObjectDisposedException)
        {
            // Closed meanwhile.
        }
    }

    private void GiveKeys(Control field)
    {
        field.Focus(FocusState.Programmatic);
        (field as TextBox)?.SelectAll();
        // Chosen from the menu, it has to wait for the menu to give up the keys.
        asked = field;
        DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
        {
            if (asked != field) return;
            field.Focus(FocusState.Programmatic);
            asked = null;
        });
    }

    private void CloseFind()
    {
        typing.Stop();
        FindField.Text = "";
        Find.Start("");
        Model.CloseFind();
        Pages.Focus(FocusState.Programmatic);
    }

    private void OnFindTyped(object sender, TextChangedEventArgs e)
    {
        typing.Stop();
        if (string.IsNullOrWhiteSpace(FindField.Text)) FindTyped();
        else typing.Start();
    }

    private void FindTyped()
    {
        typing.Stop();
        if (!Find.Search(FindField.Text, acrossLines: true)) return;
        if (Find.Query.Length > 0) Model.ShowPane(SidebarPane.Results, open: !Narrow);
        else Model.DismissResults();
    }

    internal void FindNext() => Step(1);

    internal void FindPrevious() => Step(-1);

    private void Step(int by)
    {
        // What was just typed and has not been searched for yet comes first.
        bool isNew = typing.IsEnabled && FindField.Text.Trim() != Find.Query;
        typing.Stop();
        if (isNew) FindTyped();
        else if (FindField.Text.Trim().Length == 0) OpenFind();
        else if (!Find.Step(by, FindField.Text)) Beep();
    }

    /// <summary>Before the field itself has the key.</summary>
    private void OnFindFieldKey(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Enter) return;
        Step(PdfView.IsDown(VirtualKey.Shift) ? -1 : 1);
        e.Handled = true;
    }

    private void OnFindBarKey(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Escape) return;
        CloseFind();
        e.Handled = true;
    }

    private void OnPaneChosen(object sender, RoutedEventArgs e)
    {
        if (ReferenceEquals(sender, ContentsPane) && !Model.ShowsContents) Model.ShowPane(SidebarPane.Contents);
        else if (ReferenceEquals(sender, ResultsPane) && !Model.ShowsResults)
        {
            Model.OpenFind();
            GiveKeys(FindField);
        }
        else if (ReferenceEquals(sender, HighlightsPane) && !Model.ShowsHighlights) ShowHighlights();
    }

    private void SelectResult(FindHit hit)
    {
        syncing = true;
        ResultsList.SelectedIndex = hit.Index;
        syncing = false;
        ResultsList.ScrollIntoView(hit);
    }

    private void OnResultSelected(object sender, SelectionChangedEventArgs e)
    {
        if (!syncing && ResultsList.SelectedIndex is >= 0 and var index && index != Find.Index) Find.Show(index);
    }

    /// <summary>Also for the row that is selected already.</summary>
    private void OnResultClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is not FindHit hit) return;
        Find.Show(hit.Index);
        CloseOverlay();
    }

    internal static void Beep() => MessageBeep(0);

    [LibraryImport("user32")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool MessageBeep(uint sound);
}
