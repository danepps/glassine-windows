using System.Diagnostics;
using Glassine.App.Diagnostics;
using Glassine.Core;
using Glassine.Viewer;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.System;
using Windows.UI;
using Windows.UI.Core;

namespace Glassine.App.Viewing;

/// <summary>
/// The pages of a document in one scrolling column. It joins the parts of
/// Glassine.Viewer to XAML's scroller: the layout, the plan of what to draw, the
/// queue that draws it and the cache that keeps it. The rules are in those.
/// </summary>
internal sealed partial class PdfView : UserControl
{
    /// <summary>Between and around pages, in device-independent pixels.</summary>
    private const double Gap = 12;

    private readonly ScrollViewer scroller = new()
    {
        IsTabStop = false, // so that this control has the keys, not the scroller's own idea of them
        ZoomMode = ZoomMode.Disabled,
        HorizontalScrollMode = ScrollMode.Auto,
        HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        HorizontalContentAlignment = HorizontalAlignment.Left,
        VerticalContentAlignment = VerticalAlignment.Top,
    };

    private readonly Grid sheet = new() { Background = new SolidColorBrush(Color.FromArgb(0, 0, 0, 0)) }; // clear, but takes the pointer
    private readonly SolidColorBrush gutter = new();
    private readonly PageSurface surface = new();
    private readonly TileCache<DrawnTile> cache = new(0);
    private readonly Canvas cover = new() { IsHitTestVisible = false, Visibility = Visibility.Collapsed };
    private readonly List<WriteableBitmap> covering = []; // on the cover
    private readonly Stack<WriteableBitmap> spare = new(); // of a document that has gone, to be drawn over; see TileCache for why

    private ViewerDocument? document;
    private TileQueue? queue;
    private PageRevisions revisions = new(0);
    private PageLayout? layout;
    private TilePlan plan = TilePlan.Empty;
    private HashSet<TileKey> onScreen = [];
    private TileLook? lastWhole;
    private readonly NavigationHistory history = new();
    private (PageLayout Layout, double X, double Y)? placed; // what PlaceChanged last told of
    private (double X, double Y)? pending; // asked of the scroller and not yet done
    private (double X, double Y)? owed; // to be asked of it once it knows how large the document is
    private double zoom = 1;
    private bool fitsWidth = true, refreshQueued, announced, isAsleep;
    private ReadingPosition? start; // where the document is to open
    private XamlRoot? display;
    private int page = -1;
    private long drawingTicks;
    private int tilesDrawn;

    /// <param name="Letters">Those on highlights, when they are not in the bitmap: see <see cref="TileLetters"/>.</param>
    /// <param name="Revision">Of the page, when it was drawn.</param>
    private sealed record DrawnTile(WriteableBitmap Bitmap, WriteableBitmap? Letters, int Revision)
    {
        public IEnumerable<WriteableBitmap> Bitmaps => Letters is null ? [Bitmap] : [Bitmap, Letters];
    }

    public PdfView()
    {
        IsTabStop = true;
        UseSystemFocusVisuals = true;
        FocusVisualMargin = new(-2);
        AutomationProperties.SetHelpText(this, "Press Ctrl+Shift+R to read the current page as text.");
        sheet.Children.Add(surface.Element);
        surface.Element.HorizontalAlignment = HorizontalAlignment.Left;
        surface.Element.VerticalAlignment = VerticalAlignment.Top;
        surface.Element.Opacity = surface.Letters.Opacity = Probe.DocumentOpacity;
        foreach (var above in (FrameworkElement[])[marks.Element, surface.Letters])
        {
            sheet.Children.Add(above);
            above.HorizontalAlignment = HorizontalAlignment.Left;
            above.VerticalAlignment = VerticalAlignment.Top;
        }
        scroller.Content = sheet;
        scroller.Background = gutter;
        AutomationProperties.SetAccessibilityView(cover, AccessibilityView.Raw);
        Content = new Grid { Children = { scroller, cover, new Canvas { Children = { hint }, IsHitTestVisible = false } } };
        SetGutter();

        scroller.ViewChanged += (_, _) =>
        {
            if (owed is null) pending = null;
            Refresh();
        };
        scroller.SizeChanged += (_, _) => Arrange(keep: Anchor(0, 0), 0, 0);
        sheet.PointerWheelChanged += OnWheel;
        StartSelecting();
        Loaded += (_, _) =>
        {
            display = XamlRoot;
            display.Changed += OnDisplayChanged;
            FollowDisplay(); // it can have changed while the view was out of the window
        };
        Unloaded += (_, _) => display?.Changed -= OnDisplayChanged; // the window outlives its tabs
    }

    /// <summary>The page the reader is on has changed; from 0.</summary>
    public event Action<int>? PageChanged;

    public event Action<double>? ZoomChanged;

    /// <summary>The window is over another part of the document. See <see cref="Place"/>.</summary>
    public event Action? PlaceChanged;

    public event Action<NavigationHistory>? HistoryChanged;

    /// <summary>Every tile in the window has been drawn or failed, for the first time since the document was shown.</summary>
    public event Action? FirstDrawn;

    public event Action<int?>? DrawingProblem;
    private int? failedPage;

    private void SetFailedPage(int? value)
    {
        if (failedPage == value) return;
        failedPage = value;
        DrawingProblem?.Invoke(value);
    }

    public void RetryDrawing()
    {
        queue?.Retry();
        Refresh();
    }

    private double ScrollSpan => layout is null ? 0 : layout.Height / Density - scroller.ViewportHeight;

    public double Progress => ReadingProgress.Fraction(Offset.Y, ScrollSpan);

    public void GoToFraction(double fraction)
    {
        if (ReadingProgress.Offset(fraction, ScrollSpan) is { } y) Jump(Offset.X, y);
    }

    /// <summary>
    /// The display scale the pages are laid out for. Everything that has to do with the layout goes by this: the
    /// display's own can be another already, until <see cref="Arrange"/> has laid them out for that.
    /// </summary>
    private double Density => layout?.Density ?? DisplayDensity;

    private double DisplayDensity => XamlRoot?.RasterizationScale ?? layout?.Density ?? 1;

    private (double X, double Y) Offset => pending ?? (scroller.HorizontalOffset, scroller.VerticalOffset);

    private PixelRect Window
    {
        get
        {
            var (x, y) = Offset;
            return new(x * Density, y * Density, scroller.ViewportWidth * Density, scroller.ViewportHeight * Density);
        }
    }

    /// <summary>The dark paper pages are drawn on, or null for their own colours.</summary>
    public DarkPaper? Paper
    {
        get;
        set
        {
            if (field == value) return;
            field = value;
            SetGutter();
            Refresh();
        }
    }

    private void OnDisplayChanged(XamlRoot sender, XamlRootChangedEventArgs e) => FollowDisplay();

    /// <summary>Lays the pages out for the display's scale if that has changed. Out of sight that waits for <see cref="Wake"/>.</summary>
    private void FollowDisplay()
    {
        if (layout is not null && !isAsleep && layout.Density != DisplayDensity) Arrange(Anchor(0, 0), 0, 0);
    }

    /// <summary>
    /// Shows a document. The view closes the one before, and what was in the window stays
    /// in sight until the new one has been drawn. Out of sight, it is laid out on waking.
    /// </summary>
    /// <param name="at">Where to open it; from its top, fitted to the window's width, when that is null or the page is not there.</param>
    public void Show(ViewerDocument shown, ReadingPosition? at = null)
    {
        Cover();
        Clear();
        if (isAsleep) spare.Clear();
        document = shown;
        revisions = new(shown.PageSizes.Count);
        int revision = 0; // of the page being drawn; both of these run on the queue's thread
        bool lettered = false; // the letters on its highlights are by themselves
        queue = new((key, pixels) =>
        {
            revision = revisions.Of(key.Page);
            lettered = DrawTile(key, pixels);
        }, (key, pixels, _) =>
        {
            var from = queue!;
            if (pixels is null)
            {
                DispatcherQueue.TryEnqueue(() =>
                {
                    if (from == queue) Refresh();
                });
                return;
            }
            var (drawn, apart) = (revision, lettered);
            if (!DispatcherQueue.TryEnqueue(() => Accept(from, key, pixels, apart, drawn))) from.Return(key, pixels);
        });
        start = at?.Page < shown.PageSizes.Count ? at : null;
        fitsWidth = start?.Zoom is null;
        zoom = ZoomLevels.Clamp(start?.Zoom ?? 1);
        announced = false;
        page = -1;
        history.Clear();
        HistoryChanged?.Invoke(history);
        SetSelectable(shown);
        Arrange(default, 0, 0);
    }

    /// <summary>Closes the document. Waits for a tile that is being drawn, which takes a few milliseconds.</summary>
    public void Close()
    {
        Uncover();
        Clear();
        spare.Clear();
    }

    private void Clear()
    {
        SetFailedPage(null);
        AutomationProperties.SetName(this, "");
        queue?.Dispose();
        document?.Dispose();
        queue = null;
        owed = null;
        document = null;
        start = null;
        layout = null;
        lastWhole = null;
        plan = TilePlan.Empty;
        onScreen = [];
        SetSelectable(null);
        surface.Show(plan, _ => null, _ => null, Density, default);
        foreach (var bitmap in cache.Clear().SelectMany(tile => tile.Bitmaps))
            if (!covering.Contains(bitmap)) KeepSpare(bitmap);
    }

    /// <summary>Lays over the view what is in it, as it is.</summary>
    private void Cover()
    {
        if (layout is null || isAsleep || cover.Visibility == Visibility.Visible) return;
        var window = Window;
        cover.Background = gutter;
        cover.Clip = new RectangleGeometry { Rect = new(0, 0, scroller.ViewportWidth, scroller.ViewportHeight) };
        foreach (var page in plan.Pages) Put(new Border { Background = new SolidColorBrush(ToColor(ViewerDocument.PaperColor(Paper))) }, page.Bounds);
        foreach (var tile in plan.StandIns.Concat(plan.Tiles))
        {
            foreach (var bitmap in cache.Get(tile.Key)?.Bitmaps ?? [])
            {
                covering.Add(bitmap);
                Put(new Image { Stretch = Stretch.Fill, Source = bitmap }, tile.Bounds);
            }
        }
        cover.Visibility = Visibility.Visible;

        void Put(FrameworkElement element, PixelRect bounds)
        {
            PageSurface.Place(element, bounds with { X = bounds.X - window.X, Y = bounds.Y - window.Y }, Density);
            cover.Children.Add(element);
        }
    }

    private void KeepSpare(WriteableBitmap bitmap)
    {
        if (cache.Count + spare.Count < cache.Capacity) spare.Push(bitmap);
    }

    private void Uncover()
    {
        if (cover.Visibility == Visibility.Collapsed) return;
        cover.Visibility = Visibility.Collapsed;
        cover.Children.Clear();
        foreach (var bitmap in covering) KeepSpare(bitmap);
        covering.Clear();
    }

    /// <summary>What is on these pages has changed. They stay as they are until they have been drawn again.</summary>
    public void Redraw(IReadOnlyCollection<int> pages)
    {
        foreach (int changed in pages) revisions.Changed(changed);
        Refresh();
    }

    public void ZoomIn() => SetZoom(ZoomLevels.In(zoom), scroller.ViewportWidth / 2, scroller.ViewportHeight / 2);

    public void ZoomOut() => SetZoom(ZoomLevels.Out(zoom), scroller.ViewportWidth / 2, scroller.ViewportHeight / 2);

    public void ShowActualSize() => SetZoom(1, scroller.ViewportWidth / 2, scroller.ViewportHeight / 2);

    /// <summary>Fits the width of the widest page, and goes on doing so as the window changes.</summary>
    public void FitWidth()
    {
        fitsWidth = true;
        Arrange(Anchor(0, 0), 0, 0);
    }

    public void Go(ScrollCommand command)
    {
        if (layout is null) return;
        double top = Scrolling.Target(command, layout, Window.Y, Window.Height, Scrolling.Overlap * Density) / Density;
        if (Scrolling.IsJump(command, layout)) Jump(Offset.X, top);
        else ScrollToTop(top);
    }

    /// <summary>Brings a place on a page to the top left of the window, as the Mac does, at the zoom there is.</summary>
    /// <param name="top">Points from the top of the page, or null for the top itself, with the gap above it.</param>
    /// <param name="left">Points from the left of the page, or null to leave that as it is.</param>
    public void Go(int toPage, double? top = null, double? left = null)
    {
        if (layout is null) return;
        double y = top is { } down ? layout[toPage].Y + down * layout.Scale : Scrolling.PageTop(layout, toPage);
        Jump(left is { } across ? (layout[toPage].X + across * layout.Scale) / Density : Offset.X, y / Density);
    }

    public void GoBack() => Retrace(history.Back);

    public void GoForward() => Retrace(history.Forward);

    private void Retrace(Func<PageAnchor, PageAnchor?> step)
    {
        if (layout is null || step(Anchor(0, 0)) is not { } place) return;
        var (x, y) = layout.PointAt(place);
        ScrollTo(x / Density, y / Density);
        HistoryChanged?.Invoke(history);
    }

    /// <summary>Scrolls to somewhere the reader can come back from. Going where the window is already is no jump.</summary>
    private void Jump(double x, double y)
    {
        var from = Anchor(0, 0);
        var before = Offset;
        ScrollTo(x, y);
        var after = Offset;
        if (Math.Abs(after.X - before.X) < 1 && Math.Abs(after.Y - before.Y) < 1) return;
        history.Left(from);
        HistoryChanged?.Invoke(history);
    }

    /// <summary>
    /// Where the reader is: the page at the top of the window, and points from its top, with a pixel's allowance
    /// for rounding. Until the document has been laid out, where it is to open, if that is known.
    /// </summary>
    public (int Page, double Top)? Place =>
        layout is null ? start is { } place ? (place.Page, place.Top ?? 0) : null
        : layout.PlaceAt(Window.Y) is var (at, top) ? (at, top + Density / layout.Scale) : null;

    /// <summary>The place at the top left of the window and the zoom, to come back to another time. Until the document has been laid out, as for <see cref="Place"/>.</summary>
    public ReadingPosition? Position =>
        layout is null ? start : layout.SpotAt(Window) is var (at, top, left) ? new(at, top, left, fitsWidth ? null : zoom) : null;

    /// <summary>The view is out of sight. It keeps no more than what was in the window, to have that at once when it is back.</summary>
    public void Rest()
    {
        isAsleep = true;
        Uncover();
        spare.Clear();
        queue?.Want([]);
        cache.Trim(onScreen.Contains);
    }

    public void Wake()
    {
        isAsleep = false;
        if (layout is null) Arrange(default, 0, 0); // shown while out of sight
        else
        {
            FollowDisplay();
            Refresh();
        }
    }

    /// <summary>In device-independent pixels from the top of the document.</summary>
    public void ScrollToTop(double top) => ScrollTo(Offset.X, top);

    private void ScrollTo(double x, double y, bool isAgain = false)
    {
        if (layout is null) return;
        x = Math.Clamp(x, 0, Math.Max(0, layout.Width / Density - scroller.ViewportWidth));
        y = Math.Clamp(y, 0, Math.Max(0, layout.Height / Density - scroller.ViewportHeight));
        pending = (x, y);
        owed = null;
        // Within XAML's own laying out, as when the window's size has changed, the scroller still
        // has the document's old size, and would stop at its end. So it is asked again afterwards.
        if (!isAgain && Math.Abs(scroller.ExtentHeight - Math.Max(layout.Height / Density, scroller.ViewportHeight)) > 1
            && DispatcherQueue.TryEnqueue(() =>
            {
                if (owed is var (toX, toY)) ScrollTo(toX, toY, isAgain: true);
            })) owed = pending;
        else if (!scroller.ChangeView(x, y, null, disableAnimation: true)) pending = null; // it is there already
        Refresh();
    }

    /// <summary>Zooms, keeping what is at a point of the window where it is.</summary>
    private void SetZoom(double to, double x, double y)
    {
        var anchor = Anchor(x, y);
        fitsWidth = false;
        zoom = ZoomLevels.Clamp(to);
        Arrange(anchor, x, y);
    }

    /// <summary>What is at a point of the window.</summary>
    private PageAnchor Anchor(double x, double y) =>
        layout?.AnchorAtOffset(Offset.X + x, Offset.Y + y) ?? default;

    /// <summary>Lays the pages out again, and scrolls so that a place on a page is at a point of the window.</summary>
    private void Arrange(PageAnchor keep, double x, double y)
    {
        bool first = layout is null;
        // Out of sight, the scroller goes nowhere, and the place would be lost.
        if (document is null || scroller.ViewportWidth <= 0 || first && isAsleep) return;
        if (fitsWidth) zoom = ZoomLevels.FitWidth(document.PageSizes, scroller.ViewportWidth, Gap);
        layout = PageLayout.For(document.PageSizes, zoom, DisplayDensity, scroller.ViewportWidth, Gap);

        double across = scroller.ViewportWidth * Density / TilePlan.TileSize, down = scroller.ViewportHeight * Density / TilePlan.TileSize;
        // The window and half as much again above and below, for the look being
        // drawn and the one it takes over from, and some way back up the page.
        cache.Capacity = Math.Max(48, (int)(3 * (across + 2) * (down + 2)));

        while (spare.Count > 0 && cache.Count + spare.Count > cache.Capacity) spare.Pop();
        surface.Resize(layout.Width / Density, layout.Height / Density);
        scroller.UpdateLayout(); // or the scroller refuses offsets past the old size
        ZoomChanged?.Invoke(zoom);
        if (first)
        {
            var (atX, atY) = start is { } place ? layout.PointAt(place.Page, place.Top, place.Left) : default;
            ScrollTo(atX / Density, atY / Density);
        }
        else
        {
            var (atX, atY) = layout.PointAt(keep);
            ScrollTo(atX / Density - x, atY / Density - y);
        }
    }

    /// <summary>Works out what the window needs, shows what there is of it and asks for the rest.</summary>
    private void Refresh()
    {
        refreshQueued = false;
        if (layout is null || document is null || queue is null || isAsleep) return;
        long start = Stopwatch.GetTimestamp();
        var window = Window;
        plan = TilePlan.Make(layout, window, window.Height / 2, Paper, lastWhole, cache.Contains);
        onScreen = [.. plan.Tiles.Concat(plan.StandIns).Select(tile => tile.Key)];
        if (cache.Count > cache.Capacity) cache.TrimToCapacity(onScreen.Contains);
        surface.Show(plan, key => cache.Get(key)?.Bitmap, key => cache.Get(key)?.Letters, Density, ToColor(ViewerDocument.PaperColor(Paper)));
        queue.Want(revisions.Wanted(plan, key => cache.Get(key)!.Revision));
        ShowMarks();
        if (plan.MissingInView == 0) lastWhole = new(layout.Scale, Paper);

        int current = layout.CurrentPage(window.Y, window.Height);
        if (current != page)
        {
            page = current;
            AutomationProperties.SetName(this, document.NeedsPages ? document.Name : $"{document.Name}, {document.Readout(page)}");
            PageChanged?.Invoke(page);
        }
        if (placed is not var (at, x, y) || at != layout || Math.Abs(x - window.X) >= 1 || Math.Abs(y - window.Y) >= 1)
        {
            placed = (layout, window.X, window.Y);
            HideHint();
            ShapePointer(); // the page has moved under it
            PlaceChanged?.Invoke();
        }
        LastUpdateMilliseconds = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        SetFailedPage(queue.FailedPage(plan));
        if (!announced && queue.Settled(plan))
        {
            announced = true;
            Uncover();
            FirstDrawn?.Invoke();
        }
    }

    /// <summary>On the queue's thread.</summary>
    private bool DrawTile(TileKey key, byte[] pixels)
    {
        long start = Stopwatch.GetTimestamp();
        bool lettered = document!.Draw(key, pixels, pixels.AsSpan(TilePlan.TileBytes, TilePlan.TileBytes));
        Interlocked.Add(ref drawingTicks, Stopwatch.GetTimestamp() - start);
        Interlocked.Increment(ref tilesDrawn);
        return lettered;
    }

    private void Accept(TileQueue from, TileKey key, byte[] pixels, bool lettered, int revision)
    {
        if (from == queue)
        {
            // Over the same tile from before a change, which may be on screen, or over one no longer needed.
            var same = cache.Get(key);
            var old = same ?? cache.Recycle(onScreen.Contains);
            var letters = lettered ? PageSurface.Upload(pixels, TilePlan.TileBytes, old?.Letters ?? Spare()) : null;
            cache.Add(key, new(PageSurface.Upload(pixels, 0, old?.Bitmap ?? Spare()), letters, revision));
            if (!lettered && same is null && old?.Letters is { } unused) KeepSpare(unused); // of the same tile, it is still on screen
            if (lettered || same?.Letters is not null) marked = null; // see ShowMarks
            // A tile in sight has just lost letters that are not over it yet.
            if (lettered && same is { Letters: null } && onScreen.Contains(key)) Refresh();
        }
        from.Return(key, pixels);
        if (refreshQueued || from != queue) return;
        refreshQueued = DispatcherQueue.TryEnqueue(Refresh); // once for all the tiles that are waiting

        WriteableBitmap? Spare() => spare.TryPop(out var bitmap) ? bitmap : null;
    }

    private void OnWheel(object sender, PointerRoutedEventArgs e)
    {
        if (!e.KeyModifiers.HasFlag(VirtualKeyModifiers.Control)) return;
        var point = e.GetCurrentPoint(scroller);
        SetZoom(ZoomLevels.ByWheel(zoom, point.Properties.MouseWheelDelta), point.Position.X, point.Position.Y);
        e.Handled = true;
    }

    /// <summary>Before the scroller inside sees the key, which has its own ideas for the same ones.</summary>
    protected override void OnPreviewKeyDown(KeyRoutedEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        bool control = IsDown(VirtualKey.Control), shift = IsDown(VirtualKey.Shift);
        if (e.Handled || IsDown(VirtualKey.Menu)) return;
        if (control && !shift && e.Key is VirtualKey.A or VirtualKey.C)
        {
            if (e.Key == VirtualKey.A) SelectAll();
            else CopyAsked?.Invoke();
            e.Handled = true;
            return;
        }
        ScrollCommand? command = e.Key switch
        {
            VirtualKey.Up when control => ScrollCommand.FirstPage,
            VirtualKey.Down when control => ScrollCommand.LastPage,
            VirtualKey.Home => ScrollCommand.FirstPage,
            VirtualKey.End => ScrollCommand.LastPage,
            _ when control => null,
            VirtualKey.Up or VirtualKey.Left => ScrollCommand.PreviousPage,
            VirtualKey.Down or VirtualKey.Right => ScrollCommand.NextPage,
            VirtualKey.PageUp => ScrollCommand.WindowUp,
            VirtualKey.PageDown => ScrollCommand.WindowDown,
            VirtualKey.Space => shift ? ScrollCommand.WindowUp : ScrollCommand.WindowDown,
            _ => null,
        };
        if (command is not { } known) return;
        Go(known);
        e.Handled = true;
    }

    internal static bool IsDown(VirtualKey key) =>
        InputKeyboardSource.GetKeyStateForCurrentThread(key).HasFlag(CoreVirtualKeyStates.Down);

    protected override AutomationPeer OnCreateAutomationPeer() => new FrameworkElementAutomationPeer(this);

    /// <summary>The Mac's greys for the space around the pages.</summary>
    private void SetGutter()
    {
        if (marks.Contrast is { } contrast)
        {
            gutter.Color = contrast.Window;
            return;
        }
        byte level = Paper is null ? (byte)0xF0 : (byte)0x12;
        gutter.Color = Color.FromArgb(Probe.Backdrop is null ? (byte)255 : (byte)0, level, level, level);
    }

    private static Color ToColor(uint rgb) => Color.FromArgb(255, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);

    // For ScrollProbe.
    internal double LastUpdateMilliseconds { get; private set; }
    internal double BareShare => plan.BareShare;
    internal int TilesDrawn => tilesDrawn;
    internal double MeanTileMilliseconds => tilesDrawn == 0 ? 0 : Stopwatch.GetElapsedTime(0, Interlocked.Read(ref drawingTicks)).TotalMilliseconds / tilesDrawn;
}
