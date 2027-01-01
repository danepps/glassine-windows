using Glassine.Core;
using Microsoft.UI.Xaml;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;

namespace Glassine.App;

public sealed partial class MainWindow
{
    // Leave the tab strip's own drags alone. Opening a file never moves the original.
    private bool CanDropFiles(DragEventArgs e) =>
        !closing && !mayClose && !Dialogs.IsOpen && e.DataView.Contains(StandardDataFormats.StorageItems)
        && (e.AllowedOperations & DataPackageOperation.Copy) != 0;

    private void OnFileDragOver(object sender, DragEventArgs e)
    {
        if (!CanDropFiles(e)) return;
        e.AcceptedOperation = DataPackageOperation.Copy;
        e.DragUIOverride.Caption = "Open in Glassine";
        e.Handled = true;
    }

    private async void OnFileDrop(object sender, DragEventArgs e)
    {
        if (!CanDropFiles(e)) return;
        e.Handled = true;
        var paths = await Dialogs.PickAsync(async () =>
        {
            var deferral = e.GetDeferral();
            try
            {
                var items = await e.DataView.GetStorageItemsAsync();
                return items.Select(item => item.IsOfType(StorageItemTypes.File) && item.Path is { Length: > 0 } path
                    && Path.IsPathFullyQualified(path) && LinkPolicy.CanOpen(path) ? path : null).ToArray();
            }
            finally
            {
                deferral.Complete();
            }
        }, "The dropped files could not be opened.");
        if (paths is null || closing || mayClose || Root.XamlRoot is null) return;
        foreach (var path in paths)
            if (path is not null) Open(path);

        if (paths.Length == 0 || paths.Contains(null))
            await Dialogs.AskAsync("Some items could not be opened.", "Drop PDF or Markdown files from File Explorer. Folders and other file types are skipped.", null, null, "OK");
    }
}
