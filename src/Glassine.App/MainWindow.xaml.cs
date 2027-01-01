using System.ComponentModel;
using Glassine.App.Diagnostics;
using Glassine.App.Services;
using Glassine.App.Viewing;
using Glassine.Core;
using Glassine.Pdf;
using Glassine.Viewer;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.Windows.Storage.Pickers;
using Windows.System;
using Windows.UI.ViewManagement;

namespace Glassine.App;

/// <summary>The window: its menus, which act on the tab in front, and how things look. The tabs are in MainWindow.Tabs.cs.</summary>
public sealed partial class MainWindow : Window, INotifyPropertyChanged
{
    private readonly AppServices app;
    private readonly ReaderModel nothing = new(); // what the menus go by when no document is in front
    private readonly UISettings system = new();
    private readonly Microsoft.UI.System.ThemeSettings theme;

    internal MainWindow(AppServices app)
    {
        this.app = app;
        InitializeComponent();
        Dialogs = new(Root);
        Printer = new(this);
        Dialogs.Closed += () =>
        {
            foreach (var tab in tabs) tab.Reader?.LookAtFile(); // none was read again meanwhile
        };
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(Handle);

        // The + and - of the main keyboard, which VirtualKey has no names for, so
        // XAML cannot say them. Shift, because + is above = on many layouts.
        const VirtualKey plus = (VirtualKey)187, minus = (VirtualKey)189;
        ZoomInItem.KeyboardAccelerators.Add(new() { Key = plus, Modifiers = VirtualKeyModifiers.Control });
        ZoomInItem.KeyboardAccelerators.Add(new() { Key = plus, Modifiers = VirtualKeyModifiers.Control | VirtualKeyModifiers.Shift });
        ZoomOutItem.KeyboardAccelerators.Add(new() { Key = minus, Modifiers = VirtualKeyModifiers.Control });
        foreach (var color in HighlightColor.All) HighlightInMenu.Items.Add(ReaderView.ColorItem(color, () => Reader?.HighlightIn(color.Color)));

        Title = Model.WindowTitle;
        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "Glassine.ico")); // else the taskbar and Alt+Tab may show a plain one
        PlaceWindow();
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

        // The mouse's own two buttons, over any part of the window.
        Root.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler((_, e) =>
        {
            var buttons = e.GetCurrentPoint(Root).Properties;
            if (buttons.IsXButton1Pressed) GoBack();
            else if (buttons.IsXButton2Pressed) GoForward();
        }), handledEventsToo: true);

        // AccessibilitySettings.HighContrastChanged needs a CoreWindow. WinUI desktop
        // has an AppWindow, so keep one ThemeSettings subscription for all its tabs.
        theme = Microsoft.UI.System.ThemeSettings.CreateForWindowId(AppWindow.Id);
        ShowLook();
        app.Settings.Changed += ShowLook;
        system.ColorValuesChanged += OnColorsChanged;
        theme.Changed += OnColorsChanged;
        Activated += (_, e) =>
        {
            if (e.WindowActivationState == WindowActivationState.Deactivated) return;
            current?.Recents?.Reload(); // dates and places move on
            Reader?.LookAtFile();
        };
        AppWindow.Closing += (_, e) =>
        {
            Reader?.KeepPlace(); // by the time it has closed, the page is no longer anywhere
            mayClose |= !Printer.IsPrinting && !tabs.Any(tab => tab.Reader is { HoldsUpClosing: true });
            if (mayClose) return;
            e.Cancel = true;
            CloseWindow();
        };
        Closed += (_, _) =>
        {
            app.Settings.Changed -= ShowLook;
            system.ColorValuesChanged -= OnColorsChanged;
            theme.Changed -= OnColorsChanged;
            foreach (var tab in tabs) tab.Reader?.Close();
            KeepWindow();
            app.History.Save();
        };
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    internal Dialogs Dialogs { get; }

    internal Printer Printer { get; }

    private ReaderView? Reader => current?.Reader;

    /// <summary>That of the tab in front.</summary>
    public ReaderModel Model => Reader?.Model ?? nothing;

    /// <summary>In the document or, by name, in the list of recent ones.</summary>
    private bool CanFind(bool hasDocument) => hasDocument || current?.Recents is not null;

    // How things look

    private void OnColorsChanged(object sender, object args) => DispatcherQueue.TryEnqueue(ShowLook);

    private bool SystemIsDark => system.GetColorValue(UIColorType.Background).R < 128;

    /// <summary>Has every tab look as the settings say.</summary>
    private void ShowLook()
    {
        var settings = app.Settings.Current;
        bool isDark = settings.IsDark(SystemIsDark);
        var paper = settings.PaperInUse(SystemIsDark);
        Root.RequestedTheme = isDark ? ElementTheme.Dark : ElementTheme.Light;
        AppWindow.TitleBar.PreferredTheme = isDark ? TitleBarTheme.Dark : TitleBarTheme.Light;
        foreach (var (item, itsPaper) in ((RadioMenuFlyoutItem, DarkPaper?)[])[(OriginalColors, null), (BlackPaper, DarkPaper.Black), (CharcoalPaper, DarkPaper.Charcoal), (GrayPaper, DarkPaper.Gray)])
            item.IsChecked = itsPaper == paper;
        foreach (var tab in tabs)
        {
            if (tab.Reader is not { } reader) continue;
            reader.Pages.SetContrast(theme.HighContrast);
            reader.Pages.Paper = paper;
            reader.Restyle(settings.Markdown);
        }
    }

    private void Use(DarkPaper? paper) => app.Settings.Update(settings => settings.Showing(paper, SystemIsDark));

    private void UseOriginalColors() => Use(null);
    private void UseBlackPaper() => Use(DarkPaper.Black);
    private void UseCharcoalPaper() => Use(DarkPaper.Charcoal);
    private void UseGrayPaper() => Use(DarkPaper.Gray);

    internal Task SayNotKept() =>
        Dialogs.AskAsync("Your settings could not be saved.", "What you chose holds until you close this window.", null, null, "OK");

    private async void ShowSettings()
    {
        if (Dialogs.IsOpen) return;
        bool kept = true;
        bool clear = await Dialogs.ShowSettingsAsync(app.Settings.Current, change => kept = app.Settings.Update(change));
        TakeKeys();
        if (!kept) await SayNotKept();
        if (clear) ClearHistory();
    }

    /// <summary>
    /// Asks, and then forgets the recent documents and the places kept. On the
    /// Mac, Clear Menu empties only the system's list of recent files.
    /// </summary>
    internal async void ClearHistory()
    {
        if (Dialogs.IsOpen) return;
        var answer = await Dialogs.AskAsync("Clear history?",
            "This removes the list of recent documents, and the place Glassine remembers in each document you have read. The documents themselves are not touched.\n\n"
            + "Open documents stay open, and your place in them is remembered again from now on. This cannot be undone.",
            "Clear History", null, "Cancel", ContentDialogButton.Close);
        if (answer == ContentDialogResult.Primary)
        {
            app.History.Clear();
            foreach (var tab in tabs) tab.Recents?.Reload();
            if (!await Task.Run(app.History.Save))
                await Dialogs.AskAsync("The history could not be cleared.", "Windows did not let Glassine write its file. It will be tried again while Glassine is open.", null, null, "OK");
        }
        TakeKeys();
    }

    private void ShowPageText() => Reader?.ShowPageText();

    private async void ShowShortcuts()
    {
        if (Dialogs.IsOpen) return;
        await Dialogs.AskAsync("Keyboard shortcuts",
            "Ctrl+O    Open a file\nCtrl+Tab    Next tab\nCtrl+Shift+Tab    Previous tab\nCtrl+W    Close tab\n" +
            "F6 or Shift+F6    Move between areas\nF4    Toggle sidebar\nCtrl+G    Go to page or percentage\n" +
            "Ctrl+F    Find\nF3 or Shift+F3    Next or previous match\nCtrl+Shift+R    Read page text\n" +
            "Ctrl++ or Ctrl+−    Zoom in or out\nCtrl+0    Fit width\nCtrl+1    Actual size\n" +
            "Ctrl+Shift+H    Highlight selection\nCtrl+P    Print\nCtrl+,    Settings", null, null, "Close");
        TakeKeys();
    }

    private async void ShowAbout()
    {
        if (Dialogs.IsOpen) return;
        await Dialogs.ShowAboutAsync(ErrorLog.Build, ErrorLog.Location);
        TakeKeys();
    }

    // The keys

    /// <summary>Before anything in the window has the key.</summary>
    private void OnKey(object sender, KeyRoutedEventArgs e)
    {
        if (PdfView.IsDown(VirtualKey.Menu) || Dialogs.IsOpen) return;
        if (!PdfView.IsDown(VirtualKey.Control))
        {
            if (e.Key == VirtualKey.F6 && Reader is { Model.HasDocument: true } reader)
            {
                reader.MoveFocus(PdfView.IsDown(VirtualKey.Shift));
                e.Handled = true;
            }
            return;
        }
        const VirtualKey comma = (VirtualKey)188;
        bool shift = PdfView.IsDown(VirtualKey.Shift);
        switch (e.Key)
        {
            case comma when !shift: // as an accelerator it would not come out of a text box, which takes it for an accent
                ShowSettings();
                break;
            case VirtualKey.R when shift && Model.HasDocument:
                ShowPageText();
                break;
            case VirtualKey.Tab:
                Step(shift ? -1 : 1);
                break;
            case VirtualKey.Z or VirtualKey.Y when FocusManager.GetFocusedElement(Root.XamlRoot) is not (TextBox or PasswordBox): // they have an undo of their own
                if (e.Key == VirtualKey.Y || shift) Redo();
                else Undo();
                break;
            default:
                return;
        }
        e.Handled = true;
    }

    /// <summary>When a menu closes, the keys go back to the page and not to the menu's name.</summary>
    private void OnMenuGettingFocus(UIElement sender, GettingFocusEventArgs e)
    {
        // An open menu is in a layer of its own, not under this window's root.
        for (var from = e.OldFocusedElement; from is not null; from = VisualTreeHelper.GetParent(from))
            if (from == Root) return;
        if (e.OldFocusedElement is not null) DispatcherQueue.TryEnqueue(TakeKeys);
    }

    internal (double Width, double Height) MenuSize => (Menus.ActualWidth, Menus.ActualHeight);

    private void OnMenusSized(object sender, SizeChangedEventArgs e)
    {
        foreach (var tab in tabs) tab.Reader?.ArrangeTools();
    }

    /// <summary>A menu has opened with an item that depends on every page.</summary>
    private void OnWholeItemLoaded(object sender, RoutedEventArgs e) => Reader?.OfferWhole();

    // The menus

    private async void ChooseFiles()
    {
        var files = await Dialogs.PickAsync(async () =>
        {
            var picker = new FileOpenPicker(AppWindow.Id);
            foreach (string extension in DocumentOpener.Extensions) picker.FileTypeFilter.Add(extension);
            return await picker.PickMultipleFilesAsync();
        });
        foreach (var file in files ?? []) Open(file.Path);
    }

    internal void ChooseOther() => ChooseFiles();

    private void OpenFind()
    {
        if (current?.Recents is { } recents) recents.Find();
        else Reader?.OpenFind();
    }

    private void Save() => Reader?.Save();
    private void SaveAs() => Reader?.SaveAs();
    private void Print() => Reader?.Print();
    private void ExportAsPdf() => Reader?.ExportAsPdf();
    private void ExportHighlights() => Reader?.ExportHighlights();
    private void Undo() => Reader?.Undo();
    private void Redo() => Reader?.Redo();
    private void Copy() => Reader?.Copy(isRaw: false);
    private void CopyRaw() => Reader?.Copy(isRaw: true);
    private void SelectAll() => Reader?.Pages.SelectAll();
    private void HighlightSelection() => Reader?.HighlightSelection();
    private void RemoveAuthorNames() => Reader?.RemoveAuthorNames();
    private void FindNext() => Reader?.FindNext();
    private void FindPrevious() => Reader?.FindPrevious();
    private void FindSelection() => Reader?.FindSelection();
    private void ShowHighlights() => Reader?.ShowHighlights();
    private void ZoomIn() => Reader?.Pages.ZoomIn();
    private void ZoomOut() => Reader?.Pages.ZoomOut();
    private void FitWidth() => Reader?.Pages.FitWidth();
    private void ShowActualSize() => Reader?.Pages.ShowActualSize();
    private void GoToPreviousPage() => Reader?.Pages.Go(ScrollCommand.PreviousPage);
    private void GoToNextPage() => Reader?.Pages.Go(ScrollCommand.NextPage);
    private void GoToFirstPage() => Reader?.Pages.Go(ScrollCommand.FirstPage);
    private void GoToLastPage() => Reader?.Pages.Go(ScrollCommand.LastPage);
    private void ChoosePage() => Reader?.ChoosePage();
    private void GoBack() => Reader?.Pages.GoBack();
    private void GoForward() => Reader?.Pages.GoForward();
}
