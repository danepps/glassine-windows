using System.Runtime.InteropServices;
using Glassine.Core;
using Glassine.Viewer;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace Glassine.App.Viewing;

/// <summary>Selecting with the mouse, and marking what is selected or found.</summary>
internal sealed partial class PdfView
{
    private static readonly InputCursor arrow = InputSystemCursor.Create(InputSystemCursorShape.Arrow);
    private static readonly InputCursor beam = InputSystemCursor.Create(InputSystemCursorShape.IBeam);

    private readonly MarkLayer marks = new();
    private readonly ClickCounter clicks = new(TimeSpan.FromMilliseconds(GetDoubleClickTime()), GetSystemMetrics(36), GetSystemMetrics(37));
    private readonly DispatcherTimer pull = new() { Interval = TimeSpan.FromMilliseconds(30) };

    private PageTexts? texts;
    private TextSelector? selector;
    private FindSession? find;
    private bool dragging;
    private Windows.Foundation.Point pointer; // in the window, during a drag
    private Windows.Foundation.Point? hovering; // in the sheet, when the mouse is over it and no button is down
    private (PageLayout Layout, int First, int End, DarkPaper? Paper)? marked; // what the marks were last placed for

    /// <summary>There is a selection, or another, or none.</summary>
    public event Action? SelectionChanged;

    /// <summary>
    /// A menu is asked for, by the right button or the keyboard. The first is
    /// the place on a page, or null for the keyboard; the second is where to open it, in this view.
    /// </summary>
    public event Action<PagePoint?, Windows.Foundation.Point>? MenuAsked;

    /// <summary>The keys for copying were pressed on the page.</summary>
    public event Action? CopyAsked;

    public ViewerDocument? Document => document;

    public TextSelection? Selection => selector?.Selection;

    /// <summary>Whose matches to mark.</summary>
    public FindSession? Find
    {
        get => find;
        set
        {
            find = value!;
            find.MarksChanged += Remark;
            find.Shown += hit => ShowMatch(hit);
            find.Cleared += () =>
            {
                ClearSelection();
                Remark();
            };
        }
    }

    private void StartSelecting()
    {
        sheet.PointerPressed += OnPressed;
        sheet.PointerMoved += OnMoved;
        sheet.PointerReleased += (_, e) =>
        {
            if (dragging)
            {
                pointer = e.GetCurrentPoint(scroller).Position; // it can have moved since the last word of it
                DragOn();
            }
            sheet.ReleasePointerCapture(e.Pointer);
        };
        sheet.PointerCaptureLost += (_, _) => EndDrag();
        sheet.PointerExited += (_, _) =>
        {
            hovering = null;
            if (!dragging) ProtectedCursor = arrow;
        };
        pull.Tick += (_, _) => PullOn();
        ContextRequested += (_, e) =>
        {
            if (layout is null || texts is null) return;
            PagePoint? at = e.TryGetPosition(sheet, out var inSheet) ? PointAt(inSheet) : null;
            if (!e.TryGetPosition(this, out var here)) here = new(ActualWidth / 2, ActualHeight / 3);
            MenuAsked?.Invoke(at, here);
            e.Handled = true;
        };
    }

    private void SetSelectable(ViewerDocument? shown)
    {
        EndDrag();
        marked = null;
        if (shown is null)
        {
            (texts, selector) = (null, null);
            ShowMarks();
        }
        else
        {
            PageTexts read = null!;
            read = texts = new(shown.Pdf, _ => DispatcherQueue.TryEnqueue(() =>
            {
                if (read != texts) return;
                Remark();
                ShapePointer();
            }));
            selector = new(shown.PageSizes.Count, page => read.Get(page).Text);
        }
        SelectionChanged?.Invoke();
    }

    public void SelectAll()
    {
        selector?.SelectAll();
        Reselected();
    }

    public void ClearSelection()
    {
        if (selector is null) return;
        selector.Clear();
        Reselected();
    }

    private void Reselected()
    {
        Remark();
        SelectionChanged?.Invoke();
    }

    private void OnPressed(object sender, PointerRoutedEventArgs e)
    {
        Focus(FocusState.Pointer);
        var point = e.GetCurrentPoint(sheet);
        // A finger scrolls, and the other buttons leave the selection be.
        if (selector is null || layout is null || e.Pointer.PointerDeviceType != PointerDeviceType.Mouse || !point.Properties.IsLeftButtonPressed) return;
        pointer = e.GetCurrentPoint(scroller).Position;
        int count = clicks.Press(TimeSpan.FromMicroseconds(point.Timestamp), pointer.X * Density, pointer.Y * Density);
        selector.Press(PointAt(point.Position), count, e.KeyModifiers.HasFlag(VirtualKeyModifiers.Shift));
        dragging = sheet.CapturePointer(e.Pointer);
        Reselected();
        e.Handled = true;
    }

    private void OnMoved(object sender, PointerRoutedEventArgs e)
    {
        if (layout is null || texts is null) return;
        if (!dragging)
        {
            hovering = e.GetCurrentPoint(sheet).Position;
            ShapePointer();
            return;
        }
        pointer = e.GetCurrentPoint(scroller).Position;
        DragOn();
        bool outside = Scrolling.Pull(pointer.X, scroller.ViewportWidth) != 0 || Scrolling.Pull(pointer.Y, scroller.ViewportHeight) != 0;
        if (outside != pull.IsEnabled)
        {
            if (outside) pull.Start();
            else pull.Stop();
        }
    }

    /// <summary>A beam over text. Also called when the text of a page arrives, since the mouse may have stopped before.</summary>
    private void ShapePointer()
    {
        if (dragging || layout is null || texts is null || hovering is not { } over) return;
        bool overText = PointAt(over, wait: false) is { } at && texts.Ready(at.Page)?.Text?.IsOverText(at.Point) == true;
        ProtectedCursor = overText ? beam : arrow;
    }

    private void DragOn()
    {
        var (x, y) = Offset;
        var before = selector!.Selection;
        selector.Drag(PointAt(new(x + pointer.X, y + pointer.Y)));
        if (selector.Selection != before) Reselected();
    }

    /// <summary>Scrolls on while a drag is held outside the window, and selects what comes in.</summary>
    private void PullOn()
    {
        if (!dragging || selector is null || layout is null)
        {
            pull.Stop();
            return;
        }
        var (x, y) = Offset;
        ScrollTo(x + Scrolling.Pull(pointer.X, scroller.ViewportWidth), y + Scrolling.Pull(pointer.Y, scroller.ViewportHeight));
        DragOn();
    }

    private void EndDrag()
    {
        dragging = false;
        pull.Stop();
    }

    /// <param name="at">In the sheet, in device-independent pixels.</param>
    private PagePoint PointAt(Windows.Foundation.Point at) => PointAt(at, wait: true)!.Value;

    private PagePoint? PointAt(Windows.Foundation.Point at, bool wait)
    {
        double x = at.X * Density, y = at.Y * Density;
        int page = layout!.PageAt(y);
        var content = wait ? texts!.Get(page) : texts!.Ready(page);
        if (content is null) return null;
        return content.Text is null ? new(page, default) : layout.PointAt(page, content.Geometry, x, y);
    }

    /// <summary>Scrolls to a match if it is not well in sight, and draws the eye to it.</summary>
    private void ShowMatch(FindHit hit)
    {
        if (layout is null || hit.Match.Rects.Count == 0) return;
        BringIntoSight(hit.Match.PageIndex, hit.Match.Rects[0]);
        Remark();
        marks.Pulse();
    }

    /// <summary>Scrolls to a part of a page if it is not well in sight.</summary>
    /// <param name="rect">In page space.</param>
    public void BringIntoSight(int onPage, PdfRect rect)
    {
        if (layout is null || document is null) return;
        var target = layout.RectOf(onPage, document.Pdf.Pages[onPage].Geometry, rect);
        var window = Window;
        var (x, y) = Scrolling.ToShow(target, window, 40 * Density);
        if (x != window.X || y != window.Y) ScrollTo(x / Density, y / Density);
    }

    private void Remark()
    {
        marked = null;
        ShowMarks();
    }

    /// <summary>Marks the pages in and near the window. They stay put while the same pages are there, since they scroll with them.</summary>
    private void ShowMarks()
    {
        if (layout is null || texts is null || plan.Pages.Count == 0)
        {
            marks.Show([], [], [], MarkColors.On(Paper), Density);
            return;
        }
        var wanted = (layout, plan.Pages[0].Page, plan.Pages[^1].Page + 1, Paper);
        if (marked == wanted) return;
        marked = wanted;
        texts.Capacity = Math.Max(64, 2 * plan.Pages.Count);

        List<PixelRect> selected = [], found = [], current = [];
        foreach (var (page, _) in plan.Pages)
        {
            bool inSelection = Selection is { } selection && page >= selection.FirstPage && page <= selection.LastPage;
            var matches = find?.MarkedOn(page).ToList() ?? [];
            if (!inSelection && matches.Count == 0) continue;
            // Not here yet: this is called again when it is.
            if (texts.Ready(page) is not { Text: { } text } content) continue;

            if (inSelection && Selection!.RangeOn(page, text.Text.Length) is { } range)
                selected.AddRange(PagePlaces.Parted(text.LinesIn(range).Where(line => !line.Bounds.IsEmpty)
                    .Select(line => layout.RectOf(page, content.Geometry, line.Bounds))));
            foreach (var match in matches)
            {
                var rects = match.Rects.Select(rect => layout.RectOf(page, content.Geometry, rect)).ToList();
                found.AddRange(rects);
                if (ReferenceEquals(match, find!.Current?.Match)) current.AddRange(rects);
            }
        }
        marks.Show(selected, found, current, MarkColors.On(Paper), Density);
    }

    [LibraryImport("user32")] private static partial uint GetDoubleClickTime();
    [LibraryImport("user32")] private static partial int GetSystemMetrics(int index);
}
