using System.Buffers;
using System.Text;
using Glassine.Core;
using Kind = Glassine.Pdf.PdfAnnotationKind;

namespace Glassine.Pdf.Tests;

public class AuthorTests
{
    private static readonly PdfColor Yellow = HighlightColor.Yellow.Color;

    /// <summary>Every annotation's entries as the file has them, read without PDFium.</summary>
    private static List<string> Annotations(byte[] file)
    {
        var objects = new PdfObjectFile(file);
        var found = new List<string>();
        foreach (var page in objects.Pages())
        {
            if (objects.Resolve(((PdfDictionary)page.Value)["Annots"], page) is not { Item: PdfArray list } place) continue;
            foreach (var item in list.Items)
            {
                var output = new ArrayBufferWriter<byte>();
                objects.Resolve(item, place.Owner).Item!.WriteTo(output);
                found.Add(Encoding.Latin1.GetString(output.WrittenSpan));
            }
        }
        return found;
    }

    private static PdfAnnotation Mark(PdfDocument document, string? author) =>
        document.Pages[0].AddMarkup(Kind.Highlight, document.Pages[0].Text.Find("harbour board"), Yellow, "A note", author)!;

    [Theory, InlineData(null), InlineData("")]
    public void WithNoNameTheFileSaysNothingOfAnAuthor(string? author)
    {
        foreach (var mode in Enum.GetValues<PdfSaveMode>())
        {
            using var document = Fixture.Open("columns");
            Assert.Null(Mark(document, author).Author);
            byte[] file = document.ToBytes(mode);
            string entries = Assert.Single(Annotations(file));
            Assert.Contains("/Contents", entries);
            Assert.DoesNotContain("/T ", entries);
            Assert.DoesNotContain("/T(", Encoding.Latin1.GetString(file));
            using var saved = PdfDocument.Open(file);
            Assert.Null(Assert.Single(saved.Pages[0].ReadAnnotations()).Author);
        }
    }

    [Theory, InlineData("Sample Reader"), InlineData(" R. (Sam) O’Reader – 港 ")]
    public void AGivenNameIsWrittenExactly(string author)
    {
        using var document = Fixture.Open("columns");
        Assert.Equal(author, Mark(document, author).Author);
        using var saved = PdfDocument.Open(document.ToBytes());
        Assert.Equal(author, Assert.Single(saved.Pages[0].ReadAnnotations()).Author);
    }

    [Theory, InlineData(null), InlineData("Second Reader")]
    public void ChangingAndUndoingKeepTheNameThereWas(string? author)
    {
        using var document = Fixture.Open("columns");
        var page = document.Pages[0];
        var made = Mark(document, author);
        made = page.SetNote(page.SetColor(made, HighlightColor.Pink.Color), "Another note");
        Assert.Equal(author, made.Author);
        page.Remove(made);
        Assert.Equal(author, page.AddMarkup(PdfMarkup.From(made)).Author);
        string entries = Assert.Single(Annotations(document.ToBytes()));
        Assert.Equal(author is not null, entries.Contains("/T "));
    }

    [Fact]
    public void AnotherProgramsNameOutlivesAChangeOfColour()
    {
        using var document = Fixture.Open("almanac");
        var page = document.Pages[1];
        Assert.Equal("Second Reader", page.SetColor(page.ReadAnnotations()[1], Yellow).Author);
        using var saved = PdfDocument.Open(document.ToBytes());
        Assert.Equal("Second Reader", saved.Pages[1].ReadAnnotations()[1].Author);
    }

    [Theory]
    [InlineData("almanac", 2)] // two people, a pop-up, and two form fields whose names are not people
    [InlineData("compressed", 2)]
    [InlineData("pdfkit-marked", 6)]
    [InlineData("columns", 0)]
    public void RemovingAuthorsChangesNothingElse(string name, int expected)
    {
        using var document = Fixture.Open(name);
        var before = document.Pages.SelectMany(page => page.ReadAnnotations()).ToList();
        var entries = Annotations(document.ToBytes());
        var pictures = document.Pages.Select(page => Image.Of(page).Pixels).ToList();

        using var other = Fixture.Open(name); // one that nothing has drawn
        Assert.Equal(expected, other.RemoveAuthors());
        Assert.Equal(0, other.RemoveAuthors());
        Assert.All(other.Pages.SelectMany(page => page.ReadAnnotations()), annotation => Assert.Null(annotation.Author));

        foreach (var mode in Enum.GetValues<PdfSaveMode>())
        {
            byte[] file = other.ToBytes(mode);
            string raw = Encoding.Latin1.GetString(file);
            foreach (string person in new[] { "Second Reader", "Third Reader", "Sample Reader" })
            {
                Assert.DoesNotContain(person, raw);
                Assert.DoesNotContain(Convert.ToHexString(Encoding.BigEndianUnicode.GetBytes(person)), raw, StringComparison.OrdinalIgnoreCase);
            }
            Assert.Equal(entries.Select(entry => entry.Contains("/Widget") ? entry : WithoutName(entry)), Annotations(file));
            PostProcessorTests.CheckWithQpdf(file);

            using var saved = PdfDocument.Open(file);
            Assert.Equal(before.Select(annotation => Plain(annotation with { Author = null })),
                saved.Pages.SelectMany(page => page.ReadAnnotations()).Select(Plain));
            Assert.Equal(pictures, saved.Pages.Select(page => Image.Of(page).Pixels));
            Assert.Equal(0, saved.RemoveAuthors());
        }

        static string WithoutName(string entry) => System.Text.RegularExpressions.Regex.Replace(entry, @"/T (\([^)]*\)|<[^>]*>)", "");
        static string Plain(PdfAnnotation annotation) => (annotation with { Id = 0, Quads = [] }) + string.Join(' ', annotation.Quads);
    }

    [Fact]
    public void ANameGivenAfterwardsIsKept()
    {
        using var document = Fixture.Open("pdfkit-marked");
        document.RemoveAuthors();
        Mark(document, "New Reader");
        using var saved = PdfDocument.Open(document.ToBytes());
        Assert.Equal(["New Reader"], saved.Pages.SelectMany(page => page.ReadAnnotations()).Select(annotation => annotation.Author).OfType<string>());
    }

    [Fact]
    public void PopUpsAndRepliesOutsideThePagesListAreFoundToo()
    {
        byte[] file = PostProcessorTests.Linked("", "[5 0 R]",
            "<< /Type /Annot /Subtype /Text /Rect [72 700 90 718] /T (Second Reader) /Contents (Here) /Popup 6 0 R /IRT 7 0 R >>",
            "<< /Type /Annot /Subtype /Popup /Rect [100 600 200 700] /T (Second Reader) /Parent 5 0 R >>",
            "<< /Type /Annot /Subtype /Text /Rect [72 600 90 618] /T 8 0 R /Contents (There) >>", "(Third Reader)");
        using var document = PdfDocument.Open(file);
        Assert.Equal(3, document.RemoveAuthors());
        string saved = Encoding.Latin1.GetString(document.ToBytes());
        Assert.DoesNotContain("Reader", saved);
        // PDFium's own part of the file has the names empty; the part after it has the annotations without.
        Assert.DoesNotContain("/T ", saved[saved.IndexOf("%%EOF", StringComparison.Ordinal)..]);
        Assert.Contains("(There)", saved[saved.IndexOf("%%EOF", StringComparison.Ordinal)..]);
    }

    [Theory, InlineData("almanac"), InlineData("compressed"), InlineData("pdfkit-marked")]
    public void RemovedNamesCanBePutBack(string name)
    {
        using var document = Fixture.Open(name);
        var before = Annotations(document.ToBytes());
        List<PdfRemovedAuthor> removed = [];
        Assert.Equal(document.RemoveAuthors(removed), removed.Count);
        document.RestoreAuthors(removed);
        Assert.Equal(before, Annotations(document.ToBytes()));
        Assert.Equal(removed.Count, document.RemoveAuthors());
    }

    [Fact]
    public void NamesOutsideThePagesListArePutBackToo()
    {
        byte[] file = PostProcessorTests.Linked("", "[5 0 R]",
            "<< /Type /Annot /Subtype /Text /Rect [72 700 90 718] /T (Second Reader) /Contents (Here) /Popup 6 0 R /IRT 7 0 R >>",
            "<< /Type /Annot /Subtype /Popup /Rect [100 600 200 700] /T (Fourth Reader) /Parent 5 0 R >>",
            "<< /Type /Annot /Subtype /Text /Rect [72 600 90 618] /T 8 0 R /Contents (There) >>", "(Third Reader)");
        using var document = PdfDocument.Open(file);
        List<PdfRemovedAuthor> removed = [];
        document.RemoveAuthors(removed);
        document.RestoreAuthors(removed);
        string saved = Encoding.Latin1.GetString(document.ToBytes());
        foreach (string person in new[] { "Second Reader", "Third Reader", "Fourth Reader" }) Assert.Contains(person, saved);
    }

    [Fact]
    public void ANameCanBeAddedLaterAndChangesNothingElse()
    {
        using var document = Fixture.Open("columns");
        var page = document.Pages[0];
        var made = page.AddMarkup(Kind.Highlight, page.Text.Find("harbour board"), Yellow, "A note", modified: new(2026, 2, 3, 4, 5, 6, TimeSpan.Zero))!;
        var named = page.SetAuthor(made, "Test Reader");
        Assert.Equal(made with { Author = "Test Reader", Quads = [] }, named with { Quads = [] });
        using var saved = PdfDocument.Open(document.ToBytes());
        Assert.Equal("Test Reader", Assert.Single(saved.Pages[0].ReadAnnotations()).Author);
    }

    [Fact]
    public void AFormFieldsNameIsNotAnAuthor()
    {
        using var document = Fixture.Open("almanac");
        document.RemoveAuthors();
        byte[] file = document.ToBytes();
        var fields = Annotations(file).Where(entry => entry.Contains("/Widget")).ToList();
        Assert.Contains(fields, entry => entry.Contains("(place)"));
        Assert.Contains(fields, entry => entry.Contains("(insured)"));
        using var saved = PdfDocument.Open(file);
        Assert.All(saved.Pages.SelectMany(page => page.ReadAnnotations()).Where(annotation => annotation.Kind == Kind.Widget),
            field => Assert.Null(field.Author));
    }

    [Fact]
    public void AReadOnlyDocumentKeepsItsNames()
    {
        using var signature = Fixture.Open("signature-field");
        Assert.Throws<PdfReadOnlyException>(() => signature.RemoveAuthors());
        using var locked = PdfDocument.Open(Fixture.PathOf("locked"), "owner");
        Assert.Throws<PdfReadOnlyException>(() => locked.RemoveAuthors());
    }
}
