using Glassine.Viewer;
using Microsoft.UI.Xaml;
using Windows.UI;

namespace Glassine.App.Viewing;

/// <summary>Puts pages and tiles on screen. It lies inside the scroller, as large as the whole document.</summary>
internal interface IPageSurface
{
    FrameworkElement Element { get; }

    /// <summary>In device-independent pixels.</summary>
    void Resize(double width, double height);

    /// <summary>A bitmap of a finished tile.</summary>
    /// <param name="pixels">Blue, green, red, alpha; at least <see cref="TilePlan.TileBytes"/>.</param>
    /// <param name="old">One this surface made that is no longer shown, to draw over.</param>
    object Upload(byte[] pixels, object? old);

    /// <param name="bitmap">What <see cref="Upload"/> made for a tile of the plan.</param>
    /// <param name="density">Device pixels to the device-independent one.</param>
    void Show(TilePlan plan, Func<TileKey, object?> bitmap, double density, Color paper);
}
