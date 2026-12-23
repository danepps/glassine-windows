using System.Runtime.InteropServices;
using Glassine.App.Diagnostics;
using Glassine.App.Services;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;

namespace Glassine.App;

public static partial class Program
{
    /// <summary>How long to wait at the end for the typesetter's browser to close.</summary>
    private static readonly TimeSpan CloseLimit = TimeSpan.FromSeconds(12);

    [LibraryImport("Microsoft.ui.xaml.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static partial void XamlCheckProcessRequirements();

    [STAThread]
    private static void Main(string[] args)
    {
        LaunchTimeline.Mark("main");
        ErrorLog.Start();
        var opener = new DocumentOpener();
        // Opened alongside XAML's start rather than after it.
        var first = args is [var path, ..] ? opener.Start(Path.GetFullPath(path)) : null;

        XamlCheckProcessRequirements();
        WinRT.ComWrappersSupport.InitializeComWrappers();
        Application.Start(callback =>
        {
            SynchronizationContext.SetSynchronizationContext(new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread()));
            new App(opener, first, new(Probe.SettingsPath
                ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Glassine", "settings.json")));
        });

        // The last window has closed. Leave no browser behind.
        opener.DisposeAsync().AsTask().Wait(CloseLimit);
    }
}
