using System.Runtime.InteropServices.WindowsRuntime;
using Glassine.Viewer;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.UI;

namespace Glassine.App.Viewing;

/// <summary>
/// Puts pages and tiles on screen: an image element for each tile, over a plain
/// rectangle for each page. It lies inside the scroller, as large as the whole document.
/// </summary>
/// <remarks>
/// Win2D's CanvasVirtualControl was tried in its place and scrolled no better;
/// see the history of this folder at be0c5f1.
/// </remarks>
internal sealed partial class PageSurface
{
    private const int StandInLayer = 1, StandInLetterLayer = 2, TileLayer = 3; // pages are at 0

    private readonly Canvas canvas = new(), letterCanvas = new() { IsHitTestVisible = false };
    private readonly Dictionary<int, Border> pages = [];
    private readonly Pictures tiles, standInLetters, letters;
    private readonly SolidColorBrush paperBrush = new();

    public PageSurface() => (tiles, standInLetters, letters) = (new(canvas), new(canvas), new(letterCanvas));

    public FrameworkElement Element => canvas;

    /// <summary>The letters on highlights, to go over what is laid on <see cref="Element"/>. See <see cref="TileLetters"/>.</summary>
    /// <remarks>Those of stand-ins are not here, or they would show through the tiles that come in their place.</remarks>
    public FrameworkElement Letters => letterCanvas;

    /// <summary>In device-independent pixels.</summary>
    public void Resize(double width, double height) => (canvas.Width, canvas.Height) = (width, height);

    /// <summary>A bitmap of a finished tile.</summary>
    /// <param name="pixels">Blue, green, red, alpha; <see cref="TilePlan.TileBytes"/> of it from <paramref name="start"/>.</param>
    /// <param name="old">One this surface made, to draw over: no longer shown, or showing the same tile as it was.</param>
    public static WriteableBitmap Upload(byte[] pixels, int start, WriteableBitmap? old)
    {
        var bitmap = old ?? new WriteableBitmap(TilePlan.TileSize, TilePlan.TileSize);
        pixels.CopyTo(start, bitmap.PixelBuffer, 0, TilePlan.TileBytes);
        bitmap.Invalidate();
        return bitmap;
    }

    /// <param name="bitmap">What <see cref="Upload"/> made for a tile of the plan.</param>
    /// <param name="lettersOf">The same for its letters, or null for a tile in one piece.</param>
    /// <param name="density">Device pixels to the device-independent one.</param>
    public void Show(TilePlan plan, Func<TileKey, WriteableBitmap?> bitmap, Func<TileKey, WriteableBitmap?> lettersOf, double density, Color paper)
    {
        if (paperBrush.Color != paper) paperBrush.Color = paper;

        var keptPages = plan.Pages.Select(page => page.Page).ToHashSet();
        foreach (int page in pages.Keys.Where(page => !keptPages.Contains(page)).ToList())
        {
            canvas.Children.Remove(pages[page]);
            pages.Remove(page);
        }
        foreach (var (page, bounds) in plan.Pages)
        {
            if (!pages.TryGetValue(page, out var sheet))
            {
                pages[page] = sheet = new Border { Background = paperBrush };
                canvas.Children.Add(sheet);
            }
            Place(sheet, bounds, density);
        }

        tiles.Show([.. plan.StandIns.Select(tile => (tile, StandInLayer)), .. plan.Tiles.Select(tile => (tile, TileLayer))], bitmap, density);
        standInLetters.Show([.. plan.StandIns.Where(IsLettered).Select(tile => (tile, StandInLetterLayer))], lettersOf, density);
        letters.Show([.. plan.Tiles.Where(IsLettered).Select(tile => (tile, 0))], lettersOf, density);

        bool IsLettered(PlacedTile tile) => lettersOf(tile.Key) is not null;
    }

    public static void Place(FrameworkElement element, PixelRect bounds, double density)
    {
        double left = bounds.X / density, top = bounds.Y / density, width = bounds.Width / density, height = bounds.Height / density;
        // Each of these is a call into XAML, and most frames change none.
        if (Canvas.GetLeft(element) != left) Canvas.SetLeft(element, left);
        if (Canvas.GetTop(element) != top) Canvas.SetTop(element, top);
        if (element.Width != width) element.Width = width;
        if (element.Height != height) element.Height = height;
    }

    /// <summary>Image elements on a canvas, one for each tile, used again for others.</summary>
    private sealed class Pictures(Canvas canvas)
    {
        private readonly Dictionary<TileKey, Image> shown = [];
        private readonly Stack<Image> spare = new();

        public void Show(IReadOnlyList<(PlacedTile Tile, int Layer)> wanted, Func<TileKey, WriteableBitmap?> bitmap, double density)
        {
            if (wanted.Count == 0 && shown.Count == 0) return;
            var kept = wanted.Select(tile => tile.Tile.Key).ToHashSet();
            foreach (var key in shown.Keys.Where(key => !kept.Contains(key)).ToList())
            {
                shown.Remove(key, out var image);
                image!.Source = null; // its bitmap may be drawn over next
                image.Visibility = Visibility.Collapsed;
                spare.Push(image);
            }
            foreach (var (tile, layer) in wanted)
            {
                if (!shown.TryGetValue(tile.Key, out var image))
                {
                    if (!spare.TryPop(out image))
                    {
                        image = new Image { Stretch = Stretch.Fill };
                        canvas.Children.Add(image);
                    }
                    image.Source = bitmap(tile.Key);
                    image.Visibility = Visibility.Visible;
                    shown[tile.Key] = image;
                }
                if (Canvas.GetZIndex(image) != layer) Canvas.SetZIndex(image, layer);
                Place(image, tile.Bounds, density);
            }
        }
    }
}
