using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Glassine.Pdf;

public enum PdfSaveMode
{
    /// <summary>Everything written afresh, as the Mac app does. What nothing refers to any more is left out.</summary>
    Full,

    /// <summary>
    /// The file as it was opened, byte for byte, with a new section after it.
    /// PDFium puts into that section every object it has read, changed or
    /// not, so it grows with how much of the document has been looked at.
    /// </summary>
    Incremental,
}

public sealed partial class PdfDocument
{
    /// <summary>The document as it now is, as the bytes of a file.</summary>
    /// <remarks>
    /// After <see cref="RemoveAuthors"/> the file is always written in full:
    /// an incremental save begins with the original, names and all.
    /// </remarks>
    public byte[] ToBytes(PdfSaveMode mode = PdfSaveMode.Full)
    {
        if (!authorsRemoved) return Write(mode);
        // The names are gone already. If this cannot take away what held them, an empty name is left, which does no harm.
        return PdfPostProcessor.RemoveEmptyAuthors(Write(PdfSaveMode.Full)).Bytes;
    }

    private unsafe byte[] Write(PdfSaveMode mode)
    {
        using var memory = new MemoryStream(handle.Bytes.Length);
        var output = new Output(memory);
        var pin = GCHandle.Alloc(output);
        try
        {
            var writer = new NativeMethods.FileWrite { Version = 1, WriteBlock = &WriteBlock, Writer = GCHandle.ToIntPtr(pin) };
            using (Pdfium.Enter())
            {
                uint flags = mode == PdfSaveMode.Incremental ? 1u : 2u;
                if (NativeMethods.FPDF_SaveAsCopy(handle.Document, &writer, new(flags)) == 0 || output.Error is not null)
                    throw new PdfException("The PDF could not be saved.", output.Error);
            }
        }
        finally
        {
            pin.Free();
        }
        return memory.ToArray();
    }

    /// <summary>
    /// Writes the document to a stream. It is put together in memory first, so
    /// a slow disk or network does not hold up drawing.
    /// </summary>
    public void Save(Stream stream, PdfSaveMode mode = PdfSaveMode.Full) => stream.Write(ToBytes(mode));

    /// <summary>
    /// Replaces or creates the file at <paramref name="path"/>: see
    /// <see cref="AtomicFile"/>. What is written is opened again first, and
    /// nothing is written if that fails.
    /// </summary>
    public void SaveToFile(string path, PdfSaveMode mode = PdfSaveMode.Full)
    {
        byte[] bytes = ToBytes(mode);
        Check(bytes);
        AtomicFile.Write(path, bytes);
    }

    /// <summary>Opens what <see cref="ToBytes"/> gave, and throws if it is not this document whole.</summary>
    /// <exception cref="PdfException"/>
    public void Check(byte[] saved)
    {
        using var written = Open(saved, handle.Password);
        if (written.PageCount != PageCount) throw new PdfException("The PDF could not be saved: pages would have been lost.");
    }

    private sealed class Output(MemoryStream stream)
    {
        public MemoryStream Stream { get; } = stream;
        public Exception? Error { get; set; }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static unsafe int WriteBlock(NativeMethods.FileWrite* self, byte* data, CULong size)
    {
        var output = (Output)GCHandle.FromIntPtr(self->Writer).Target!;
        try
        {
            output.Stream.Write(new ReadOnlySpan<byte>(data, checked((int)size.Value)));
            return 1;
        }
        catch (Exception error)
        {
            // Not through native code: it is thrown again on the other side.
            output.Error = error;
            return 0;
        }
    }
}
