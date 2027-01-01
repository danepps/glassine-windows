using System.Runtime.InteropServices;
using Glassine.Core;
using Glassine.Viewer;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.System;
using Windows.UI;

namespace Glassine.App.Viewing;

/// <summary>Selecting with a mouse or pen, following links, and marking what is selected or found.</summary>
internal sealed partial class PdfView
{
    private static readonly InputCursor arrow = InputSystemCursor.Create(InputSystemCursorShape.Arrow);
    private static readonly InputCursor beam = InputSystemCursor.Create(InputSystemCursorShape.IBeam);
    private static readonly InputCursor hand = InputSystemCursor.Create(InputSystemCursorShape.Hand);

    private readonly MarkLayer marks = new();
    private readonly ClickCounter clicks = new(TimeSpan.FromMilliseconds(GetDoubleClickTime()), GetSystemMetrics(36), GetSystemMetrics(37));
    private readonly LinkPress press = new(GetSystemMetrics(68), GetSystemMetrics(69));
    private readonly TextBlock hintText = new() { TextWrapping = TextWrapping.Wrap, FontSize = 12 };
    private readonly Border hint = new()
    {
        Padding = new(8, 5, 8, 6), CornerRadius = new(4), BorderThickness = new(1), MaxWidth = 420, MaxHeight = 160, Visibility = Visibility.Collapsed,
    };
    private readonly DispatcherTimer resting = new() { Interval = TimeSpan.FromMilliseconds(700) };
    private readonly DispatcherTimer pull = new() { Interval = TimeSpan.FromMilliseconds(30) };

    private PageTexts? texts;
    private TextSelector? selector;
    private FindSession? find;
    private uint? capturedPointer;
    private bool dragging;
    private PagePoint pressed; // where a press on a link was
    private Windows.Foundation.Point pointer; // in the window, during a drag
    private PageLink? hinted; // the link the pointer is over
    private Windows.Foundation.Point? hovering; // in the window, when the mouse is over it and no button is down
    private IReadOnlyList<PixelRect> selectedLines = [];
    private PixelRect selectionArea; // how far the selection has been drawn ahead of the window
    private (PageLayout Layout, int First, int End, DarkPaper? Paper)? marked; // what the marks were last placed for

    /// <summary>There is a selection, or another, or none.</summary>
    public event Action? SelectionChanged;

    /// <summary>
    /// A menu is asked for, by the right button or the keyboard. The first is
    /// the place on a page, or null for the keyboard; the second is where to open it, in this view.
    /// </summary>
    public event Action<PagePoint?, Windows.Foundation.Point>? MenuAsked;

    /// <summary>A link was clicked. Nothing has been done about it.</summary>
    public event Action<PageLink>? LinkClicked;

    /// <summary>A mouse button or pen is held down on the page, selecting or on a link.</summary>
    public bool IsPressed => dragging || press.IsHeld;

    /// <summary>It is held no longer.</summary>
    public event Action? Released;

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

    public void SetContrast(bool highContrast)
    {
        if (!marks.SetContrast(highContrast)) return;
        SetGutter();
        Remark();
        if (hint.Visibility == Visibility.Visible) ShowHint();
    }

    private void StartSelecting()
    {
        sheet.PointerPressed += OnPressed;
        sheet.PointerMoved += OnMoved;
        sheet.PointerReleased += (_, e) =>
        {
            if (e.Pointer.PointerId != capturedPointer) return;
            var follow = press.IsHeld ? press.Release(LinkAt(e.GetCurrentPoint(sheet).Position)) : null;
            if (dragging)
            {
                pointer = e.GetCurrentPoint(scroller).Position; // it can have moved since the last word of it
                DragOn();
            }
            sheet.ReleasePointerCapture(e.Pointer);
            if (follow is not null) LinkClicked?.Invoke(follow);
        };
        sheet.PointerCaptureLost += (_, e) =>
        {
            if (e.Pointer.PointerId != capturedPointer) return;
            EndDrag();
            Released?.Invoke();
        };
        sheet.Tapped += (_, e) =>
        {
            // Mouse and pen already follow links on release. Let a finger scroll or tap.
            if (e.PointerDeviceType == PointerDeviceType.Touch && capturedPointer is null && LinkAt(e.GetPosition(sheet)) is { } link) LinkClicked?.Invoke(link);
        };
        hint.Child = hintText;
        resting.Tick += (_, _) => ShowHint();
        sheet.PointerExited += (_, _) =>
        {
            hovering = null;
            HideHint();
            if (!dragging) ProtectedCursor = arrow;
        };
        pull.Tick += (_, _) => PullOn();
        ContextRequested += (_, e) =>
        {
            if (layout is null || texts is null) return;
            PagePoint? at = e.TryGetPosition(sheet, out var inSheet) ? PointAt(inSheet) : null;
            if (!e.TryGetPosition(this, out var here)) here = PlaceForMenu();
            MenuAsked?.Invoke(at, here);
            e.Handled = true;
        };
    }

    /// <summary>For a menu asked for with the keys: under the first line of the selection that is in sight, or in the middle.</summary>
    private Windows.Foundation.Point PlaceForMenu()
    {
        var window = Window;
        foreach (var line in selectedLines)
            if (line.Intersect(window) is { IsEmpty: false } seen) return new((seen.X - window.X) / Density, (seen.Bottom - window.Y) / Density);
        return new(ActualWidth / 2, ActualHeight / 3);
    }

    private void SetSelectable(ViewerDocument? shown)
    {
        EndDrag();
        HideHint();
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
        if (selector is null || layout is null || capturedPointer is not null) return;
        if (e.Pointer.PointerDeviceType == PointerDeviceType.Pen)
        {
            if (!point.IsInContact || point.Properties.IsBarrelButtonPressed || point.Properties.IsEraser || point.Properties.IsInverted) return;
            sheet.CancelDirectManipulations(); // let the tip select instead of panning the ScrollViewer
        }
        else if (e.Pointer.PointerDeviceType != PointerDeviceType.Mouse || !point.Properties.IsLeftButtonPressed) return;
        if (!sheet.CapturePointer(e.Pointer)) return;
        capturedPointer = e.Pointer.PointerId;
        pointer = e.GetCurrentPoint(scroller).Position;
        int count = clicks.Press(TimeSpan.FromMicroseconds(point.Timestamp), pointer.X * Density, pointer.Y * Density);
        bool shift = e.KeyModifiers.HasFlag(VirtualKeyModifiers.Shift);
        HideHint();
        e.Handled = true;
        if (press.Press(LinkAt(point.Position), count, shift, pointer.X * Density, pointer.Y * Density) == LinkPressResult.Hold)
        {
            pressed = PointAt(point.Position);
            return;
        }
        selector.Press(PointAt(point.Position), count, shift);
        dragging = true;
        Reselected();
    }

    private void OnMoved(object sender, PointerRoutedEventArgs e)
    {
        if (layout is null || texts is null || e.Pointer.PointerDeviceType == PointerDeviceType.Touch) return;
        if (capturedPointer is { } id && id != e.Pointer.PointerId) return;
        var at = e.GetCurrentPoint(scroller).Position;
        if (press.IsHeld)
        {
            if (press.Move(at.X * Density, at.Y * Density) == LinkPressResult.Hold) return;
            // It is a printed address, and it is being selected.
            selector!.Press(pressed, 1, extend: false);
            dragging = true;
        }
        if (!dragging)
        {
            hovering = at;
            ShapePointer();
            return;
        }
        pointer = at;
        DragOn();
        bool outside = Scrolling.Pull(pointer.X, scroller.ViewportWidth) != 0 || Scrolling.Pull(pointer.Y, scroller.ViewportHeight) != 0;
        if (outside != pull.IsEnabled)
        {
            if (outside) pull.Start();
            else pull.Stop();
        }
    }

    /// <summary>
    /// A hand over a link, and a beam over text. Also called when a page's
    /// text arrives or the page scrolls, since the mouse may have stopped before.
    /// </summary>
    private void ShapePointer()
    {
        if (dragging || press.IsHeld || layout is null || texts is null || hovering is not { } over) return;
        var (x, y) = Offset;
        PageLink? link = null;
        bool overText = false;
        if (PointAt(new(x + over.X, y + over.Y), wait: false) is { } at && texts.Ready(at.Page) is { } content)
        {
            link = content.LinkAt(at.Point);
            overText = content.Text?.IsOverText(at.Point) == true;
        }
        ProtectedCursor = link is not null ? hand : overText ? beam : arrow;
        if (link == hinted) return;
        HideHint();
        hinted = link;
        if (link is not null) resting.Start();
    }

    /// <summary>Says where the link under the pointer leads, once it has rested there.</summary>
    private void ShowHint()
    {
        resting.Stop();
        if (hinted is null || hovering is not { } over) return;
        const double below = 22, edge = 4;
        bool dark = ActualTheme == ElementTheme.Dark;
        hintText.Text = hinted.Hint;
        if (marks.Contrast is { } contrast)
        {
            hintText.Foreground = hint.BorderBrush = new SolidColorBrush(contrast.Text);
            hint.Background = new SolidColorBrush(contrast.Window);
        }
        else
        {
            hintText.Foreground = Grey(dark ? (byte)0xFF : (byte)0x1A);
            hint.Background = Grey(dark ? (byte)0x2C : (byte)0xF9);
            hint.BorderBrush = Grey(dark ? (byte)0x50 : (byte)0xC8);
        }
        hint.Visibility = Visibility.Visible;
        hint.Measure(new(hint.MaxWidth, hint.MaxHeight));
        var size = hint.DesiredSize;
        Canvas.SetLeft(hint, Math.Max(edge, Math.Min(over.X, ActualWidth - size.Width - edge)));
        Canvas.SetTop(hint, over.Y + below + size.Height + edge <= ActualHeight ? over.Y + below : Math.Max(edge, over.Y - size.Height - edge));
    }

    private static SolidColorBrush Grey(byte level) => new(Color.FromArgb(255, level, level, level));

    private void HideHint()
    {
        resting.Stop();
        hinted = null;
        hint.Visibility = Visibility.Collapsed;
    }

    /// <param name="at">In the sheet, in device-independent pixels.</param>
    private PageLink? LinkAt(Windows.Foundation.Point at) => layout is null || texts is null ? null : LinkAt(PointAt(at));

    public PageLink? LinkAt(PagePoint at) => texts?.Get(at.Page).LinkAt(at.Point);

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
        capturedPointer = null;
        dragging = false;
        press.Cancel();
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
        if (x != window.X || y != window.Y) Jump(x / Density, y / Density);
    }

    private void Remark()
    {
        marked = null;
        ShowMarks();
    }

    /// <summary>Marks scroll with the pages. Draw a little ahead even within a single tall page.</summary>
    private void ShowMarks()
    {
        if (layout is null || texts is null || plan.Pages.Count == 0)
        {
            marked = null;
            selectedLines = [];
            marks.Show([], [], [], [], Paper, Density);
            return;
        }
        var wanted = (layout, plan.Pages[0].Page, plan.Pages[^1].Page + 1, Paper);
        var window = Window;
        if (marked == wanted && (Selection is null ||
            window.X >= selectionArea.X && window.Right <= selectionArea.Right &&
            window.Y >= selectionArea.Y && window.Bottom <= selectionArea.Bottom)) return;
        marked = wanted;
        selectionArea = window.Grow(window.Width / 4, window.Height / 4);
        texts.Capacity = Math.Max(64, 2 * plan.Pages.Count);

        List<PixelRect> selected = [], found = [], onHighlights = [], current = [];
        foreach (var (page, _) in plan.Pages)
        {
            bool inSelection = Selection is { } selection && page >= selection.FirstPage && page <= selection.LastPage;
            var matches = find?.MarkedOn(page).ToList() ?? [];
            if (!inSelection && matches.Count == 0) continue;
            // Not here yet: this is called again when it is.
            if (texts.Ready(page) is not { Text: { } text } content) continue;

            if (inSelection && Selection!.RangeOn(page, text.Text.Length) is { } range)
                selected.AddRange(layout.SelectionIn(text, content.Geometry, range, selectionArea));
            // Only where the letters are over the marks: until such a tile has been drawn, they would be lost in the ground.
            var tinted = Paper is null || matches.Count == 0 ? []
                : document!.TintedOn(page).Select(rect => layout.RectOf(page, content.Geometry, rect)).ToList();
            foreach (var match in matches)
            {
                var rects = match.Rects.Select(rect => layout.RectOf(page, content.Geometry, rect)).ToList();
                found.AddRange(rects);
                onHighlights.AddRange(PagePlaces.Shared(rects, tinted).Where(both =>
                    TilePlan.Under(layout, page, Paper, both).All(tile => cache.Get(tile)?.Letters is not null)));
                if (ReferenceEquals(match, find!.Current?.Match)) current.AddRange(rects);
            }
        }
        selectedLines = selected;
        marks.Show(selected, found, onHighlights, current, Paper, Density);
    }

    [LibraryImport("user32")] private static partial uint GetDoubleClickTime();
    [LibraryImport("user32")] private static partial int GetSystemMetrics(int index);
}
