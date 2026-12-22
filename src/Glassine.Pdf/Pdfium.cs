using System.Runtime.InteropServices;
using System.Text;

namespace Glassine.Pdf;

/// <summary>PDFium's process-wide state: the one lock around it, and starting it.</summary>
/// <remarks>
/// PDFium keeps global caches and is not safe to call from two threads at once,
/// even for different documents, so every call in this library is made inside
/// <see cref="Enter"/>. A lock rather than a worker thread: callers already have
/// threads of their own (the viewer's tile queue, a search), each call is short,
/// and nothing has to be marshalled or awaited. No managed callback into the
/// app is ever made with the lock held.
///
/// The library is started on first use and never shut down. Shutting it down
/// would have to wait for every document in the process, and the process ending
/// frees the same memory.
/// </remarks>
internal static unsafe class Pdfium
{
    public static readonly Lock Gate = new();
    private static bool started;

    public static Lock.Scope Enter()
    {
        var scope = Gate.EnterScope();
        if (started) return scope;
        try
        {
            NativeMethods.FPDF_InitLibrary();
            started = true;
            return scope;
        }
        catch
        {
            scope.Dispose();
            throw;
        }
    }

    public delegate CULong Reader(byte* buffer, CULong length);

    /// <summary>
    /// Reads a string from the functions that return the length in bytes, the
    /// terminator included, and fill the buffer when it is large enough.
    /// </summary>
    public static string? ReadUtf16(Reader read)
    {
        int length = Length(read(null, default));
        if (length < 2) return null;
        var buffer = new byte[length];
        fixed (byte* p = buffer) read(p, new CULong((uint)length));
        return Encoding.Unicode.GetString(buffer, 0, length - 2);
    }

    /// <summary>As <see cref="ReadUtf16"/>, for paths and addresses, which come as bytes: UTF-8, or Latin-1 when they are not.</summary>
    public static string? ReadBytes(Reader read)
    {
        int length = Length(read(null, default));
        if (length < 1) return null;
        var buffer = new byte[length];
        fixed (byte* p = buffer) read(p, new CULong((uint)length));
        var text = buffer.AsSpan(0, length - 1);
        return System.Text.Unicode.Utf8.IsValid(text) ? Encoding.UTF8.GetString(text) : Encoding.Latin1.GetString(text);
    }

    private static int Length(CULong value) => value.Value > int.MaxValue ? 0 : (int)value.Value;
}
