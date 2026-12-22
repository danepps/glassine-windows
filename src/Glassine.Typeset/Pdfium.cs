using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Glassine.Typeset;

/// <summary>
/// The few PDFium functions <see cref="PrintedPdf"/> needs. PDFium allows one
/// call at a time in the whole process: hold <see cref="Gate"/> throughout.
/// Anything else in the app that calls PDFium must hold the same lock.
/// </summary>
internal static unsafe partial class Pdfium
{
    private const string Library = "pdfium";

    public static readonly Lock Gate = new();

    public const int LinkSubtype = 2;
    public const uint UriAction = 3;
    public const uint SaveWhole = 2; // FPDF_NO_INCREMENTAL

    [StructLayout(LayoutKind.Sequential)] public struct Rect { public float Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    public struct FileWrite
    {
        public int Version;
        public delegate* unmanaged[Cdecl]<FileWrite*, byte*, uint, int> WriteBlock;
        public nint Stream; // ours, past the part PDFium reads: a GCHandle
    }

    static Pdfium() => FPDF_InitLibrary();

    [LibraryImport(Library)] private static partial void FPDF_InitLibrary();
    [LibraryImport(Library)] public static partial nint FPDF_LoadMemDocument64(byte* data, nuint size, byte* password);
    [LibraryImport(Library)] public static partial void FPDF_CloseDocument(nint document);
    [LibraryImport(Library)] public static partial int FPDF_GetPageCount(nint document);
    [LibraryImport(Library)] public static partial nint FPDF_LoadPage(nint document, int index);
    [LibraryImport(Library)] public static partial void FPDF_ClosePage(nint page);
    [LibraryImport(Library)] public static partial float FPDF_GetPageHeightF(nint page);
    [LibraryImport(Library)] public static partial int FPDF_SaveAsCopy(nint document, FileWrite* writer, uint flags);
    [LibraryImport(Library)] public static partial int FPDFPage_GetAnnotCount(nint page);
    [LibraryImport(Library)] public static partial nint FPDFPage_GetAnnot(nint page, int index);
    [LibraryImport(Library)] public static partial int FPDFPage_RemoveAnnot(nint page, int index);
    [LibraryImport(Library)] public static partial void FPDFPage_CloseAnnot(nint annotation);
    [LibraryImport(Library)] public static partial int FPDFAnnot_GetSubtype(nint annotation);
    [LibraryImport(Library)] public static partial int FPDFAnnot_GetRect(nint annotation, Rect* rect);
    [LibraryImport(Library)] public static partial nint FPDFAnnot_GetLink(nint annotation);
    [LibraryImport(Library)] public static partial nint FPDFLink_GetDest(nint document, nint link);
    [LibraryImport(Library)] public static partial nint FPDFLink_GetAction(nint link);
    [LibraryImport(Library)] public static partial uint FPDFAction_GetType(nint action);
    [LibraryImport(Library)] public static partial uint FPDFAction_GetURIPath(nint document, nint action, byte* buffer, uint length);
    [LibraryImport(Library)] public static partial int FPDFDest_GetDestPageIndex(nint document, nint destination);
    [LibraryImport(Library)] public static partial int FPDFDest_GetLocationInPage(nint destination, int* hasX, int* hasY, int* hasZoom, float* x, float* y, float* zoom);

    /// <summary>The document as a new file, or null if PDFium could not write it.</summary>
    public static byte[]? Save(nint document)
    {
        using var stream = new MemoryStream();
        var handle = GCHandle.Alloc(stream);
        try
        {
            var writer = new FileWrite { Version = 1, WriteBlock = &Write, Stream = GCHandle.ToIntPtr(handle) };
            return FPDF_SaveAsCopy(document, &writer, SaveWhole) != 0 ? stream.ToArray() : null;
        }
        finally
        {
            handle.Free();
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int Write(FileWrite* self, byte* data, uint size)
    {
        try
        {
            ((MemoryStream)GCHandle.FromIntPtr(self->Stream).Target!).Write(new ReadOnlySpan<byte>(data, (int)size));
            return 1;
        }
        catch (Exception)
        {
            return 0; // nothing may be thrown into PDFium
        }
    }
}
