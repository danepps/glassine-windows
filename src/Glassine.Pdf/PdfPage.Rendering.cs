using System.Buffers;
using Glassine.Core;

namespace Glassine.Pdf;

/// <summary>Part of a page's image, in whole pixels from the top left of the page as displayed.</summary>
public readonly record struct PdfTile(int X, int Y, int Width, int Height);

public sealed record PdfRenderOptions
{
    public static PdfRenderOptions Default { get; } = new();

    /// <summary>Draw annotations and form fields.</summary>
    public bool Annotations { get; init; } = true;

    /// <summary>Only what is meant for paper: annotations marked as printing.</summary>
    public bool ForPrinting { get; init; }

    /// <summary>What the page is painted on, as 0xAARRGGBB. Opaque white by default.</summary>
    public uint Background { get; init; } = 0xFFFF_FFFF;
}

public sealed partial class PdfPage
{
    /// <summary>
    /// PDFium shifts a letter that begins left of or above the bitmap by a
    /// pixel, which shows as a nick where two tiles meet in the middle of a
    /// word. So a tile is drawn with this much more on those sides, and cut.
    /// Letters larger than 50 pixels are drawn as shapes and do not shift.
    /// </summary>
    private const int Bleed = 64;

    private const int BgraFormat = 4;
    private const int DrawAnnotations = 0x01, DrawForPrinting = 0x800;

    /// <summary>The size in pixels of the whole page at <paramref name="scale"/> pixels per point.</summary>
    public (int Width, int Height) PixelSize(double scale) => PixelSize(Geometry, scale);

    private static (int Width, int Height) PixelSize(PdfPageGeometry geometry, double scale) =>
        (Math.Max(1, (int)Math.Round(geometry.DisplayWidth * scale)), Math.Max(1, (int)Math.Round(geometry.DisplayHeight * scale)));

    /// <summary>
    /// Draws a tile of the page into <paramref name="pixels"/>: four bytes a
    /// pixel (blue, green, red, alpha), top row first.
    /// </summary>
    /// <remarks>
    /// Tiles drawn at one scale meet without a seam: each is cut from the same
    /// page image of <see cref="PixelSize(double)"/> pixels. A tile may reach
    /// past the page, where it is left as background.
    /// </remarks>
    /// <param name="stride">Bytes from one row to the next, at least four times the width.</param>
    public void Render(PdfTile tile, double scale, Span<byte> pixels, int stride, PdfRenderOptions? options = null)
    {
        options ??= PdfRenderOptions.Default;
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(tile.Width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(tile.Height);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(scale);
        ArgumentOutOfRangeException.ThrowIfLessThan(stride, 4L * tile.Width);
        if (pixels.Length < (long)stride * (tile.Height - 1) + 4L * tile.Width)
            throw new ArgumentException("The buffer is too small for the tile.", nameof(pixels));

        int left = Math.Clamp(tile.X, 0, Bleed), top = Math.Clamp(tile.Y, 0, Bleed);
        if (left == 0 && top == 0)
        {
            Draw(tile, scale, pixels, stride, options);
            return;
        }
        var larger = new PdfTile(tile.X - left, tile.Y - top, tile.Width + left, tile.Height + top);
        int largerStride = 4 * larger.Width;
        byte[] buffer = ArrayPool<byte>.Shared.Rent(largerStride * larger.Height);
        try
        {
            Draw(larger, scale, buffer, largerStride, options);
            for (int row = 0; row < tile.Height; row++)
                buffer.AsSpan((row + top) * largerStride + 4 * left, 4 * tile.Width).CopyTo(pixels[(row * stride)..]);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    private unsafe void Draw(PdfTile tile, double scale, Span<byte> pixels, int stride, PdfRenderOptions options)
    {
        using (Pdfium.Enter())
        fixed (byte* p = pixels)
        {
            nint page = document.Handle.Page(Index);
            var (width, height) = PixelSize(ReadGeometry(page), scale);
            nint bitmap = NativeMethods.FPDFBitmap_CreateEx(tile.Width, tile.Height, BgraFormat, p, stride);
            if (bitmap == 0) throw new PdfException("There was not enough memory to draw the page.");
            try
            {
                NativeMethods.FPDFBitmap_FillRect(bitmap, 0, 0, tile.Width, tile.Height, new(options.Background));
                int flags = options.ForPrinting ? DrawForPrinting : 0;
                NativeMethods.FPDF_RenderPageBitmap(bitmap, page, -tile.X, -tile.Y, width, height, 0,
                    options.Annotations ? flags | DrawAnnotations : flags);
                // PDFium leaves form fields out of the page and draws them separately.
                if (options.Annotations && document.Handle.Form is var form and not 0)
                    NativeMethods.FPDF_FFLDraw(form, bitmap, page, -tile.X, -tile.Y, width, height, 0, flags);
            }
            finally
            {
                NativeMethods.FPDFBitmap_Destroy(bitmap);
            }
        }
    }

    /// <summary>The tile that covers a rectangle of the page, given in page space.</summary>
    public PdfTile TileFor(PdfRect region, double scale)
    {
        var shown = Geometry.ToDisplay(region);
        int left = (int)Math.Floor(shown.MinX * scale), top = (int)Math.Floor(shown.MinY * scale);
        return new(left, top, Math.Max(1, (int)Math.Ceiling(shown.MaxX * scale) - left),
            Math.Max(1, (int)Math.Ceiling(shown.MaxY * scale) - top));
    }

    /// <summary>Draws a tile into a new array, its rows packed together.</summary>
    public byte[] Render(PdfTile tile, double scale, PdfRenderOptions? options = null)
    {
        var pixels = new byte[4 * tile.Width * tile.Height];
        Render(tile, scale, pixels, 4 * tile.Width, options);
        return pixels;
    }
}
