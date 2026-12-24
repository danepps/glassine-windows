using System.Globalization;
using System.Runtime.InteropServices;
using Glassine.Core;

namespace Glassine.Pdf;

/// <summary>What the document's author allows, as its encryption states it. Everything, when it is not encrypted.</summary>
[Flags]
public enum PdfPermissions
{
    None = 0,
    Print = 1 << 2,
    Modify = 1 << 3,
    Copy = 1 << 4,
    Annotate = 1 << 5,
    FillForms = 1 << 8,
    ExtractForAccessibility = 1 << 9,
    Assemble = 1 << 10,
    PrintHighQuality = 1 << 11,
    All = Print | Modify | Copy | Annotate | FillForms | ExtractForAccessibility | Assemble | PrintHighQuality,
}

/// <summary>The document information dictionary. Null where the file says nothing.</summary>
public sealed record PdfMetadata(string? Title, string? Author, string? Subject, string? Keywords,
    string? Creator, string? Producer, DateTimeOffset? Created, DateTimeOffset? Modified);

/// <summary>
/// An open PDF. The whole file is held in memory, so the file on disk can be
/// replaced or removed while the document is open.
/// </summary>
/// <remarks>
/// Safe to use from several threads: calls take turns on one process-wide
/// lock, because PDFium allows only one at a time (see <see cref="Pdfium"/>).
/// Everything returned is plain data that needs no lock to read. Dispose it
/// when done; anything asked of it afterwards throws
/// <see cref="ObjectDisposedException"/>.
/// </remarks>
public sealed partial class PdfDocument : IDisposable
{
    private readonly DocumentHandle handle;
    private readonly PdfPage[] pages;
    private readonly Lazy<IReadOnlyList<string?>> pageLabels;
    private readonly Lazy<PageJump> pageJump;

    private PdfDocument(DocumentHandle handle)
    {
        this.handle = handle;
        using (Pdfium.Enter())
        {
            pages = new PdfPage[NativeMethods.FPDF_GetPageCount(handle.Document)];
            Permissions = (PdfPermissions)unchecked((int)NativeMethods.FPDF_GetDocPermissions(handle.Document).Value) & PdfPermissions.All;
            IsEncrypted = NativeMethods.FPDF_GetSecurityHandlerRevision(handle.Document) >= 0;
        }
        for (int index = 0; index < pages.Length; index++) pages[index] = new PdfPage(this, index);
        searchedText = new string?[pages.Length];
        pageLabels = new(ReadPageLabels);
        pageJump = new(() => new PageJump(PageLabels));
        access = new(ReadAnnotationAccess);
    }

    /// <exception cref="PdfPasswordException"/>
    /// <exception cref="PdfDamagedException"/>
    /// <exception cref="NotAPdfException"/>
    /// <exception cref="PdfUnsupportedSecurityException"/>
    public static PdfDocument Open(string path, string? password = null) => Open(File.ReadAllBytes(path), password);

    /// <inheritdoc cref="Open(string, string?)"/>
    /// <param name="bytes">Used as it is, not copied: leave it unchanged while the document is open.</param>
    public static PdfDocument Open(byte[] bytes, string? password = null) => new(DocumentHandle.Open(bytes, password));

    /// <inheritdoc cref="Open(string, string?)"/>
    /// <param name="stream">Read to its end, and left open.</param>
    public static PdfDocument Open(Stream stream, string? password = null)
    {
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        return Open(copy.ToArray(), password);
    }

    /// <summary>Opens another version of the same file, with the password this one was opened with.</summary>
    /// <inheritdoc cref="Open(byte[], string?)"/>
    public PdfDocument OpenAgain(byte[] bytes) => Open(bytes, handle.Password);

    /// <summary>Whether these are the bytes of the file as it was opened.</summary>
    public bool WasOpenedFrom(ReadOnlySpan<byte> bytes) => handle.Bytes.AsSpan().SequenceEqual(bytes);

    internal DocumentHandle Handle => handle;

    /// <summary>The bytes of the file as it was opened. They are the document's own, not a copy: leave them unchanged.</summary>
    public byte[] Source => handle.Bytes;

    /// <summary>The size in bytes of the file as it was opened.</summary>
    public long SourceLength => handle.Bytes.LongLength;

    public int PageCount => pages.Length;

    public IReadOnlyList<PdfPage> Pages => pages;

    public PdfPermissions Permissions { get; }

    public bool IsEncrypted { get; }

    /// <summary>
    /// Every page's own label, in page order: "ii", "A-1". Null for all of
    /// them when the document has none, or has some that only restate the page
    /// numbers, as <see cref="PageJump"/> and
    /// <see cref="PageReadout"/> expect.
    /// </summary>
    public IReadOnlyList<string?> PageLabels => pageLabels.Value;

    /// <summary>Go to Page for this document's labels.</summary>
    public PageJump PageJump => pageJump.Value;

    private string?[] ReadPageLabels()
    {
        var labels = new string?[pages.Length];
        using (Pdfium.Enter())
        {
            nint document = handle.Document;
            unsafe
            {
                for (int index = 0; index < labels.Length; index++)
                {
                    int page = index;
                    labels[index] = Pdfium.ReadUtf16((buffer, length) => NativeMethods.FPDF_GetPageLabel(document, page, buffer, length));
                }
            }
        }
        bool restates = labels.Index().All(page => page.Item == (page.Index + 1).ToString(CultureInfo.InvariantCulture));
        return restates ? new string?[labels.Length] : labels;
    }

    /// <summary>
    /// Every page's size as displayed, without parsing the pages: enough to
    /// lay out the whole document before any of it is drawn.
    /// </summary>
    public unsafe (double Width, double Height)[] ReadPageSizes()
    {
        var sizes = new (double, double)[pages.Length];
        using (Pdfium.Enter())
        {
            nint document = handle.Document;
            for (int index = 0; index < sizes.Length; index++)
            {
                NativeMethods.Size size;
                sizes[index] = NativeMethods.FPDF_GetPageSizeByIndexF(document, index, &size) != 0
                    ? (size.Width, size.Height) : (0, 0);
            }
        }
        return sizes;
    }

    public PdfMetadata ReadMetadata()
    {
        using (Pdfium.Enter())
        {
            return new(Text("Title\0"u8), Text("Author\0"u8), Text("Subject\0"u8), Text("Keywords\0"u8), Text("Creator\0"u8),
                Text("Producer\0"u8), PdfDate.Parse(Text("CreationDate\0"u8)), PdfDate.Parse(Text("ModDate\0"u8)));
        }

        unsafe string? Text(ReadOnlySpan<byte> tag)
        {
            nint document = handle.Document;
            fixed (byte* p = tag)
            {
                byte* name = p;
                return Pdfium.ReadUtf16((buffer, length) => NativeMethods.FPDF_GetMetaText(document, name, buffer, length))
                    is { Length: > 0 } text ? text : null;
            }
        }
    }

    public void Dispose() => handle.Dispose();
}

/// <summary>PDF dates: <c>D:20260203040506+01'00'</c>, with everything after the year optional.</summary>
internal static class PdfDate
{
    /// <summary>As the Mac's PDFKit writes it: local time with its offset.</summary>
    public static string Format(DateTimeOffset date)
    {
        var offset = date.Offset.Duration();
        return string.Create(CultureInfo.InvariantCulture,
            $"D:{date:yyyyMMddHHmmss}{(date.Offset < TimeSpan.Zero ? '-' : '+')}{offset.Hours:00}'{offset.Minutes:00}'");
    }

    /// <summary>Null for anything that is not a date. A time without an offset is taken as UTC.</summary>
    public static DateTimeOffset? Parse(string? text)
    {
        if (text is null) return null;
        var rest = text.AsSpan().Trim();
        if (rest.StartsWith("D:")) rest = rest[2..];
        if (rest.Length < 4 || !Take(ref rest, 4, out int year) || year == 0) return null;
        int month = 1, day = 1, hour = 0, minute = 0, second = 0;
        _ = Take(ref rest, 2, out month, 1) && Take(ref rest, 2, out day, 1) && Take(ref rest, 2, out hour)
            && Take(ref rest, 2, out minute) && Take(ref rest, 2, out second);

        var offset = TimeSpan.Zero;
        if (rest.Length >= 3 && rest[0] is '+' or '-')
        {
            bool west = rest[0] == '-';
            rest = rest[1..];
            if (!Take(ref rest, 2, out int hours)) return null;
            rest = rest.TrimStart('\'');
            Take(ref rest, 2, out int minutes);
            offset = new TimeSpan(hours, minutes, 0);
            if (west) offset = -offset;
        }
        try
        {
            return new DateTimeOffset(year, Math.Max(month, 1), Math.Max(day, 1), hour, minute, Math.Min(second, 59), offset);
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    private static bool Take(ref ReadOnlySpan<char> text, int digits, out int value, int otherwise = 0)
    {
        value = otherwise;
        if (text.Length < digits || text[..digits].ContainsAnyExceptInRange('0', '9')) return false;
        value = int.Parse(text[..digits], CultureInfo.InvariantCulture);
        text = text[digits..];
        return true;
    }
}
