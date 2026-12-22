using System.Runtime.InteropServices;
using Microsoft.UI.Composition;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.UI;
using SystemCompositor = Windows.UI.Composition.Compositor;

namespace Glassine.App.Diagnostics;

/// <summary>
/// An experiment for the translucency question: nothing behind the window's
/// contents, so what is behind the window shows, sharp or blurred. Not what
/// Mica and Acrylic do, which is a tint of Windows' choosing.
/// </summary>
internal sealed partial class ClearBackdrop(Window window, bool blurred) : SystemBackdrop
{
    [StructLayout(LayoutKind.Sequential)] private struct BlurBehind { public uint Flags; public int Enable; public nint Region; public int OnMaximized; }

    private readonly record struct Area(int Left, int Top, int Right, int Bottom);

    [LibraryImport("dwmapi")] private static partial int DwmEnableBlurBehindWindow(nint window, in BlurBehind settings);
    [LibraryImport("dwmapi")] private static partial int DwmSetWindowAttribute(nint window, uint attribute, in int value, int size);
    [LibraryImport("gdi32")] private static partial nint CreateRectRgn(int left, int top, int right, int bottom);
    [LibraryImport("gdi32")] private static partial nint GetStockObject(int what);
    [LibraryImport("user32")] private static partial nint GetDC(nint window);
    [LibraryImport("user32")] private static partial int ReleaseDC(nint window, nint context);
    [LibraryImport("user32")] private static partial int FillRect(nint context, in Area area, nint brush);
    [LibraryImport("user32", EntryPoint = "SetClassLongPtrW")] private static partial nint SetClassLongPtr(nint window, int index, nint value);

    private SystemCompositor? compositor;

    protected override void OnTargetConnected(ICompositionSupportsSystemBackdrop target, XamlRoot root)
    {
        base.OnTargetConnected(target, root);
        nint handle = WinRT.Interop.WindowNative.GetWindowHandle(window);
        // An empty region to blur: asks DWM to respect the window's alpha, and blurs nothing.
        var settings = new BlurBehind { Flags = 3, Enable = 1, Region = CreateRectRgn(-2, -2, -1, -1) };
        int first = DwmEnableBlurBehindWindow(handle, settings);
        SetClassLongPtr(handle, -10, GetStockObject(4)); // erase with black, whose alpha is 0
        Clear(handle);
        DispatcherQueue.GetForCurrentThread().TryEnqueue(DispatcherQueuePriority.Low, () => Clear(handle));
        int second = DwmSetWindowAttribute(handle, 17, blurred ? 1 : 0, sizeof(int)); // DWMWA_USE_HOSTBACKDROPBRUSH

        DispatcherQueue.GetForCurrentThread().EnsureSystemDispatcherQueue();
        compositor = new();
        target.SystemBackdrop = blurred ? compositor.CreateHostBackdropBrush() : compositor.CreateColorBrush(Color.FromArgb(0, 0, 0, 0));
        ErrorLog.Note($"clear backdrop: 0x{first:X8} 0x{second:X8}");
    }

    /// <summary>Paints out the white that Windows gave the window when it was made.</summary>
    private static void Clear(nint window)
    {
        nint context = GetDC(window);
        FillRect(context, new Area(0, 0, 10_000, 10_000), GetStockObject(4));
        ReleaseDC(window, context);
    }

    protected override void OnTargetDisconnected(ICompositionSupportsSystemBackdrop target)
    {
        base.OnTargetDisconnected(target);
        target.SystemBackdrop = null;
        compositor?.Dispose();
    }

    public static void Report() => ErrorLog.Note(
        $"Mica supported: {MicaController.IsSupported()}, Desktop Acrylic supported: {DesktopAcrylicController.IsSupported()}, " +
        $"transparency effects on: {new Windows.UI.ViewManagement.UISettings().AdvancedEffectsEnabled}");
}
