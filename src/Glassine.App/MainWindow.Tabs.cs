using System.Runtime.InteropServices;
using Glassine.App.Diagnostics;
using Glassine.App.Services;
using Glassine.App.Viewing;
using Glassine.Core;
using Glassine.Viewer;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using DispatcherQueuePriority = Microsoft.UI.Dispatching.DispatcherQueuePriority;

namespace Glassine.App;

/// <summary>The tabs: opening, choosing and closing them.</summary>
public sealed partial class MainWindow
{
    /// <summary>A tab, with a document in it or the list of recent ones.</summary>
    /// <param name="From">The tab it was opened from, to go back to if nothing comes of it.</param>
    private sealed class Tab(TabViewItem item, Tab? from)
    {
        public TabViewItem Item { get; } = item;
        public Tab? From { get; set; } = from;

        /// <summary>It showed the list of recent documents, and is to do so again if what was chosen cannot be opened.</summary>
        public bool BeganAsRecents { get; set; }

        public UserControl? View { get; set; }
        public ReaderView? Reader => View as ReaderView;
        public RecentsView? Recents => View as RecentsView;
    }

    private readonly List<Tab> tabs = []; // in no order; the strip has that
    private Tab? current;
    private bool closing, mayClose;

    // Opening

    /// <summary>Opens a file in a tab of its own, or goes to the one it is in already. It takes the place of a tab with nothing in it.</summary>
    /// <param name="started">Its opening, when that has been begun already.</param>
    internal void Open(string file, Opening? started = null)
    {
        string path = Path.GetFullPath(file);
        var spare = current is { Recents: not null } or { Reader.HasFailed: true } ? current : null;
        if (tabs.FirstOrDefault(tab => tab.Reader is { HasFailed: false } reader && ReadingHistory.IsSame(reader.FilePath, path)) is { } there)
        {
            BringForward(there);
            if (spare is not null) Remove(spare);
            return;
        }
        if (tabs.Any(tab => tab.Reader?.OutputPath is { } target && PdfExport.IsDocument(path, target)))
        {
            _ = Dialogs.AskAsync($"\u201C{Path.GetFileName(path)}\u201D is being saved.", "Try opening it again when saving finishes.", null, null, "OK");
            return;
        }
        var tab = spare ?? Add();
        tab.BeganAsRecents = tab.Recents is not null;
        var reader = new ReaderView(this, app);
        reader.Pages.SetContrast(theme.HighContrast);
        reader.Pages.Paper = app.Settings.Current.PaperInUse(SystemIsDark);
        Put(tab, reader, Path.GetFileName(path));
        ToolTipService.SetToolTip(tab.Item, path);
        BringForward(tab);
        reader.Show(started ?? app.Opener.Start(path, app.Settings.Current.Markdown));
    }

    internal enum Destination { Available, Retry, Cancel }

    /// <summary>A picker can replace a file that another tab is opening, editing or writing.</summary>
    internal async Task<Destination> CheckDestinationAsync(ReaderView writer, string path)
    {
        // Take names on the UI thread. Following links and checking file identities may involve a network drive.
        var paths = new List<(Tab Tab, string Path)>();
        foreach (var tab in tabs)
        {
            if (tab.Reader is not { } reader || reader == writer) continue;
            if (!reader.HasFailed && reader.FilePath.Length > 0) paths.Add((tab, reader.FilePath));
            if (reader.OutputPath is { } target) paths.Add((tab, target));
        }
        if (paths.Count == 0) return Destination.Available;
        var owner = await Task.Run(() => paths.FirstOrDefault(entry => PdfExport.IsDocument(path, entry.Path)).Tab);
        if (owner is null || !tabs.Contains(owner)) return Destination.Available;

        var answer = await Dialogs.AskAsync($"\u201C{Path.GetFileName(path)}\u201D is in use by another tab.",
            "Choose a different name or folder to avoid replacing that file.", "Choose Another Name\u2026", "Switch to Tab", "Cancel");
        if (answer == ContentDialogResult.Primary) return Destination.Retry;
        if (answer == ContentDialogResult.Secondary && tabs.Contains(owner)) BringForward(owner);
        return Destination.Cancel;
    }

    /// <summary>Opens what other launches were given, and comes to the front. Not while closing: what is left then goes to a new app.</summary>
    internal void ReceiveFiles()
    {
        if (closing || mayClose || SingleInstance.Take() is not { Count: > 0 } launches) return;
        if (presenter.State == OverlappedPresenterState.Minimized) presenter.Restore();
        Activate();
        SetForegroundWindow(WinRT.Interop.WindowNative.GetWindowHandle(this));
        foreach (string file in launches.SelectMany(files => files))
        {
            if (Probe.TakenPath is { } list) File.AppendAllText(list, file + Environment.NewLine);
            Open(file);
        }
    }

    [LibraryImport("user32")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetForegroundWindow(nint window);

    /// <summary>
    /// Nothing came of an opening. As on the Mac the reader is told, and is back
    /// where they were. Only when there is nowhere to go back to does the tab
    /// stay, to say why it is empty.
    /// </summary>
    internal async void CouldNotOpen(ReaderView reader, string name, string reason)
    {
        if (tabs.FirstOrDefault(tab => tab.Reader == reader) is not { } failed) return;
        if (failed.BeganAsRecents) ShowRecentsIn(failed);
        else if (tabs.Count > 1) Remove(failed);
        else
        {
            reader.Fail(name, reason);
            return;
        }
        await Dialogs.AskAsync($"\u201C{name}\u201D could not be opened.", reason, null, null, "OK");
        TakeKeys();
    }

    /// <summary>A new tab, with the list of recent documents.</summary>
    internal void AddTab()
    {
        var tab = Add();
        ShowRecentsIn(tab);
        BringForward(tab);
    }

    private void ShowRecents()
    {
        if (tabs.FirstOrDefault(tab => tab.Recents is not null) is { } there) BringForward(there);
        else AddTab();
    }

    private void ShowRecentsIn(Tab tab)
    {
        var recents = new RecentsView(this, app);
        Put(tab, recents, "Recents");
        ToolTipService.SetToolTip(tab.Item, null);
        recents.Reload();
    }

    /// <summary>Adds an empty tab after the one in front.</summary>
    private Tab Add()
    {
        var tab = new Tab(new TabViewItem(), current);
        tab.Item.ContextRequested += (_, e) => OpenTabMenu(tab, e);
        tabs.Add(tab);
        Strip.TabItems.Insert(current is null ? 0 : Strip.TabItems.IndexOf(current.Item) + 1, tab.Item);
        return tab;
    }

    private void Put(Tab tab, UserControl view, string title)
    {
        tab.Reader?.LetGo();
        if (tab.View is { } old) Views.Children.Remove(old);
        tab.Item.IconSource = null;
        AutomationProperties.SetItemStatus(tab.Item, "");
        tab.View = view;
        tab.Item.Header = title;
        view.Visibility = tab == current ? Visibility.Visible : Visibility.Collapsed;
        Views.Children.Add(view);
        if (tab == current) TellOfCurrent();
    }

    /// <summary>The document in a tab has a name, or another.</summary>
    internal void Rename(ReaderView reader)
    {
        if (tabs.FirstOrDefault(tab => tab.Reader == reader) is not { } renamed) return;
        renamed.Item.Header = Path.GetFileName(reader.FilePath);
        ToolTipService.SetToolTip(renamed.Item, reader.FilePath);
        if (renamed == current) Title = Model.WindowTitle;
    }

    /// <summary>Keep the file name and the tab's accessible name stable while an edit is pending.</summary>
    internal void MarkUnsaved(ReaderView reader, bool pending)
    {
        if (tabs.FirstOrDefault(tab => tab.Reader == reader) is not { } tab || (tab.Item.IconSource is not null) == pending) return;
        tab.Item.IconSource = pending ? new FontIconSource { Glyph = "\u2022" } : null;
        AutomationProperties.SetItemStatus(tab.Item, pending ? "Unsaved changes" : "");
        ToolTipService.SetToolTip(tab.Item, pending ? reader.FilePath + "\nUnsaved changes" : reader.FilePath);
    }

    // Choosing

    private void BringForward(Tab tab)
    {
        if (tab != current)
        {
            if (current?.Reader is { } last) last.Rest();
            else current?.View?.Visibility = Visibility.Collapsed;
            current = tab;
            if (tab.Reader is { } reader) reader.Wake();
            else tab.View?.Visibility = Visibility.Visible;
            Strip.SelectedItem = tab.Item;
            TellOfCurrent();
            tab.Recents?.Reload();
        }
        // After the click or the key that chose it is done with.
        DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, TakeKeys);
    }

    private void TellOfCurrent()
    {
        Title = Model.WindowTitle;
        PropertyChanged?.Invoke(this, new(nameof(Model)));
    }

    internal void TakeKeys()
    {
        if (Dialogs.IsOpen) return;
        Reader?.TakeKeys();
        current?.Recents?.TakeKeys();
    }

    /// <summary>To the next tab, and from the last to the first.</summary>
    private void Step(int by)
    {
        int count = Strip.TabItems.Count, at = Strip.TabItems.IndexOf(current!.Item);
        Strip.SelectedIndex = (at + by + count) % count;
    }

    private void OnTabSelected(object sender, SelectionChangedEventArgs e)
    {
        // Nothing is selected for a moment when a tab is dragged elsewhere.
        if (tabs.FirstOrDefault(tab => ReferenceEquals(tab.Item, Strip.SelectedItem)) is { View: not null } chosen && chosen != current) BringForward(chosen);
    }

    private void OnTabDragged(TabView sender, TabViewTabDragCompletedEventArgs args) => Strip.SelectedItem = current?.Item;

    private void OnAddTab(TabView sender, object args) => AddTab();

    // The menu of a tab

    private void OpenTabMenu(Tab tab, ContextRequestedEventArgs e)
    {
        string path = tab.Reader?.FilePath ?? "";
        var menu = new MenuFlyout();
        menu.Add("Close", true, () => CloseTab(tab));
        menu.Add("Close Others", tabs.Count > 1, () => CloseOthers(tab));
        menu.Items.Add(new MenuFlyoutSeparator());
        menu.Add("Copy Path", path.Length > 0, () => CopyPath(path));
        menu.Add("Show in File Explorer", path.Length > 0, () => ShowInExplorer(path));
        menu.Closed += (_, _) => DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, TakeKeys);
        if (e.TryGetPosition(tab.Item, out var at)) menu.ShowAt(tab.Item, at);
        else menu.ShowAt(tab.Item);
        e.Handled = true;
    }

    private async void CopyPath(string path)
    {
        if (await TextClipboard.SetAsync(path)) return;
        await Dialogs.AskAsync("Couldn’t copy the path.", "The clipboard is busy. Please try again.", null, null, "OK");
        TakeKeys();
    }

    /// <summary>Selects a file in File Explorer, or says that it cannot be shown.</summary>
    internal async void ShowInExplorer(string path)
    {
        if (await ReaderView.Succeeds(() => Handover.ShowAsync(path))) return;
        await Dialogs.AskAsync($"\u201C{Path.GetFileName(path)}\u201D could not be shown.", "The file is not there, or Windows did not allow it.", null, null, "OK");
        TakeKeys();
    }

    // Closing

    private void OnTabClosing(TabView sender, TabViewTabCloseRequestedEventArgs args)
    {
        if (tabs.FirstOrDefault(tab => tab.Item == args.Tab) is { } tab) CloseTab(tab);
    }

    private void CloseCurrent() => CloseTab(current!);

    internal void CloseTab(ReaderView reader)
    {
        if (tabs.FirstOrDefault(tab => tab.Reader == reader) is { } tab) CloseTab(tab);
    }

    private async void CloseTab(Tab tab) => await CloseAsync(tab);

    /// <summary>Closes the other tabs, up to one the reader would rather keep.</summary>
    private async void CloseOthers(Tab kept)
    {
        foreach (var tab in tabs.Where(tab => tab != kept).ToList())
        {
            if (!tabs.Contains(tab)) continue;
            if (!tabs.Contains(kept) || !await CloseAsync(tab)) return; // it is the one in front now
        }
        if (tabs.Contains(kept)) BringForward(kept);
    }

    /// <summary>Closes a tab once what is unsaved in it is saved, and the window with the last.</summary>
    /// <returns>False when the reader would rather keep it.</returns>
    private async Task<bool> CloseAsync(Tab tab)
    {
        if (tab.Reader is { } reader)
        {
            if (reader.HoldsUpClosing) BringForward(tab); // there may be something to ask
            if (!await reader.LeaveAsync()) return false;
        }
        if (!tabs.Contains(tab)) return true; // closed meanwhile
        if (tabs.Count > 1)
        {
            Remove(tab);
            app.SaveHistory();
            return true;
        }
        return await CloseWindowAsync(); // which may have pages to print yet
    }

    private void Remove(Tab tab)
    {
        if (tab == current)
        {
            // Back to where it was opened from, or to its neighbour.
            int at = Strip.TabItems.IndexOf(tab.Item);
            var next = tab.From is { } from && tabs.Contains(from) ? from.Item : Strip.TabItems[at + 1 < Strip.TabItems.Count ? at + 1 : at - 1];
            BringForward(tabs.First(other => ReferenceEquals(other.Item, next)));
        }
        tabs.Remove(tab);
        // Or it, and its document, would be kept for as long as they are.
        foreach (var other in tabs.Where(other => other.From == tab)) other.From = tab.From;
        Strip.TabItems.Remove(tab.Item);
        tab.Reader?.LetGo();
        Views.Children.Remove(tab.View);
    }

    private async void CloseWindow() => await CloseWindowAsync();

    /// <summary>Closes every tab, unless the reader would rather keep one with something unsaved, or wait for the printer.</summary>
    /// <returns>False when it stays open.</returns>
    private async Task<bool> CloseWindowAsync()
    {
        if (closing) return false;
        closing = true;
        bool closes = false;
        try
        {
            bool asked = false;
            while (true)
            {
                // Looked for anew each time: the others can change while one is asked about.
                if (tabs.FirstOrDefault(tab => tab.Reader is { HoldsUpClosing: true }) is { } tab)
                {
                    BringForward(tab);
                    if (!await tab.Reader!.LeaveAsync()) return false;
                }
                else if (Printer.IsPrinting && !asked)
                {
                    asked = true;
                    if (await Dialogs.AskAsync("Glassine is still printing.", "The pages that have not gone to the printer will not be printed if it closes now.",
                        "Close Anyway", null, "Keep Open", ContentDialogButton.Close) != ContentDialogResult.Primary) return false;
                }
                else break;
            }
            closes = true;
        }
        finally
        {
            closing = false;
            if (!closes)
            {
                foreach (var tab in tabs) tab.Reader?.Stay();
                DispatcherQueue.TryEnqueue(ReceiveFiles); // it stays open after all
            }
        }
        Reader?.KeepPlace();
        mayClose = true;
        Close();
        return true;
    }
}
