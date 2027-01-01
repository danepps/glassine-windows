using Glassine.App.Diagnostics;
using Windows.Storage;
using Windows.System;

namespace Glassine.App.Services;

/// <summary>
/// The only place where anything is handed to Windows: of what a document names,
/// what <see cref="Core.LinkPolicy"/> allows and nothing else; and the reader's own documents
/// and the error log, to be shown in their folders. The Settings dialog
/// also has its own fixed destination in Windows Settings.
/// It starts no program and takes no command line.
/// </summary>
internal static class Handover
{
    /// <summary>Opens a web page, a mail message or, once the reader has agreed, another app's address.</summary>
    /// <param name="address">From <see cref="Core.LinkDecision.ToLaunch"/>.</param>
    /// <returns>False when Windows has nothing to open it with.</returns>
    public static async Task<bool> OpenAsync(Uri address) =>
        WroteDown($"open {address.AbsoluteUri}") || await Launcher.LaunchUriAsync(address);

    /// <summary>Only at the reader's request in Settings. A document cannot supply this address.</summary>
    public static Task<bool> ChooseDefaultsAsync() => OpenAsync(new Uri("ms-settings:defaultapps"));

    /// <summary>Selects a file or folder in File Explorer, without opening it.</summary>
    /// <returns>False when it is not there.</returns>
    public static async Task<bool> ShowAsync(string path)
    {
        bool isFolder = Directory.Exists(path);
        if (!isFolder && !File.Exists(path)) return false;
        if (WroteDown($"show {path}")) return true;
        if (Path.GetDirectoryName(path) is not { } parent) return await Launcher.LaunchFolderPathAsync(path); // the top of a disk
        var options = new FolderLauncherOptions();
        options.ItemsToSelect.Add(isFolder ? await StorageFolder.GetFolderFromPathAsync(path) : await StorageFile.GetFileFromPathAsync(path));
        return await Launcher.LaunchFolderPathAsync(parent, options);
    }

    private static bool WroteDown(string what)
    {
        if (Probe.HandoverPath is not { } log) return false;
        File.AppendAllText(log, what + "\n");
        return true;
    }
}
