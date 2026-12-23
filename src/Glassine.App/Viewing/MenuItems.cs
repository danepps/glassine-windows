using Microsoft.UI.Xaml.Controls;

namespace Glassine.App.Viewing;

internal static class MenuItems
{
    /// <summary>Adds an item to a menu that is made anew each time it is asked for.</summary>
    public static void Add(this MenuFlyout menu, string text, bool enabled, Action work)
    {
        var item = new MenuFlyoutItem { Text = text, IsEnabled = enabled };
        item.Click += (_, _) => work();
        menu.Items.Add(item);
    }
}
