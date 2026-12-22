using System.Runtime.InteropServices;
using System.Text;
using Glassine.Typeset;

namespace Glassine.Typeset.Tests;

internal sealed record FileLink(int Page, string? Uri, int? TargetPage, double? TargetY);

/// <summary>Reads a finished file back with PDFium, apart from the code under test.</summary>
internal sealed unsafe partial class PdfReader : IDisposable
{
    private const string Library = "pdfium";

    [LibraryImport(Library)] private static partial float FPDF_GetPageWidthF(nint page);
    [LibraryImport(Library)] private static partial int FPDFLink_Enumerate(nint page, int* position, nint* link);
    [LibraryImport(Library)] private static partial uint FPDF_GetMetaText(nint document, byte* tag, char* buffer, uint bytes);
    [LibraryImport(Library)] private static partial nint FPDFText_LoadPage(nint page);
    [LibraryImport(Library)] private static partial void FPDFText_ClosePage(nint text);
    [LibraryImport(Library)] private static partial int FPDFText_CountChars(nint text);
    [LibraryImport(Library)] private static partial int FPDFText_GetText(nint text, int start, int count, char* buffer);
    [LibraryImport(Library)] private static partial int FPDFText_GetBoundedText(nint text, double left, double top, double right, double bottom, char* buffer, int length);
    [LibraryImport(Library)] private static partial double FPDFText_GetFontSize(nint text, int index);
    [LibraryImport(Library)] private static partial int FPDFText_GetMatrix(nint text, int index, float* matrix);
    [LibraryImport(Library)] private static partial nint FPDFText_FindStart(nint text, char* what, uint flags, int start);
    [LibraryImport(Library)] private static partial int FPDFText_FindNext(nint search);
    [LibraryImport(Library)] private static partial int FPDFText_GetSchResultIndex(nint search);
    [LibraryImport(Library)] private static partial void FPDFText_FindClose(nint search);
    [LibraryImport(Library)] private static partial nint FPDFBitmap_Create(int width, int height, int alpha);
    [LibraryImport(Library)] private static partial int FPDFBitmap_FillRect(nint bitmap, int left, int top, int width, int height, uint color);
    [LibraryImport(Library)] private static partial byte* FPDFBitmap_GetBuffer(nint bitmap);
    [LibraryImport(Library)] private static partial int FPDFBitmap_GetStride(nint bitmap);
    [LibraryImport(Library)] private static partial void FPDFBitmap_Destroy(nint bitmap);
    [LibraryImport(Library)] private static partial void FPDF_RenderPageBitmap(nint bitmap, nint page, int x, int y, int width, int height, int rotate, int flags);

    private readonly GCHandle pin;
    private readonly nint document;

    public PdfReader(byte[] file)
    {
        pin = GCHandle.Alloc(file, GCHandleType.Pinned);
        document = Pdfium.FPDF_LoadMemDocument64((byte*)pin.AddrOfPinnedObject(), (nuint)file.Length, null);
        Assert.NotEqual(0, document);
    }

    public int PageCount => Pdfium.FPDF_GetPageCount(document);

    private T WithPage<T>(int index, Func<nint, nint, T> read)
    {
        var page = Pdfium.FPDF_LoadPage(document, index);
        var text = FPDFText_LoadPage(page);
        try { return read(page, text); }
        finally
        {
            FPDFText_ClosePage(text);
            Pdfium.FPDF_ClosePage(page);
        }
    }

    public (double Width, double Height) Size(int index) =>
        WithPage(index, (page, _) => ((double)FPDF_GetPageWidthF(page), (double)Pdfium.FPDF_GetPageHeightF(page)));

    public string Text(int index) => WithPage(index, (_, text) =>
    {
        var count = FPDFText_CountChars(text);
        var buffer = new char[count + 1];
        fixed (char* p = buffer) return new string(p, 0, Math.Max(0, FPDFText_GetText(text, 0, count, p) - 1));
    });

    public string AllText() => string.Concat(Enumerable.Range(0, PageCount).Select(Text));

    /// <summary>The text below a height, across the whole page.</summary>
    public string TextBelow(int index, double y) => WithPage(index, (page, text) =>
    {
        double width = FPDF_GetPageWidthF(page);
        var length = FPDFText_GetBoundedText(text, 0, y, width, 0, null, 0);
        var buffer = new char[length + 1];
        fixed (char* p = buffer) FPDFText_GetBoundedText(text, 0, y, width, 0, p, length);
        return new string(buffer).TrimEnd('\0');
    });

    /// <summary>The size on the page of the first letter of a phrase.</summary>
    public double FontSize(int index, string phrase) => WithPage(index, (_, text) =>
    {
        fixed (char* p = phrase)
        {
            var search = FPDFText_FindStart(text, p, 0, 0);
            var found = FPDFText_FindNext(search) != 0;
            var at = FPDFText_GetSchResultIndex(search);
            FPDFText_FindClose(search);
            Assert.True(found);
            var m = stackalloc float[6];
            FPDFText_GetMatrix(text, at, m);
            return FPDFText_GetFontSize(text, at) * Math.Sqrt(m[2] * m[2] + m[3] * m[3]);
        }
    });

    /// <summary>
    /// The darkest line drawn down the page between two distances from its left
    /// edge: the median shade of each column of pixels, 0 black to 255 white.
    /// </summary>
    public int DarkestColumn(int index, double left, double right, double top, double bottom) => WithPage(index, (page, _) =>
    {
        const int scale = 4;
        int width = (int)(FPDF_GetPageWidthF(page) * scale), height = (int)(Pdfium.FPDF_GetPageHeightF(page) * scale);
        var bitmap = FPDFBitmap_Create(width, height, 0);
        FPDFBitmap_FillRect(bitmap, 0, 0, width, height, 0xFFFFFFFF);
        FPDF_RenderPageBitmap(bitmap, page, 0, 0, width, height, 0, 0);
        var pixels = FPDFBitmap_GetBuffer(bitmap);
        var stride = FPDFBitmap_GetStride(bitmap);
        var darkest = 255;
        for (var x = (int)(left * scale); x < (int)(right * scale); x++)
        {
            var shades = new List<int>();
            for (var y = (int)(top * scale); y < (int)(bottom * scale); y++) shades.Add(pixels[y * stride + x * 4]);
            shades.Sort();
            darkest = Math.Min(darkest, shades[shades.Count / 2]);
        }
        FPDFBitmap_Destroy(bitmap);
        return darkest;
    });

    public List<FileLink> Links()
    {
        var links = new List<FileLink>();
        for (var index = 0; index < PageCount; index++)
        {
            var page = Pdfium.FPDF_LoadPage(document, index);
            var position = 0;
            nint link;
            while (FPDFLink_Enumerate(page, &position, &link) != 0)
            {
                string? uri = null;
                var action = Pdfium.FPDFLink_GetAction(link);
                if (action != 0 && Pdfium.FPDFAction_GetType(action) == Pdfium.UriAction)
                {
                    var buffer = new byte[4096];
                    fixed (byte* p = buffer) Pdfium.FPDFAction_GetURIPath(document, action, p, 4096);
                    uri = Encoding.UTF8.GetString(buffer).TrimEnd('\0');
                }
                var target = Pdfium.FPDFLink_GetDest(document, link);
                int hasX, hasY = 0, hasZoom;
                float x, y = 0, zoom;
                if (target != 0) Pdfium.FPDFDest_GetLocationInPage(target, &hasX, &hasY, &hasZoom, &x, &y, &zoom);
                links.Add(new(index, uri, target == 0 ? null : Pdfium.FPDFDest_GetDestPageIndex(document, target), hasY == 0 ? null : y));
            }
            Pdfium.FPDF_ClosePage(page);
        }
        return links;
    }

    public string Title()
    {
        var buffer = new char[1024];
        fixed (byte* tag = "Title\0"u8)
        fixed (char* p = buffer) FPDF_GetMetaText(document, tag, p, 2048);
        return new string(buffer).TrimEnd('\0');
    }

    public void Dispose()
    {
        Pdfium.FPDF_CloseDocument(document);
        pin.Free();
    }
}
