using Glassine.Core;
using Glassine.Pdf;

namespace Glassine.Viewer;

/// <summary>
/// The highlights of a document and every change to them, each of which can be
/// undone. Safe to read from any thread; make changes from one.
/// </summary>
/// <remarks>An annotation given to a method may be out of date. Only its page and id are used.</remarks>
public sealed class HighlightEditor
{
    private sealed record PageMarks(IReadOnlyList<PdfAnnotation> Annotations, IReadOnlyList<PdfHighlight> Highlights, int Named)
    {
        public static PageMarks None { get; } = new([], [], 0);
    }

    /// <summary>How the document was when its bytes were made.</summary>
    public readonly record struct SavePoint(long State, int Stamps, long AuthorRemoval = 0);

    private readonly ViewerDocument document;
    private readonly PdfDocument pdf;
    private readonly Lock gate = new(); // so that a save has the whole of a change or none
    private readonly EditHistory history = new();
    private readonly Dictionary<int, PageMarks> known = [];
    private SavePoint saved;
    private int stamps;
    private long authorRemoval; // history state of the last removal still in effect

    internal HighlightEditor(ViewerDocument document)
    {
        this.document = document;
        pdf = document.Pdf;
    }

    /// <summary>Annotations on these pages have changed. Raised where the change was made.</summary>
    public event Action<IReadOnlyCollection<int>>? Changed;

    /// <summary>
    /// Whether highlights can be made. A typeset Markdown document has no PDF to
    /// keep them in. The first call can read every page of a form.
    /// </summary>
    public bool CanEdit => document.File is not null && pdf.AnnotationAccess == PdfAnnotationAccess.Allowed;

    public string? UndoName => history.UndoName;
    public string? RedoName => history.RedoName;

    // Reading

    private PageMarks On(int page)
    {
        lock (gate)
        {
            if (known.TryGetValue(page, out var marks)) return marks;
            try
            {
                var highlights = pdf.Pages[page].ReadHighlights(out var annotations, out int named);
                marks = annotations.Count == 0 ? PageMarks.None : new(annotations, highlights, named);
            }
            catch (PdfException)
            {
                marks = PageMarks.None; // a damaged page
            }
            return known[page] = marks;
        }
    }

    /// <summary>Every highlight, in reading order. The first call reads every page, so not on the interface's thread.</summary>
    /// <exception cref="ObjectDisposedException"/>
    public IReadOnlyList<PdfHighlight> ReadAll() =>
        document.File is null ? [] : [.. Enumerable.Range(0, pdf.PageCount).SelectMany(page => On(page).Highlights)];

    /// <summary>A page's highlights, in reading order.</summary>
    public IReadOnlyList<PdfHighlight> ReadOn(int page) => document.File is null ? [] : On(page).Highlights;

    /// <summary>The highlights to be seen on a page, those drawn last at the end.</summary>
    internal IEnumerable<PdfAnnotation> DrawnOn(int page) => document.File is null ? [] : On(page).Annotations.Where(IsVisible);

    private static bool IsVisible(PdfAnnotation annotation) => annotation.Kind == PdfAnnotationKind.Highlight
        && (annotation.Flags & (PdfAnnotationFlags.Hidden | PdfAnnotationFlags.NoView)) == 0;

    /// <summary>
    /// How many annotations of any kind name an author, including linked notes and pop-ups.
    /// Reads every page, as <see cref="ReadAll"/>.
    /// </summary>
    public int CountAuthors() => document.File is null ? 0 : Enumerable.Range(0, pdf.PageCount).Sum(page => On(page).Named);

    /// <summary>The highlight drawn uppermost at a point.</summary>
    public PdfHighlight? At(PagePoint at)
    {
        if (document.File is null) return null;
        var marks = On(at.Page);
        return marks.Annotations.LastOrDefault(annotation =>
            IsVisible(annotation) && annotation.Rects.Any(rect => rect.Contains(at.Point))) is { } found
            ? marks.Highlights.First(highlight => highlight.Annotation.Id == found.Id) : null;
    }

    public bool CanChange(PdfAnnotation highlight) => CanEdit && pdf.Pages[highlight.PageIndex].CanEdit(highlight);

    private PdfAnnotation? Now(PdfAnnotation annotation) => On(annotation.PageIndex).Annotations.FirstOrDefault(known => known.Id == annotation.Id);

    public string Markdown(IEnumerable<PdfHighlight> highlights) => Markdown(Excerpts(highlights));

    public string Markdown(IReadOnlyList<HighlightExcerpt> excerpts) =>
        HighlightMarkdown.Render(excerpts, Path.GetFileNameWithoutExtension(document.Name), document.File?.Path);

    private List<HighlightExcerpt> Excerpts(IEnumerable<PdfHighlight> highlights) =>
        [.. highlights.Select(highlight => highlight.ToExcerpt(pdf.PageLabels[highlight.Annotation.PageIndex]))];

    /// <summary>
    /// What would be lost if another version of the file took this one's place: with something
    /// unsaved, every highlight and note that is not in the other. Reads every page, as <see cref="ReadAll"/>.
    /// </summary>
    /// <param name="other">Null when it cannot be read.</param>
    public IReadOnlyList<HighlightExcerpt> MissingFrom(ViewerDocument? other)
    {
        if (!IsEdited) return [];
        var here = Excerpts(ReadAll());
        if (other is null) return here;
        var there = other.Highlights.Excerpts(other.Highlights.ReadAll()).CountBy(excerpt => excerpt).ToDictionary();
        // Each match accounts for just one highlight, even when its words and note are identical.
        return here.FindAll(excerpt =>
        {
            if (!there.TryGetValue(excerpt, out int count) || count == 0) return true;
            there[excerpt] = count - 1;
            return false;
        });
    }

    // Changing

    /// <summary>Highlights a selection, with one annotation to a page.</summary>
    /// <returns>What was made; nothing when the selection has no text or the document takes no highlights.</returns>
    public IReadOnlyList<PdfAnnotation> Add(TextSelection selection, PdfColor color, AnnotationAuthor author)
    {
        if (!CanEdit) return [];
        List<PdfAnnotation> added = [];
        lock (gate)
        {
            try
            {
                for (int page = selection.FirstPage; page <= selection.LastPage; page++)
                    if (LengthOf(page) is { } length && selection.RangeOn(page, length) is { } range
                        && pdf.Pages[page].AddMarkup(PdfAnnotationKind.Highlight, range, color, author: author.Name) is { } made) added.Add(made);
            }
            catch
            {
                foreach (var made in added) pdf.Pages[made.PageIndex].Remove(made);
                throw;
            }
            if (added.Count == 0) return [];
            Forget(PagesOf(added));
            history.Did("Highlight", () => TakeOff(added), () => PutBack(added));
        }
        Tell(PagesOf(added));
        return [.. added];

        int? LengthOf(int page)
        {
            try { return pdf.Pages[page].Text.Text.Length; }
            catch (PdfException) { return null; }
        }
    }

    /// <returns>False, and nothing is changed, unless all of them can be deleted.</returns>
    public bool Remove(IReadOnlyList<PdfAnnotation> highlights)
    {
        List<PdfAnnotation> items = [.. highlights.Select(Now).OfType<PdfAnnotation>()];
        if (items.Count == 0 || items.Count < highlights.Count || !items.All(CanChange)) return false;
        lock (gate)
        {
            TakeOff(items);
            history.Did(items.Count == 1 ? "Delete Highlight" : "Delete Highlights", () => PutBack(items), () => TakeOff(items));
        }
        Tell(PagesOf(items));
        return true;
    }

    // Each keeps the annotations as they were last, so that a name given since comes back with them.

    private void TakeOff(List<PdfAnnotation> items)
    {
        for (int index = 0; index < items.Count; index++)
        {
            items[index] = Now(items[index]) ?? items[index];
            pdf.Pages[items[index].PageIndex].Remove(items[index]);
        }
        Forget(PagesOf(items));
    }

    private void PutBack(List<PdfAnnotation> items)
    {
        for (int index = 0; index < items.Count; index++) items[index] = pdf.Pages[items[index].PageIndex].Restore(items[index]);
        Forget(PagesOf(items));
    }

    /// <returns>False when the highlight cannot be changed.</returns>
    public bool SetColor(PdfAnnotation highlight, PdfColor color)
    {
        if (Now(highlight) is not { } before || !CanChange(before)) return false;
        if (before.Color == color) return true;
        Change("Change Highlight Color", before, (page, modified) => page.SetColor(before, color, modified),
            page => page.SetColor(before, before.Color ?? HighlightColor.Yellow.Color, before.Modified));
        return true;
    }

    /// <summary>Gives a highlight a note, or changes or removes the one it has. Spaces around it are dropped.</summary>
    /// <returns>False when the highlight cannot be changed.</returns>
    public bool SetNote(PdfAnnotation highlight, string note)
    {
        if (Now(highlight) is not { } before || !CanChange(before)) return false;
        string text = Lines(note).Trim();
        if (text == Lines(before.Contents)) return true;
        Change("Edit Highlight Note", before, (page, modified) => page.SetNote(before, text, modified),
            page => page.SetNote(before, before.Contents, before.Modified));
        return true;

        // A Windows text box ends its lines with a carriage return alone, and the Mac app writes line feeds.
        static string Lines(string text) => text.Replace("\r\n", "\n").Replace('\r', '\n');
    }

    private void Change(string name, PdfAnnotation highlight, Action<PdfPage, DateTimeOffset> change, Action<PdfPage> back)
    {
        var (page, now) = (pdf.Pages[highlight.PageIndex], DateTimeOffset.Now);
        int[] pages = [highlight.PageIndex];
        lock (gate)
        {
            Do();
            history.Did(name, () =>
            {
                back(page);
                Forget(pages);
            }, Do);
        }
        Tell(pages);

        void Do()
        {
            change(page, now);
            Forget(pages);
        }
    }

    /// <summary>
    /// The reader has just answered the author question about highlights that
    /// were made, and perhaps already saved, without a name. This is not an
    /// undo step of its own: undoing the highlight removes it, and redoing
    /// brings it back, name included.
    /// </summary>
    public void Stamp(IReadOnlyList<PdfAnnotation> highlights, AnnotationAuthor author)
    {
        if (author.Name is not { } name) return;
        List<PdfAnnotation> items;
        lock (gate)
        {
            items = [.. highlights.Select(Now).OfType<PdfAnnotation>()];
            if (items.Count == 0) return;
            foreach (var item in items) pdf.Pages[item.PageIndex].SetAuthor(item, name);
            stamps++;
            Forget(PagesOf(items));
        }
        Tell(PagesOf(items));
    }

    /// <summary>
    /// Every annotation in the document, whatever its kind and whichever
    /// program made it, loses its author and nothing else.
    /// </summary>
    public bool RemoveAuthors()
    {
        if (!CanEdit || CountAuthors() == 0) return false;
        List<PdfRemovedAuthor> removed = [];
        int[] pages;
        lock (gate)
        {
            try
            {
                pdf.RemoveAuthors(removed);
            }
            catch
            {
                pdf.RestoreAuthors(removed);
                throw;
            }
            pages = [.. removed.Select(name => name.PageIndex).Distinct()];
            Forget(pages);
            long previous = authorRemoval, removal = 0;
            history.Did("Remove Author Names", () =>
            {
                pdf.RestoreAuthors(removed);
                authorRemoval = previous;
                Forget(pages);
            }, () =>
            {
                pdf.RemoveAuthors();
                authorRemoval = removal;
                Forget(pages);
            });
            authorRemoval = removal = history.State;
        }
        Tell(pages);
        return true;
    }

    public bool Undo() => Step(history.Undo);

    public bool Redo() => Step(history.Redo);

    private readonly HashSet<int> touched = [];

    private bool Step(Func<bool> step)
    {
        int[] pages;
        lock (gate)
        {
            touched.Clear();
            if (!step()) return false;
            pages = [.. touched];
        }
        Tell(pages);
        return true;
    }

    private void Forget(IEnumerable<int> pages)
    {
        foreach (int page in pages)
        {
            known.Remove(page);
            touched.Add(page);
        }
    }

    private void Tell(IReadOnlyCollection<int> pages) => Changed?.Invoke(pages);

    private static int[] PagesOf(IEnumerable<PdfAnnotation> annotations) => [.. annotations.Select(annotation => annotation.PageIndex).Distinct()];

    // Saving

    /// <summary>Something has changed that the file does not have.</summary>
    public bool IsEdited
    {
        get
        {
            lock (gate) return Point != saved;
        }
    }

    /// <summary>How the document is now.</summary>
    public SavePoint Point => new(history.State, stamps, authorRemoval);

    /// <summary>True until the current removal has reached the file or been undone.</summary>
    public bool HasUnsavedAuthorRemoval
    {
        get
        {
            lock (gate) return authorRemoval > saved.AuthorRemoval;
        }
    }

    /// <summary>The whole document as a file, and what to tell <see cref="Saved"/> once it is written.</summary>
    public (byte[] Bytes, SavePoint Point) ToBytes()
    {
        lock (gate) return (pdf.ToBytes(), Point);
    }

    /// <summary>
    /// The document as it now is, as a file: what it was opened from, byte for byte, if
    /// nothing has been changed since. Otherwise it is written out, so not on the interface's thread.
    /// Leave the bytes unchanged.
    /// </summary>
    /// <exception cref="PdfException"/>
    public byte[] Current()
    {
        byte[] bytes;
        lock (gate)
        {
            if (Point == default) return pdf.Source;
            bytes = pdf.ToBytes();
        }
        pdf.Check(bytes);
        return bytes;
    }

    public void Saved(SavePoint point)
    {
        lock (gate) saved = point;
    }
}
