using Glassine.App.Services;
using Glassine.App.Viewing;
using Glassine.Core;
using Glassine.Viewer;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.ApplicationModel.DataTransfer;
using Windows.System;
using DispatcherQueuePriority = Microsoft.UI.Dispatching.DispatcherQueuePriority;

namespace Glassine.App;

/// <summary>What a new tab shows: the documents opened lately. The one chosen opens in the tab's place.</summary>
public sealed partial class RecentsView : UserControl
{
    private static readonly string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    private readonly MainWindow window;
    private readonly AppServices app;
    private List<RecentRow> rows = [];
    private int readings;
    private bool wantsKeys;

    internal RecentsView(MainWindow window, AppServices app)
    {
        (this.window, this.app) = (window, app);
        InitializeComponent();
    }

    /// <summary>Reads the list again. Until every file has been looked for, it shows what it did.</summary>
    internal async void Reload()
    {
        int reading = ++readings;
        var read = await Task.Run(() => Recents.Rows(app.History, home, DateTime.Now));
        if (reading != readings) return;
        rows = read;
        Fill(Chosen?.Path);
        if (wantsKeys) TakeKeys();
    }

    private RecentRow? Chosen => List.SelectedItem as RecentRow;

    /// <param name="select">The row to select, or the first when it is not there.</param>
    private void Fill(string? select)
    {
        var shown = Recents.Filter(rows, Filter.Text);
        bool hadKeys = XamlRoot is not null && FocusManager.GetFocusedElement(XamlRoot) is var focused
            && (ReferenceEquals(focused, List) || focused is ListViewItem item && List.IndexFromContainer(item) >= 0);
        if (List.ItemsSource is not List<RecentRow> old || !old.SequenceEqual(shown)) List.ItemsSource = shown;
        List.SelectedIndex = shown.Count == 0 ? -1 : Math.Max(0, shown.FindIndex(row => row.Path == select));
        Empty.Text = shown.Count > 0 ? "" : rows.Count == 0 ? "No recent documents" : "No matches";
        if (hadKeys) TakeKeys(); // which went with the old rows, to whatever comes after the list
    }

    /// <summary>To the list, or to the filter while there is none.</summary>
    internal void TakeKeys()
    {
        wantsKeys = List.Items.Count == 0; // it may still be being read
        if (wantsKeys) Filter.Focus(FocusState.Programmatic);
        else
        {
            // The row itself, which has to be there first.
            if (Chosen is { } row) List.ScrollIntoView(row);
            List.UpdateLayout();
            ((List.ContainerFromIndex(List.SelectedIndex) as Control) ?? List).Focus(FocusState.Programmatic);
        }
    }

    internal void Find()
    {
        wantsKeys = false;
        Filter.Focus(FocusState.Programmatic);
        Filter.SelectAll();
    }

    private void OnFilterTyped(object sender, TextChangedEventArgs e)
    {
        wantsKeys = false;
        Fill(Chosen?.Path);
    }

    private void OnSelected(object sender, SelectionChangedEventArgs e) => RemoveButton.IsEnabled = Chosen is not null;

    private void OnDoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
    {
        if ((e.OriginalSource as FrameworkElement)?.DataContext is RecentRow) Open(); // not the space below the rows
    }

    private void OnListKey(object sender, KeyRoutedEventArgs e)
    {
        switch (e.Key)
        {
            case VirtualKey.Enter:
                Open();
                break;
            case VirtualKey.Delete or VirtualKey.Back:
                Remove();
                break;
            default:
                return;
        }
        e.Handled = true;
    }

    /// <summary>The menu of the row under the pointer, which it chooses, or of the row chosen already.</summary>
    private void OnMenuAsked(UIElement sender, ContextRequestedEventArgs e)
    {
        bool byPointer = e.TryGetPosition(List, out var at);
        if ((byPointer ? RowOf(e.OriginalSource) : Chosen) is not { } row) return;
        List.SelectedItem = row;
        var menu = new MenuFlyout();
        menu.Add("Open", !row.IsMissing, Open);
        menu.Add("Remove from List", true, Remove);
        menu.Items.Add(new MenuFlyoutSeparator());
        menu.Add("Show in File Explorer", !row.IsMissing, () => window.ShowInExplorer(row.Path));
        menu.Closed += (_, _) => DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, window.TakeKeys);
        if (byPointer) menu.ShowAt(List, at);
        else menu.ShowAt(List.ContainerFromItem(row) as FrameworkElement ?? List);
        e.Handled = true;
    }

    private RecentRow? RowOf(object element)
    {
        for (var at = element as DependencyObject; at is not null && at != List; at = VisualTreeHelper.GetParent(at))
            if (at is ListViewItem item) return List.ItemFromContainer(item) as RecentRow;
        return null;
    }

    private void Open()
    {
        if (Chosen is not { } row) return;
        if (row.IsMissing) ReaderView.Beep();
        else window.Open(row.Path);
    }

    private void ClearHistory() => window.ClearHistory();

    private void OpenOther() => window.ChooseOther();

    /// <summary>Takes the chosen row off the list, and chooses the one that comes in its place.</summary>
    private void Remove()
    {
        if (Chosen is not { } row) return;
        int at = List.SelectedIndex;
        readings++; // a reading under way may still have it
        app.History.Forget(row.Path);
        app.SaveHistory();
        rows.Remove(row);
        Fill(null);
        List.SelectedIndex = Math.Min(at, List.Items.Count - 1);
        TakeKeys();
    }

    private void OnDragOver(object sender, DragEventArgs e) =>
        e.AcceptedOperation = e.DataView.Contains(StandardDataFormats.StorageItems) ? DataPackageOperation.Copy : DataPackageOperation.None;

    private async void OnDrop(object sender, DragEventArgs e)
    {
        if (!e.DataView.Contains(StandardDataFormats.StorageItems)) return;
        foreach (var item in await window.Dialogs.PickAsync(async () => await e.DataView.GetStorageItemsAsync(), "What was dropped could not be opened.") ?? [])
            if (LinkPolicy.CanOpen(item.Path)) window.Open(item.Path);
    }
}
