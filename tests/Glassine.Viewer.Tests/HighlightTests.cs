using Glassine.Core;
using Glassine.Pdf;

namespace Glassine.Viewer.Tests;

/// <summary>A copy of a fixture in a folder of its own, open as the app opens a file.</summary>
internal sealed class Copy : IDisposable
{
    private readonly DirectoryInfo folder = Directory.CreateTempSubdirectory("glassine-viewer-");

    public Copy(string name = "columns.pdf")
    {
        Path = In(name);
        File.Copy(Fixture.Path(name), Path);
        Document = new(PdfDocument.Open(Path), name, file: new(Path, FileStamp.Of(Path)));
    }

    public string Path { get; }
    public ViewerDocument Document { get; }
    public HighlightEditor Edits => Document.Highlights;

    public string In(string name) => System.IO.Path.Combine(folder.FullName, name);

    public PdfAnnotation Mark(string words, AnnotationAuthor? author = null) =>
        Assert.Single(Edits.Add(Selection(words), HighlightColor.Yellow.Color, author ?? AnnotationAuthor.NoName));

    public TextSelection Selection(string words)
    {
        int at = Document.Pdf.Pages[0].Text.Text.IndexOf(words, StringComparison.Ordinal);
        Assert.True(at >= 0);
        return new(0, at, 0, at + words.Length);
    }

    public Task Save() => Document.File!.SaveAsync(Document);

    /// <summary>The highlights in the file now.</summary>
    public List<PdfHighlight> Saved(string? path = null)
    {
        using var saved = PdfDocument.Open(path ?? Path);
        return [.. saved.ReadHighlights()];
    }

    public void Dispose()
    {
        Document.Dispose();
        folder.Delete(recursive: true);
    }
}

public class HighlightTests
{
    private const string Words = "harbour board";
    private static readonly AnnotationAuthor reader = AnnotationAuthor.FromAnswer("Test Reader");
    private static readonly PdfColor pink = HighlightColor.Pink.Color;

    private static List<PdfHighlight> All(Copy copy) => [.. copy.Edits.ReadAll()];

    [Fact]
    public async Task AHighlightIsSavedAndUndoneAndRedone()
    {
        using var copy = new Copy();
        List<int> told = [];
        copy.Edits.Changed += told.AddRange;
        Assert.False(copy.Edits.IsEdited);
        var made = copy.Mark(Words);
        Assert.Equal([0], told);
        Assert.True(copy.Edits.IsEdited);
        Assert.Equal(("Highlight", null), (copy.Edits.UndoName, copy.Edits.RedoName));
        await copy.Save();
        Assert.False(copy.Edits.IsEdited);
        var saved = Assert.Single(copy.Saved());
        Assert.Equal((Words, null, HighlightColor.Yellow.Color), (saved.Text, saved.Annotation.Author, saved.Annotation.Color));

        Assert.True(copy.Edits.Undo());
        Assert.Empty(All(copy));
        Assert.True(copy.Edits.IsEdited); // the file has it still
        await copy.Save();
        Assert.Empty(copy.Saved());

        Assert.True(copy.Edits.Redo());
        Assert.Equal(made.Id, Assert.Single(All(copy)).Annotation.Id);
        await copy.Save();
        Assert.Single(copy.Saved());
        Assert.False(copy.Edits.Redo());
        Assert.Equal([0, 0, 0], told);
    }

    [Fact]
    public async Task UndoneBeforeItWasSavedNothingIsWritten()
    {
        using var copy = new Copy();
        var stamp = FileStamp.Of(copy.Path);
        copy.Mark(Words);
        copy.Edits.Undo();
        Assert.False(copy.Edits.IsEdited);
        await copy.Save();
        Assert.Equal(stamp, FileStamp.Of(copy.Path));
        // Another change instead is another state, not the saved one.
        copy.Mark("harbour");
        Assert.True(copy.Edits.IsEdited);
        Assert.Null(copy.Edits.RedoName);
    }

    [Fact]
    public void ASelectionOverPagesMakesOneHighlightOnEach()
    {
        using var copy = new Copy();
        int start = copy.Document.Pdf.Pages[0].Text.Text.Length - 20;
        var made = copy.Edits.Add(new(0, start, 1, null), pink, AnnotationAuthor.NotAsked);
        Assert.Equal([0, 1], made.Select(mark => mark.PageIndex));
        copy.Edits.Undo();
        Assert.Empty(All(copy));
        Assert.Empty(copy.Edits.Add(new(0, 5, 0, 5), pink, AnnotationAuthor.NotAsked));
    }

    [Fact]
    public void ColourNoteAndDeletionAreUndoneInTurn()
    {
        using var copy = new Copy();
        var made = copy.Mark(Words, reader);
        Assert.True(copy.Edits.SetColor(made, pink));
        Assert.True(copy.Edits.SetNote(made, "  First line\rSecond line \r\n"));
        Assert.Equal("Edit Highlight Note", copy.Edits.UndoName);
        Assert.True(copy.Edits.SetNote(made, "First line\r\nSecond line")); // the same: no step of its own
        Assert.True(copy.Edits.Remove([made]));
        Assert.Equal("Delete Highlight", copy.Edits.UndoName);
        Assert.False(copy.Edits.SetNote(made, "Too late"));
        Assert.False(copy.Edits.SetColor(made, pink));
        Assert.False(copy.Edits.Remove([made]));

        copy.Edits.Undo();
        var back = Assert.Single(All(copy)).Annotation;
        Assert.Equal((made.Id, "First line\nSecond line", pink, "Test Reader"), (back.Id, back.Contents, back.Color, back.Author));
        copy.Edits.Undo();
        Assert.Equal("", Assert.Single(All(copy)).Annotation.Contents);
        copy.Edits.Undo();
        Assert.Equal(HighlightColor.Yellow.Color, Assert.Single(All(copy)).Annotation.Color);
        copy.Edits.Undo();
        Assert.Empty(All(copy));
        for (int step = 0; step < 4; step++) Assert.True(copy.Edits.Redo());
        Assert.Empty(All(copy));
        copy.Edits.Undo();
        Assert.Equal("First line\nSecond line", Assert.Single(All(copy)).Annotation.Contents);
    }

    [Fact]
    public void SeveralAreDeletedTogether()
    {
        using var copy = new Copy();
        PdfAnnotation one = copy.Mark(Words), two = copy.Mark("ferry company");
        Assert.True(copy.Edits.Remove([one, two]));
        Assert.Equal("Delete Highlights", copy.Edits.UndoName);
        copy.Edits.Undo();
        Assert.Equal([one.Id, two.Id], All(copy).Select(mark => mark.Annotation.Id).Order());
    }

    // The author

    [Fact]
    public async Task ANameChosenAfterwardsReachesTheFileWithoutAStepOfItsOwn()
    {
        using var copy = new Copy();
        var made = copy.Mark(Words, AnnotationAuthor.NotAsked);
        await copy.Save();
        Assert.Null(Assert.Single(copy.Saved()).Annotation.Author);
        copy.Edits.Stamp([made], AnnotationAuthor.NoName);
        Assert.False(copy.Edits.IsEdited);
        copy.Edits.Stamp([made], reader);
        Assert.True(copy.Edits.IsEdited);
        await copy.Save();
        Assert.Equal("Test Reader", Assert.Single(copy.Saved()).Annotation.Author);

        Assert.Equal("Highlight", copy.Edits.UndoName);
        copy.Edits.Undo();
        Assert.True(copy.Edits.IsEdited);
        copy.Edits.Redo();
        Assert.Equal("Test Reader", Assert.Single(All(copy)).Annotation.Author);
    }

    [Theory, InlineData("almanac.pdf", 2), InlineData("pdfkit-marked.pdf", 6), InlineData("columns.pdf", 0)]
    public async Task AuthorNamesAreCountedRemovedAndPutBack(string name, int count)
    {
        using var copy = new Copy(name);
        Assert.Equal(count, copy.Edits.CountAuthors());
        Assert.Equal(count > 0, copy.Edits.RemoveAuthors());
        Assert.Equal(0, copy.Edits.CountAuthors());
        if (count == 0) return;
        Assert.Equal("Remove Author Names", copy.Edits.UndoName);
        await copy.Save();
        using (var saved = PdfDocument.Open(copy.Path)) Assert.All(saved.Pages.SelectMany(page => page.ReadAnnotations()), mark => Assert.Null(mark.Author));
        copy.Edits.Undo();
        Assert.Equal(count, copy.Edits.CountAuthors());
        await copy.Save();
        using (var saved = PdfDocument.Open(copy.Path)) Assert.Contains(saved.Pages.SelectMany(page => page.ReadAnnotations()), mark => mark.Author is not null);
        copy.Edits.Redo();
        Assert.Equal(0, copy.Edits.CountAuthors());
    }

    [Fact]
    public void TheQuestionIsPutOnce()
    {
        var question = new AuthorQuestion();
        Assert.False(question.ShouldAsk(reader));
        Assert.False(question.ShouldAsk(AnnotationAuthor.NoName));
        Assert.True(question.ShouldAsk(AnnotationAuthor.NotAsked));
        question.MarkAsked();
        Assert.False(question.ShouldAsk(AnnotationAuthor.NotAsked));
        Assert.Equal("Remove the author name from 1 highlight or note in this document?", AuthorQuestion.RemovalQuestion(1));
        Assert.Equal("Remove the author name from 2 highlights and notes in this document?", AuthorQuestion.RemovalQuestion(2));
    }

    // What takes no highlights

    [Fact]
    public void SignedLockedAndTypesetDocumentsAreLeftAlone()
    {
        using var signed = new Copy("signature-field.pdf");
        Assert.False(signed.Edits.CanEdit);
        Assert.Empty(signed.Edits.Add(new(0, 0, 0, null), pink, reader));
        Assert.False(signed.Edits.RemoveAuthors());
        Assert.Equal("Highlights are read-only in this PDF", HighlightRow.Status(signed.Document, 0));

        using var typeset = Fixture.Open("columns.pdf"); // no file, as Markdown has none
        Assert.False(typeset.Highlights.CanEdit);
        Assert.Empty(typeset.Highlights.Add(new(0, 0, 0, null), pink, reader));
        Assert.Equal("Highlighting is available for PDF files", HighlightRow.Status(typeset, 0));

        string path = Fixture.Path("locked.pdf");
        using var locked = new ViewerDocument(PdfDocument.Open(path, "reader"), "locked.pdf", file: new(path, FileStamp.Of(path)));
        Assert.False(locked.Highlights.CanEdit);
    }

    // Saving

    [Fact]
    public async Task RecoverySaveAsCannotReplaceTheConflictingSource()
    {
        using var copy = new Copy();
        copy.Mark(Words);
        byte[] other = [.. File.ReadAllBytes(copy.Path), .. "\n% other revision\n"u8];
        File.WriteAllBytes(copy.Path, other);
        await Assert.ThrowsAsync<FileChangedException>(copy.Save);

        var error = await Record.ExceptionAsync(() => copy.Document.File!.SaveAsAsync(copy.Document, copy.Path));
        Assert.Equal(other, File.ReadAllBytes(copy.Path));
        Assert.True(copy.Edits.IsEdited);
        Assert.NotNull(error);

        string target = copy.In("recovered.pdf");
        await copy.Document.File!.SaveAsAsync(copy.Document, target);
        Assert.Single(copy.Saved(target));
        Assert.Equal(other, File.ReadAllBytes(copy.Path));
    }

    // The page lists only the first object when a popup belongs to its parent.
    // ASCII keeps the string offsets equal to PDF byte offsets.
    private static ViewerDocument AnnotatedPage(string path, string references, params string[] annotations)
    {
        string[] objects = [
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Count 1 /Kids [3 0 R] >>",
            $"<< /Type /Page /Parent 2 0 R /Resources << >> /MediaBox [0 0 612 792] /Annots [{references}] >>",
            .. annotations
        ];
        var pdf = new System.Text.StringBuilder("%PDF-1.7\n");
        List<int> offsets = [];
        for (int index = 0; index < objects.Length; index++)
        {
            offsets.Add(pdf.Length);
            pdf.Append($"{index + 1} 0 obj\n{objects[index]}\nendobj\n");
        }
        int table = pdf.Length;
        pdf.Append($"xref\n0 {objects.Length + 1}\n0000000000 65535 f \n");
        foreach (int offset in offsets) pdf.Append($"{offset:0000000000} 00000 n \n");
        pdf.Append($"trailer\n<< /Size {objects.Length + 1} /Root 1 0 R >>\nstartxref\n{table}\n%%EOF\n");
        File.WriteAllBytes(path, System.Text.Encoding.ASCII.GetBytes(pdf.ToString()));
        return new(PdfDocument.Open(path), Path.GetFileName(path), file: new(path, FileStamp.Of(path)));
    }

    [Fact]
    public void ANameOnAnUnlistedPopupCanBeRemovedFromTheViewer()
    {
        using var copy = new Copy();
        using var shown = AnnotatedPage(copy.In("popup.pdf"), "4 0 R",
            "<< /Type /Annot /Subtype /Text /Rect [72 700 90 718] /Contents (Hello) /Popup 5 0 R >>",
            "<< /Type /Annot /Subtype /Popup /Rect [100 600 200 700] /T (Example Author) /Parent 4 0 R >>");
        Assert.True(shown.Highlights.CanEdit);
        Assert.Equal(1, shown.Highlights.CountAuthors());
        Assert.True(shown.Highlights.RemoveAuthors());
        Assert.Equal(0, shown.Highlights.CountAuthors());
        using var saved = PdfDocument.Open(shown.Pdf.ToBytes());
        Assert.Equal(0, saved.RemoveAuthors());
        Assert.True(shown.Highlights.Undo());
        Assert.Equal(1, shown.Highlights.CountAuthors());
    }

    [Theory]
    [InlineData("4 0 R")]
    [InlineData("4 0 R 5 0 R")]
    public void ANoteAndItsNamedPopupCountOnce(string references)
    {
        using var copy = new Copy();
        using var shown = AnnotatedPage(copy.In("popup.pdf"), references,
            "<< /Type /Annot /Subtype /Text /Rect [72 700 90 718] /T (Reader) /Popup 5 0 R >>",
            "<< /Type /Annot /Subtype /Popup /Rect [100 600 200 700] /T (Reader) /Parent 4 0 R >>");
        Assert.Equal(1, shown.Highlights.CountAuthors());
        Assert.True(shown.Highlights.RemoveAuthors());
        Assert.Equal(0, shown.Highlights.CountAuthors());
        Assert.True(shown.Highlights.Undo());
        Assert.Equal(1, shown.Highlights.CountAuthors());
    }

    [Theory]
    [InlineData(2)]  // Hidden
    [InlineData(32)] // NoView
    public void AHiddenHighlightCannotInterceptAVisibleOne(int flags)
    {
        const string mark = "/Type /Annot /Subtype /Highlight /Rect [50 550 150 570] /QuadPoints [50 570 150 570 50 550 150 550] /C [1 1 0]";
        using var copy = new Copy();
        using var shown = AnnotatedPage(copy.In("stack.pdf"), "4 0 R 5 0 R",
            $"<< {mark} /F 4 >>", $"<< {mark} /F {flags} >>");
        var annotations = shown.Pdf.Pages[0].ReadAnnotations();
        Assert.Equal(2, annotations.Count);
        var rect = annotations[0].Rects[0];
        var hit = shown.Highlights.At(new(0, new(rect.MidX, rect.MidY)));
        Assert.NotNull(hit);
        Assert.Equal(annotations[0].Id, hit.Annotation.Id);
    }

    [Fact]
    public async Task AFileAnotherProgramWroteIsNotWrittenOver()
    {
        using var copy = new Copy();
        copy.Mark(Words);
        byte[] theirs = [.. File.ReadAllBytes(copy.Path), .. "\n% theirs\n"u8];
        File.WriteAllBytes(copy.Path, theirs);
        for (int attempt = 0; attempt < 2; attempt++) await Assert.ThrowsAsync<FileChangedException>(copy.Save);
        Assert.Equal(theirs, File.ReadAllBytes(copy.Path));
        Assert.True(copy.Edits.IsEdited);
        Assert.Contains($"> {Words}", copy.Edits.Markdown(copy.Edits.ReadAll()));

        string elsewhere = copy.In("elsewhere.pdf");
        await copy.Document.File!.SaveAsAsync(copy.Document, elsewhere);
        Assert.Equal(theirs, File.ReadAllBytes(copy.Path));
        Assert.Single(copy.Saved(elsewhere));
        Assert.Equal(("elsewhere.pdf", false), (copy.Document.Name, copy.Edits.IsEdited));
        copy.Mark("ferry company");
        await copy.Save();
        Assert.Equal(2, copy.Saved(elsewhere).Count);
    }

    [Fact]
    public async Task ADifferentFileOfTheSameSizeAndDateIsNotWrittenOver()
    {
        using var copy = new Copy();
        copy.Mark(Words);
        var date = File.GetLastWriteTimeUtc(copy.Path);
        byte[] theirs = File.ReadAllBytes(copy.Path);
        "village"u8.CopyTo(theirs.AsSpan(theirs.AsSpan().IndexOf("harbour"u8)));
        File.WriteAllBytes(copy.Path, theirs);
        File.SetLastWriteTimeUtc(copy.Path, date);
        Assert.Equal(copy.Document.Stamp, FileStamp.Of(copy.Path));
        await Assert.ThrowsAsync<FileChangedException>(copy.Save);
        Assert.Equal(theirs, File.ReadAllBytes(copy.Path));
        Assert.True(copy.Edits.IsEdited);
        Assert.NotEqual(FileStamp.Of(copy.Path), copy.Document.Stamp); // so that it is read again
        Assert.Single(Directory.GetFiles(Path.GetDirectoryName(copy.Path)!));
    }

    /// <summary>Holds back what follows a save, as a busy interface does, until it is let go on.</summary>
    private sealed class Interface : SynchronizationContext
    {
        private readonly System.Collections.Concurrent.BlockingCollection<Action> waiting = [];

        public override void Post(SendOrPostCallback work, object? state) => waiting.Add(() => work(state));

        public static void Run(Action<Interface> test)
        {
            var before = Current;
            var mine = new Interface();
            SetSynchronizationContext(mine);
            try { test(mine); }
            finally { SetSynchronizationContext(before); }
        }

        /// <summary>Waits until a save has written, and leaves what follows it.</summary>
        public void WaitForWork() => Assert.True(SpinWait.SpinUntil(() => waiting.Count > 0, 30_000));

        public void Finish(Task task)
        {
            while (!task.IsCompleted)
            {
                Assert.True(waiting.TryTake(out var work, 30_000));
                work();
            }
        }
    }

    [Fact]
    public void WhatIsMadeDuringASaveAsGoesToTheNewFile() => Interface.Run(ui =>
    {
        using var copy = new Copy();
        byte[] original = File.ReadAllBytes(copy.Path);
        string elsewhere = copy.In("elsewhere.pdf");
        copy.Mark(Words);
        var saving = copy.Document.File!.SaveAsAsync(copy.Document, elsewhere);
        ui.WaitForWork();
        copy.Mark("ferry company");
        var closing = copy.Save();
        ui.Finish(saving);
        Assert.True(copy.Document.File.IsSaving);
        ui.Finish(closing);
        Assert.Equal((false, false), (copy.Edits.IsEdited, copy.Document.File.IsSaving));
        Assert.Equal(2, copy.Saved(elsewhere).Count);
        Assert.Equal(original, File.ReadAllBytes(copy.Path));
    });

    [Fact]
    public void WhatIsMadeDuringASaveAsThatFailsGoesToTheOldFile() => Interface.Run(ui =>
    {
        using var copy = new Copy();
        copy.Mark(Words);
        var saving = copy.Document.File!.SaveAsAsync(copy.Document, copy.In(Path.Combine("nowhere", "copy.pdf")));
        var closing = copy.Save();
        ui.Finish(closing);
        Assert.True(saving.IsFaulted);
        Assert.Single(copy.Saved());
    });

    [Fact]
    public void WhatIsUndoneDuringASaveIsTakenOutAgain() => Interface.Run(ui =>
    {
        using var copy = new Copy();
        copy.Mark(Words);
        var saving = copy.Save();
        copy.Edits.Undo();
        Assert.True(copy.Document.File!.IsSaving); // which is what holds up the closing
        ui.Finish(saving);
        Assert.False(copy.Edits.IsEdited);
        Assert.Empty(copy.Saved());
    });

    [Fact]
    public async Task ASaveThatFailsLosesNothing()
    {
        using var copy = new Copy();
        copy.Mark(Words);
        await Assert.ThrowsAnyAsync<IOException>(() => copy.Document.File!.SaveAsAsync(copy.Document, copy.In(Path.Combine("nowhere", "copy.pdf"))));
        Assert.True(copy.Edits.IsEdited);
        Assert.Equal("columns.pdf", copy.Document.Name);
        await copy.Save();
        Assert.Single(copy.Saved());
    }

    [Fact]
    public async Task AFileThatHasGoneIsMadeAgain()
    {
        using var copy = new Copy();
        copy.Mark(Words);
        File.Delete(copy.Path);
        await copy.Save();
        Assert.Single(copy.Saved());
    }

    [Fact]
    public async Task ChangesMadeDuringASaveAreSavedToo()
    {
        using var copy = new Copy();
        copy.Mark(Words);
        var first = copy.Save();
        copy.Mark("ferry company");
        await Task.WhenAll(first, copy.Save());
        await copy.Save();
        Assert.False(copy.Edits.IsEdited);
        Assert.Equal(2, copy.Saved().Count);
    }

    // The list

    [Fact]
    public void TheListSaysWhatTheMacSays()
    {
        using var copy = new Copy();
        Assert.Equal("Select text to highlight it (Ctrl+Shift+H)", HighlightRow.Status(copy.Document, 0));
        Assert.Equal("1 highlight", HighlightRow.Status(copy.Document, 1));
        Assert.Equal("2 highlights", HighlightRow.Status(copy.Document, 2));
        var made = copy.Mark(Words);
        copy.Edits.SetNote(made, "Which\nboard?");
        var row = Assert.Single(HighlightRow.Read(copy.Document));
        Assert.Equal(("Page 1", Words, "Note: Which board?", true), (row.Page, row.Passage, row.Note, row.CanChange));

        var one = new HighlightChoice([row], MayCopy: true);
        Assert.True(one is { CanRecolor: true, CanDelete: true, CanOpenNote: true, CanCopy: true });
        var two = new HighlightChoice([row, row with { CanChange = false }], MayCopy: false);
        Assert.True(two is { CanRecolor: false, CanDelete: false, CanOpenNote: false, CanCopy: false });
        Assert.True(new HighlightChoice([row with { CanChange = false }], true).CanOpenNote); // to read it
    }

    [Fact]
    public void RowsAreTheSameUntilSomethingChanges()
    {
        using var copy = new Copy();
        var first = copy.Mark(Words);
        var rows = HighlightRow.Read(copy.Document);
        Assert.Equal(rows, HighlightRow.Read(copy.Document));
        foreach (Action change in (Action[])[() => copy.Edits.SetNote(first, "a note"), () => copy.Edits.SetColor(first, HighlightColor.Pink.Color),
            () => copy.Mark("harbour"), () => copy.Edits.Undo(), () => copy.Edits.Remove([first])])
        {
            change();
            var after = HighlightRow.Read(copy.Document);
            Assert.NotEqual(rows, after);
            Assert.Equal(after, HighlightRow.Read(copy.Document));
            rows = after;
        }
    }

    [Fact]
    public void WhatIsAddedToAPageThatWasReadIsFoundThere()
    {
        using var copy = new Copy();
        copy.Mark(Words);
        Assert.Single(copy.Edits.ReadAll());
        var second = copy.Mark("harbour");
        Assert.Equal(2, copy.Edits.ReadAll().Count);
        Assert.True(copy.Edits.SetNote(second, "found"));
    }

    [Fact]
    public void TheHighlightUnderThePointerIsTheUppermost()
    {
        using var copy = new Copy();
        copy.Mark(Words);
        var upper = copy.Mark("harbour");
        var rect = upper.Rects[0];
        Assert.Equal(upper.Id, copy.Edits.At(new(0, new(rect.MidX, rect.MidY)))!.Annotation.Id);
        Assert.Null(copy.Edits.At(new(0, new(1, 1))));
    }

    // Drawing

    [Theory, InlineData(null), InlineData(DarkPaper.Charcoal)]
    public void AHighlightIsDrawnIntoThePagesTiles(DarkPaper? paper)
    {
        using var copy = new Copy();
        byte[] before = new byte[TilePlan.TileBytes], after = new byte[TilePlan.TileBytes];
        foreach (double scale in new[] { 0.5, 1 })
        {
            var key = new TileKey(0, 0, 0, new(scale, paper));
            copy.Document.Draw(key, before);
            copy.Mark(Words);
            copy.Document.Draw(key, after);
            Assert.NotEqual(before, after);
            copy.Edits.Undo();
            copy.Document.Draw(key, after);
            Assert.Equal(before, after);
        }
    }

    [Fact]
    public void AChangedPagesTilesAreWantedAgainAndStayMeanwhile()
    {
        var layout = new PageLayout([(300, 300), (300, 300)], 1, 400, 10);
        var revisions = new PageRevisions(2);
        var drawn = new Dictionary<TileKey, int>();
        TilePlan Plan() => TilePlan.Make(layout, new(0, 0, 400, 700), 0, null, null, drawn.ContainsKey);
        foreach (var key in revisions.Wanted(Plan(), key => drawn[key])) drawn[key] = revisions.Of(key.Page);
        Assert.Equal(2, drawn.Count);
        Assert.Empty(revisions.Wanted(Plan(), key => drawn[key]));

        revisions.Changed(1);
        Assert.Equal(2, Plan().Tiles.Count);
        var wanted = Assert.Single(revisions.Wanted(Plan(), key => drawn[key]));
        Assert.Equal(1, wanted.Page);
        drawn[wanted] = revisions.Of(1);
        Assert.Empty(revisions.Wanted(Plan(), key => drawn[key]));
    }

    [Fact]
    public void TheMenusFollowTheDocument()
    {
        using var copy = new Copy();
        var model = new ReaderModel();
        model.Show(copy.Document);
        model.Offer(copy.Document, canEdit: true, hasSelection: false);
        Assert.True(model is { CanSave: true, CanHighlight: false, CanUndo: false, UndoText: "Undo" });
        copy.Mark(Words, reader);
        model.Offer(copy.Document, true, true);
        Assert.True(model is { CanHighlight: true, CanUndo: true, UndoText: "Undo Highlight", CanRedo: false });
        copy.Edits.Undo();
        model.Offer(copy.Document, true, false);
        Assert.True(model is { CanUndo: false, CanRedo: true, RedoText: "Redo Highlight" });
        model.OfferWhole(copy.Document, true, true);
        Assert.True(model is { CanRemoveAuthors: true, CanExportHighlights: true });
        model.Offer(copy.Document, canEdit: false, hasSelection: true);
        model.OfferWhole(copy.Document, true, true);
        Assert.True(model is { CanRemoveAuthors: false, CanHighlight: false, CanSave: false });

        // Another program protects the file: nothing of it is to be seen or done until it is unlocked.
        model.Offer(copy.Document, canEdit: true, hasSelection: true);
        model.OfferWhole(copy.Document, true, true);
        model.ShowPane(SidebarPane.Highlights);
        model.AskPassword(wasWrong: false);
        Assert.True(model is { IsSidebarOpen: false, ShowsHighlights: false, CanSave: false, CanHighlight: false, CanCopy: false, CanRedo: false, CanRemoveAuthors: false, CanExportHighlights: false });
        model.Offer(null, canEdit: true, hasSelection: false);
        Assert.False(model.CanSave);
    }
}

public class SettingsTests
{
    [Fact]
    public void TheAnswerIsKeptAndOthersSeeIt()
    {
        var folder = Directory.CreateTempSubdirectory("glassine-settings-");
        try
        {
            string path = Path.Combine(folder.FullName, "Glassine", "settings.json");
            SettingsStore one = new(path), two = new(path);
            Assert.Equal(AnnotationAuthor.NotAsked, one.Author);
            Assert.False(File.Exists(path));
            one.SetAuthor(AnnotationAuthor.NotAsked);
            Assert.False(File.Exists(path)); // nothing was decided
            one.SetAuthor(AnnotationAuthor.NoName);
            Assert.Equal(AnnotationAuthor.NoName, two.Author);
            Assert.Contains("\"annotationAuthor\": \"\"", File.ReadAllText(path));
            two.SetAuthor(AnnotationAuthor.FromAnswer("Test Reader"));
            Assert.Equal("Test Reader", one.Author.Name);

            File.WriteAllText(path, """{ "annotationAuthor": "Test Reader", "fromALaterVersion": [1, 2] }""");
            one.SetAuthor(AnnotationAuthor.NoName);
            Assert.Contains("fromALaterVersion", File.ReadAllText(path));

            File.WriteAllText(path, "{ damaged");
            Assert.Equal(AnnotationAuthor.NotAsked, new SettingsStore(path).Author);
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    [Fact]
    public void AFileThatCannotBeReadNowIsNotWrittenOver()
    {
        var folder = Directory.CreateTempSubdirectory("glassine-settings-");
        try
        {
            string path = Path.Combine(folder.FullName, "settings.json");
            File.WriteAllText(path, """{ "annotationAuthor": "Test Reader", "darkPaper": "gray" }""");
            var store = new SettingsStore(path);
            using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                Assert.False(store.Update(settings => settings with { Appearance = "dark" }));
                Assert.Equal("dark", store.Current.Appearance); // it holds all the same
            }
            Assert.Equal(("dark", "gray", "Test Reader"), (store.Current.Appearance, store.Current.DarkPaper, store.Author.Name));
            Assert.True(store.Update(settings => settings with { MarkdownFontSize = 14 }));
            var again = new SettingsStore(path).Current;
            Assert.Equal(("dark", "gray", 14), (again.Appearance, again.DarkPaper, again.MarkdownFontSize));
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }
}
