using System.Runtime.InteropServices;
using Glassine.Viewer;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Windows.Graphics;

namespace Glassine.App;

/// <summary>The window's size and place, which are as they were when it last closed.</summary>
public sealed partial class MainWindow
{
    /// <summary>
    /// Made here and held on to. In the app compiled ahead of time AppWindow.Presenter is not known to be an
    /// OverlappedPresenter, so that asking whether it is one says no.
    /// </summary>
    private readonly OverlappedPresenter presenter = OverlappedPresenter.Create();

    private WindowPlacement place = WindowPlacement.First(0, 0);
    private bool isMoved; // by the reader, or by Windows
    private double leastFor; // the display scale that the least size was given for

    /// <summary>AppWindow counts in pixels, whatever the display's scale is.</summary>
    private void PlaceWindow()
    {
        AppWindow.SetPresenter(presenter);
        var kept = app.History.Window;
        var area = kept is null ? DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Nearest)
            : DisplayArea.GetFromRect(new((int)kept.X, (int)kept.Y, (int)WindowPlacement.LeastWidth, (int)WindowPlacement.LeastHeight), DisplayAreaFallback.Nearest);
        double scale = ScaleOf(area);
        var bounds = (kept ?? WindowPlacement.First(AppWindow.Position.X, AppWindow.Position.Y)).On(Usable(area), scale);
        // First to the display alone: on arriving at one of another scale, Windows gives a window another size.
        AppWindow.Move(new((int)bounds.X, (int)bounds.Y));
        AppWindow.MoveAndResize(new((int)bounds.X, (int)bounds.Y, (int)bounds.Width, (int)bounds.Height));
        LimitSize(area, scale);
        place = WindowPlacement.Of(bounds, scale, kept is { IsMaximized: true });
        AppWindow.Changed += OnWindowChanged;
    }

    /// <summary>Shows the window for the first time.</summary>
    internal void Appear()
    {
        if (place.IsMaximized) presenter.Maximize();
        Activate();
    }

    private void OnWindowChanged(AppWindow sender, AppWindowChangedEventArgs e)
    {
        if (!e.DidPositionChange && !e.DidSizeChange && !e.DidPresenterChange) return;
        if (presenter.State == OverlappedPresenterState.Minimized) return; // it comes back as it was
        isMoved = true;
        if (presenter.State == OverlappedPresenterState.Maximized)
        {
            place = place with { IsMaximized = true };
            return;
        }
        var area = DisplayArea.GetFromWindowId(sender.Id, DisplayAreaFallback.Nearest);
        double scale = ScaleOf(area);
        place = WindowPlacement.Of(new(sender.Position.X, sender.Position.Y, sender.Size.Width, sender.Size.Height), scale, isMaximized: false);
        if (scale != leastFor) LimitSize(area, scale);
    }

    /// <summary>Has it kept with the history, for the next launch.</summary>
    private void KeepWindow()
    {
        if (isMoved) app.History.Window = place;
    }

    private void LimitSize(DisplayArea area, double scale)
    {
        leastFor = scale;
        (presenter.PreferredMinimumWidth, presenter.PreferredMinimumHeight) = WindowPlacement.Least(Usable(area), scale);
    }

    private static PixelRect Usable(DisplayArea area) => new(area.WorkArea.X, area.WorkArea.Y, area.WorkArea.Width, area.WorkArea.Height);

    private static double ScaleOf(DisplayArea area) =>
        GetDpiForMonitor(Win32Interop.GetMonitorFromDisplayId(area.DisplayId), 0, out uint dpi, out _) >= 0 && dpi > 0 ? dpi / 96.0 : 1;

    [LibraryImport("shcore")]
    private static partial int GetDpiForMonitor(nint monitor, int kind, out uint across, out uint down);
}
