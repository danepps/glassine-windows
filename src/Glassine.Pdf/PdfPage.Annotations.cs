using System.Runtime.InteropServices;
using Glassine.Core;

namespace Glassine.Pdf;

/// <summary>Whether annotations may be added and changed, or why not.</summary>
public enum PdfAnnotationAccess
{
    Allowed,

    /// <summary>
    /// Encrypted: read-only as on the Mac, whatever password opened it and
    /// whatever it permits.
    /// </summary>
    Encrypted,

    /// <summary>The document does not permit annotations.</summary>
    NotPermitted,

    /// <summary>It is signed, or has a place for a signature. Rewriting it could break the signature.</summary>
    HasSignature,
}

public sealed partial class PdfDocument
{
    private const int SignatureField = 7;

    private readonly Lazy<PdfAnnotationAccess> access;

    /// <summary>
    /// The annotations of each page that has been asked for them, in the order
    /// of the page's own list. With the gate held.
    /// </summary>
    internal Dictionary<int, List<AnnotationEntry>> Annotations { get; } = [];

    private int lastAnnotationId;

    internal int NextAnnotationId() => ++lastAnnotationId;

    public PdfAnnotationAccess AnnotationAccess => access.Value;

    /// <exception cref="PdfReadOnlyException"/>
    internal void DemandAnnotationAccess()
    {
        if (AnnotationAccess == PdfAnnotationAccess.Allowed) return;
        throw new PdfReadOnlyException(AnnotationAccess switch
        {
            PdfAnnotationAccess.HasSignature => "PDFs with signature fields are read-only to protect their signatures.",
            PdfAnnotationAccess.Encrypted => "Encrypted PDFs are read-only.",
            _ => "This PDF does not permit annotations.",
        });
    }

    private PdfAnnotationAccess ReadAnnotationAccess()
    {
        if (IsEncrypted) return PdfAnnotationAccess.Encrypted;
        if (!Permissions.HasFlag(PdfPermissions.Annotate)) return PdfAnnotationAccess.NotPermitted;
        return HasSignature() ? PdfAnnotationAccess.HasSignature : PdfAnnotationAccess.Allowed;
    }

    /// <remarks>
    /// PDFium counts only the signature fields at the top of the form, and does
    /// not tell the rest of the form apart. So: a signature that has been made
    /// is found by the byte range it covers, which cannot be compressed; a
    /// field that inherits its type is found by where it is on a page. An
    /// unsigned field that is both nested and on no page is missed.
    /// </remarks>
    private bool HasSignature()
    {
        bool hasForm;
        using (Pdfium.Enter())
        {
            if (NativeMethods.FPDF_GetSignatureCount(handle.Document) > 0) return true;
            hasForm = NativeMethods.FPDF_GetFormType(handle.Document) != 0;
        }
        if (handle.Bytes.AsSpan().IndexOf("/ByteRange"u8) >= 0) return true;
        if (!hasForm) return false;

        // On a copy, so that saving this one does not have every page to write.
        using var copy = handle.Reopen();
        for (int index = 0; index < PageCount; index++)
        {
            using (Pdfium.Enter())
            {
                nint page = copy.Page(index), form = copy.Form;
                if (form == 0) return false;
                for (int item = 0; item < NativeMethods.FPDFPage_GetAnnotCount(page); item++)
                {
                    using var annotation = OpenAnnotation.At(page, item);
                    if (annotation.IsOpen && NativeMethods.FPDFAnnot_GetSubtype(annotation.Handle) == (int)PdfAnnotationKind.Widget
                        && NativeMethods.FPDFAnnot_GetFormFieldType(form, annotation.Handle) == SignatureField) return true;
                }
            }
        }
        return false;
    }

    private bool authorsRemoved;

    /// <summary>
    /// Takes the author's name off every annotation in the document, whatever
    /// its kind, whichever program made it, and even if it is locked. Nothing
    /// else about them changes, their dates included.
    /// </summary>
    /// <remarks>
    /// It does not look for names elsewhere, such as in the words of a note, in the
    /// picture of a stamp, or in the document information.
    /// </remarks>
    /// <param name="removed">Is given what <see cref="RestoreAuthors"/> needs to put the names back.</param>
    /// <returns>How many annotations had a name.</returns>
    /// <exception cref="PdfReadOnlyException"/>
    public int RemoveAuthors(ICollection<PdfRemovedAuthor>? removed = null)
    {
        DemandAnnotationAccess();
        authorsRemoved = true;
        int changed = 0;
        for (int index = 0; index < PageCount; index++)
        {
            using (Pdfium.Enter())
            {
                nint page = handle.Page(index);
                int count = NativeMethods.FPDFPage_GetAnnotCount(page);
                for (int item = 0; item < count; item++)
                {
                    using var annotation = OpenAnnotation.At(page, item);
                    if (!annotation.IsOpen) continue;
                    Clear(annotation, null);
                    // These are nearly always in the page's list as well, but need not be.
                    foreach (var link in OpenAnnotation.AuthorLinks)
                    {
                        using var linked = annotation.Linked(link);
                        if (linked.IsOpen) Clear(linked, link);
                    }

                    void Clear(OpenAnnotation named, PdfAnnotationLink? link)
                    {
                        if (named.Author is not { } name) return;
                        named.SetAuthor("");
                        removed?.Add(new(pages[index].IdAt(page, item), index, link, name));
                        changed++;
                    }
                }
            }
        }
        return changed;
    }

    /// <summary>Puts back names that <see cref="RemoveAuthors"/> took off, for undo. An annotation deleted since is passed over.</summary>
    /// <exception cref="PdfReadOnlyException"/>
    public void RestoreAuthors(IEnumerable<PdfRemovedAuthor> removed)
    {
        DemandAnnotationAccess();
        foreach (var (id, index, link, name) in removed)
        {
            using (Pdfium.Enter())
            {
                nint page = handle.Page(index);
                int at = pages[index].IndexOf(page, id);
                if (at < 0) continue;
                using var annotation = OpenAnnotation.At(page, at);
                if (link is not { } to)
                {
                    annotation.SetAuthor(name);
                    continue;
                }
                using var linked = annotation.Linked(to);
                if (linked.IsOpen) linked.SetAuthor(name);
            }
        }
    }

    /// <summary>
    /// Every highlight in the document, page by page and in reading order
    /// within a page, with the words it marks.
    /// </summary>
    public IReadOnlyList<PdfHighlight> ReadHighlights() => [.. pages.SelectMany(page => page.ReadHighlights())];
}

/// <summary>An annotation that another refers to.</summary>
public enum PdfAnnotationLink { Popup, InReplyTo }

/// <summary>A name taken off an annotation, or off the one it refers to.</summary>
/// <param name="Id">The annotation's, or that of the one that refers to it.</param>
public sealed record PdfRemovedAuthor(int Id, int PageIndex, PdfAnnotationLink? Link, string Name);

/// <param name="Color">
/// Kept here because PDFium will not give the colour of an annotation that has
/// an appearance, as nearly all have once saved.
/// </param>
internal readonly record struct AnnotationEntry(int Id, PdfColor? Color);

/// <summary>An annotation handle, closed with the block that uses it.</summary>
internal readonly ref struct OpenAnnotation(nint handle)
{
    public nint Handle { get; } = handle;

    public bool IsOpen => Handle != 0;

    public static OpenAnnotation At(nint page, int index) => new(NativeMethods.FPDFPage_GetAnnot(page, index));

    public void Dispose()
    {
        if (Handle != 0) NativeMethods.FPDFPage_CloseAnnot(Handle);
    }

    public unsafe OpenAnnotation Linked(ReadOnlySpan<byte> key)
    {
        fixed (byte* p = key) return new(NativeMethods.FPDFAnnot_GetLinkedAnnot(Handle, p));
    }

    /// <summary>Null when there is none, or when the same entry means something else: a form field's name, a film's title.</summary>
    public string? Author =>
        (PdfAnnotationKind)NativeMethods.FPDFAnnot_GetSubtype(Handle) is PdfAnnotationKind.Widget or PdfAnnotationKind.Screen or PdfAnnotationKind.Movie
        || String("T\0"u8) is not { Length: > 0 } name ? null : name;

    /// <summary>An empty name is as far as PDFium goes towards none; saving removes the entry.</summary>
    public void SetAuthor(string name) => SetString("T\0"u8, name);

    public OpenAnnotation Linked(PdfAnnotationLink link) => link == PdfAnnotationLink.Popup ? Linked("Popup\0"u8) : Linked("IRT\0"u8);

    public static readonly PdfAnnotationLink[] AuthorLinks = Enum.GetValues<PdfAnnotationLink>();

    public unsafe bool Has(ReadOnlySpan<byte> key)
    {
        fixed (byte* p = key) return NativeMethods.FPDFAnnot_HasKey(Handle, p) != 0;
    }

    public unsafe string? String(ReadOnlySpan<byte> key)
    {
        if (!Has(key)) return null;
        nint annotation = Handle;
        fixed (byte* p = key)
        {
            byte* name = p;
            return Pdfium.ReadUtf16((buffer, length) => NativeMethods.FPDFAnnot_GetStringValue(annotation, name, buffer, length)) ?? "";
        }
    }

    public unsafe void SetString(ReadOnlySpan<byte> key, string value)
    {
        fixed (byte* p = key)
        fixed (char* text = value)
        {
            if (NativeMethods.FPDFAnnot_SetStringValue(Handle, p, text) == 0) throw new PdfException("The annotation could not be changed.");
        }
    }
}

public sealed partial class PdfPage
{
    private const int NormalAppearance = 0, MainColor = 0;

    /// <summary>All of the page's annotations in drawing order, links and form fields among them.</summary>
    public IReadOnlyList<PdfAnnotation> ReadAnnotations() => ReadAnnotations(out _, countAuthors: false);

    private IReadOnlyList<PdfAnnotation> ReadAnnotations(out int named, bool countAuthors)
    {
        named = 0;
        using (Pdfium.Enter())
        {
            nint page = document.Handle.Page(Index);
            var entries = Entries(page);
            var found = new List<PdfAnnotation>(entries.Count);
            for (int index = 0; index < entries.Count; index++)
            {
                using var annotation = OpenAnnotation.At(page, index);
                // The list can hold something that is not an annotation.
                if (!annotation.IsOpen) continue;
                var mark = Read(annotation, entries[index]);
                found.Add(mark);
                if (!countAuthors) continue;
                if (mark.Author is not null)
                {
                    // The confirmation counts a note and its pop-up together.
                    if (mark.Kind != PdfAnnotationKind.Popup) named++;
                    else
                    {
                        using var parent = annotation.Linked("Parent\0"u8);
                        if (!parent.IsOpen || NativeMethods.FPDFPage_GetAnnotIndex(page, parent.Handle) < 0 || parent.Author is null) named++;
                    }
                }
                // Follow the same links as RemoveAuthors. A listed target has its own turn in this loop.
                foreach (var link in OpenAnnotation.AuthorLinks)
                {
                    if (link == PdfAnnotationLink.Popup && mark.Author is not null) continue;
                    using var linked = annotation.Linked(link);
                    if (linked.IsOpen && NativeMethods.FPDFPage_GetAnnotIndex(page, linked.Handle) < 0 && linked.Author is not null) named++;
                }
            }
            return found;
        }
    }

    /// <summary>The page's highlights in reading order, with the words they mark.</summary>
    /// <remarks>Text order keeps columns together; position decides on a page without text.</remarks>
    public IReadOnlyList<PdfHighlight> ReadHighlights() => HighlightsIn(ReadAnnotations());

    /// <summary>Also gives the viewer the underlying annotations and author count in the same pass.</summary>
    public IReadOnlyList<PdfHighlight> ReadHighlights(out IReadOnlyList<PdfAnnotation> annotations, out int named)
    {
        annotations = ReadAnnotations(out named, countAuthors: true);
        return HighlightsIn(annotations);
    }

    private IReadOnlyList<PdfHighlight> HighlightsIn(IReadOnlyList<PdfAnnotation> annotations)
    {
        var highlights = annotations.Where(annotation => annotation.Kind == PdfAnnotationKind.Highlight).ToList();
        if (highlights.Count == 0) return [];
        var text = Text;
        return [.. highlights
            .Select(annotation =>
            {
                var (words, start) = text.TextUnder(annotation.Rects);
                return new PdfHighlight(annotation, JoinedLetters.Apart(words), start);
            })
            .OrderBy(highlight => highlight.Start ?? int.MaxValue)
            .ThenByDescending(highlight => highlight.Annotation.Bounds.MaxY)
            .ThenBy(highlight => highlight.Annotation.Bounds.MinX)];
    }

    /// <summary>The document and the annotation both allow a change.</summary>
    public bool CanEdit(PdfAnnotation annotation) =>
        document.AnnotationAccess == PdfAnnotationAccess.Allowed && annotation.IsUnlocked
        && annotation.Kind is not (PdfAnnotationKind.Link or PdfAnnotationKind.Widget or PdfAnnotationKind.Popup);

    /// <summary>
    /// Marks a range of the page's text, one quad to a printed line. Null when
    /// the range has nothing to mark. A scan's picture is never marked.
    /// </summary>
    public PdfAnnotation? AddMarkup(PdfAnnotationKind kind, TextRange range, PdfColor color,
        string? note = null, string? author = null, DateTimeOffset? modified = null)
    {
        PdfRect[] rects = [.. Text.LinesIn(range).Select(line => line.Bounds).Where(rect => !rect.IsEmpty)];
        return rects.Length == 0 ? null : AddMarkup(new PdfMarkup(kind, rects, color, note, author, modified));
    }

    /// <exception cref="PdfReadOnlyException"/>
    public PdfAnnotation AddMarkup(PdfMarkup markup)
    {
        if (markup.Kind is not (PdfAnnotationKind.Highlight or PdfAnnotationKind.Underline
            or PdfAnnotationKind.Squiggly or PdfAnnotationKind.StrikeOut))
            throw new ArgumentException("Only text markup can be added.", nameof(markup));
        if (markup.Rects.Count == 0 || markup.Rects.Any(rect => rect.IsEmpty))
            throw new ArgumentException("The markup has nothing to mark.", nameof(markup));
        return Add(markup, markup.Rects.Union(), [.. markup.Rects.Select(rect => new PdfQuad(rect))], null);
    }

    /// <summary>
    /// Puts back text markup that was deleted, for undo. It has the
    /// <see cref="PdfAnnotation.Id"/> it had. What only another program knew
    /// of it is not put back, nor is its pop-up.
    /// </summary>
    /// <exception cref="PdfReadOnlyException"/>
    public PdfAnnotation Restore(PdfAnnotation removed)
    {
        if (!removed.IsTextMarkup) throw new ArgumentException("Only text markup can be put back.", nameof(removed));
        return Add(PdfMarkup.From(removed), removed.Bounds, removed.Quads.Count > 0 ? removed.Quads : [new(removed.Bounds)], removed);
    }

    private unsafe PdfAnnotation Add(PdfMarkup markup, PdfRect around, IReadOnlyList<PdfQuad> quads, PdfAnnotation? before)
    {
        document.DemandAnnotationAccess();
        using (Pdfium.Enter())
        {
            nint page = document.Handle.Page(Index);
            var entries = Entries(page);
            if (before is not null && entries.Exists(known => known.Id == before.Id))
                throw new ArgumentException("The annotation is on the page already.", nameof(before));
            using var annotation = new OpenAnnotation(NativeMethods.FPDFPage_CreateAnnot(page, (int)markup.Kind));
            if (!annotation.IsOpen) throw new PdfException("The annotation could not be added.");
            var entry = new AnnotationEntry(before?.Id ?? document.NextAnnotationId(), markup.Color);
            entries.Add(entry);

            var bounds = around.ToNative();
            Check(NativeMethods.FPDFAnnot_SetRect(annotation.Handle, &bounds));
            foreach (var corners in quads)
            {
                var quad = corners.ToNative();
                Check(NativeMethods.FPDFAnnot_AppendAttachmentPoints(annotation.Handle, &quad));
            }
            Check(NativeMethods.FPDFAnnot_SetFlags(annotation.Handle, (int)markup.Flags));
            if (!string.IsNullOrEmpty(markup.Note)) annotation.SetString("Contents\0"u8, markup.Note);
            if (!string.IsNullOrEmpty(markup.Author)) annotation.SetAuthor(markup.Author);
            if (before?.Name is { Length: > 0 } name) annotation.SetString("NM\0"u8, name);
            if (before?.Created is { } created) annotation.SetString("CreationDate\0"u8, PdfDate.Format(created));
            annotation.SetString("M\0"u8, PdfDate.Format(markup.Modified ?? DateTimeOffset.Now));
            Paint(page, annotation, markup.Color, markup.Opacity);
            return Read(annotation, entry);
        }
    }

    /// <summary>Changes the colour of text markup, whichever program made it, and draws it afresh.</summary>
    /// <exception cref="PdfReadOnlyException"/>
    public PdfAnnotation SetColor(PdfAnnotation markup, PdfColor color, DateTimeOffset? modified = null)
    {
        if (!markup.IsTextMarkup) throw new ArgumentException("Only text markup can be recoloured.", nameof(markup));
        return Change(markup, modified, (page, annotation, entry) =>
        {
            Paint(page, annotation, color, Opacity(annotation));
            return entry with { Color = color };
        });
    }

    /// <summary>Changes an annotation's note. Spaces around it are dropped, and an empty one removes it.</summary>
    /// <exception cref="PdfReadOnlyException"/>
    public PdfAnnotation SetNote(PdfAnnotation annotation, string note, DateTimeOffset? modified = null) =>
        Change(annotation, modified, (_, open, entry) =>
        {
            open.SetString("Contents\0"u8, note.Trim());
            return entry;
        });

    /// <summary>
    /// Writes the name of an annotation's author, exactly as given. Its date
    /// stays: the annotation is the same, and only now says whose it is.
    /// </summary>
    /// <exception cref="PdfReadOnlyException"/>
    public PdfAnnotation SetAuthor(PdfAnnotation annotation, string name)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        Demand(annotation);
        using (Pdfium.Enter())
        {
            nint page = document.Handle.Page(Index);
            var entries = Entries(page);
            int index = Find(entries, annotation);
            using var open = OpenAnnotation.At(page, index);
            open.SetAuthor(name);
            return Read(open, entries[index]);
        }
    }

    /// <summary>
    /// Deletes an annotation, and the pop-up window that belongs to it.
    /// <see cref="Restore"/> puts it back.
    /// </summary>
    /// <exception cref="PdfReadOnlyException"/>
    public void Remove(PdfAnnotation annotation)
    {
        Demand(annotation);
        using (Pdfium.Enter())
        {
            nint page = document.Handle.Page(Index);
            var entries = Entries(page);
            int index = Find(entries, annotation), popup = -1;
            using (var open = OpenAnnotation.At(page, index))
            {
                using var linked = open.Linked(PdfAnnotationLink.Popup);
                if (linked.IsOpen) popup = NativeMethods.FPDFPage_GetAnnotIndex(page, linked.Handle);
            }
            foreach (int gone in new[] { index, popup }.Where(at => at >= 0).OrderDescending())
            {
                Check(NativeMethods.FPDFPage_RemoveAnnot(page, gone));
                entries.RemoveAt(gone);
            }
        }
    }

    private delegate AnnotationEntry Edit(nint page, OpenAnnotation annotation, AnnotationEntry entry);

    private PdfAnnotation Change(PdfAnnotation annotation, DateTimeOffset? modified, Edit edit)
    {
        Demand(annotation);
        using (Pdfium.Enter())
        {
            nint page = document.Handle.Page(Index);
            var entries = Entries(page);
            int index = Find(entries, annotation);
            using var open = OpenAnnotation.At(page, index);
            entries[index] = edit(page, open, entries[index]);
            open.SetString("M\0"u8, PdfDate.Format(modified ?? DateTimeOffset.Now));
            return Read(open, entries[index]);
        }
    }

    private void Demand(PdfAnnotation annotation)
    {
        document.DemandAnnotationAccess();
        if (!CanEdit(annotation)) throw new PdfReadOnlyException("This annotation is locked.");
    }

    /// <summary>The <see cref="PdfAnnotation.Id"/> of the annotation at a place in the page's list. With the gate held.</summary>
    internal int IdAt(nint page, int index) => Entries(page)[index].Id;

    /// <summary>Where the annotation with an id is in the page's list, or below 0. With the gate held.</summary>
    internal int IndexOf(nint page, int id) => Entries(page).FindIndex(entry => entry.Id == id);

    private int Find(List<AnnotationEntry> entries, PdfAnnotation annotation)
    {
        int index = annotation.PageIndex == Index ? entries.FindIndex(entry => entry.Id == annotation.Id) : -1;
        return index >= 0 ? index : throw new ArgumentException("The annotation is not on this page any more.", nameof(annotation));
    }

    private static void Check(int succeeded)
    {
        if (succeeded == 0) throw new PdfException("The annotation could not be changed.");
    }

    /// <summary>Sets the colour and has PDFium write a new appearance for it.</summary>
    /// <remarks>
    /// PDFium refuses to set the colour of an annotation that has an
    /// appearance, so the old one goes first. It makes a new one for any
    /// text markup without, but only when the page is drawn with annotations;
    /// drawing one pixel off the page is enough, and touches nothing on it.
    /// Without an appearance many programs would show nothing at all.
    /// </remarks>
    private static unsafe void Paint(nint page, OpenAnnotation annotation, PdfColor color, double opacity)
    {
        Check(NativeMethods.FPDFAnnot_SetAP(annotation.Handle, NormalAppearance, null));
        Check(NativeMethods.FPDFAnnot_SetColor(annotation.Handle, MainColor, color.R, color.G, color.B,
            (uint)Math.Round(Math.Clamp(opacity, 0, 1) * 255)));
        uint pixel = 0;
        nint bitmap = NativeMethods.FPDFBitmap_CreateEx(1, 1, BgraFormat, (byte*)&pixel, sizeof(uint));
        if (bitmap == 0) throw new PdfException("The annotation could not be drawn.");
        NativeMethods.FPDF_RenderPageBitmap(bitmap, page, 10, 10, 1, 1, 0, DrawAnnotations);
        NativeMethods.FPDFBitmap_Destroy(bitmap);
    }

    /// <summary>What is known of the page's annotations beyond PDFium's own list, read on first use.</summary>
    private unsafe List<AnnotationEntry> Entries(nint page)
    {
        if (document.Annotations.TryGetValue(Index, out var known)) return known;
        int count = NativeMethods.FPDFPage_GetAnnotCount(page);
        var entries = new List<AnnotationEntry>(count);
        DocumentHandle? copy = null;
        try
        {
            for (int index = 0; index < count; index++)
            {
                using var annotation = OpenAnnotation.At(page, index);
                PdfColor? color = null;
                if (annotation.IsOpen && annotation.Has("C\0"u8) && !TryReadColor(annotation, out color))
                {
                    // It has an appearance, which hides the colour. Take that off in
                    // a copy of the document; nothing has been changed on this page yet,
                    // so the two lists are the same.
                    copy ??= document.Handle.Reopen();
                    using var twin = OpenAnnotation.At(copy.Page(Index), index);
                    NativeMethods.FPDFAnnot_SetAP(twin.Handle, NormalAppearance, null);
                    TryReadColor(twin, out color);
                }
                entries.Add(new(document.NextAnnotationId(), color));
            }
        }
        finally
        {
            copy?.Dispose();
        }
        document.Annotations.Add(Index, entries);
        return entries;
    }

    private static unsafe bool TryReadColor(OpenAnnotation annotation, out PdfColor? color)
    {
        uint r, g, b, a;
        bool found = NativeMethods.FPDFAnnot_GetColor(annotation.Handle, MainColor, &r, &g, &b, &a) != 0;
        color = found ? new((byte)Math.Min(r, 255), (byte)Math.Min(g, 255), (byte)Math.Min(b, 255)) : null;
        return found;
    }

    private static unsafe double Opacity(OpenAnnotation annotation)
    {
        float opacity;
        fixed (byte* key = "CA\0"u8)
            return NativeMethods.FPDFAnnot_GetNumberValue(annotation.Handle, key, &opacity) != 0 ? Math.Clamp(opacity, 0, 1) : 1;
    }

    private unsafe PdfAnnotation Read(OpenAnnotation annotation, AnnotationEntry entry)
    {
        nint handle = annotation.Handle;
        NativeMethods.Rect rect = default;
        NativeMethods.FPDFAnnot_GetRect(handle, &rect);
        var quads = new List<PdfQuad>();
        for (nuint index = 0; index < NativeMethods.FPDFAnnot_CountAttachmentPoints(handle); index++)
        {
            NativeMethods.Quad quad;
            if (NativeMethods.FPDFAnnot_GetAttachmentPoints(handle, index, &quad) != 0) quads.Add(quad.ToPdfQuad());
        }
        int kind = NativeMethods.FPDFAnnot_GetSubtype(handle);
        return new(entry.Id, Index, Enum.IsDefined((PdfAnnotationKind)kind) ? (PdfAnnotationKind)kind : PdfAnnotationKind.Unknown,
            rect.ToPdfRect(), quads, entry.Color, Opacity(annotation), annotation.String("Contents\0"u8) ?? "",
            annotation.Author, PdfDate.Parse(annotation.String("M\0"u8)), PdfDate.Parse(annotation.String("CreationDate\0"u8)),
            (PdfAnnotationFlags)NativeMethods.FPDFAnnot_GetFlags(handle), annotation.String("NM\0"u8));
    }
}

internal static class QuadConversions
{
    public static PdfQuad ToPdfQuad(this NativeMethods.Quad quad) =>
        new(new(quad.X1, quad.Y1), new(quad.X2, quad.Y2), new(quad.X3, quad.Y3), new(quad.X4, quad.Y4));

    public static NativeMethods.Quad ToNative(this PdfQuad quad) => new()
    {
        X1 = (float)quad.TopLeft.X, Y1 = (float)quad.TopLeft.Y, X2 = (float)quad.TopRight.X, Y2 = (float)quad.TopRight.Y,
        X3 = (float)quad.BottomLeft.X, Y3 = (float)quad.BottomLeft.Y, X4 = (float)quad.BottomRight.X, Y4 = (float)quad.BottomRight.Y,
    };
}
