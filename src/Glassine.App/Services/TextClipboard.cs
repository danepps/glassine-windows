using System.Runtime.InteropServices;
using Windows.ApplicationModel.DataTransfer;

namespace Glassine.App.Services;

internal static class TextClipboard
{
    /// <summary>Puts text on the clipboard, to stay there after the app has closed. Call on the interface's thread.</summary>
    /// <returns>False when another program would not let go of the clipboard.</returns>
    public static async Task<bool> SetAsync(string text)
    {
        for (int attempt = 0; attempt < 10; attempt++)
        {
            try
            {
                var package = new DataPackage();
                package.SetText(text);
                Clipboard.SetContent(package);
                Clipboard.Flush();
                return true;
            }
            catch (COMException)
            {
                await Task.Delay(50);
            }
        }
        return false;
    }
}
