using System.Runtime.InteropServices;
using System.Text;

namespace TypesetProbe;

/// <summary>The few PDFium functions the probe needs. Windows only in earnest:
/// 'unsigned long' is written as uint.</summary>
internal static unsafe class Native
{
    private const string Dll = "pdfium";

    [StructLayout(LayoutKind.Sequential)] public struct RectF { public float Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] public struct Quad { public float X1, Y1, X2, Y2, X3, Y3, X4, Y4; }
    [StructLayout(LayoutKind.Sequential)]
    public struct FileWrite
    {
        public int Version;
        public delegate* unmanaged[Cdecl]<FileWrite*, byte*, uint, int> WriteBlock;
    }

    [DllImport(Dll)] public static extern void FPDF_InitLibrary();
    [DllImport(Dll)] public static extern uint FPDF_GetLastError();
    [DllImport(Dll)] public static extern nint FPDF_LoadMemDocument64(byte* data, nuint size, byte* password);
    [DllImport(Dll)] public static extern void FPDF_CloseDocument(nint doc);
    [DllImport(Dll)] public static extern int FPDF_GetPageCount(nint doc);
    [DllImport(Dll)] public static extern nint FPDF_LoadPage(nint doc, int index);
    [DllImport(Dll)] public static extern void FPDF_ClosePage(nint page);
    [DllImport(Dll)] public static extern float FPDF_GetPageWidthF(nint page);
    [DllImport(Dll)] public static extern float FPDF_GetPageHeightF(nint page);
    [DllImport(Dll)] public static extern int FPDFCatalog_IsTagged(nint doc);
    [DllImport(Dll)] public static extern int FPDF_SaveAsCopy(nint doc, FileWrite* writer, uint flags);

    [DllImport(Dll)] public static extern nint FPDFBitmap_Create(int width, int height, int alpha);
    [DllImport(Dll)] public static extern int FPDFBitmap_FillRect(nint bitmap, int left, int top, int width, int height, uint color);
    [DllImport(Dll)] public static extern byte* FPDFBitmap_GetBuffer(nint bitmap);
    [DllImport(Dll)] public static extern int FPDFBitmap_GetStride(nint bitmap);
    [DllImport(Dll)] public static extern void FPDFBitmap_Destroy(nint bitmap);
    [DllImport(Dll)] public static extern void FPDF_RenderPageBitmap(nint bitmap, nint page, int x, int y, int width, int height, int rotate, int flags);

    [DllImport(Dll)] public static extern nint FPDFText_LoadPage(nint page);
    [DllImport(Dll)] public static extern void FPDFText_ClosePage(nint text);
    [DllImport(Dll)] public static extern int FPDFText_CountChars(nint text);
    [DllImport(Dll)] public static extern int FPDFText_GetText(nint text, int start, int count, char* buffer);
    [DllImport(Dll)] public static extern int FPDFText_GetBoundedText(nint text, double left, double top, double right, double bottom, char* buffer, int length);
    [DllImport(Dll)] public static extern int FPDFText_GetCharBox(nint text, int index, double* left, double* right, double* bottom, double* top);
    [DllImport(Dll)] public static extern int FPDFText_GetLooseCharBox(nint text, int index, RectF* rect);
    [DllImport(Dll)] public static extern double FPDFText_GetFontSize(nint text, int index);
    [DllImport(Dll)] public static extern int FPDFText_GetMatrix(nint text, int index, float* matrix);
    [DllImport(Dll)] public static extern uint FPDFText_GetFontInfo(nint text, int index, byte* buffer, uint length, int* flags);
    [DllImport(Dll)] public static extern int FPDFText_CountRects(nint text, int start, int count);
    [DllImport(Dll)] public static extern int FPDFText_GetRect(nint text, int index, double* left, double* top, double* right, double* bottom);
    [DllImport(Dll)] public static extern nint FPDFText_FindStart(nint text, char* what, uint flags, int start);
    [DllImport(Dll)] public static extern int FPDFText_FindNext(nint search);
    [DllImport(Dll)] public static extern int FPDFText_GetSchResultIndex(nint search);
    [DllImport(Dll)] public static extern int FPDFText_GetSchCount(nint search);
    [DllImport(Dll)] public static extern void FPDFText_FindClose(nint search);

    [DllImport(Dll)] public static extern int FPDFLink_Enumerate(nint page, int* position, nint* link);
    [DllImport(Dll)] public static extern int FPDFLink_GetAnnotRect(nint link, RectF* rect);
    [DllImport(Dll)] public static extern nint FPDFLink_GetDest(nint doc, nint link);
    [DllImport(Dll)] public static extern nint FPDFLink_GetAction(nint link);
    [DllImport(Dll)] public static extern uint FPDFAction_GetType(nint action);
    [DllImport(Dll)] public static extern uint FPDFAction_GetURIPath(nint doc, nint action, byte* buffer, uint length);
    [DllImport(Dll)] public static extern int FPDFDest_GetDestPageIndex(nint doc, nint dest);
    [DllImport(Dll)] public static extern int FPDFDest_GetLocationInPage(nint dest, int* hasX, int* hasY, int* hasZoom, float* x, float* y, float* zoom);
    [DllImport(Dll)] public static extern nint FPDFBookmark_GetFirstChild(nint doc, nint bookmark);
    [DllImport(Dll)] public static extern nint FPDFBookmark_GetNextSibling(nint doc, nint bookmark);
    [DllImport(Dll)] public static extern uint FPDFBookmark_GetTitle(nint bookmark, char* buffer, uint bytes);
    [DllImport(Dll)] public static extern nint FPDFBookmark_GetDest(nint doc, nint bookmark);

    [DllImport(Dll)] public static extern nint FPDFPage_CreateAnnot(nint page, int subtype);
    [DllImport(Dll)] public static extern int FPDFPage_GetAnnotCount(nint page);
    [DllImport(Dll)] public static extern nint FPDFPage_GetAnnot(nint page, int index);
    [DllImport(Dll)] public static extern void FPDFPage_CloseAnnot(nint annot);
    [DllImport(Dll)] public static extern int FPDFAnnot_GetSubtype(nint annot);
    [DllImport(Dll)] public static extern int FPDFAnnot_SetColor(nint annot, int type, uint r, uint g, uint b, uint a);
    [DllImport(Dll)] public static extern int FPDFAnnot_GetColor(nint annot, int type, uint* r, uint* g, uint* b, uint* a);
    [DllImport(Dll)] public static extern int FPDFAnnot_SetRect(nint annot, RectF* rect);
    [DllImport(Dll)] public static extern int FPDFAnnot_AppendAttachmentPoints(nint annot, Quad* quad);
    [DllImport(Dll)] public static extern nuint FPDFAnnot_CountAttachmentPoints(nint annot);
    [DllImport(Dll)] public static extern int FPDFAnnot_GetAttachmentPoints(nint annot, nuint index, Quad* quad);
    [DllImport(Dll)] public static extern int FPDFAnnot_SetStringValue(nint annot, [MarshalAs(UnmanagedType.LPUTF8Str)] string key, char* value);
    [DllImport(Dll)] public static extern uint FPDFAnnot_GetStringValue(nint annot, [MarshalAs(UnmanagedType.LPUTF8Str)] string key, char* buffer, uint bytes);
    [DllImport(Dll)] public static extern uint FPDFAnnot_GetAP(nint annot, int mode, char* buffer, uint bytes);
}

internal sealed record PdfLink(int Page, string Kind, string? Uri, int? DestPage, float? DestY,
                               float Left, float Bottom, float Right, float Top);

internal sealed record PdfBookmark(int Level, string Title, int Page, float? Y);

internal sealed unsafe class PdfPage(PdfFile file, int index) : IDisposable
{
    public readonly nint Handle = Native.FPDF_LoadPage(file.Doc, index);
    private nint text;
    public int Index => index;
    public float Width => Native.FPDF_GetPageWidthF(Handle);
    public float Height => Native.FPDF_GetPageHeightF(Handle);
    public nint TextHandle => text != 0 ? text : text = Native.FPDFText_LoadPage(Handle);

    public string Text()
    {
        var count = Native.FPDFText_CountChars(TextHandle);
        if (count <= 0) return "";
        var buffer = new char[count + 1];
        fixed (char* p = buffer) return new string(p, 0, Math.Max(0, Native.FPDFText_GetText(TextHandle, 0, count, p) - 1));
    }

    public string TextIn(double left, double top, double right, double bottom)
    {
        var length = Native.FPDFText_GetBoundedText(TextHandle, left, top, right, bottom, null, 0);
        if (length <= 0) return "";
        var buffer = new char[length + 1];
        fixed (char* p = buffer)
        {
            Native.FPDFText_GetBoundedText(TextHandle, left, top, right, bottom, p, length);
            return new string(p, 0, length).TrimEnd('\0');
        }
    }

    /// <summary>Index and length of each match, in PDFium's character positions.</summary>
    public List<(int Index, int Count)> Find(string phrase)
    {
        var found = new List<(int, int)>();
        fixed (char* p = phrase)
        {
            var search = Native.FPDFText_FindStart(TextHandle, p, 0, 0);
            while (Native.FPDFText_FindNext(search) != 0)
                found.Add((Native.FPDFText_GetSchResultIndex(search), Native.FPDFText_GetSchCount(search)));
            Native.FPDFText_FindClose(search);
        }
        return found;
    }

    public List<Native.RectF> Rects(int start, int count)
    {
        var rects = new List<Native.RectF>();
        var total = Native.FPDFText_CountRects(TextHandle, start, count);
        for (var i = 0; i < total; i++)
        {
            double l, t, r, b;
            Native.FPDFText_GetRect(TextHandle, i, &l, &t, &r, &b);
            rects.Add(new() { Left = (float)l, Top = (float)t, Right = (float)r, Bottom = (float)b });
        }
        return rects;
    }

    /// <summary>One rectangle per line, from the characters' full-height boxes.</summary>
    public List<Native.RectF> Lines(int start, int count)
    {
        var lines = new List<Native.RectF>();
        for (var i = start; i < start + count; i++)
        {
            Native.RectF box;
            if (Native.FPDFText_GetLooseCharBox(TextHandle, i, &box) == 0 || box.Right <= box.Left || box.Top <= box.Bottom) continue;
            if (lines.Count > 0 && lines[^1] is var line && box.Bottom < line.Top && box.Top > line.Bottom)
                lines[^1] = new()
                {
                    Left = Math.Min(line.Left, box.Left), Right = Math.Max(line.Right, box.Right),
                    Bottom = Math.Min(line.Bottom, box.Bottom), Top = Math.Max(line.Top, box.Top),
                };
            else lines.Add(box);
        }
        return lines;
    }

    public (double Left, double Bottom, double Right, double Top) CharBox(int i)
    {
        double l, r, b, t;
        Native.FPDFText_GetCharBox(TextHandle, i, &l, &r, &b, &t);
        return (l, b, r, t);
    }

    /// <summary>The font's name and its size on the page: the text matrix counts too.</summary>
    public (string Name, double Size) FontAt(int i)
    {
        int flags;
        var buffer = stackalloc byte[256];
        var length = Native.FPDFText_GetFontInfo(TextHandle, i, buffer, 256, &flags);
        var name = length is > 0 and <= 256 ? Encoding.UTF8.GetString(buffer, (int)length - 1) : "";
        var m = stackalloc float[6];
        Native.FPDFText_GetMatrix(TextHandle, i, m);
        return (name, Math.Round(Native.FPDFText_GetFontSize(TextHandle, i) * Math.Sqrt(m[2] * m[2] + m[3] * m[3]), 2));
    }

    /// <summary>Renders part of the page as BGRA. 'top' is points from the top edge.</summary>
    public (byte[] Pixels, int Width, int Height) Tile(double top, double height, double scale, bool annotations = false)
    {
        int w = (int)(Width * scale), h = (int)(height * scale);
        var bitmap = Native.FPDFBitmap_Create(w, h, 0);
        Native.FPDFBitmap_FillRect(bitmap, 0, 0, w, h, 0xFFFFFFFF);
        Native.FPDF_RenderPageBitmap(bitmap, Handle, 0, (int)(-top * scale), w, (int)(Height * scale), 0, annotations ? 1 : 0);
        var pixels = new byte[w * h * 4];
        var stride = Native.FPDFBitmap_GetStride(bitmap);
        for (var y = 0; y < h; y++)
            Marshal.Copy((nint)Native.FPDFBitmap_GetBuffer(bitmap) + y * stride, pixels, y * w * 4, w * 4);
        Native.FPDFBitmap_Destroy(bitmap);
        return (pixels, w, h);
    }

    public void Dispose()
    {
        if (text != 0) Native.FPDFText_ClosePage(text);
        Native.FPDF_ClosePage(Handle);
    }
}

internal sealed unsafe class PdfFile : IDisposable
{
    public readonly nint Doc;
    public readonly byte[] Bytes;
    private GCHandle pin;
    private static bool initialised;

    public PdfFile(byte[] bytes)
    {
        if (!initialised) Native.FPDF_InitLibrary();
        initialised = true;
        Bytes = bytes;
        pin = GCHandle.Alloc(bytes, GCHandleType.Pinned);
        Doc = Native.FPDF_LoadMemDocument64((byte*)pin.AddrOfPinnedObject(), (nuint)bytes.Length, null);
        if (Doc == 0) throw new InvalidDataException($"PDFium could not open the file (error {Native.FPDF_GetLastError()}).");
    }

    public PdfFile(string path) : this(File.ReadAllBytes(path)) { }

    public int PageCount => Native.FPDF_GetPageCount(Doc);
    public bool Tagged => Native.FPDFCatalog_IsTagged(Doc) != 0;
    public PdfPage Page(int index) => new(this, index);

    public List<PdfLink> Links()
    {
        var links = new List<PdfLink>();
        for (var p = 0; p < PageCount; p++)
        {
            using var page = Page(p);
            int position = 0;
            nint link;
            while (Native.FPDFLink_Enumerate(page.Handle, &position, &link) != 0)
            {
                Native.RectF r;
                Native.FPDFLink_GetAnnotRect(link, &r);
                var action = Native.FPDFLink_GetAction(link);
                var type = action == 0 ? 0 : Native.FPDFAction_GetType(action);
                string? uri = null;
                if (type == 3)
                {
                    var length = Native.FPDFAction_GetURIPath(Doc, action, null, 0);
                    var buffer = new byte[length + 1];
                    fixed (byte* b = buffer) Native.FPDFAction_GetURIPath(Doc, action, b, length);
                    uri = Encoding.UTF8.GetString(buffer).TrimEnd('\0');
                }
                var dest = Destination(Native.FPDFLink_GetDest(Doc, link));
                links.Add(new(p, type switch { 1 => "goto", 3 => "uri", 0 => dest.Page is null ? "none" : "dest", _ => $"action{type}" },
                              uri, dest.Page, dest.Y, r.Left, r.Bottom, r.Right, r.Top));
            }
        }
        return links;
    }

    private (int? Page, float? Y) Destination(nint dest)
    {
        if (dest == 0) return (null, null);
        int hasX, hasY, hasZoom;
        float x, y, zoom;
        var located = Native.FPDFDest_GetLocationInPage(dest, &hasX, &hasY, &hasZoom, &x, &y, &zoom) != 0;
        return (Native.FPDFDest_GetDestPageIndex(Doc, dest), located && hasY != 0 ? y : null);
    }

    public List<PdfBookmark> Outline()
    {
        var all = new List<PdfBookmark>();
        void Walk(nint parent, int level)
        {
            for (var b = Native.FPDFBookmark_GetFirstChild(Doc, parent); b != 0; b = Native.FPDFBookmark_GetNextSibling(Doc, b))
            {
                var bytes = Native.FPDFBookmark_GetTitle(b, null, 0);
                var buffer = new char[bytes / 2 + 1];
                fixed (char* p = buffer) Native.FPDFBookmark_GetTitle(b, p, bytes);
                var dest = Destination(Native.FPDFBookmark_GetDest(Doc, b));
                all.Add(new(level, new string(buffer).TrimEnd('\0'), dest.Page ?? -1, dest.Y));
                Walk(b, level + 1);
            }
        }
        Walk(0, 1);
        return all;
    }

    [ThreadStatic] private static MemoryStream? sink;

    [UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    private static int Write(Native.FileWrite* self, byte* data, uint size)
    {
        sink!.Write(new ReadOnlySpan<byte>(data, (int)size));
        return 1;
    }

    public (bool Ok, byte[] Bytes) Save(uint flags)
    {
        sink = new MemoryStream();
        var writer = new Native.FileWrite { Version = 1, WriteBlock = &Write };
        var ok = Native.FPDF_SaveAsCopy(Doc, &writer, flags) != 0;
        return (ok, sink.ToArray());
    }

    public void Dispose()
    {
        Native.FPDF_CloseDocument(Doc);
        pin.Free();
    }
}
