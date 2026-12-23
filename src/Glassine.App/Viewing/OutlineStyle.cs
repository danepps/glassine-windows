using Microsoft.UI.Xaml;

namespace Glassine.App.Viewing;

public static class OutlineStyle
{
    /// <summary>Each level down is set in a little further.</summary>
    public static Thickness Indent(int level) => new(14 * (level - 1), 0, 0, 0);
}
