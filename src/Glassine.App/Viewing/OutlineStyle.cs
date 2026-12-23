using Microsoft.UI.Xaml;

namespace Glassine.App.Viewing;

public static class OutlineStyle
{
    /// <summary>Each level down is set in a little further.</summary>
    public static Thickness Indent(int depth) => new(14 * depth, 0, 0, 0);

    public static string ToggleGlyph(bool isExpanded) => isExpanded ? "\uE70D" : "\uE76C";

    public static string ToggleName(bool isExpanded, string title) => $"{(isExpanded ? "Collapse" : "Expand")} {title}";

    // XAML can call these with what it shows, and has no words of its own for them.
    public static Visibility If(bool shown) => shown ? Visibility.Visible : Visibility.Collapsed;
    public static Visibility Unless(bool hidden) => hidden ? Visibility.Collapsed : Visibility.Visible;
    public static Visibility Both(bool one, bool other) => one && other ? Visibility.Visible : Visibility.Collapsed;
}
