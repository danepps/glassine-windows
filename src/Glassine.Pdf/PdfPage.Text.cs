using System.Text;
using Glassine.Core;

namespace Glassine.Pdf;

public sealed partial class PdfPage
{
    private readonly Lock textLock = new();
    private WeakReference<PdfPageText>? text;

    /// <summary>
    /// The page's text and where each character is. Built on first use and kept
    /// while something refers to it.
    /// </summary>
    public PdfPageText Text
    {
        get
        {
            lock (textLock)
            {
                if (text is not null && text.TryGetTarget(out var known)) return known;
                var built = ReadText();
                text = new(built);
                return built;
            }
        }
    }

    private unsafe PdfPageText ReadText()
    {
        using (Pdfium.Enter())
        {
            nint page = document.Handle.Page(Index);
            var geometry = ReadGeometry(page);
            nint handle = NativeMethods.FPDFText_LoadPage(page);
            if (handle == 0) throw new PdfException($"The text of page {Index + 1} could not be read.");
            try
            {
                var builder = new PageTextBuilder(geometry.Box);
                int count = NativeMethods.FPDFText_CountChars(handle);
                var scan = ScanDetector.Find(page, geometry.Box, handle, count);
                if (!scan.IsNull) builder.AddScan(scan);
                for (int index = 0; index < count; index++)
                {
                    uint unicode = NativeMethods.FPDFText_GetUnicode(handle, index);
                    if (NativeMethods.FPDFText_IsGenerated(handle, index) == 1)
                    {
                        builder.AddGenerated(unicode);
                        continue;
                    }
                    NativeMethods.Rect box = default;
                    NativeMethods.FPDFText_GetLooseCharBox(handle, index, &box);
                    bool hyphen = unicode is 0x02 or 0xFFFE || NativeMethods.FPDFText_IsHyphen(handle, index) == 1;
                    builder.Add(hyphen ? '-' : unicode, box.ToPdfRect(), NativeMethods.FPDFText_GetCharAngle(handle, index), hyphen);
                }
                return builder.Build(Index, geometry, scan);
            }
            finally
            {
                NativeMethods.FPDFText_ClosePage(handle);
            }
        }
    }
}

/// <summary>
/// Decides whether a page is a scan: a picture of a page, with or without
/// recognised text under or over it.
/// </summary>
/// <remarks>
/// The Mac's engine puts such a picture into the page's text as one U+FFFC,
/// though only when the file tags it as a figure. PDFium never does, so this
/// looks at what is on the page instead: images that together cover at least
/// half of it, over which no text is actually seen, because the text is drawn
/// invisibly or was drawn first and painted over.
/// </remarks>
internal static unsafe class ScanDetector
{
    private const int TextObject = 1, ImageObject = 3, FormObject = 5, InvisibleText = 3;
    private const int DeepestForm = 8;

    private readonly record struct Item(int Order, bool IsHidden);

    /// <summary>The part of the page the scan covers, or a null rectangle.</summary>
    public static PdfRect Find(nint page, PdfRect box, nint text, int characters)
    {
        int order = 0, lastImage = -1;
        double area = 0;
        var cover = PdfRect.Null;
        var texts = new Dictionary<nint, Item>();

        void Visit(nint item, NativeMethods.Matrix toPage, int depth)
        {
            order++;
            switch (NativeMethods.FPDFPageObj_GetType(item))
            {
                case TextObject:
                    texts[item] = new(order, NativeMethods.FPDFTextObj_GetTextRenderMode(item) == InvisibleText);
                    break;
                case ImageObject:
                    float left, bottom, right, top;
                    if (NativeMethods.FPDFPageObj_GetBounds(item, &left, &bottom, &right, &top) == 0) return;
                    var rect = Clip(Transform(toPage, left, bottom, right, top), box);
                    if (rect.IsEmpty) return;
                    area += rect.Width * rect.Height;
                    cover = cover.Union(rect);
                    lastImage = order;
                    break;
                case FormObject when depth < DeepestForm:
                    NativeMethods.Matrix own;
                    if (NativeMethods.FPDFPageObj_GetMatrix(item, &own) == 0) return;
                    var inner = Multiply(own, toPage);
                    int count = NativeMethods.FPDFFormObj_CountObjects(item);
                    for (int index = 0; index < count; index++)
                        Visit(NativeMethods.FPDFFormObj_GetObject(item, new((uint)index)), inner, depth + 1);
                    break;
            }
        }

        int objects = NativeMethods.FPDFPage_CountObjects(page);
        for (int index = 0; index < objects; index++)
            Visit(NativeMethods.FPDFPage_GetObject(page, index), new() { A = 1, D = 1 }, 0);

        if (area < box.Width * box.Height / 2) return PdfRect.Null;

        int seen = 0, unseen = 0;
        for (int index = 0; index < characters; index++)
        {
            if (!texts.TryGetValue(NativeMethods.FPDFText_GetTextObject(text, index), out var item)) continue;
            if (item.IsHidden || item.Order < lastImage) unseen++;
            else seen++;
        }
        // A scanner's own stamp or a library's cover line may be real text.
        return seen > unseen ? PdfRect.Null : cover;
    }

    private static NativeMethods.Matrix Multiply(NativeMethods.Matrix m, NativeMethods.Matrix n) => new()
    {
        A = m.A * n.A + m.B * n.C, B = m.A * n.B + m.B * n.D,
        C = m.C * n.A + m.D * n.C, D = m.C * n.B + m.D * n.D,
        E = m.E * n.A + m.F * n.C + n.E, F = m.E * n.B + m.F * n.D + n.F,
    };

    private static PdfRect Transform(NativeMethods.Matrix m, float left, float bottom, float right, float top)
    {
        PdfRect Corner(float x, float y) => new((double)m.A * x + (double)m.C * y + m.E, (double)m.B * x + (double)m.D * y + m.F, 0, 0);
        return Corner(left, bottom).Union(Corner(right, top)).Union(Corner(left, top)).Union(Corner(right, bottom));
    }

    private static PdfRect Clip(PdfRect rect, PdfRect to)
    {
        double left = Math.Max(rect.MinX, to.MinX), bottom = Math.Max(rect.MinY, to.MinY);
        double right = Math.Min(rect.MaxX, to.MaxX), top = Math.Min(rect.MaxY, to.MaxY);
        return right > left && top > bottom ? new(left, bottom, right - left, top - bottom) : PdfRect.Null;
    }
}
