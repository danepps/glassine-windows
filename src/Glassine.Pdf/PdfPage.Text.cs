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
                var dropped = DroppedLetters.Find(page, handle, count);
                DroppedLetters.Letter? put = null;
                for (int index = 0; index < count; index++)
                {
                    uint unicode = NativeMethods.FPDFText_GetUnicode(handle, index);
                    if (NativeMethods.FPDFText_IsGenerated(handle, index) == 1)
                    {
                        // The room a dropped letter left was taken for a space.
                        if (unicode != ' ' || put is not { } before || before.IsApartFromNext(handle, index, count)) builder.AddGenerated(unicode);
                        continue;
                    }
                    put = null;
                    NativeMethods.Rect box = default;
                    NativeMethods.FPDFText_GetLooseCharBox(handle, index, &box);
                    bool hyphen = unicode is 0x02 or 0xFFFE || NativeMethods.FPDFText_IsHyphen(handle, index) == 1;
                    var placed = box.ToPdfRect();
                    float angle = NativeMethods.FPDFText_GetCharAngle(handle, index);
                    builder.Add(hyphen ? '-' : unicode, placed, angle, hyphen);
                    if (!dropped.TryGetValue(index, out var letters)) continue;
                    foreach (var letter in letters)
                    {
                        builder.Add(unicode, new(placed.X + letter.ShiftX, placed.Y + letter.ShiftY, placed.Width, placed.Height), angle, false);
                        put = letter;
                    }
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

    internal static NativeMethods.Matrix Multiply(NativeMethods.Matrix m, NativeMethods.Matrix n) => new()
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

/// <summary>
/// Finds letters that PDFium leaves out of a page's text although they are
/// drawn: the second f of an italic 'official', which it read as 'of icial'.
/// </summary>
/// <remarks>
/// Some programs draw a word twice, a hair apart, to make it bold, and PDFium
/// drops a piece of text that repeats one of the five before it in nearly the
/// same place. 'Nearly' is up to nine tenths of the letter's advance, but it
/// compares a distance on the page with an advance that has not been scaled to
/// the page, and Chromium scales everything down: to four fifths in Glassine's
/// own files, to three quarters by default. An italic f can also be twice as
/// wide as its advance, so two in a row overlap as a repeated one would. It
/// takes letters drawn as pieces of their own, which is how Chromium on
/// Windows writes many fonts, so this is not only about Glassine's files.
///
/// PDFium will not say what a dropped piece was. It must have had the same
/// character codes as the piece it was taken to repeat, so that is looked for:
/// the same font, size and shape. A real repeat lies much closer to it than
/// any letter's advance, and stays out.
/// </remarks>
internal static unsafe class DroppedLetters
{
    private const int TextObject = 1, FormObject = 5;
    private const int DeepestForm = 8;
    /// <summary>How many pieces back PDFium looks.</summary>
    private const int Reach = 5;
    /// <summary>In ems. Text made bold by repeating it moves by a few hundredths; the narrowest letters advance by about a fifth.</summary>
    private const double LeastAdvance = 0.15;
    /// <summary>In ems, off the line the letters stand on.</summary>
    private const double Level = 0.02;
    /// <summary>In ems. Less than any space, more than kerning.</summary>
    private const double LeastSpace = 0.1;

    /// <summary>A letter to put back, by how far it is from the one it was taken to repeat.</summary>
    /// <param name="X">Where it stands, in page space.</param>
    /// <param name="StepX">From the letter just before it to this one, which is the letter's advance.</param>
    /// <param name="EmX">Along the line, as long as the font's size.</param>
    public readonly record struct Letter(double X, double Y, double ShiftX, double ShiftY, double StepX, double StepY, double EmX, double EmY)
    {
        /// <summary>Whether there is room for a space between this letter and the first real character after an index.</summary>
        public bool IsApartFromNext(nint text, int index, int count)
        {
            while (index < count && NativeMethods.FPDFText_IsGenerated(text, index) == 1) index++;
            double x, y;
            if (index >= count || NativeMethods.FPDFText_GetCharOrigin(text, index, &x, &y) == 0) return true;
            return Along(x - X - StepX, y - Y - StepY, EmX, EmY) > LeastSpace;
        }
    }

    private readonly record struct Piece(nint Font, float Size, NativeMethods.Matrix Matrix, float Left, float Bottom, float Right, float Top)
    {
        public double EmX => (double)Matrix.A * Size;
        public double EmY => (double)Matrix.B * Size;
    }

    /// <summary>The letters to put back after each character, by its index.</summary>
    public static IReadOnlyDictionary<int, List<Letter>> Find(nint page, nint text, int characters)
    {
        var letters = new Dictionary<int, List<Letter>>();

        // The one character of each piece that has just one; -1 for the others.
        var read = new Dictionary<nint, int>();
        for (int index = 0; index < characters; index++)
        {
            if (NativeMethods.FPDFText_IsGenerated(text, index) == 1) continue;
            nint item = NativeMethods.FPDFText_GetTextObject(text, index);
            if (item != 0 && !read.TryAdd(item, index)) read[item] = -1;
        }
        if (read.Count == 0) return letters;
        var found = new Dictionary<nint, (int Index, Letter Letter)>();

        void Look(int count, Func<int, nint> at, NativeMethods.Matrix toPage, int depth)
        {
            var before = new Queue<nint>(Reach + 1);
            for (int index = 0; index < count; index++)
            {
                nint item = at(index);
                switch (NativeMethods.FPDFPageObj_GetType(item))
                {
                    case TextObject:
                        if (!read.ContainsKey(item)) Consider(item, before, toPage);
                        before.Enqueue(item);
                        if (before.Count > Reach) before.Dequeue();
                        break;
                    case FormObject when depth < DeepestForm:
                        NativeMethods.Matrix own;
                        if (NativeMethods.FPDFPageObj_GetMatrix(item, &own) == 0) break;
                        Look(NativeMethods.FPDFFormObj_CountObjects(item), inner => NativeMethods.FPDFFormObj_GetObject(item, new((uint)inner)),
                            ScanDetector.Multiply(own, toPage), depth + 1);
                        break;
                }
            }
        }

        void Consider(nint item, IEnumerable<nint> before, NativeMethods.Matrix toPage)
        {
            if (Read(item) is not { } piece) return; // a space
            nint repeated = 0;
            double nearest = double.MaxValue, moveX = 0, moveY = 0;
            foreach (nint other in before)
            {
                if (Read(other) is not { } earlier || !IsSameShape(piece, earlier)) continue;
                double x = (double)piece.Matrix.E - earlier.Matrix.E, y = (double)piece.Matrix.F - earlier.Matrix.F;
                double along = Along(x, y, piece.EmX, piece.EmY), off = Math.Abs(Along(y, -x, piece.EmX, piece.EmY));
                if (Math.Abs(along) < LeastAdvance && off < LeastAdvance) return; // drawn twice
                if (along < LeastAdvance || off > Level || along >= nearest || !Overlaps(piece, earlier)) continue;
                if (!found.ContainsKey(other) && read.GetValueOrDefault(other, -1) < 0) continue;
                (repeated, nearest, moveX, moveY) = (other, along, x, y);
            }
            if (repeated == 0) return;

            double stepX = toPage.A * moveX + toPage.C * moveY, stepY = toPage.B * moveX + toPage.D * moveY;
            double emX = toPage.A * piece.EmX + toPage.C * piece.EmY, emY = toPage.B * piece.EmX + toPage.D * piece.EmY;
            int index;
            double shiftX = stepX, shiftY = stepY;
            if (found.TryGetValue(repeated, out var last)) // the third f in a row
            {
                index = last.Index;
                shiftX += last.Letter.ShiftX;
                shiftY += last.Letter.ShiftY;
            }
            else
            {
                index = read[repeated];
            }
            double originX, originY;
            if (NativeMethods.FPDFText_GetCharOrigin(text, index, &originX, &originY) == 0) return;
            var letter = new Letter(originX + shiftX, originY + shiftY, shiftX, shiftY, stepX, stepY, emX, emY);
            found.Add(item, (index, letter));
            if (!letters.TryGetValue(index, out var here)) letters.Add(index, here = []);
            here.Add(letter);
        }

        Look(NativeMethods.FPDFPage_CountObjects(page), index => NativeMethods.FPDFPage_GetObject(page, index), new() { A = 1, D = 1 }, 0);
        return letters;
    }

    /// <summary>A length as a share of the em, measured along it.</summary>
    private static double Along(double x, double y, double emX, double emY) => (x * emX + y * emY) / (emX * emX + emY * emY);

    /// <summary>Null for a piece with nothing to see.</summary>
    private static Piece? Read(nint item)
    {
        float left, bottom, right, top, size;
        NativeMethods.Matrix matrix;
        if (NativeMethods.FPDFPageObj_GetBounds(item, &left, &bottom, &right, &top) == 0 || !(right > left) || !(top > bottom)
            || NativeMethods.FPDFTextObj_GetFontSize(item, &size) == 0 || NativeMethods.FPDFPageObj_GetMatrix(item, &matrix) == 0) return null;
        var piece = new Piece(NativeMethods.FPDFTextObj_GetFont(item), size, matrix, left, bottom, right, top);
        return piece.EmX == 0 && piece.EmY == 0 ? null : piece;
    }

    private static bool IsSameShape(Piece one, Piece other)
    {
        double within = 0.005 * Math.Max(Math.Abs(one.EmX), Math.Abs(one.EmY));
        return one.Font == other.Font && one.Size == other.Size
            && (one.Matrix.A, one.Matrix.B, one.Matrix.C, one.Matrix.D) == (other.Matrix.A, other.Matrix.B, other.Matrix.C, other.Matrix.D)
            && Math.Abs((one.Right - one.Left) - (other.Right - other.Left)) < within
            && Math.Abs((one.Top - one.Bottom) - (other.Top - other.Bottom)) < within;
    }

    /// <summary>By more than half their width: PDFium calls nothing else a repeat.</summary>
    private static bool Overlaps(Piece one, Piece other) =>
        Math.Min(one.Right, other.Right) - Math.Max(one.Left, other.Left) > (one.Right - one.Left) / 2
        && Math.Min(one.Top, other.Top) > Math.Max(one.Bottom, other.Bottom);
}
