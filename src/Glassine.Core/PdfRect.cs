namespace Glassine.Core;

/// <summary>A point in PDF page space: origin at the bottom left, y growing upward.</summary>
public readonly record struct PdfPoint(double X, double Y);

/// <summary>
/// A rectangle in PDF page space, behaving as Core Graphics' <c>CGRect</c> does
/// wherever the ported geometry relies on it. A negative width or height is
/// turned the right way round when the rectangle is made, which
/// <c>CGRect</c>'s own accessors do on every read.
/// </summary>
public readonly record struct PdfRect
{
    public PdfRect(double x, double y, double width, double height)
    {
        X = width < 0 ? x + width : x;
        Y = height < 0 ? y + height : y;
        Width = Math.Abs(width);
        Height = Math.Abs(height);
    }

    public double X { get; }
    public double Y { get; }
    public double Width { get; }
    public double Height { get; }

    public double MinX => X;
    public double MinY => Y;
    public double MaxX => X + Width;
    public double MaxY => Y + Height;
    public double MidX => X + Width / 2;
    public double MidY => Y + Height / 2;

    /// <summary>
    /// No rectangle at all, which is not the same as an empty one: the union
    /// of null and a rectangle is that rectangle, while the union with a
    /// zero rectangle reaches to the origin.
    /// </summary>
    public static PdfRect Null { get; } = new(double.PositiveInfinity, double.PositiveInfinity, 0, 0);

    public bool IsNull => double.IsPositiveInfinity(X) || double.IsPositiveInfinity(Y);

    /// <summary>Null, or without area.</summary>
    public bool IsEmpty => IsNull || Width == 0 || Height == 0;

    /// <summary>The left and bottom edges are inside, the right and top edges are not.</summary>
    public bool Contains(PdfPoint point) =>
        !IsEmpty && point.X >= MinX && point.X < MaxX && point.Y >= MinY && point.Y < MaxY;

    /// <summary>The smallest rectangle holding both. Only a null rectangle is left out, not an empty one.</summary>
    public PdfRect Union(PdfRect other)
    {
        if (IsNull) return other;
        if (other.IsNull) return this;
        double x = Math.Min(MinX, other.MinX), y = Math.Min(MinY, other.MinY);
        return new PdfRect(x, y, Math.Max(MaxX, other.MaxX) - x, Math.Max(MaxY, other.MaxY) - y);
    }

    /// <summary>Moved in by <paramref name="dx"/> and <paramref name="dy"/> on each side; null when nothing is left.</summary>
    public PdfRect InsetBy(double dx, double dy)
    {
        if (IsNull) return this;
        double width = Width - 2 * dx, height = Height - 2 * dy;
        return width < 0 || height < 0 ? Null : new PdfRect(X + dx, Y + dy, width, height);
    }

    /// <summary>
    /// This rectangle, or a zero one when it is null or not finite. PDF text
    /// layers give both for characters and lines they have no geometry for,
    /// and an infinite edge would poison every comparison made with it.
    /// </summary>
    internal PdfRect OrZeroIfUnusable() =>
        double.IsFinite(X) && double.IsFinite(Y) && double.IsFinite(Width) && double.IsFinite(Height)
            ? this
            : default;
}
