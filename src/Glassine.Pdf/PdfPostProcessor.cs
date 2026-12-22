using Glassine.Core;

namespace Glassine.Pdf;

/// <summary>A bookmark to be written.</summary>
/// <param name="Level">1 for a chapter, more for what is under it. Levels may be skipped.</param>
public sealed record PdfOutlineEntry(int Level, string Title, PdfDestination Destination);

/// <param name="Bytes">The finished file; the very array that was given when nothing was changed.</param>
/// <param name="IsChanged">Whether anything was changed.</param>
/// <param name="Problem">Why the file was left as it was, for a log. Null when all is well.</param>
public sealed record PdfPostProcessResult(byte[] Bytes, bool IsChanged, string? Problem);

/// <summary>
/// The changes to a finished PDF that PDFium has no functions for. They are
/// added after the file's own bytes, and the result is opened again with
/// PDFium before it is returned. A file that is not in the expected form is
/// left alone, and the result says why.
/// </summary>
public static class PdfPostProcessor
{
    /// <summary>
    /// Gives the document an outline in place of any it has, and moves the
    /// places its internal links lead to.
    /// </summary>
    /// <param name="outline">In document order. Empty leaves the outline alone.</param>
    /// <param name="move">
    /// Given a page index and a place on it, in page space, returns where the
    /// place really is. Asked once for every destination with a position,
    /// whether links share it by name or have it to themselves. Null leaves
    /// them alone.
    /// </param>
    /// <param name="mendText">
    /// Also changes what a file of Chromium's says about its fonts so that
    /// Preview reads and finds its text. Nothing looks different.
    /// </param>
    public static PdfPostProcessResult Finish(byte[] file, IReadOnlyList<PdfOutlineEntry> outline,
        Func<int, PdfPoint, PdfPoint>? move = null, bool mendText = false) =>
        Edit(file, outline.Count, (objects, pages) =>
        {
            if (move is not null) new Destinations(objects, pages, move).MoveAll();
            if (outline.Count > 0) WriteOutline(objects, pages, outline);
            if (mendText) PdfFontText.Mend(objects);
        });

    /// <summary>
    /// Takes the author's name off annotations where it is empty. PDFium can
    /// empty the name but not remove it.
    /// </summary>
    internal static PdfPostProcessResult RemoveEmptyAuthors(byte[] file) => Edit(file, null, (objects, pages) =>
    {
        foreach (var (annotation, owner) in Annotations(objects, pages))
        {
            Clear(annotation, owner);
            // These are nearly always in the page's list as well, but need not be.
            foreach (string key in new[] { "Popup", "IRT" })
                if (objects.Resolve(annotation[key], owner) is { Item: PdfDictionary linked } place) Clear(linked, place.Owner);
        }

        void Clear(PdfDictionary annotation, PdfIndirectObject owner)
        {
            var kind = (objects.Resolve(annotation["Subtype"], owner).Item as PdfName)?.Text;
            if (kind is "Widget" or "Screen" or "Movie") return; // there it is a field's name or a title
            if (objects.Resolve(annotation["T"], owner).Item is not PdfToken { IsEmptyString: true }) return;
            annotation["T"] = null;
            objects.Change(owner);
        }
    });

    private static PdfPostProcessResult Edit(byte[] file, int? outlineCount, Action<PdfObjectFile, List<PdfIndirectObject>> edit)
    {
        try
        {
            var objects = new PdfObjectFile(file);
            var pages = objects.Pages();
            edit(objects, pages);
            if (!objects.IsChanged) return new(file, false, null);
            byte[] edited = objects.ToBytes();
            using var opened = PdfDocument.Open(edited);
            if (opened.PageCount != pages.Count) throw new PdfShapeException("Its pages were not all found.");
            if (outlineCount > 0 && opened.CountOutline() != Math.Min(outlineCount.Value, PdfDocument.MostOutlineItems))
                throw new PdfShapeException("The outline did not read back.");
            return new(edited, true, null);
        }
        catch (Exception error) when (error is PdfShapeException or PdfException)
        {
            return new(file, false, error.Message);
        }
    }

    private static IEnumerable<(PdfDictionary Annotation, PdfIndirectObject Owner)> Annotations(PdfObjectFile objects, List<PdfIndirectObject> pages)
    {
        foreach (var page in pages)
        {
            var (list, owner) = objects.Resolve(((PdfDictionary)page.Value)["Annots"], page);
            if (list is not PdfArray annotations) continue;
            foreach (var item in annotations.Items)
                if (objects.Resolve(item, owner) is { Item: PdfDictionary annotation } place) yield return (annotation, place.Owner);
        }
    }

    // The outline, as the Mac's MarkdownDocumentModel.applyOutline nests it and PDFKit writes it.

    private sealed class Node(int level, PdfIndirectObject item)
    {
        public int Level { get; } = level;
        public PdfIndirectObject Item { get; } = item;
        public PdfDictionary Entries => (PdfDictionary)Item.Value;
        public List<Node> Children { get; } = [];
    }

    private static void WriteOutline(PdfObjectFile objects, List<PdfIndirectObject> pages, IReadOnlyList<PdfOutlineEntry> outline)
    {
        var root = new Node(0, objects.Add(new PdfDictionary { ["Type"] = new PdfName("Outlines") }));
        var branch = new Stack<Node>([root]);
        var all = new List<Node> { root };
        foreach (var entry in outline)
        {
            // From a first level straight to a third simply nests the third in the first.
            while (branch.Count > 1 && branch.Peek().Level >= entry.Level) branch.Pop();
            var place = entry.Destination;
            if (place.PageIndex < 0 || place.PageIndex >= pages.Count) throw new PdfShapeException($"There is no page {place.PageIndex + 1} for the outline.");
            var parent = branch.Peek();
            var node = new Node(entry.Level, objects.Add(new PdfDictionary
            {
                ["Title"] = PdfToken.Of(entry.Title),
                ["Parent"] = parent.Item.Reference,
                ["Dest"] = new PdfArray([pages[place.PageIndex].Reference, new PdfName("XYZ"), Number(place.X), Number(place.Y), Number(place.Zoom)]),
            }));
            parent.Children.Add(node);
            branch.Push(node);
            all.Add(node);
        }
        foreach (var node in all.Where(node => node.Children.Count > 0))
        {
            node.Entries["First"] = node.Children[0].Item.Reference;
            node.Entries["Last"] = node.Children[^1].Item.Reference;
            // Negative for closed, which every entry of the Mac's is. The root has no count when nothing is open.
            if (node != root) node.Entries["Count"] = PdfToken.Of(-node.Children.Count);
            foreach (var (one, next) in node.Children.Zip(node.Children.Skip(1)))
            {
                one.Entries["Next"] = next.Item.Reference;
                next.Entries["Prev"] = one.Item.Reference;
            }
        }
        ((PdfDictionary)objects.Catalog.Value)["Outlines"] = root.Item.Reference;
        objects.Change(objects.Catalog);

        static PdfToken Number(double? value) => value is { } number ? PdfToken.Of(number) : PdfToken.Null;
    }

    /// <summary>Finds every place an internal link can lead to, each once.</summary>
    private sealed class Destinations(PdfObjectFile objects, List<PdfIndirectObject> pages, Func<int, PdfPoint, PdfPoint> move)
    {
        private const int DeepestNames = 32;
        private readonly Dictionary<int, int> pageIndexes = pages.Index().ToDictionary(page => page.Item.Number, page => page.Index);
        private readonly HashSet<PdfItem> seen = new(ReferenceEqualityComparer.Instance);

        public void MoveAll()
        {
            var catalog = (PdfDictionary)objects.Catalog.Value;

            // Chromium names its places in a dictionary, as PDF 1.1 did; a name tree came later.
            var (old, owner) = objects.Resolve(catalog["Dests"], objects.Catalog);
            if (old is PdfDictionary named)
                foreach (var place in named.Values) Move(place, owner);

            var (names, namesOwner) = objects.Resolve(catalog["Names"], objects.Catalog);
            if (names is PdfDictionary trees) MoveTree(trees["Dests"], namesOwner, 0);

            foreach (var (annotation, holder) in Annotations(objects, pages))
            {
                if ((objects.Resolve(annotation["Subtype"], holder).Item as PdfName)?.Text != "Link") continue;
                Move(annotation["Dest"], holder);
                var (action, actionOwner) = objects.Resolve(annotation["A"], holder);
                if (action is PdfDictionary act && (objects.Resolve(act["S"], actionOwner).Item as PdfName)?.Text == "GoTo") Move(act["D"], actionOwner);
            }
        }

        private void MoveTree(PdfItem? item, PdfIndirectObject owner, int depth)
        {
            if (depth > DeepestNames) throw new PdfShapeException("Its names are nested too deeply.");
            (item, owner) = objects.Resolve(item, owner);
            if (item is not PdfDictionary node || !seen.Add(node)) return;
            var (names, namesOwner) = objects.Resolve(node["Names"], owner);
            if (names is PdfArray pairs)
                for (int index = 1; index < pairs.Items.Count; index += 2) Move(pairs.Items[index], namesOwner);
            var (kids, kidsOwner) = objects.Resolve(node["Kids"], owner);
            if (kids is PdfArray branches)
                foreach (var kid in branches.Items) MoveTree(kid, kidsOwner, depth + 1);
        }

        /// <summary>
        /// Moves a destination written as <c>[page /XYZ left top zoom]</c>, or
        /// as a dictionary around one. A name is left alone, since what it names is moved
        /// where it is defined; so is any kind without a point.
        /// </summary>
        private void Move(PdfItem? item, PdfIndirectObject owner)
        {
            (item, owner) = objects.Resolve(item, owner);
            if (item is PdfDictionary wrapper) (item, owner) = objects.Resolve(wrapper["D"], owner);
            if (item is not PdfArray { Items: [var page, PdfName { Text: "XYZ" }, var left, var top, ..] parts } || !seen.Add(item)) return;
            int index = page switch
            {
                PdfReference reference => pageIndexes.GetValueOrDefault(reference.Number, -1),
                PdfToken { Number: >= 0 and var number } when number < pages.Count => (int)number,
                _ => -1,
            };
            if (index < 0) return;
            double? x = (left as PdfToken)?.Number, y = (top as PdfToken)?.Number;
            var moved = move(index, new(x ?? 0, y ?? 0));
            if (x is not null) parts[2] = PdfToken.Of(moved.X);
            if (y is not null) parts[3] = PdfToken.Of(moved.Y);
            objects.Change(owner);
        }
    }
}
