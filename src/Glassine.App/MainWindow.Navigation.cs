using System.Runtime.InteropServices;
using Glassine.App.Diagnostics;
using Glassine.App.Services;
using Glassine.Core;
using Glassine.Viewer;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace Glassine.App;

/// <summary>Getting about: links, the contents, back and forward, and going to a page.</summary>
public sealed partial class MainWindow
{
    private PageField? pageField;
    private bool leading; // an entry of the contents was chosen, and the page is on its way there

    private void StartNavigating()
    {
        Pages.LinkClicked += link =>
        {
            if (link.Target.Destination is { } destination && Pages.Document is { } document)
            {
                var (page, top, left) = ViewerDocument.PlaceOf(document.Pdf, destination);
                Pages.Go(page, top, left);
            }
            else if (link.Target.Address is { } address) Follow(address);
        };
        Pages.HistoryChanged += Model.OfferHistory;
        Pages.PlaceChanged += FollowPlace;
        // The mouse's own two buttons, over any part of the window.
        Root.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler((_, e) =>
        {
            var buttons = e.GetCurrentPoint(Root).Properties;
            if (buttons.IsXButton1Pressed) Pages.GoBack();
            else if (buttons.IsXButton2Pressed) Pages.GoForward();
        }), handledEventsToo: true);
    }

    // Links

    /// <summary>Every link that leads out of the document ends here, whatever kind it is and however it was chosen.</summary>
    private async void Follow(string address)
    {
        if (Pages.Document is not { } document || dialogs.IsOpen) return;
        var decision = LinkPolicy.Decide(address, document.Path);
        switch (decision.Action)
        {
            case LinkAction.Open when decision.ToLaunch() is { } uri:
                await OpenAsync(uri);
                break;
            case LinkAction.Confirm when decision.ToLaunch() is { } uri:
                bool yes = await dialogs.AskToOpenAsync(uri.AbsoluteUri);
                Pages.Focus(FocusState.Programmatic);
                if (yes) await OpenAsync(uri);
                break;
            case LinkAction.OpenInGlassine:
                Show(opener.Start(Path.GetFullPath(decision.Target!)));
                break;
            case LinkAction.RevealInExplorer:
                await RevealAsync(Path.GetFullPath(decision.Target!));
                break;
            case LinkAction.Refuse:
                await dialogs.RefuseAsync(address, decision.Refusal);
                Pages.Focus(FocusState.Programmatic);
                break;
        }
    }

    private async Task OpenAsync(Uri uri)
    {
        if (!await Succeeds(() => Handover.OpenAsync(uri))) await SayNotOpened("Windows has no app for this link.", LinkWords.Visible(uri.AbsoluteUri));
    }

    private async Task RevealAsync(string path)
    {
        if (!await Succeeds(() => Handover.ShowAsync(path))) await SayNotOpened($"\u201C{Path.GetFileName(path)}\u201D could not be shown.", "The file is not there, or Windows did not allow it.");
    }

    private async Task SayNotOpened(string heading, string text)
    {
        await dialogs.AskAsync(heading, text, null, null, "OK");
        Pages.Focus(FocusState.Programmatic);
    }

    /// <summary>What Windows cannot do it says in several ways.</summary>
    private static async Task<bool> Succeeds(Func<Task<bool>> work)
    {
        try { return await work(); }
        catch (Exception error) when (error is COMException or IOException or UnauthorizedAccessException or ArgumentException) { return false; }
    }

    private static async void CopyLink(string address)
    {
        if (!await TextClipboard.SetAsync(address)) Beep();
    }

    // The contents

    /// <summary>Marks the entry the reader is in.</summary>
    private void FollowPlace()
    {
        if (leading || Pages.Place is not var (page, top)) return;
        int index = Model.Outline.IndexAt(page, top);
        if (index == OutlineList.SelectedIndex) return;
        Mark(index);
    }

    private void Mark(int index)
    {
        syncing = true;
        OutlineList.SelectedIndex = index;
        syncing = false;
        if (index >= 0) OutlineList.ScrollIntoView(Model.Outline.Visible[index]);
    }

    private void OnOutlineSelected(object sender, SelectionChangedEventArgs e)
    {
        if (syncing) return;
        if (OutlineList.SelectedItem is OutlineEntry entry) Go(entry);
        else DispatcherQueue.TryEnqueue(FollowPlace); // what it was under has been closed over it
    }

    /// <summary>Also for the entry that is marked already.</summary>
    private void OnOutlineClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is OutlineEntry entry) Go(entry);
    }

    private void Go(OutlineEntry entry)
    {
        // As on the Mac, one that leads outside the document does nothing.
        if (entry.Row is not { Page: { } page } row) return;
        // Near the end of the document the window cannot bring it to the top. It stays marked all the same, until the reader moves on.
        leading = true;
        Pages.Go(page, row.Top, row.Left);
        leading = false;
    }

    /// <summary>Left and right close and open, as in any tree.</summary>
    private void OnOutlineKey(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key is not (VirtualKey.Left or VirtualKey.Right) || Viewing.PdfView.IsDown(VirtualKey.Menu) || OutlineList.SelectedItem is not OutlineEntry entry) return;
        var next = e.Key == VirtualKey.Left ? Model.Outline.Left(entry) : Model.Outline.Right(entry);
        if (next != entry)
        {
            OutlineList.SelectedItem = next;
            OutlineList.ScrollIntoView(next);
            OutlineList.UpdateLayout();
            (OutlineList.ContainerFromItem(next) as Control)?.Focus(FocusState.Keyboard);
        }
        e.Handled = true;
    }

    private void OnOutlineRowShown(ListViewBase sender, ContainerContentChangingEventArgs e)
    {
        if (!e.InRecycleQueue && e.Item is OutlineEntry entry) AutomationProperties.SetLevel(e.ItemContainer, entry.Depth + 1);
    }

    // Pages

    private void GoToPreviousPage() => Pages.Go(ScrollCommand.PreviousPage);
    private void GoToNextPage() => Pages.Go(ScrollCommand.NextPage);
    private void GoToFirstPage() => Pages.Go(ScrollCommand.FirstPage);
    private void GoToLastPage() => Pages.Go(ScrollCommand.LastPage);

    private void OnReadoutTapped(object sender, TappedRoutedEventArgs e) => ChoosePage();

    private void ChoosePage()
    {
        if (Pages.Document is not { } document || Model.IsChoosingPage) return;
        pageField = new(document, Model.Page);
        PageBox.Text = pageField.Text;
        PageBox.PlaceholderText = pageField.Placeholder;
        Model.IsChoosingPage = true;
        GiveKeys(PageBox);
    }

    private void OnPageBoxKey(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key is not (VirtualKey.Enter or VirtualKey.Escape)) return;
        int? page = e.Key == VirtualKey.Enter ? pageField?.Target(PageBox.Text) : null;
        Model.IsChoosingPage = false;
        Pages.Focus(FocusState.Programmatic);
        if (page is { } wanted) Pages.Go(wanted);
        e.Handled = true;
    }

    /// <summary>Left for something else, the field goes, and goes nowhere.</summary>
    private void OnPageBoxLeft(object sender, RoutedEventArgs e)
    {
        if (asked != PageBox) Model.IsChoosingPage = false;
    }
}
