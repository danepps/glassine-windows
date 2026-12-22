using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using Glassine.Pdf;

namespace Glassine.Typeset.Tests;

internal sealed record FileLink(int Page, string? Uri, int? TargetPage, double? TargetY, double? TargetX);

internal sealed record FileBookmark(int Depth, string Title, int Page, double Y, bool IsOpen);

/// <summary>Reads a finished file back.</summary>
/// <remarks>
/// Its own calls into PDFium are for what <see cref="PdfDocument"/> has no need
/// of, and are made under the same lock.
/// </remarks>
internal sealed unsafe partial class PdfReader(byte[] file) : IDisposable
{
    private const string Library = "pdfium";

    [LibraryImport(Library)] private static partial int FPDFText_GetBoundedText(nint text, double left, double top, double right, double bottom, char* buffer, int length);
    [LibraryImport(Library)] private static partial double FPDFText_GetFontSize(nint text, int index);
    [LibraryImport(Library)] private static partial int FPDFText_GetMatrix(nint text, int index, float* matrix);
    [LibraryImport(Library)] private static partial uint FPDFText_GetFontInfo(nint text, int index, byte* buffer, uint length, int* flags);

    private readonly PdfDocument document = PdfDocument.Open(file);

    public int PageCount => document.PageCount;

    /// <summary>
    /// The fonts in the file, by the names in their descriptors. Chromium draws
    /// a variable font's letters as procedures (Type 3), and PDFium has no name
    /// for those.
    /// </summary>
    public IReadOnlyList<string> FontNames() => [.. FontNamePattern().Matches(Encoding.Latin1.GetString(file)).Select(match => match.Groups[1].Value).Distinct().Order()];

    [GeneratedRegex(@"/FontName\s*/[A-Z]{6}\+([^\s/<>\[\]()]+)")] private static partial Regex FontNamePattern();

    /// <summary>
    /// The tables that say which characters the fonts' glyphs stand for, as
    /// the file has them. PDFium's own text will not do for finding joined
    /// letters: it takes U+FB03 apart into 'ffi', where other readers do not.
    /// </summary>
    public IReadOnlyList<string> CharacterMaps()
    {
        var found = new List<string>();
        ReadOnlySpan<byte> mark = "stream"u8;
        for (var at = 0; file.AsSpan(at).IndexOf(mark) is >= 0 and var next;)
        {
            at += next + mark.Length;
            var start = at + (file[at] == '\r' ? 2 : 1);
            if (start >= file.Length) break;
            var text = Inflate(start);
            if (text?.Contains("beginbf") == true) found.Add(text);
        }
        return found;
    }

    private string? Inflate(int start)
    {
        try
        {
            using var zlib = new ZLibStream(new MemoryStream(file, start, file.Length - start), CompressionMode.Decompress);
            using var text = new StreamReader(zlib, Encoding.Latin1);
            return text.ReadToEnd();
        }
        catch (InvalidDataException) { return null; }
    }

    public (double Width, double Height) Size(int index) => document.ReadPageSizes()[index];

    public string Text(int index) => document.Pages[index].Text.Text;

    public string AllText() => string.Concat(document.Pages.Select(page => page.Text.Text));

    private T WithText<T>(int index, Func<nint, T> read)
    {
        using (Pdfium.Enter())
        {
            var text = NativeMethods.FPDFText_LoadPage(document.Handle.Page(index));
            try { return read(text); }
            finally { NativeMethods.FPDFText_ClosePage(text); }
        }
    }

    /// <summary>The text below a height, across the whole page.</summary>
    public string TextBelow(int index, double y)
    {
        var width = Size(index).Width;
        return WithText(index, text =>
        {
            var length = FPDFText_GetBoundedText(text, 0, y, width, 0, null, 0);
            var buffer = new char[length + 1];
            fixed (char* p = buffer) FPDFText_GetBoundedText(text, 0, y, width, 0, p, length);
            return new string(buffer).TrimEnd('\0');
        });
    }

    /// <summary>The place of a phrase in PDFium's own count, which skips nothing.</summary>
    private static int Find(nint text, string phrase)
    {
        var all = string.Concat(Enumerable.Range(0, NativeMethods.FPDFText_CountChars(text))
            .Select(at => NativeMethods.FPDFText_GetUnicode(text, at) is > 0 and <= char.MaxValue and var c ? (char)c : '\uFFFD'));
        var found = Regex.Match(all, string.Join(@"\s+", phrase.Split(' ').Select(Regex.Escape)),
            RegexOptions.IgnoreCase); // it may run over a line's end, and small capitals come out as capitals
        Assert.True(found.Success, $"'{phrase}' is not on the page.");
        return found.Index;
    }

    /// <summary>The size on the page of the first letter of a phrase.</summary>
    public double FontSize(int index, string phrase) => WithText(index, text =>
    {
        var at = Find(text, phrase);
        var m = stackalloc float[6];
        FPDFText_GetMatrix(text, at, m);
        return FPDFText_GetFontSize(text, at) * Math.Sqrt(m[2] * m[2] + m[3] * m[3]);
    });

    private static string FontAt(nint text, int at)
    {
        var buffer = stackalloc byte[256];
        int flags;
        FPDFText_GetFontInfo(text, at, buffer, 256, &flags);
        var name = Marshal.PtrToStringUTF8((nint)buffer) ?? "";
        return name.Length > 7 && name[6] == '+' ? name[7..] : name;
    }

    /// <summary>The name of the font a phrase is set in, as the file has it but for the mark of a subset.</summary>
    public string FontName(int index, string phrase) => WithText(index, text => FontAt(text, Find(text, phrase)));

    /// <summary>Every font in the document with the number of characters set in it.</summary>
    public Dictionary<string, int> FontCounts() => Enumerable.Range(0, PageCount)
        .SelectMany(index => WithText(index, text => Enumerable.Range(0, NativeMethods.FPDFText_CountChars(text))
            .Where(at => NativeMethods.FPDFText_IsGenerated(text, at) == 0).Select(at => FontAt(text, at)).ToList()))
        .CountBy(name => name).ToDictionary();

    /// <summary>
    /// The darkest line drawn down the page between two distances from its left
    /// edge: the median shade of each column of pixels, 0 black to 255 white.
    /// </summary>
    public int DarkestColumn(int index, double left, double right, double top, double bottom)
    {
        const int scale = 4;
        int first = (int)(left * scale), width = (int)(right * scale) - first, height = (int)((bottom - top) * scale);
        var pixels = document.Pages[index].Render(new(first, (int)(top * scale), width, height), scale);
        return Enumerable.Range(0, width).Min(x =>
            Enumerable.Range(0, height).Select(y => (int)pixels[4 * (y * width + x)]).Order().ElementAt(height / 2));
    }

    public List<FileLink> Links() => [.. document.Pages.SelectMany(page => page.ReadLinks().Select(link =>
        new FileLink(page.Index, link.Target.Address, link.Target.Destination?.PageIndex, link.Target.Destination?.Y, link.Target.Destination?.X)))];

    public List<FileBookmark> Bookmarks()
    {
        var all = new List<FileBookmark>();
        Visit(document.ReadOutline(), 0);
        return all;

        void Visit(IReadOnlyList<PdfOutlineItem> items, int depth)
        {
            foreach (var item in items)
            {
                var place = item.Target.Destination!.Value;
                all.Add(new(depth, item.Title, place.PageIndex, place.Y!.Value, item.IsOpen));
                Visit(item.Children, depth + 1);
            }
        }
    }

    public string Title() => document.ReadMetadata().Title ?? "";

    public void Dispose() => document.Dispose();
}
