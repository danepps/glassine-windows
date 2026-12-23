using System.ComponentModel;
using System.Runtime.InteropServices;
using Glassine.App.Diagnostics;
using Glassine.App.Services;
using Glassine.App.Viewing;
using Glassine.Core;
using Glassine.Viewer;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.Windows.Storage.Pickers;
using Windows.System;
using DispatcherQueuePriority = Microsoft.UI.Dispatching.DispatcherQueuePriority; // Windows.System has one too

namespace Glassine.App;

/// <summary>A window on one document. It joins the menus, the model and the page view, and decides nothing itself.</summary>
public sealed partial class MainWindow : Window
{
    /// <summary>How long the reader stops typing before the search begins.</summary>
    private static readonly TimeSpan typingPause = TimeSpan.FromMilliseconds(250);

    private readonly DocumentOpener opener;
    private readonly DispatcherTimer typing = new() { Interval = typingPause };
    private Opening? latest;
    private TextBox? asked; // a field that is to have the keys once the menu has given them up
    private bool syncing;

    public ReaderModel Model { get; } = new();

    public FindSession Find { get; }

    internal MainWindow(DocumentOpener opener, SettingsStore settings)
    {
        this.opener = opener;
        this.settings = settings;
        Find = new(work => DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () => work()));
        InitializeComponent();
        // The + and - of the main keyboard, which VirtualKey has no names for,
        // so XAML cannot say them. Shift, because + is above = on many layouts.
        const VirtualKey plus = (VirtualKey)187, minus = (VirtualKey)189;
        ZoomInItem.KeyboardAccelerators.Add(new() { Key = plus, Modifiers = VirtualKeyModifiers.Control });
        ZoomInItem.KeyboardAccelerators.Add(new() { Key = plus, Modifiers = VirtualKeyModifiers.Control | VirtualKeyModifiers.Shift });
        ZoomOutItem.KeyboardAccelerators.Add(new() { Key = minus, Modifiers = VirtualKeyModifiers.Control });

        Title = Model.WindowTitle;
        AppWindow.Resize(new(1100, 900));
        SystemBackdrop = Probe.Backdrop switch
        {
            "mica" => new MicaBackdrop(),
            "mica-alt" => new MicaBackdrop { Kind = MicaKind.BaseAlt },
            "acrylic" => new DesktopAcrylicBackdrop(),
            "clear" => new ClearBackdrop(this, blurred: false),
            "blurred" => new ClearBackdrop(this, blurred: true),
            _ => null,
        };
        if (Probe.Backdrop is not null)
        {
            Root.Background = null;
            ClearBackdrop.Report();
        }

        Model.PropertyChanged += OnModelChanged;
        Pages.PageChanged += Model.PageChanged;
        Pages.ZoomChanged += Model.ZoomChanged;
        Pages.Find = Find;
        Pages.SelectionChanged += () =>
        {
            CopyItem.IsEnabled = Pages.Selection is not null && Pages.Document is { CanCopy: true };
            Offer();
        };
        Pages.CopyAsked += Copy;
        ResultsList.ItemsSource = Find.Hits;
        Find.Shown += hit => SelectResult(hit);
        typing.Tick += (_, _) => FindTyped();
        StartHighlighting();
        StartNavigating();
        Closed += (_, _) =>
        {
            Find.SetDocument(null);
            Pages.Close();
        };
    }

    /// <summary>Shows a document once it is open, unless another has been asked for by then.</summary>
    internal async void Show(Opening opening)
    {
        latest = opening;
        if (!opening.Document.IsCompleted) Model.Opening(opening.Name);
        ViewerDocument document;
        try
        {
            document = await opening.Document;
        }
        catch (Exception error)
        {
            if (opening != latest) return;
            string reason = DocumentOpener.Reason(error);
            if (Model.HasDocument) // it stays, and there is no room for words over it
            {
                Model.Stayed();
                await dialogs.AskAsync($"\u201C{opening.Name}\u201D could not be opened.", reason, null, null, "OK");
                Pages.Focus(FocusState.Programmatic);
            }
            else Model.Failed(opening.Name, reason);
            return;
        }
        // The one there now may have changes that cannot be saved.
        if (opening != latest || !await LeaveAsync() || opening != latest)
        {
            document.Dispose();
            if (opening == latest) Model.Stayed();
            return;
        }

        Pages.FirstDrawn += Drawn;
        typing.Stop();
        FindField.Text = "";
        Find.SetDocument(document.Pdf); // before the page view closes the last one
        Model.Show(document);
        Pages.Show(document);
        BeginHighlighting(document);

        async void Drawn()
        {
            Pages.FirstDrawn -= Drawn;
            LaunchTimeline.MarkFrame("page shown", thenWrite: true);
            // After the page, so as not to hold it up.
            var outline = await Task.Run(() => document.Outline);
            Model.ShowOutline(document, outline);
            if (Probe.ScrollPath is { } path) ScrollProbe.Run(Pages, path);
        }
    }

    private void OnModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(ReaderModel.WindowTitle):
                Title = Model.WindowTitle;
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
            case nameof(ReaderModel.Paper):
                Pages.Paper = Model.Paper;
                Root.RequestedTheme = Model.Paper is null ? ElementTheme.Default : ElementTheme.Dark;
                AppWindow.TitleBar.PreferredTheme = Model.Paper is null ? TitleBarTheme.UseDefaultAppMode : TitleBarTheme.Dark;
                break;
        }
    }

    private async void ChooseFile()
    {
        var picker = new FileOpenPicker(AppWindow.Id);
        foreach (string extension in DocumentOpener.Extensions) picker.FileTypeFilter.Add(extension);
        if (await picker.PickSingleFileAsync() is { } file) Show(opener.Start(file.Path));
    }

    /// <summary>When a menu closes, the keys go back to the page and not to the menu's name.</summary>
    private void OnMenuGettingFocus(UIElement sender, GettingFocusEventArgs e)
    {
        // An open menu is in a layer of its own, not under this window's root.
        for (var from = e.OldFocusedElement; from is not null; from = VisualTreeHelper.GetParent(from))
            if (from == Root) return;
        if (e.OldFocusedElement is not null) DispatcherQueue.TryEnqueue(() =>
        {
            if (asked is { } field) field.Focus(FocusState.Programmatic);
            else Pages.Focus(FocusState.Programmatic);
        });
    }

    private async void Copy()
    {
        if (Pages.Document is not { CanCopy: true } document || Pages.Selection is not { } selection) return;
        try
        {
            string text = await Task.Run(() => document.CopyText(selection, WordList.Find()));
            if (text.Length > 0 && !await TextClipboard.SetAsync(text)) Beep();
        }
        catch (ObjectDisposedException)
        {
            // Closed meanwhile.
        }
    }

    // Finding

    private void OpenFind()
    {
        if (!Model.HasDocument) return;
        Model.OpenFind();
        GiveKeys(FindField);
    }

    private void GiveKeys(TextBox field)
    {
        field.Focus(FocusState.Programmatic);
        field.SelectAll();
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
        if (!Find.Search(FindField.Text)) return;
        if (Find.Query.Length > 0) Model.ShowPane(SidebarPane.Results);
        else Model.DismissResults();
    }

    private void FindNext() => Step(1);

    private void FindPrevious() => Step(-1);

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
        else if (ReferenceEquals(sender, ResultsPane) && !Model.ShowsResults) OpenFind();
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
        if (e.ClickedItem is FindHit hit) Find.Show(hit.Index);
    }

    private static void Beep() => MessageBeep(0);

    [LibraryImport("user32")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool MessageBeep(uint sound);

    private void UseOriginalColors() => Model.Paper = null;
    private void UseBlackPaper() => Model.Paper = DarkPaper.Black;
    private void UseCharcoalPaper() => Model.Paper = DarkPaper.Charcoal;
    private void UseGrayPaper() => Model.Paper = DarkPaper.Gray;
}
