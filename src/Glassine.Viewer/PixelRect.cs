namespace Glassine.Viewer;

/// <summary>A rectangle in device pixels, y growing downward.</summary>
public readonly record struct PixelRect(double X, double Y, double Width, double Height)
{
    public double Right => X + Width;
    public double Bottom => Y + Height;
    public bool IsEmpty => Width <= 0 || Height <= 0;

    /// <summary>What the two have in common; empty when they do not touch.</summary>
    public PixelRect Intersect(PixelRect other)
    {
        double x = Math.Max(X, other.X), y = Math.Max(Y, other.Y);
        return new(x, y, Math.Max(0, Math.Min(Right, other.Right) - x), Math.Max(0, Math.Min(Bottom, other.Bottom) - y));
    }

    public PixelRect Offset(double dx, double dy) => this with { X = X + dx, Y = Y + dy };

    /// <summary>Grown by this much on each side.</summary>
    public PixelRect Grow(double dx, double dy) => new(X - dx, Y - dy, Width + 2 * dx, Height + 2 * dy);
}
