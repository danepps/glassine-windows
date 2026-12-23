using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

[assembly: DisableRuntimeMarshalling]

namespace Glassine.Pdf;

/// <summary>
/// The PDFium functions in use. Every call must be made while holding
/// <see cref="Pdfium.Gate"/>. PDFium's <c>unsigned long</c> is 32 bits wide on
/// Windows and 64 on a Mac, hence <see cref="CULong"/>.
/// </summary>
internal static unsafe partial class NativeMethods
{
    private const string Library = "pdfium";

    [StructLayout(LayoutKind.Sequential)]
    public struct Rect
    {
        public float Left, Top, Right, Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct Quad
    {
        public float X1, Y1, X2, Y2, X3, Y3, X4, Y4;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct Matrix
    {
        public float A, B, C, D, E, F;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct Size
    {
        public float Width, Height;
    }

    /// <summary>FPDF_FILEWRITE, with room after it for the handle of the managed writer.</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct FileWrite
    {
        public int Version;
        public delegate* unmanaged[Cdecl]<FileWrite*, byte*, CULong, int> WriteBlock;
        public nint Writer;
    }

    // Library and document

    [LibraryImport(Library)] public static partial void FPDF_InitLibrary();
    [LibraryImport(Library)] public static partial CULong FPDF_GetLastError();
    [LibraryImport(Library)] public static partial nint FPDF_LoadMemDocument64(byte* data, nuint size, byte* password);
    [LibraryImport(Library)] public static partial void FPDF_CloseDocument(nint document);
    [LibraryImport(Library)] public static partial int FPDF_GetFileVersion(nint document, int* version);
    [LibraryImport(Library)] public static partial CULong FPDF_GetDocPermissions(nint document);
    [LibraryImport(Library)] public static partial int FPDF_GetSecurityHandlerRevision(nint document);
    [LibraryImport(Library)] public static partial int FPDF_GetPageCount(nint document);
    [LibraryImport(Library)] public static partial int FPDF_GetPageSizeByIndexF(nint document, int index, Size* size);
    [LibraryImport(Library)] public static partial CULong FPDF_GetMetaText(nint document, byte* tag, byte* buffer, CULong length);
    [LibraryImport(Library)] public static partial CULong FPDF_GetPageLabel(nint document, int index, byte* buffer, CULong length);
    [LibraryImport(Library)] public static partial int FPDF_GetSignatureCount(nint document);
    [LibraryImport(Library)] public static partial int FPDF_SaveAsCopy(nint document, FileWrite* writer, CULong flags);

    // Pages

    [LibraryImport(Library)] public static partial nint FPDF_LoadPage(nint document, int index);
    [LibraryImport(Library)] public static partial void FPDF_ClosePage(nint page);
    [LibraryImport(Library)] public static partial int FPDF_GetPageBoundingBox(nint page, Rect* rect);
    [LibraryImport(Library)] public static partial int FPDFPage_GetRotation(nint page);
    [LibraryImport(Library)] public static partial int FPDFPage_CountObjects(nint page);
    [LibraryImport(Library)] public static partial nint FPDFPage_GetObject(nint page, int index);
    [LibraryImport(Library)] public static partial int FPDFPageObj_GetType(nint item);
    [LibraryImport(Library)] public static partial int FPDFPageObj_GetMatrix(nint item, Matrix* matrix);
    [LibraryImport(Library)] public static partial int FPDFPageObj_GetBounds(nint item, float* left, float* bottom, float* right, float* top);
    [LibraryImport(Library)] public static partial int FPDFFormObj_CountObjects(nint form);
    [LibraryImport(Library)] public static partial nint FPDFFormObj_GetObject(nint form, CULong index);
    [LibraryImport(Library)] public static partial int FPDFTextObj_GetTextRenderMode(nint text);
    [LibraryImport(Library)] public static partial nint FPDFTextObj_GetFont(nint text);
    [LibraryImport(Library)] public static partial int FPDFTextObj_GetFontSize(nint text, float* size);

    // Drawing

    [LibraryImport(Library)] public static partial nint FPDFBitmap_CreateEx(int width, int height, int format, byte* pixels, int stride);
    [LibraryImport(Library)] public static partial int FPDFBitmap_FillRect(nint bitmap, int left, int top, int width, int height, CULong argb);
    [LibraryImport(Library)] public static partial void FPDFBitmap_Destroy(nint bitmap);
    [LibraryImport(Library)] public static partial void FPDF_RenderPageBitmap(nint bitmap, nint page, int x, int y, int width, int height, int rotate, int flags);
    [LibraryImport(Library)] public static partial int FPDF_GetFormType(nint document);
    [LibraryImport(Library)] public static partial nint FPDFDOC_InitFormFillEnvironment(nint document, nint* info);
    [LibraryImport(Library)] public static partial void FPDFDOC_ExitFormFillEnvironment(nint form);
    [LibraryImport(Library)] public static partial void FORM_OnAfterLoadPage(nint page, nint form);
    [LibraryImport(Library)] public static partial void FORM_OnBeforeClosePage(nint page, nint form);
    [LibraryImport(Library)] public static partial void FPDF_SetFormFieldHighlightAlpha(nint form, byte alpha);
    [LibraryImport(Library)] public static partial void FPDF_FFLDraw(nint form, nint bitmap, nint page, int x, int y, int width, int height, int rotate, int flags);

    // Text. The per-character functions only read a record that is already in memory.

    [LibraryImport(Library)] public static partial nint FPDFText_LoadPage(nint page);
    [LibraryImport(Library)] public static partial void FPDFText_ClosePage(nint text);
    [LibraryImport(Library)] public static partial int FPDFText_CountChars(nint text);
    [LibraryImport(Library), SuppressGCTransition] public static partial uint FPDFText_GetUnicode(nint text, int index);
    [LibraryImport(Library), SuppressGCTransition] public static partial int FPDFText_IsGenerated(nint text, int index);
    [LibraryImport(Library), SuppressGCTransition] public static partial int FPDFText_IsHyphen(nint text, int index);
    [LibraryImport(Library), SuppressGCTransition] public static partial int FPDFText_GetLooseCharBox(nint text, int index, Rect* rect);
    [LibraryImport(Library), SuppressGCTransition] public static partial float FPDFText_GetCharAngle(nint text, int index);
    [LibraryImport(Library), SuppressGCTransition] public static partial int FPDFText_GetCharOrigin(nint text, int index, double* x, double* y);
    [LibraryImport(Library), SuppressGCTransition] public static partial nint FPDFText_GetTextObject(nint text, int index);

    // Links, destinations and the outline

    [LibraryImport(Library)] public static partial int FPDFLink_GetAnnotRect(nint link, Rect* rect);
    [LibraryImport(Library)] public static partial int FPDFLink_CountQuadPoints(nint link);
    [LibraryImport(Library)] public static partial int FPDFLink_GetQuadPoints(nint link, int index, Quad* quad);
    [LibraryImport(Library)] public static partial nint FPDFLink_GetDest(nint document, nint link);
    [LibraryImport(Library)] public static partial nint FPDFLink_GetAction(nint link);
    [LibraryImport(Library)] public static partial CULong FPDFAction_GetType(nint action);
    [LibraryImport(Library)] public static partial nint FPDFAction_GetDest(nint document, nint action);
    [LibraryImport(Library)] public static partial CULong FPDFAction_GetURIPath(nint document, nint action, byte* buffer, CULong length);
    [LibraryImport(Library)] public static partial CULong FPDFAction_GetFilePath(nint action, byte* buffer, CULong length);
    [LibraryImport(Library)] public static partial int FPDFDest_GetDestPageIndex(nint document, nint destination);
    [LibraryImport(Library)] public static partial CULong FPDFDest_GetView(nint destination, CULong* count, float* parameters);
    [LibraryImport(Library)] public static partial int FPDFDest_GetLocationInPage(nint destination, int* hasX, int* hasY, int* hasZoom, float* x, float* y, float* zoom);
    [LibraryImport(Library)] public static partial CULong FPDF_CountNamedDests(nint document);
    [LibraryImport(Library)] public static partial nint FPDF_GetNamedDest(nint document, int index, byte* buffer, CLong* length);
    [LibraryImport(Library)] public static partial nint FPDFBookmark_GetFirstChild(nint document, nint bookmark);
    [LibraryImport(Library)] public static partial nint FPDFBookmark_GetNextSibling(nint document, nint bookmark);
    [LibraryImport(Library)] public static partial CULong FPDFBookmark_GetTitle(nint bookmark, byte* buffer, CULong length);
    [LibraryImport(Library)] public static partial int FPDFBookmark_GetCount(nint bookmark);
    [LibraryImport(Library)] public static partial nint FPDFBookmark_GetDest(nint document, nint bookmark);
    [LibraryImport(Library)] public static partial nint FPDFBookmark_GetAction(nint bookmark);

    // Annotations

    [LibraryImport(Library)] public static partial int FPDFPage_GetAnnotCount(nint page);
    [LibraryImport(Library)] public static partial nint FPDFPage_GetAnnot(nint page, int index);
    [LibraryImport(Library)] public static partial int FPDFPage_GetAnnotIndex(nint page, nint annotation);
    [LibraryImport(Library)] public static partial nint FPDFPage_CreateAnnot(nint page, int subtype);
    [LibraryImport(Library)] public static partial int FPDFPage_RemoveAnnot(nint page, int index);
    [LibraryImport(Library)] public static partial void FPDFPage_CloseAnnot(nint annotation);
    [LibraryImport(Library)] public static partial int FPDFAnnot_GetSubtype(nint annotation);
    [LibraryImport(Library)] public static partial nint FPDFAnnot_GetLink(nint annotation);
    [LibraryImport(Library)] public static partial int FPDFAnnot_HasKey(nint annotation, byte* key);
    [LibraryImport(Library)] public static partial int FPDFAnnot_GetNumberValue(nint annotation, byte* key, float* value);
    [LibraryImport(Library)] public static partial CULong FPDFAnnot_GetStringValue(nint annotation, byte* key, byte* buffer, CULong length);
    [LibraryImport(Library)] public static partial int FPDFAnnot_SetStringValue(nint annotation, byte* key, char* value);
    [LibraryImport(Library)] public static partial nint FPDFAnnot_GetLinkedAnnot(nint annotation, byte* key);
    [LibraryImport(Library)] public static partial int FPDFAnnot_GetFlags(nint annotation);
    [LibraryImport(Library)] public static partial int FPDFAnnot_SetFlags(nint annotation, int flags);
    [LibraryImport(Library)] public static partial int FPDFAnnot_GetRect(nint annotation, Rect* rect);
    [LibraryImport(Library)] public static partial int FPDFAnnot_SetRect(nint annotation, Rect* rect);
    [LibraryImport(Library)] public static partial nuint FPDFAnnot_CountAttachmentPoints(nint annotation);
    [LibraryImport(Library)] public static partial int FPDFAnnot_GetAttachmentPoints(nint annotation, nuint index, Quad* quad);
    [LibraryImport(Library)] public static partial int FPDFAnnot_AppendAttachmentPoints(nint annotation, Quad* quad);
    [LibraryImport(Library)] public static partial int FPDFAnnot_GetColor(nint annotation, int type, uint* r, uint* g, uint* b, uint* a);
    [LibraryImport(Library)] public static partial int FPDFAnnot_SetColor(nint annotation, int type, uint r, uint g, uint b, uint a);
    [LibraryImport(Library)] public static partial int FPDFAnnot_SetAP(nint annotation, int mode, char* content);
    [LibraryImport(Library)] public static partial CULong FPDFAnnot_GetAP(nint annotation, int mode, byte* buffer, CULong length);
    [LibraryImport(Library)] public static partial int FPDFAnnot_GetFormFieldType(nint form, nint annotation);
}
