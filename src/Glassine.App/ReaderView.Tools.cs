using Glassine.Viewer;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;

namespace Glassine.App;

/// <summary>Reader commands and keyboard access to the document and its surrounding controls.</summary>
public sealed partial class ReaderView
{
    private bool Narrow => Sidebar.DisplayMode == SplitViewDisplayMode.Overlay;

    internal void ArrangeTools()
    {
        if (ActualWidth <= 0) return;
        var size = window.MenuSize;
        double height = Math.Max(40, size.Height);
        Toolbar.MinHeight = height;
        Commands.Margin = ActualWidth - size.Width < 440 ? new(0, height, 0, 0) : new(size.Width, 0, 0, 0);
        var mode = ActualWidth < 720 ? SplitViewDisplayMode.Overlay : SplitViewDisplayMode.Inline;
        if (Sidebar.DisplayMode == mode) return;
        Sidebar.DisplayMode = mode;
        if (Narrow) CloseOverlay();
    }

    private void CloseOverlay()
    {
        if (Narrow) Model.IsSidebarOpen = false;
    }

    /// <summary>F6 skips over individual controls within a region. Tab still visits those controls.</summary>
    internal void MoveFocus(bool backwards)
    {
        List<(DependencyObject Region, Control Start)> areas = [(Commands, PaneToggle)];
        if (Model.IsFinding) areas.Add((FindBar, FindField));
        if (Model.IsSidebarOpen)
        {
            Control active = Model.Pane switch
            {
                SidebarPane.Results => ResultsPane,
                SidebarPane.Highlights => HighlightsPane,
                _ => ContentsPane,
            };
            areas.Add((PaneBody, active));
        }
        areas.Add((Pages, Pages));
        int index = -1;
        for (var at = FocusManager.GetFocusedElement(XamlRoot) as DependencyObject; at is not null; at = VisualTreeHelper.GetParent(at))
        {
            index = areas.FindIndex(area => area.Region == at);
            if (index >= 0) break;
        }
        int destination = index < 0 ? (backwards ? areas.Count - 1 : 0) : (index + (backwards ? -1 : 1) + areas.Count) % areas.Count;
        var next = areas[destination].Start;
        if (next == Pages) CloseOverlay();
        next.Focus(FocusState.Keyboard);
    }

    private void ShowNotice(string text)
    {
        Notice.Message = text;
        Notice.IsOpen = true;
    }

    private void ReportDrawingProblem(int? page)
    {
        if (page is { } index) RenderWarning.Message = $"Part of page {index + 1} could not be drawn. The page may be incomplete.";
        RenderWarning.IsOpen = page is not null;
    }

    /// <summary>Use a native, selectable text control for assistive technology. Respect the PDF's copy permission.</summary>
    internal async void ShowPageText()
    {
        if (Dialogs.IsOpen || Pages.Document is not { } document) return;
        if (!document.CanCopy)
        {
            ShowNotice("This document restricts copying. Page text is unavailable.");
            return;
        }
        int page = Model.Page;
        string text;
        try
        {
            text = await Task.Run(() => document.Pdf.Pages[page].Text.Text);
        }
        catch (ObjectDisposedException)
        {
            return;
        }
        catch (Exception)
        {
            if (Pages.Document == document) ShowNotice("Couldn’t read the text on this page.");
            return;
        }
        if (window.Model != Model || document != Pages.Document || Dialogs.IsOpen) return;
        string title = document.NeedsPages ? "Document text" : document.Readout(page);
        await Dialogs.ShowPageTextAsync(title, string.IsNullOrWhiteSpace(text) ? "No readable text on this page." : text);
        window.TakeKeys();
    }
}
