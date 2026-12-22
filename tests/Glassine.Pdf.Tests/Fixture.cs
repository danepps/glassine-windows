using Glassine.Core;

namespace Glassine.Pdf.Tests;

/// <summary>The PDFs in Fixtures; its README says what is in each.</summary>
internal static class Fixture
{
    public static string PathOf(string name) => Path.Combine(AppContext.BaseDirectory, "Fixtures", name + ".pdf");

    public static byte[] Bytes(string name) => File.ReadAllBytes(PathOf(name));

    public static PdfDocument Open(string name) => PdfDocument.Open(PathOf(name));

    public static TextRange Find(this PdfPageText page, string words, int from = 0)
    {
        int at = page.Text.IndexOf(words, from, StringComparison.Ordinal);
        Assert.True(at >= 0, $"'{words}' is not on the page");
        return new(at, words.Length);
    }

    public static PdfPoint Center(this PdfRect box) => new(box.MidX, box.MidY);

    public static void Near(PdfRect expected, PdfRect actual, double within = 0.5)
    {
        Assert.InRange(actual.MinX, expected.MinX - within, expected.MinX + within);
        Assert.InRange(actual.MinY, expected.MinY - within, expected.MinY + within);
        Assert.InRange(actual.MaxX, expected.MaxX - within, expected.MaxX + within);
        Assert.InRange(actual.MaxY, expected.MaxY - within, expected.MaxY + within);
    }
}

/// <summary>A directory of its own for a test that writes files.</summary>
public sealed class ScratchFolder : IDisposable
{
    public string Path { get; } = Directory.CreateTempSubdirectory("glassine-pdf-").FullName;

    public string File(string name) => System.IO.Path.Combine(Path, name);

    public void Dispose() => Directory.Delete(Path, recursive: true);
}

/// <summary>A rendered image, read by pixel.</summary>
internal sealed record Image(byte[] Pixels, int Width, int Height)
{
    public static Image Of(PdfPage page, double scale = 1, PdfRenderOptions? options = null)
    {
        var (width, height) = page.PixelSize(scale);
        return new(page.Render(new(0, 0, width, height), scale, options), width, height);
    }

    public (byte R, byte G, byte B) this[int x, int y]
    {
        get
        {
            int at = 4 * (y * Width + x);
            return (Pixels[at + 2], Pixels[at + 1], Pixels[at]);
        }
    }

    public int Differences(Image other) => Enumerable.Range(0, Width * Height)
        .Count(at => !Pixels.AsSpan(4 * at, 4).SequenceEqual(other.Pixels.AsSpan(4 * at, 4)));
}
