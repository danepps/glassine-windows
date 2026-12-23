using System.Runtime.InteropServices;
using Glassine.App.Diagnostics;
using Glassine.App.Services;
using Glassine.Viewer;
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
        XamlCheckProcessRequirements();
        LaunchTimeline.Mark("checked");
        WinRT.ComWrappersSupport.InitializeComWrappers();
        string settingsPath = Path.GetFullPath(Probe.SettingsPath
            ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Glassine", "settings.json"));
        if (SingleInstance.HandOver(settingsPath, args)) return;
        LaunchTimeline.Mark("alone");

        var app = new AppServices(new(), new(settingsPath), new(ReadingHistory.PathFor(settingsPath)));
        string[] files = [.. (args.Length > 0 ? args : SingleInstance.FilesOfThisLaunch()).Select(Path.GetFullPath)];
        // Opened alongside XAML's start rather than after it.
        var first = files is [var path, ..] ? app.Opener.Start(path, app.Settings.Current.Markdown) : null;
        Application.Start(callback =>
        {
            SynchronizationContext.SetSynchronizationContext(new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread()));
            new App(app, first, files);
        });

        // The last window has closed. Leave no browser behind.
        app.Opener.DisposeAsync().AsTask().Wait(CloseLimit);
    }
}
