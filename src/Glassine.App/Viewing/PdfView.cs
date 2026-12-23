using System.Diagnostics;
using Glassine.App.Diagnostics;
using Glassine.Core;
using Glassine.Viewer;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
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

    private ViewerDocument? document;
    private TileQueue? queue;
    private PageRevisions revisions = new(0);
    private PageLayout? layout;
    private TilePlan plan = TilePlan.Empty;
    private HashSet<TileKey> onScreen = [];
    private TileLook? lastWhole;
    private (double X, double Y)? pending; // asked of the scroller and not yet done
    private double zoom = 1;
    private bool fitsWidth = true, refreshQueued, announced;
    private int page = -1;
    private long drawingTicks;
    private int tilesDrawn;

    /// <param name="Revision">Of the page, when it was drawn.</param>
    private sealed record DrawnTile(WriteableBitmap Bitmap, int Revision);

    public PdfView()
    {
        IsTabStop = true;
        UseSystemFocusVisuals = false;
        sheet.Children.Add(surface.Element);
        surface.Element.HorizontalAlignment = HorizontalAlignment.Left;
        surface.Element.VerticalAlignment = VerticalAlignment.Top;
        surface.Element.Opacity = Probe.DocumentOpacity;
        sheet.Children.Add(marks.Element);
        marks.Element.HorizontalAlignment = HorizontalAlignment.Left;
        marks.Element.VerticalAlignment = VerticalAlignment.Top;
        scroller.Content = sheet;
        scroller.Background = gutter;
        Content = scroller;
        SetGutter();

        scroller.ViewChanged += (_, _) =>
        {
            pending = null;
            Refresh();
        };
        scroller.SizeChanged += (_, _) => Arrange(keep: Anchor(0, 0), 0, 0);
        sheet.PointerWheelChanged += OnWheel;
        StartSelecting();
        Loaded += (_, _) =>
        {
            // The first document can be shown before this, when nothing takes the
            // focus. But a reader who is quick with Ctrl+F is in the find field.
            if (FocusManager.GetFocusedElement(XamlRoot) is not TextBox) Focus(FocusState.Programmatic);
            XamlRoot.Changed += (_, _) =>
            {
                if (layout is not null && layout.Scale != PixelsPerPoint) Arrange(Anchor(0, 0), 0, 0);
            };
        };
    }

    /// <summary>The page the reader is on has changed; from 0.</summary>
    public event Action<int>? PageChanged;

    public event Action<double>? ZoomChanged;

    /// <summary>Every tile in the window has been drawn, for the first time since the document was shown.</summary>
    public event Action? FirstDrawn;

    private double Density => XamlRoot?.RasterizationScale ?? 1;

    private double PixelsPerPoint => zoom * ZoomLevels.ActualSize * Density;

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

    /// <summary>Shows a document from its top, fitted to the window's width. The view closes the one before.</summary>
    public void Show(ViewerDocument shown)
    {
        Close();
        document = shown;
        revisions = new(shown.PageSizes.Count);
        int revision = 0; // of the page being drawn; both of these run on the queue's thread
        queue = new((key, pixels) =>
        {
            revision = revisions.Of(key.Page);
            DrawTile(key, pixels);
        }, (key, pixels, _) =>
        {
            if (pixels is null) return; // a damaged page stays blank
            var from = queue!;
            int drawn = revision;
            if (!DispatcherQueue.TryEnqueue(() => Accept(from, key, pixels, drawn))) from.Return(key, pixels);
        });
        fitsWidth = true;
        announced = false;
        page = -1;
        SetSelectable(shown);
        Arrange(default, 0, 0);
        Focus(FocusState.Programmatic);
    }

    /// <summary>Closes the document. Waits for a tile that is being drawn, which takes a few milliseconds.</summary>
    public void Close()
    {
        queue?.Dispose();
        document?.Dispose();
        queue = null;
        document = null;
        layout = null;
        lastWhole = null;
        plan = TilePlan.Empty;
        onScreen = [];
        SetSelectable(null);
        surface.Show(plan, _ => null, Density, default);
        cache.Clear();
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
        ScrollToTop(Scrolling.Target(command, layout, Window.Y, Window.Height, Scrolling.Overlap * Density) / Density);
    }

    /// <param name="top">Points from the top of the page, or null for the top itself.</param>
    public void Go(int toPage, double? top)
    {
        if (layout is null) return;
        double y = top is { } points ? layout[toPage].Y + points * layout.Scale : Scrolling.PageTop(layout, toPage);
        ScrollToTop(y / Density);
    }

    /// <summary>In device-independent pixels from the top of the document.</summary>
    public void ScrollToTop(double top) => ScrollTo(Offset.X, top);

    private void ScrollTo(double x, double y)
    {
        if (layout is null) return;
        x = Math.Clamp(x, 0, Math.Max(0, layout.Width / Density - scroller.ViewportWidth));
        y = Math.Clamp(y, 0, Math.Max(0, layout.Height / Density - scroller.ViewportHeight));
        pending = (x, y);
        if (!scroller.ChangeView(x, y, null, disableAnimation: true)) pending = null; // it is there already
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
        layout?.AnchorAt((Offset.X + x) * Density, (Offset.Y + y) * Density) ?? default;

    /// <summary>Lays the pages out again, and scrolls so that a place on a page is at a point of the window.</summary>
    private void Arrange(PageAnchor keep, double x, double y)
    {
        if (document is null || scroller.ViewportWidth <= 0) return;
        bool first = layout is null;
        if (fitsWidth) zoom = ZoomLevels.FitWidth(document.PageSizes, scroller.ViewportWidth, Gap);
        layout = new(document.PageSizes, PixelsPerPoint, scroller.ViewportWidth * Density, (int)Math.Round(Gap * Density));

        double across = scroller.ViewportWidth * Density / TilePlan.TileSize, down = scroller.ViewportHeight * Density / TilePlan.TileSize;
        // The window and half as much again above and below, for the look being
        // drawn and the one it takes over from, and some way back up the page.
        cache.Capacity = Math.Max(48, (int)(3 * (across + 2) * (down + 2)));

        surface.Resize(layout.Width / Density, layout.Height / Density);
        scroller.UpdateLayout(); // or the scroller refuses offsets past the old size
        ZoomChanged?.Invoke(zoom);
        if (first) ScrollTo(0, 0);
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
        if (layout is null || document is null || queue is null) return;
        long start = Stopwatch.GetTimestamp();
        var window = Window;
        plan = TilePlan.Make(layout, window, window.Height / 2, Paper, lastWhole, cache.Contains);
        onScreen = [.. plan.Tiles.Concat(plan.StandIns).Select(tile => tile.Key)];
        surface.Show(plan, key => cache.Get(key)?.Bitmap, Density, ToColor(ViewerDocument.PaperColor(Paper)));
        queue.Want(revisions.Wanted(plan, key => cache.Get(key)!.Revision));
        ShowMarks();
        if (plan.MissingInView == 0) lastWhole = new(layout.Scale, Paper);

        int current = layout.CurrentPage(window.Y, window.Height);
        if (current != page)
        {
            page = current;
            PageChanged?.Invoke(page);
        }
        LastUpdateMilliseconds = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        if (plan.MissingInView == 0 && !announced)
        {
            announced = true;
            FirstDrawn?.Invoke();
        }
    }

    /// <summary>On the queue's thread.</summary>
    private void DrawTile(TileKey key, byte[] pixels)
    {
        long start = Stopwatch.GetTimestamp();
        document!.Draw(key, pixels);
        Interlocked.Add(ref drawingTicks, Stopwatch.GetTimestamp() - start);
        Interlocked.Increment(ref tilesDrawn);
    }

    private void Accept(TileQueue from, TileKey key, byte[] pixels, int revision)
    {
        // Over the same tile from before a change, which may be on screen, or over one no longer needed.
        if (from == queue) cache.Add(key, new(PageSurface.Upload(pixels, (cache.Get(key) ?? cache.Recycle(onScreen.Contains))?.Bitmap), revision));
        from.Return(key, pixels);
        if (refreshQueued || from != queue) return;
        refreshQueued = DispatcherQueue.TryEnqueue(Refresh); // once for all the tiles that are waiting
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
