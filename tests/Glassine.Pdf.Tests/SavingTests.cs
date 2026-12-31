using System.Text;
using Glassine.Core;

namespace Glassine.Pdf.Tests;

public class SavingTests
{
    /// <summary>Everything this library can see of a document, as text.</summary>
    private static string Describe(PdfDocument document)
    {
        var all = new StringBuilder();
        all.AppendLine(document.ReadMetadata().ToString());
        all.AppendJoin(',', document.PageLabels).AppendLine();
        void Outline(IEnumerable<PdfOutlineItem> items, int depth)
        {
            foreach (var item in items)
            {
                all.AppendLine($"{depth} {item.Title} {item.IsOpen} {item.Target}");
                Outline(item.Children, depth + 1);
            }
        }
        Outline(document.ReadOutline(), 0);
        foreach (var named in document.ReadNamedDestinations().OrderBy(named => named.Key, StringComparer.Ordinal)) all.AppendLine(named.ToString());
        foreach (var page in document.Pages)
        {
            all.AppendLine($"{page.Geometry.Box} {page.Geometry.Rotation}").AppendLine(page.Text.Text);
            foreach (var link in page.ReadLinks()) all.AppendLine($"{link.Bounds} {link.Target}");
            foreach (var annotation in page.ReadAnnotations())
                all.AppendLine((annotation with { Id = 0, Quads = [] }).ToString()).AppendJoin(' ', annotation.Quads).AppendLine();
            all.AppendLine(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Image.Of(page).Pixels)));
        }
        return all.ToString();
    }

    public static TheoryData<string, PdfSaveMode> Documents
    {
        get
        {
            var data = new TheoryData<string, PdfSaveMode>();
            foreach (string name in new[] { "almanac", "labels", "rotated", "cropped", "columns", "scan", "scripts", "signature-field", "pdfkit-marked" })
            foreach (var mode in Enum.GetValues<PdfSaveMode>()) data.Add(name, mode);
            return data;
        }
    }

    [Theory, MemberData(nameof(Documents))]
    public void SavingLosesNothing(string name, PdfSaveMode mode)
    {
        using var document = Fixture.Open(name);
        string before = Describe(document);
        using var stream = new MemoryStream();
        document.Save(stream, mode);
        using var saved = PdfDocument.Open(stream.ToArray());
        Assert.Equal(before, Describe(saved));
    }

    /// <summary>Things this library does not read but must not drop.</summary>
    [Theory, InlineData(PdfSaveMode.Full), InlineData(PdfSaveMode.Incremental)]
    public void NorAnythingItDoesNotUnderstand(PdfSaveMode mode)
    {
        using var document = Fixture.Open("almanac");
        var page = document.Pages[1];
        page.SetColor(page.ReadAnnotations()[1], HighlightColor.Pink.Color);
        page.AddMarkup(PdfAnnotationKind.Highlight, page.Text.Find("bicycles"), HighlightColor.Blue.Color);
        string file = Encoding.Latin1.GetString(document.ToBytes(mode));
        // The new section of an incremental save repeats what was read, so look at that alone.
        if (mode == PdfSaveMode.Incremental) file = file[(int)document.SourceLength..];
        foreach (string kept in new[] { "/ZZKept", "/RC", "/NM", "/IRT", "/Popup", "/Subj", "/CreationDate" }.Where(key => Original(key)))
            Assert.Contains(kept, file);
        if (mode == PdfSaveMode.Full)
            foreach (string kept in new[] { "/Metadata", "/AcroForm", "/EmbeddedFiles", "/Names", "/Outlines", "<x:xmpmeta" }.Where(key => Original(key)))
                Assert.Contains(kept, file);

        static bool Original(string key) => Encoding.Latin1.GetString(Fixture.Bytes("almanac")).Contains(key);
    }

    [Fact]
    public void AnIncrementalSaveBeginsWithTheOriginalFile()
    {
        byte[] original = Fixture.Bytes("columns");
        using var document = PdfDocument.Open(original.ToArray());
        document.Pages[0].AddMarkup(PdfAnnotationKind.Highlight, new TextRange(0, 11), HighlightColor.Yellow.Color);
        byte[] saved = document.ToBytes(PdfSaveMode.Incremental);
        Assert.True(saved.AsSpan().StartsWith(original));
        Assert.True(saved.Length > original.Length);
    }

    [Fact]
    public void AnEncryptedDocumentStaysEncrypted()
    {
        using var scratch = new ScratchFolder();
        using var document = PdfDocument.Open(Fixture.PathOf("locked"), "reader");
        document.SaveToFile(scratch.File("saved.pdf"));
        Assert.Throws<PdfPasswordException>(() => PdfDocument.Open(scratch.File("saved.pdf")));
        using var saved = PdfDocument.Open(scratch.File("saved.pdf"), "reader");
        Assert.Equal("Sheet 7", saved.Pages[6].Text.Text);
        Assert.Equal(document.Permissions, saved.Permissions);
    }

    // To a path

    [Fact]
    public void SavingReplacesTheFileAndLeavesNothingBeside()
    {
        using var scratch = new ScratchFolder();
        string path = scratch.File("minutes.pdf");
        File.Copy(Fixture.PathOf("columns"), path);
        using var document = PdfDocument.Open(path);
        for (int turn = 1; turn <= 3; turn++)
        {
            document.Pages[0].AddMarkup(PdfAnnotationKind.Highlight, new TextRange(turn * 4, 3), HighlightColor.Green.Color);
            document.SaveToFile(path);
            using var saved = PdfDocument.Open(path);
            Assert.Equal(turn, saved.ReadHighlights().Count);
        }
        document.SaveToFile(scratch.File("copy – 港.pdf"));
        Assert.Equal(["copy – 港.pdf", "minutes.pdf"], Directory.GetFiles(scratch.Path).Select(Path.GetFileName).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void AFailedSaveLeavesTheOriginal()
    {
        using var scratch = new ScratchFolder();
        string path = scratch.File("held.pdf");
        byte[] original = Fixture.Bytes("columns");
        File.WriteAllBytes(path, original);
        using var document = PdfDocument.Open(path);

        if (OperatingSystem.IsWindows())
        {
            // Another program has it open.
            using var held = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            Assert.ThrowsAny<Exception>(() => document.SaveToFile(path));
        }
        else
        {
            // The folder takes no new files.
            var mode = File.GetUnixFileMode(scratch.Path);
            File.SetUnixFileMode(scratch.Path, UnixFileMode.UserRead | UnixFileMode.UserExecute);
            try
            {
                Assert.ThrowsAny<Exception>(() => document.SaveToFile(path));
            }
            finally
            {
                File.SetUnixFileMode(scratch.Path, mode);
            }
        }
        Assert.Equal(original, File.ReadAllBytes(path));
        Assert.Equal([path], Directory.GetFiles(scratch.Path));
        Assert.Throws<DirectoryNotFoundException>(() => document.SaveToFile(scratch.File("none/there.pdf")));
    }

    [Fact]
    public void AFileWrittenMeanwhileIsNotReplaced()
    {
        using var scratch = new ScratchFolder();
        string path = scratch.File("memo");
        File.WriteAllText(path, "old");
        var date = AtomicFile.Write(path, "new"u8, found => Demand("old", found));
        Assert.Equal(("new", date), (File.ReadAllText(path), File.GetLastWriteTimeUtc(path)));

        // Written before the last look, and after it.
        Assert.Throws<InvalidOperationException>(() => AtomicFile.Write(path, "newer"u8, found => Demand("old", found)));
        Assert.Equal("new", File.ReadAllText(path));
        int looks = 0;
        Assert.Throws<InvalidOperationException>(() => AtomicFile.Write(path, "newer"u8, found =>
        {
            Demand("new", found);
            if (looks++ == 0) File.WriteAllText(path, "theirs");
        }));
        Assert.Equal("theirs", File.ReadAllText(path));

        // And written yet again before that one could be put back: the last stays.
        looks = 0;
        Assert.Throws<InvalidOperationException>(() => AtomicFile.Write(path, "newer"u8, found =>
        {
            File.WriteAllText(path, looks++ == 0 ? "second" : "third");
            if (looks == 2) throw new InvalidOperationException();
        }));
        Assert.Equal("third", File.ReadAllText(path));
        Assert.Equal([path], Directory.GetFiles(scratch.Path));

        static void Demand(string known, string found)
        {
            if (File.ReadAllText(found) != known) throw new InvalidOperationException();
        }
    }

    [Fact]
    public void ALinkIsFollowedAndPermissionsAreKept()
    {
        if (OperatingSystem.IsWindows()) return; // making a link there needs a privilege
        using var scratch = new ScratchFolder();
        File.WriteAllText(scratch.File("real"), "old");
        File.SetUnixFileMode(scratch.File("real"), UnixFileMode.UserRead | UnixFileMode.UserWrite);
        File.CreateSymbolicLink(scratch.File("link"), scratch.File("real"));
        AtomicFile.Write(scratch.File("link"), "new"u8);
        Assert.Equal("new", File.ReadAllText(scratch.File("real")));
        Assert.NotNull(new FileInfo(scratch.File("link")).LinkTarget);
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(scratch.File("real")));
    }
}
