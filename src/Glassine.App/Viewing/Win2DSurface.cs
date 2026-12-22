using Glassine.Viewer;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.UI;
using Microsoft.Graphics.Canvas.UI.Xaml;
using Microsoft.UI.Xaml;
using Windows.Foundation;
using Windows.Graphics.DirectX;
using Windows.UI;

namespace Glassine.App.Viewing;

/// <summary>One virtual Direct2D surface, drawn into where it is on screen.</summary>
internal sealed partial class Win2DSurface : IPageSurface
{
    private readonly CanvasVirtualControl control = new() { ClearColor = Color.FromArgb(0, 0, 0, 0) };
    private TilePlan plan = TilePlan.Empty;
    private Func<TileKey, object?> bitmap = _ => null;
    private HashSet<PlacedTile> shown = [];
    private double density = 1;
    private Color paper;

    public Win2DSurface() => control.RegionsInvalidated += (_, e) =>
    {
        foreach (var region in e.InvalidatedRegions) Draw(region);
    };

    public FrameworkElement Element => control;

    public void Resize(double width, double height)
    {
        (control.Width, control.Height) = (width, height);
        shown = [];
    }

    public object Upload(byte[] pixels, object? old)
    {
        var tile = pixels.AsSpan(0, TilePlan.TileBytes).ToArray();
        if (old is CanvasBitmap reused)
        {
            reused.SetPixelBytes(tile);
            return reused;
        }
        return CanvasBitmap.CreateFromBytes(CanvasDevice.GetSharedDevice(), tile, TilePlan.TileSize, TilePlan.TileSize, DirectXPixelFormat.B8G8R8A8UIntNormalized);
    }

    public void Show(TilePlan next, Func<TileKey, object?> tileBitmap, double nextDensity, Color nextPaper)
    {
        bool all = nextDensity != density || nextPaper != paper;
        (plan, bitmap, density, paper) = (next, tileBitmap, nextDensity, nextPaper);
        var now = plan.Tiles.Concat(plan.StandIns).ToHashSet();
        if (all) control.Invalidate();
        else
            foreach (var tile in now)
                if (!shown.Contains(tile)) Invalidate(tile.Bounds);
        shown = now;
    }

    private void Invalidate(PixelRect bounds)
    {
        var part = ToRect(bounds.Intersect(new(0, 0, control.Width * density, control.Height * density)));
        if (part.Width > 0 && part.Height > 0) control.Invalidate(part);
    }

    private Rect ToRect(PixelRect bounds) => new(bounds.X / density, bounds.Y / density, bounds.Width / density, bounds.Height / density);

    private void Draw(Rect region)
    {
        using var session = control.CreateDrawingSession(region);
        var area = new PixelRect(region.X * density, region.Y * density, region.Width * density, region.Height * density);
        foreach (var page in plan.Pages) session.FillRectangle(ToRect(page.Bounds), paper);
        foreach (var tile in plan.StandIns.Concat(plan.Tiles))
            if (!tile.Bounds.Intersect(area).IsEmpty && bitmap(tile.Key) is CanvasBitmap image)
                session.DrawImage(image, ToRect(tile.Bounds));
    }
}
