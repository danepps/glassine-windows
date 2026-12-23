using Glassine.Pdf;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace Glassine.App.Viewing;

public static class HighlightStyle
{
    public static Brush Fill(PdfColor color) => new SolidColorBrush(Color.FromArgb(255, color.R, color.G, color.B));

    public static Visibility Shown(string text) => text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>A disc of the colour, for a menu.</summary>
    internal static IconElement Icon(PdfColor color) => new FontIcon { Glyph = "\uE91F", Foreground = Fill(color) };
}
