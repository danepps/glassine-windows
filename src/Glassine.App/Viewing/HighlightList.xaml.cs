using Glassine.Pdf;
using Glassine.Viewer;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.System;

namespace Glassine.App.Viewing;

/// <summary>The sidebar's list of highlights and its buttons. The window does what they ask.</summary>
public sealed partial class HighlightList : UserControl
{
    private readonly List<(HighlightColor Color, Button Button, UIElement Check)> colors = [];
    private bool filling;
    private int? led; // the highlight the reader was last taken to, or that was selected for them
    private int? next; // the line to select once what was deleted has gone

    public HighlightList()
    {
        InitializeComponent();
        foreach (var color in HighlightColor.All)
        {
            var check = new FontIcon { Glyph = "\uE73E", FontSize = 12, Foreground = new SolidColorBrush(Microsoft.UI.Colors.Black), Visibility = Visibility.Collapsed };
            var disc = new Ellipse { Width = 20, Height = 20, Fill = HighlightStyle.Fill(color.Color) };
            var button = new Button { Padding = new(5), Content = new Grid { Children = { disc, check } } };
            AutomationProperties.SetName(button, $"{color.Title} highlight");
            ToolTipService.SetToolTip(button, color.Title);
            button.Click += (_, _) =>
            {
                if (Choice.Single is { } row) RecolorAsked?.Invoke(row.Annotation, color.Color);
            };
            Colors.Children.Add(button);
            colors.Add((color, button, check));
        }
        Offer();
    }

    public event Action<PdfAnnotation>? Chosen;
    public event Action<PdfAnnotation, PdfColor>? RecolorAsked;
    public event Action<IReadOnlyList<PdfAnnotation>>? DeleteAsked;
    public event Action<PdfAnnotation>? NoteAsked;
    public event Action<IReadOnlyList<PdfHighlight>>? CopyAsked;
    /// <summary>Null requests the whole document. A selection never falls back to all highlights.</summary>
    public event Action<IReadOnlyList<PdfHighlight>?>? ExportAsked;

    private bool mayCopy;

    private HighlightChoice Choice => new(List.SelectedItems.OfType<HighlightRow>().ToList(), mayCopy);

    /// <summary>Fills the list, keeping what is selected unless told what to select.</summary>
    public void Show(List<HighlightRow> rows, string status, bool canCopy, IEnumerable<int>? select)
    {
        var wanted = (select ?? Choice.Rows.Select(row => row.Annotation.Id)).ToHashSet();
        mayCopy = canCopy;
        Status.Text = status;
        if (select is null && List.ItemsSource is List<HighlightRow> shown && shown.SequenceEqual(rows))
        {
            // Shown again as it was. New rows, even the same ones, would empty it for a moment and lose its place.
            next = null;
            Offer();
            return;
        }
        filling = true;
        List.ItemsSource = rows;
        var chosen = rows.Where(row => wanted.Contains(row.Annotation.Id)).ToList();
        if (chosen.Count == 0 && next is { } index && rows.Count > 0) chosen = [rows[Math.Min(index, rows.Count - 1)]];
        next = null;
        foreach (var row in chosen) List.SelectedItems.Add(row);
        led = chosen is [var only] ? only.Annotation.Id : null; // without going to it
        filling = false;
        if (select is not null && chosen.Count > 0) List.ScrollIntoView(chosen[0]);
        Offer();
    }

    private void Offer()
    {
        var choice = Choice;
        foreach (var (color, button, check) in colors)
        {
            bool isIt = choice.Single is { } row && HighlightColor.TitleOf(row.Annotation.Color) == color.Title;
            button.IsEnabled = choice.CanRecolor;
            ((Grid)button.Content).Opacity = choice.CanRecolor ? 1 : 0.3;
            check.Visibility = isIt ? Visibility.Visible : Visibility.Collapsed;
            AutomationProperties.SetItemStatus(button, isIt ? "Selected" : "");
        }
        DeleteButton.IsEnabled = choice.CanDelete;
        NoteButton.IsEnabled = choice.CanOpenNote;
        CopyButton.IsEnabled = choice.CanCopy;
        ExportButton.IsEnabled = mayCopy && List.Items.Count > 0;
    }

    private void OnSelected(object sender, SelectionChangedEventArgs e)
    {
        if (filling) return;
        Offer();
        if (Choice.Single is { } row && row.Annotation.Id != led) Lead(row);
    }

    /// <summary>Also for the line that is selected already.</summary>
    private void OnClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is HighlightRow row && Choice.Single == row) Lead(row);
    }

    private void Lead(HighlightRow row)
    {
        led = row.Annotation.Id;
        Chosen?.Invoke(row.Annotation);
    }

    private void OnListKey(object sender, KeyRoutedEventArgs e)
    {
        switch (e.Key)
        {
            case VirtualKey.Delete or VirtualKey.Back:
                Delete();
                break;
            case VirtualKey.C when PdfView.IsDown(VirtualKey.Control):
                Copy();
                break;
            default:
                return;
        }
        e.Handled = true;
    }

    private void OnMenuAsked(UIElement sender, ContextRequestedEventArgs e)
    {
        if ((e.OriginalSource as FrameworkElement)?.DataContext is HighlightRow under && !List.SelectedItems.Contains(under)) List.SelectedItem = under;
        var choice = Choice;
        var menu = new MenuFlyout();
        Add("Add or Edit Note\u2026", choice.CanOpenNote, OpenNote);
        Add("Copy as Markdown", choice.CanCopy, Copy);
        Add("Export Selected\u2026", choice.CanCopy, ExportSelected);
        Add("Export All Highlights\u2026", ExportButton.IsEnabled, Export);
        if (e.TryGetPosition(List, out var at)) menu.ShowAt(List, at);
        else menu.ShowAt(List);
        e.Handled = true;

        void Add(string text, bool enabled, Action work)
        {
            var item = new MenuFlyoutItem { Text = text, IsEnabled = enabled };
            item.Click += (_, _) => work();
            menu.Items.Add(item);
        }
    }

    private void Delete()
    {
        var choice = Choice;
        if (!choice.CanDelete) return;
        next = List.SelectedIndex;
        DeleteAsked?.Invoke(choice.Rows.Select(row => row.Annotation).ToList());
    }

    private void OpenNote()
    {
        if (Choice is { CanOpenNote: true, Single: { } row }) NoteAsked?.Invoke(row.Annotation);
    }

    private List<PdfHighlight>? SelectedHighlights()
    {
        if (Choice is not { CanCopy: true } choice) return null;
        // A Ctrl-click selection may be in a different order than the document.
        var selected = choice.Rows.Select(row => row.Annotation.Id).ToHashSet();
        return [.. List.Items.OfType<HighlightRow>().Where(row => selected.Contains(row.Annotation.Id)).Select(row => row.Highlight)];
    }

    private void Copy()
    {
        if (SelectedHighlights() is { Count: > 0 } selected) CopyAsked?.Invoke(selected);
    }

    private void ExportSelected()
    {
        if (SelectedHighlights() is { Count: > 0 } selected) ExportAsked?.Invoke(selected);
    }

    private void Export() => ExportAsked?.Invoke(null);
}
