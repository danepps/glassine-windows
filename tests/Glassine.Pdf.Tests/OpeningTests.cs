using Glassine.Core;

namespace Glassine.Pdf.Tests;

public class OpeningTests
{
    [Fact]
    public void OpensFromAPathBytesAndAStream()
    {
        using var fromPath = PdfDocument.Open(Fixture.PathOf("almanac"));
        using var fromBytes = PdfDocument.Open(Fixture.Bytes("almanac"));
        using var stream = File.OpenRead(Fixture.PathOf("almanac"));
        using var fromStream = PdfDocument.Open(stream);
        Assert.All([fromPath, fromBytes, fromStream], document => Assert.Equal(3, document.PageCount));
        Assert.True(stream.CanRead);
    }

    [Fact]
    public void AnOpenDocumentDoesNotHoldItsFile()
    {
        using var scratch = new ScratchFolder();
        File.Copy(Fixture.PathOf("columns"), scratch.File("open.pdf"));
        using var document = PdfDocument.Open(scratch.File("open.pdf"));
        File.Move(scratch.File("open.pdf"), scratch.File("moved.pdf"));
        Assert.StartsWith("The harbour board", document.Pages[0].Text.Text);
    }

    [Fact]
    public void APasswordIsAskedForAndChecked()
    {
        var missing = Assert.Throws<PdfPasswordException>(() => Fixture.Open("locked"));
        Assert.False(missing.PasswordWasGiven);
        var wrong = Assert.Throws<PdfPasswordException>(() => PdfDocument.Open(Fixture.PathOf("locked"), "guess"));
        Assert.True(wrong.PasswordWasGiven);

        using var reader = PdfDocument.Open(Fixture.PathOf("locked"), "reader");
        Assert.True(reader.IsEncrypted);
        Assert.Equal("Sheet 1", reader.Pages[0].Text.Text);
        Assert.False(reader.Permissions.HasFlag(PdfPermissions.Copy));
        Assert.False(reader.Permissions.HasFlag(PdfPermissions.Modify));
        Assert.False(reader.Permissions.HasFlag(PdfPermissions.Annotate));
        Assert.True(reader.Permissions.HasFlag(PdfPermissions.Print));

        using var owner = PdfDocument.Open(Fixture.PathOf("locked"), "owner");
        Assert.Equal(7, owner.PageCount);
    }

    [Fact]
    public void WhatCannotBeOpenedSaysWhy()
    {
        Assert.Throws<PdfDamagedException>(() => Fixture.Open("damaged"));
        Assert.Throws<NotAPdfException>(() => PdfDocument.Open("# A Markdown file\n"u8.ToArray()));
        Assert.Throws<NotAPdfException>(() => PdfDocument.Open(Array.Empty<byte>()));
        Assert.Throws<FileNotFoundException>(() => Fixture.Open("no-such-file"));
    }

    [Fact]
    public void ADisposedDocumentRefuses()
    {
        var document = Fixture.Open("columns");
        document.Dispose();
        document.Dispose();
        Assert.Throws<ObjectDisposedException>(() => document.Pages[0].Text);
        Assert.Throws<ObjectDisposedException>(() => document.ToBytes());
        Assert.Throws<ObjectDisposedException>(() => document.Search("a").ToList());
    }

    [Fact]
    public void AnUnencryptedDocumentAllowsEverything()
    {
        using var document = Fixture.Open("almanac");
        Assert.False(document.IsEncrypted);
        Assert.Equal(PdfPermissions.All, document.Permissions);
    }

    [Fact]
    public void Metadata()
    {
        using var document = Fixture.Open("almanac");
        var metadata = document.ReadMetadata();
        Assert.Equal("The Harbour Almanac — 港", metadata.Title);
        Assert.Equal("Sample Author", metadata.Author);
        Assert.Equal("Tides and ferries", metadata.Subject);
        Assert.Equal("tide, ferry", metadata.Keywords);
        Assert.Equal(new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.FromHours(-5)), metadata.Created);
        Assert.Equal(new DateTimeOffset(2026, 2, 3, 4, 5, 6, TimeSpan.Zero), metadata.Modified);

        using var bare = Fixture.Open("columns");
        Assert.Equal(new PdfMetadata(null, null, null, null, null, null, null, null), bare.ReadMetadata());
    }

    [Theory]
    [InlineData("D:20260203040506+01'00'", "2026-02-03T04:05:06+01:00")]
    [InlineData("D:20260203040506-06'30'", "2026-02-03T04:05:06-06:30")]
    [InlineData("D:20260203040506+0530", "2026-02-03T04:05:06+05:30")]
    [InlineData("D:20260203040506Z00'00'", "2026-02-03T04:05:06+00:00")]
    [InlineData("D:20260203040506Z", "2026-02-03T04:05:06+00:00")]
    [InlineData("D:202602030405", "2026-02-03T04:05:00+00:00")]
    [InlineData("20260203", "2026-02-03T00:00:00+00:00")]
    [InlineData("D:2026", "2026-01-01T00:00:00+00:00")]
    [InlineData("D:20261399", null)]
    [InlineData("yesterday", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void Dates(string? text, string? expected)
    {
        var date = PdfDate.Parse(text);
        Assert.Equal(expected, date?.ToString("yyyy-MM-ddTHH:mm:sszzz", System.Globalization.CultureInfo.InvariantCulture));
        if (date is { } read) Assert.Equal(read, PdfDate.Parse(PdfDate.Format(read)));
    }

    // Page labels, through Core's Go to Page

    [Fact]
    public void PageLabelsFeedGoToPage()
    {
        using var document = Fixture.Open("labels");
        Assert.Equal(["i", "ii", "iii", "1", "2", "A-1", "A-2"], document.PageLabels);
        Assert.True(document.PageJump.HasLabels);
        Assert.Equal(1, document.PageJump.Resolve("ii"));
        Assert.Equal(3, document.PageJump.Resolve("1"));
        Assert.Equal(6, document.PageJump.Resolve("A-2"));
        Assert.Equal("ii", document.Pages[1].Label);
        Assert.Equal("ii", PageReadout.Text(1, document.PageCount, document.Pages[1].Label).Value);
    }

    [Fact]
    public void ADocumentWithoutLabelsHasNone()
    {
        using var document = Fixture.Open("almanac");
        Assert.All(document.PageLabels, Assert.Null);
        Assert.False(document.PageJump.HasLabels);
        Assert.Equal(2, document.PageJump.Resolve("3"));
    }

    // Geometry

    [Fact]
    public void PageSizeRotationAndCropBox()
    {
        using var rotated = Fixture.Open("rotated");
        Assert.Equal([0, 90, 180, 270], rotated.Pages.Select(page => page.Geometry.Rotation));
        Assert.Equal([(612, 792), (792, 612), (612, 792), (792, 612)], rotated.ReadPageSizes());
        Assert.Equal(rotated.ReadPageSizes(), rotated.Pages.Select(page => (page.Geometry.DisplayWidth, page.Geometry.DisplayHeight)));

        using var cropped = Fixture.Open("cropped");
        Assert.All(cropped.Pages, page => Assert.Equal(new PdfRect(100, 150, 300, 400), page.Geometry.Box));
        Assert.Equal([(300, 400), (400, 300)], cropped.ReadPageSizes());
    }

    [Theory]
    [InlineData(0, 10, 20)]
    [InlineData(90, 380, 10)]
    [InlineData(180, 290, 380)]
    [InlineData(270, 20, 290)]
    public void DisplayCoordinates(int rotation, double x, double y)
    {
        // A point 10 from the left and 20 from the top of the unrotated page.
        var geometry = new PdfPageGeometry(new PdfRect(100, 150, 300, 400), rotation);
        var point = new PdfPoint(110, 530);
        Assert.Equal(new PdfPoint(x, y), geometry.ToDisplay(point));
        Assert.Equal(point, geometry.ToPage(geometry.ToDisplay(point)));
        var rect = new PdfRect(110, 500, 30, 20);
        Assert.Equal(rect, geometry.ToPage(geometry.ToDisplay(rect)));
    }
}
