using Glassine.App.Services;
using Glassine.App.Viewing;
using Glassine.Viewer;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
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

    internal RecentsView(MainWindow window, AppServices app)
    {
        (this.window, this.app) = (window, app);
        InitializeComponent();
        Unloaded += (_, _) => readings++;
    }

    /// <summary>Show the list immediately. A disconnected drive can take a long time to answer.</summary>
    internal async void Reload()
    {
        int reading = ++readings;
        var snapshot = Recents.Rows(app.History, home, DateTime.Now, checkFiles: false);
        var missing = rows.Where(row => row.IsMissing).Select(row => row.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        rows = [.. snapshot.Select(row => missing.Contains(row.Path) ? row.Missing() : row)];
        Fill(Chosen?.Path);

        // A new tab can be brought forward (and reloaded) in the same turn.
        await Task.Yield();
        foreach (var row in snapshot)
        {
            if (reading != readings) return;
            bool isMissing = !await Task.Run(() => File.Exists(row.Path));
            if (reading != readings) return;
            int i = rows.FindIndex(item => item.Path == row.Path); // a row might have been removed
            if (i < 0 || rows[i].IsMissing == isMissing) continue;
            rows[i] = isMissing ? row.Missing() : row;
            Fill(Chosen?.Path);
        }
    }

    private RecentRow? Chosen => List.SelectedItem as RecentRow;

    /// <param name="select">The row to select, or the first when it is not there.</param>
    private void Fill(string? select)
    {
        bool hasHistory = rows.Count > 0;
        if (!hasHistory && Filter.Text.Length > 0) Filter.Text = "";
        var shown = Recents.Filter(rows, Filter.Text);
        bool hadKeys = XamlRoot is not null && FocusManager.GetFocusedElement(XamlRoot) is var focused
            && (ReferenceEquals(focused, List) || focused is ListViewItem item && List.IndexFromContainer(item) >= 0);
        if (List.ItemsSource is not List<RecentRow> old || !old.SequenceEqual(shown)) List.ItemsSource = shown;
        List.SelectedIndex = shown.Count == 0 ? -1 : Math.Max(0, shown.FindIndex(row => row.Path == select));
        Filter.Visibility = Actions.Visibility = hasHistory ? Visibility.Visible : Visibility.Collapsed;
        List.Visibility = shown.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        EmptyState.Visibility = shown.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        FirstRun.Visibility = hasHistory ? Visibility.Collapsed : Visibility.Visible;
        ClearFilterButton.Visibility = hasHistory ? Visibility.Visible : Visibility.Collapsed;
        Empty.Text = shown.Count > 0 ? "" : hasHistory ? "No matches" : "No recent documents";
        if (hadKeys) TakeKeys(); // which went with the old rows, to whatever comes after the list
    }

    /// <summary>To the chosen row, the filter for an empty search, or the first file button.</summary>
    internal void TakeKeys()
    {
        if (rows.Count == 0) OpenFile.Focus(FocusState.Programmatic);
        else if (List.Items.Count == 0) Filter.Focus(FocusState.Programmatic);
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
        if (rows.Count == 0)
        {
            TakeKeys();
            return;
        }
        Filter.Focus(FocusState.Programmatic);
        Filter.SelectAll();
    }

    private void OnFilterTyped(object sender, TextChangedEventArgs e) => Fill(Chosen?.Path);

    private void ClearFilter()
    {
        Filter.Text = "";
        Filter.Focus(FocusState.Programmatic);
    }

    private void OnFilterKey(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Enter && Chosen is not null) Open();
        else if (e.Key == VirtualKey.Down && Chosen is not null) TakeKeys();
        else if (e.Key == VirtualKey.Escape && Filter.Text.Length > 0) ClearFilter();
        else return;
        e.Handled = true;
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
        menu.Add(row.IsMissing ? "Retry" : "Open", true, Open);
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
        // A removable drive or network share may be back since we last looked.
        if (Chosen is { } row) window.Open(row.Path);
    }

    private void ClearHistory() => window.ClearHistory();

    private void OpenOther() => window.ChooseOther();

    /// <summary>Takes the chosen row off the list, and chooses the one that comes in its place.</summary>
    private void Remove()
    {
        if (Chosen is not { } row) return;
        int at = List.SelectedIndex;
        app.History.Forget(row.Path);
        app.SaveHistory();
        rows.Remove(row);
        Fill(null);
        List.SelectedIndex = Math.Min(at, List.Items.Count - 1);
        TakeKeys();
    }
}
