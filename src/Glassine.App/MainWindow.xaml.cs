using System.ComponentModel;
using Glassine.App.Diagnostics;
using Glassine.App.Services;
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

namespace Glassine.App;

/// <summary>A window on one document. It joins the menus, the model and the page view, and decides nothing itself.</summary>
public sealed partial class MainWindow : Window
{
    private readonly DocumentOpener opener;
    private Opening? latest;

    public ReaderModel Model { get; } = new();

    internal MainWindow(DocumentOpener opener)
    {
        this.opener = opener;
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
        Closed += (_, _) => Pages.Close();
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
            if (opening == latest) Model.Failed(opening.Name, DocumentOpener.Reason(error));
            return;
        }
        if (opening != latest)
        {
            document.Dispose();
            return;
        }

        Pages.FirstDrawn += Drawn;
        Model.Show(document);
        Pages.Show(document);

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
                OutlineList.ItemsSource = Model.Outline.ToList(); // a type of its own, which Native AOT has to know at build time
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
        ErrorLog.Note($"menu focus: {e.OldFocusedElement?.GetType().Name} -> {e.NewFocusedElement?.GetType().Name}, {e.FocusState}, {e.InputDevice}");
        if (Environment.GetEnvironmentVariable("GLASSINE_MENU") != "focus") return;
        if (e.OldFocusedElement is MenuFlyoutItemBase or MenuFlyoutPresenter) DispatcherQueue.TryEnqueue(() => Pages.Focus(FocusState.Programmatic));
    }

    private void OnOutlineClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is OutlineRow { Page: { } page } row) Pages.Go(page, row.Top);
    }

    private void UseOriginalColors() => Model.Paper = null;
    private void UseBlackPaper() => Model.Paper = DarkPaper.Black;
    private void UseCharcoalPaper() => Model.Paper = DarkPaper.Charcoal;
    private void UseGrayPaper() => Model.Paper = DarkPaper.Gray;
}
