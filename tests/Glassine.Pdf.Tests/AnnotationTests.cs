using Glassine.Core;
using Kind = Glassine.Pdf.PdfAnnotationKind;

namespace Glassine.Pdf.Tests;

public class AnnotationTests
{
    private static readonly DateTimeOffset When = new(2026, 2, 3, 4, 5, 6, TimeSpan.FromHours(-6));
    private static readonly PdfColor Yellow = HighlightColor.Yellow.Color, Blue = HighlightColor.Blue.Color;

    /// <summary>The document as another program would find it.</summary>
    private static PdfDocument Reopen(PdfDocument document, PdfSaveMode mode = PdfSaveMode.Full) => PdfDocument.Open(document.ToBytes(mode));

    // Reading

    [Fact]
    public void ReadsWhatAnotherProgramWrote()
    {
        using var document = Fixture.Open("almanac");
        var annotations = document.Pages[1].ReadAnnotations();
        Assert.Equal([Kind.Link, Kind.Highlight, Kind.Popup, Kind.Text, Kind.Square, Kind.Ink], annotations.Select(annotation => annotation.Kind));
        var highlight = annotations[1];
        Assert.Equal(("Compare the 1902 ledger", "Second Reader", "mark-0001"), (highlight.Contents, highlight.Author, highlight.Name));
        Assert.Equal(new PdfColor(127, 255, 127), highlight.Color);
        Assert.Equal(0.5, highlight.Opacity, 3);
        Assert.Equal(new DateTimeOffset(2026, 2, 3, 4, 5, 6, TimeSpan.FromHours(1)), highlight.Modified);
        Assert.Equal(new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero), highlight.Created);
        Assert.Equal(PdfAnnotationFlags.Print, highlight.Flags);
        Assert.Equal(new PdfRect(72, 666, 98, 14), Assert.Single(highlight.Quads).Bounds);
        // This one has an appearance, behind which PDFium hides the colour.
        Assert.Equal(new PdfColor(255, 0, 0), annotations[4].Color);
        Assert.Equal(PdfAnnotationFlags.Print | PdfAnnotationFlags.Locked, annotations[5].Flags);
        Assert.Null(annotations[0].Color);
    }

    [Fact]
    public void ReadsWhatTheMacWrote()
    {
        using var document = Fixture.Open("pdfkit-marked");
        var annotations = document.Pages[0].ReadAnnotations();
        Assert.Equal([Kind.Highlight, Kind.Highlight, Kind.Underline, Kind.StrikeOut, Kind.Text], annotations.Select(annotation => annotation.Kind));
        Assert.All(annotations, annotation =>
        {
            Assert.Equal("Sample Reader", annotation.Author);
            Assert.Equal(When.ToOffset(TimeSpan.Zero).AddHours(-6), annotation.Modified);
            Assert.Equal(PdfAnnotationFlags.Print, annotation.Flags);
            Assert.Equal(1, annotation.Opacity);
        });
        Assert.Equal(["Which article? – 港", "", "By whom?", "", "A note on its own"], annotations.Select(annotation => annotation.Contents));
        Assert.Equal(["Yellow", "Green", "Blue", "Pink", "Yellow"], annotations.Select(annotation => HighlightColor.TitleOf(annotation.Color)));
        Assert.Equal(2, annotations[0].Quads.Count);
        var text = document.Pages[0].Text;
        var lines = text.LinesIn(text.Find("whether the consti-\ntution of the ferry company"));
        for (int line = 0; line < 2; line++) Fixture.Near(lines[line].Bounds, annotations[0].Quads[line].Bounds, 1.5);
        Assert.Equal(annotations[0].Quads[0].TopLeft.Y, annotations[0].Quads[0].TopRight.Y);
        Assert.True(annotations[0].Quads[0].TopLeft.Y > annotations[0].Quads[0].BottomLeft.Y);
    }

    [Fact]
    public void HighlightsWithTheirWordsInReadingOrder()
    {
        using var document = Fixture.Open("pdfkit-marked");
        var highlights = document.ReadHighlights();
        Assert.Equal(["whether the consti- tution of the ferry company", "Nothing was decided.", "text"], highlights.Select(highlight => highlight.Text));
        Assert.Equal([0, 0, 1], highlights.Select(highlight => highlight.Annotation.PageIndex));
        string markdown = HighlightMarkdown.Render([.. highlights.Select(highlight => highlight.ToExcerpt(null))], "Minutes", null);
        Assert.Contains("Nothing was decided.", markdown);
        Assert.Contains("Which article? – 港", markdown);
    }

    [Fact]
    public void AHighlightOverLigaturesHasTheirLetters()
    {
        using var document = Fixture.Open("ligatures");
        var page = document.Pages[0];
        page.AddMarkup(Kind.Highlight, page.Text.Find("official offer to finish the waffles"), Yellow);
        var highlight = Assert.Single(page.ReadHighlights());
        Assert.Equal("official offer to finish the waffles", highlight.Text);
        Assert.Contains("official offer to finish the waffles", HighlightMarkdown.Render([highlight.ToExcerpt(null)], "Notice", null));
    }

    [Fact]
    public void HighlightsAreInTextOrderNotFileOrder()
    {
        using var document = Fixture.Open("columns");
        var page = document.Pages[0];
        foreach (string words in new[] { "Nothing was", "the chair", "harbour board" }) page.AddMarkup(Kind.Highlight, page.Text.Find(words), Yellow);
        Assert.Equal(["harbour board", "the chair", "Nothing was"], page.ReadHighlights().Select(highlight => highlight.Text));
    }

    // Making

    [Theory]
    [InlineData(Kind.Highlight)]
    [InlineData(Kind.Underline)]
    [InlineData(Kind.StrikeOut)]
    public void AMarkOutlivesASave(Kind kind)
    {
        foreach (var mode in Enum.GetValues<PdfSaveMode>())
        {
            using var document = Fixture.Open("columns");
            var page = document.Pages[0];
            var range = page.Text.Find("whether the consti-\ntution of the ferry");
            var made = page.AddMarkup(kind, range, Blue, "A note – 港 \U0001F6A2", "Sample Reader", When)!;
            using var saved = Reopen(document, mode);
            var read = Assert.Single(saved.Pages[0].ReadAnnotations());
            Assert.Equal(made with { Id = read.Id, Quads = read.Quads }, read);
            Assert.Equal(made.Quads, read.Quads);

            Assert.Equal((kind, Blue, 1.0), (read.Kind, read.Color!.Value, read.Opacity));
            Assert.Equal(("A note – 港 \U0001F6A2", "Sample Reader", When), (read.Contents, read.Author, read.Modified));
            Assert.Equal(PdfAnnotationFlags.Print, read.Flags);
            var lines = page.Text.LinesIn(range);
            Assert.Equal(2, read.Quads.Count);
            for (int line = 0; line < 2; line++) Fixture.Near(lines[line].Bounds, read.Quads[line].Bounds, 0.01);
            Fixture.Near(lines[0].Bounds.Union(lines[1].Bounds), read.Bounds, 0.01);
            Assert.Contains("/AP", System.Text.Encoding.Latin1.GetString(document.ToBytes(mode)));
        }
    }

    [Fact]
    public void AMarkIsDrawnInItsColourAndTheTextShowsThroughIt()
    {
        using var document = Fixture.Open("columns");
        var page = document.Pages[0];
        var before = Image.Of(page, 2);
        var line = page.Text.Lines[0];
        page.AddMarkup(Kind.Highlight, page.Text.Find("board met"), Yellow);
        using var saved = Reopen(document);
        foreach (var shown in new[] { page, saved.Pages[0] })
        {
            var after = Image.Of(shown, 2);
            var area = page.Text.Bounds(page.Text.Find("board met"));
            // The corner of the space between the words: paper, now yellow.
            var space = page.Geometry.ToDisplay(page.Text.BoxAt(page.Text.Find("board met").Location + 5).Center());
            Assert.Equal((255, 255, 255), before[(int)(2 * space.X), (int)(2 * space.Y)]);
            Assert.Equal((255, 212, 0), after[(int)(2 * space.X), (int)(2 * space.Y)]);
            // Ink stays dark under it.
            var tile = page.TileFor(area, 2);
            int Dark(Image image) => Enumerable.Range(0, tile.Width * tile.Height)
                .Count(at => image[tile.X + at % tile.Width, tile.Y + at / tile.Width] is { R: < 90, G: < 90, B: < 90 });
            Assert.True(Dark(before) > 50);
            Assert.InRange(Dark(after), Dark(before) * 0.9, Dark(before) * 1.3);
        }
        Assert.Equal("The harbour board met on the first", line.Text);
    }

    [Fact]
    public void MarksOnTurnedAndCroppedPagesAreOverTheirWords()
    {
        foreach (var (name, words) in new[] { ("rotated", "second line"), ("cropped", "the crop") })
        {
            using var document = Fixture.Open(name);
            foreach (var page in document.Pages)
            {
                var before = Image.Of(page);
                var made = page.AddMarkup(Kind.Highlight, page.Text.Find(words), Yellow)!;
                var after = Image.Of(page);
                var shown = page.Geometry.ToDisplay(made.Bounds).InsetBy(-1.5, -1.5);
                int changed = 0;
                for (int at = 0; at < before.Width * before.Height; at++)
                {
                    int x = at % before.Width, y = at / before.Width;
                    if (before[x, y] == after[x, y]) continue;
                    changed++;
                    Assert.True(shown.Contains(new PdfPoint(x + 0.5, y + 0.5)), $"{name} {page.Index}: {x}, {y}");
                }
                Assert.InRange(changed, 0.6 * made.Bounds.Width * made.Bounds.Height, 1.6 * made.Bounds.Width * made.Bounds.Height);
                Assert.Equal(words, Assert.Single(page.ReadHighlights()).Text);
            }
        }
    }

    [Fact]
    public void NothingToMarkMakesNoMark()
    {
        using var document = Fixture.Open("scan");
        var page = document.Pages[0];
        Assert.Null(page.AddMarkup(Kind.Highlight, new TextRange(0, 2), Yellow));
        // A selection that takes in the scan marks only the words.
        var made = page.AddMarkup(Kind.Highlight, new TextRange(0, 2 + 5), Yellow)!;
        Assert.True(Assert.Single(made.Quads).Bounds.Height < 30);
        Assert.Throws<ArgumentException>(() => page.AddMarkup(new PdfMarkup(Kind.Square, [new(0, 0, 9, 9)], Yellow)));
        Assert.Throws<ArgumentException>(() => page.AddMarkup(new PdfMarkup(Kind.Highlight, [], Yellow)));
    }

    // Changing

    [Theory]
    [InlineData("pdfkit-marked", 0, 0)]
    [InlineData("almanac", 1, 1)]
    public void ColourAndNoteOfAnothersMark(string name, int pageIndex, int which)
    {
        using var document = Fixture.Open(name);
        var page = document.Pages[pageIndex];
        var original = page.ReadAnnotations()[which];
        var others = page.ReadAnnotations().Where(annotation => annotation.Id != original.Id).ToList();
        var tile = page.TileFor(original.Quads[0].Bounds, 2);
        byte[] before = page.Render(tile, 2);

        var recoloured = page.SetColor(original, HighlightColor.Pink.Color, When);
        var changed = page.SetNote(recoloured, "  Changed here \n", When);
        // PDFium keeps opacity in 255 steps.
        Assert.Equal(original.Opacity, changed.Opacity, 2);
        Assert.Equal(original with { Opacity = changed.Opacity, Color = HighlightColor.Pink.Color, Contents = "Changed here", Modified = When, Quads = changed.Quads }, changed);
        Assert.NotEqual(before, page.Render(tile, 2));

        using var saved = Reopen(document);
        var read = saved.Pages[pageIndex].ReadAnnotations();
        Assert.Equal(others.Count + 1, read.Count);
        Assert.Equal(changed with { Id = read[which].Id, Quads = read[which].Quads }, read[which]);
        Assert.Equal(original.Quads, read[which].Quads);
        Assert.Equal(page.Render(tile, 2), saved.Pages[pageIndex].Render(tile, 2));
        Assert.Equal(others.Select(annotation => (annotation.Kind, annotation.Contents, annotation.Color, annotation.Modified)),
            read.Where((_, index) => index != which).Select(annotation => (annotation.Kind, annotation.Contents, annotation.Color, annotation.Modified)));

        Assert.Equal("", page.SetNote(changed, " ").Contents);
    }

    [Fact]
    public void DeletingTakesThePopUpAlongAndLeavesTheRest()
    {
        using var document = Fixture.Open("almanac");
        var page = document.Pages[1];
        var highlight = page.ReadAnnotations()[1];
        page.Remove(highlight);
        Assert.Equal([Kind.Link, Kind.Text, Kind.Square, Kind.Ink], page.ReadAnnotations().Select(annotation => annotation.Kind));
        Assert.Throws<ArgumentException>(() => page.Remove(highlight));
        using var saved = Reopen(document);
        Assert.Equal([Kind.Link, Kind.Text, Kind.Square, Kind.Ink], saved.Pages[1].ReadAnnotations().Select(annotation => annotation.Kind));
    }

    [Fact]
    public void IdsHoldWhileOthersComeAndGo()
    {
        using var document = Fixture.Open("columns");
        var page = document.Pages[0];
        PdfAnnotation Add(string words) => page.AddMarkup(Kind.Highlight, page.Text.Find(words), Yellow, words)!;
        var (a, b, c) = (Add("harbour"), Add("Monday"), Add("second"));
        page.Remove(a);
        c = page.SetNote(c, "still c");
        page.Remove(b);
        Assert.Equal((c.Id, "still c"), (page.ReadAnnotations()[0].Id, page.ReadAnnotations()[0].Contents));

        // Undo.
        var back = page.AddMarkup(PdfMarkup.From(a));
        Assert.Equal(a with { Id = back.Id, Quads = back.Quads }, back);
        Assert.Equal(a.Quads, back.Quads);
    }

    [Theory, InlineData("almanac", 1, 1), InlineData("pdfkit-marked", 0, 0)]
    public void ADeletedMarkIsPutBackAsItWas(string name, int pageIndex, int which)
    {
        using var document = Fixture.Open(name);
        var page = document.Pages[pageIndex];
        var before = page.ReadAnnotations()[which];
        page.Remove(before);
        Assert.Equal(Plain(before), Plain(page.Restore(before)));
        Assert.Throws<ArgumentException>(() => page.Restore(before)); // it is there already
        using var saved = Reopen(document);
        Assert.Equal(Plain(before) with { Id = 0 }, Plain(saved.Pages[pageIndex].ReadAnnotations()[^1]) with { Id = 0 });
        Assert.Equal(before.Quads, saved.Pages[pageIndex].ReadAnnotations()[^1].Quads);

        static PdfAnnotation Plain(PdfAnnotation annotation) => annotation with { Quads = [], Opacity = Math.Round(annotation.Opacity, 2) }; // PDFium sets it in 255 steps
    }

    [Fact]
    public void WhatMayNotBeChangedIsRefused()
    {
        using var almanac = Fixture.Open("almanac");
        var ink = almanac.Pages[1].ReadAnnotations()[5];
        Assert.False(almanac.Pages[1].CanEdit(ink));
        Assert.Throws<PdfReadOnlyException>(() => almanac.Pages[1].SetNote(ink, "no"));
        Assert.Throws<PdfReadOnlyException>(() => almanac.Pages[1].Remove(ink));
        Assert.Equal(PdfAnnotationAccess.Allowed, almanac.AnnotationAccess);

        using var signature = Fixture.Open("signature-field");
        Assert.Equal(PdfAnnotationAccess.HasSignature, signature.AnnotationAccess);
        Assert.Throws<PdfReadOnlyException>(() => signature.Pages[0].AddMarkup(Kind.Highlight, new TextRange(0, 4), Yellow));

        using var locked = PdfDocument.Open(Fixture.PathOf("locked"), "owner");
        Assert.Equal(PdfAnnotationAccess.Encrypted, locked.AnnotationAccess);
        Assert.Throws<PdfReadOnlyException>(() => locked.Pages[0].AddMarkup(Kind.Highlight, new TextRange(0, 4), Yellow));
    }

    [Fact]
    public void ColourNames()
    {
        Assert.Equal("Yellow", HighlightColor.TitleOf(new(254, 211, 1)));
        Assert.Equal("Custom color", HighlightColor.TitleOf(new(200, 100, 0)));
        Assert.Equal("Custom color", HighlightColor.TitleOf(null));
    }
}
