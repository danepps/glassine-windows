using Glassine.Core;
using Glassine.Viewer;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Windows.UI;
using Windows.UI.ViewManagement;

namespace Glassine.App.Viewing;

/// <summary>
/// Selected and found text, coloured over the pages. It lies on the page surface and is the same size, under
/// <see cref="PageSurface.Letters"/>.
/// </summary>
/// <remarks>Plain rectangles, which cost the compositor nothing; one drawn shape would be painted anew at every move of a drag.</remarks>
internal sealed partial class MarkLayer
{
    private const double RingWidth = 2, PulseWidth = 6;
    private const int UnderTheRest = -1;

    private readonly Canvas canvas = new() { IsHitTestVisible = false };
    private readonly SolidColorBrush selectionBrush = new(), matchBrush = new(), groundBrush = new(), ringFill = new();
    private readonly SolidColorBrush ringBrush = new(Amber), matchEdge = new();
    private readonly List<Border> selected = [], matches = [], grounds = [], rings = [], pulses = [];
    private readonly UISettings settings = new();
    private readonly AccessibilitySettings accessibility = new();
    private Storyboard? pulse;

    public FrameworkElement Element => canvas;
    public sealed record Palette(Color Window, Color Text, Color Highlight, Color HighlightText);
    public Palette? Contrast { get; private set; }
    public event Action? ContrastChanged;

    public MarkLayer()
    {
        var queue = canvas.DispatcherQueue;
        canvas.Loaded += (_, _) =>
        {
            accessibility.HighContrastChanged += Changed;
            settings.ColorValuesChanged += Changed;
            ReadPalette();
        };
        canvas.Unloaded += (_, _) =>
        {
            accessibility.HighContrastChanged -= Changed;
            settings.ColorValuesChanged -= Changed;
        };

        void Changed(object sender, object args) => queue.TryEnqueue(ReadPalette);
    }

    private void ReadPalette()
    {
        Palette? palette = accessibility.HighContrast ? new(
            settings.UIElementColor(UIElementType.Window), settings.UIElementColor(UIElementType.WindowText),
            settings.UIElementColor(UIElementType.Highlight), settings.UIElementColor(UIElementType.HighlightText)) : null;
        if (palette == Contrast) return;
        Contrast = palette;
        foreach (var border in selected) border.BorderThickness = SelectionBorder;
        foreach (var border in matches) border.BorderThickness = MatchBorder;
        ContrastChanged?.Invoke();
    }

    private Thickness SelectionBorder => Contrast is null ? default : new(1);
    private Thickness MatchBorder => Contrast is null ? default : new(0, 0, 0, 2);

    /// <summary>All in the layout's pixels.</summary>
    /// <param name="onHighlights">The parts of <paramref name="found"/> on highlights whose letters lie over this layer.</param>
    /// <param name="density">Device pixels to the device-independent one.</param>
    public void Show(IReadOnlyList<PixelRect> selection, IReadOnlyList<PixelRect> found, IReadOnlyList<PixelRect> onHighlights, IReadOnlyList<PixelRect> current, DarkPaper? paper, double density)
    {
        if (Contrast is { } palette)
        {
            // Windows can use light text on dark while the PDF stays white, or vice versa.
            // Pick the more visible member of each pair. Thin outlines and underlines
            // distinguish selection and search without covering the page's own letters.
            var accent = Ink(palette.Highlight, palette.HighlightText);
            var text = Ink(palette.Text, palette.Window);
            ringBrush.Color = accent;
            matchEdge.Color = text;
            SetColor(selectionBrush, new(42, accent.R, accent.G, accent.B));
            SetColor(matchBrush, new(24, text.R, text.G, text.B));
            SetColor(groundBrush, default);
            SetColor(ringFill, default);
        }
        else
        {
            var colors = MarkColors.On(paper);
            if (ringBrush.Color != Amber) ringBrush.Color = Amber;
            SetColor(selectionBrush, colors.Selection);
            SetColor(matchBrush, colors.Match);
            SetColor(groundBrush, colors.MatchOnHighlight);
            SetColor(ringFill, colors.Ring);
        }
        Fill(grounds, onHighlights, density, () =>
        {
            var ground = new Border { Background = groundBrush };
            Canvas.SetZIndex(ground, UnderTheRest);
            return ground;
        });
        Fill(matches, found, density, () => new Border { Background = matchBrush, BorderBrush = matchEdge, BorderThickness = MatchBorder });
        Fill(selected, selection, density, () => new Border { Background = selectionBrush, BorderBrush = ringBrush, BorderThickness = SelectionBorder });
        Fill(rings, Around(current, 3, 2), density, () => new Border
        {
            Background = ringFill, BorderBrush = ringBrush, BorderThickness = new(RingWidth), CornerRadius = new(3),
        });
        Fill(pulses, Around(current, 3 + PulseWidth - RingWidth, 2 + PulseWidth - RingWidth), density, () => new Border
        {
            BorderBrush = ringBrush, BorderThickness = new(PulseWidth), CornerRadius = new(6), Opacity = 0,
        });

        PixelRect[] Around(IReadOnlyList<PixelRect> rects, double dx, double dy) =>
            [.. rects.Select(rect => rect.Grow(dx * density, dy * density))];

        Color Ink(Color a, Color b) => (Light(a) < Light(b)) == (paper is null) ? a : b;
        static int Light(Color color) => 299 * color.R + 587 * color.G + 114 * color.B;
    }

    /// <summary>Draws the eye to the current match with one ring that fades, unless Windows is set to show no animations.</summary>
    public void Pulse()
    {
        pulse?.Stop();
        pulse = null;
        if (!settings.AnimationsEnabled) return;
        pulse = new();
        foreach (var ring in pulses.Where(ring => ring.Visibility == Visibility.Visible))
        {
            var fade = new DoubleAnimation
            {
                From = 0.85, To = 0, Duration = new(TimeSpan.FromSeconds(0.8)), EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut },
            };
            Storyboard.SetTarget(fade, ring);
            Storyboard.SetTargetProperty(fade, "Opacity");
            pulse.Children.Add(fade);
        }
        pulse.Begin();
    }

    private void Fill(List<Border> pool, IReadOnlyList<PixelRect> rects, double density, Func<Border> make)
    {
        // Leave a little room for dragging, but release the peak after a long selection.
        const int spare = 16;
        while (pool.Count > rects.Count + spare)
        {
            canvas.Children.Remove(pool[^1]);
            pool.RemoveAt(pool.Count - 1);
        }
        while (pool.Count < rects.Count)
        {
            var added = make();
            pool.Add(added);
            canvas.Children.Add(added);
        }
        for (int index = 0; index < pool.Count; index++)
        {
            var wanted = index < rects.Count ? Visibility.Visible : Visibility.Collapsed;
            if (pool[index].Visibility != wanted) pool[index].Visibility = wanted;
            if (index < rects.Count) PageSurface.Place(pool[index], rects[index], density);
        }
    }

    private static void SetColor(SolidColorBrush brush, Veil veil)
    {
        var color = Color.FromArgb(veil.Alpha, veil.Red, veil.Green, veil.Blue);
        if (brush.Color != color) brush.Color = color;
    }

    private static Color Amber => Color.FromArgb(255,
        (byte)(MarkColors.Current >> 16), (byte)(MarkColors.Current >> 8 & 255), (byte)(MarkColors.Current & 255));
}
