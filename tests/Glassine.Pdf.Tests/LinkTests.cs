using Glassine.Core;

namespace Glassine.Pdf.Tests;

public class LinkTests
{
    [Fact]
    public void LinksToAddressesAndPlaces()
    {
        using var document = Fixture.Open("almanac");
        var links = document.Pages[0].ReadLinks();
        Assert.Equal(
        [
            new PdfTarget(null, "https://example.org/tides?table=2"),
            new PdfTarget(new PdfDestination(2, 72, 712, 1.5), null), // a named one
            new PdfTarget(new PdfDestination(2, 72, 700), null),
            new PdfTarget(null, "plans/next%20season.md"),
        ], links.Select(link => link.Target));
        Assert.Equal(new PdfRect(94, 640, 60, 14), links[0].Bounds);
        Assert.True(links[0].Contains(new PdfPoint(100, 645)));
        Assert.False(links[0].Contains(new PdfPoint(160, 645)));
        Assert.Equal(new PdfDestination(0, null, 720), Assert.Single(document.Pages[1].ReadLinks()).Target.Destination);
    }

    [Fact]
    public void AddressesGoThroughTheLinkPolicy()
    {
        using var document = Fixture.Open("almanac");
        var addresses = document.Pages[0].ReadLinks().Select(link => link.Target.Address).OfType<string>().ToList();
        string here = Fixture.PathOf("almanac");
        var web = LinkPolicy.Decide(addresses[0], here);
        Assert.Equal((LinkAction.Open, "https://example.org/tides?table=2"), (web.Action, web.Target));
        var file = LinkPolicy.Decide(addresses[1], here);
        Assert.Equal(LinkAction.OpenInGlassine, file.Action);
        Assert.Contains("next season.md", file.Target);
    }

    [Fact]
    public void Outline()
    {
        using var document = Fixture.Open("almanac");
        var outline = document.ReadOutline();
        Assert.Equal(["Chapter One", "Chapter Two", "Tide tables online"], outline.Select(item => item.Title));
        Assert.True(outline[0].IsOpen);
        Assert.Equal(new PdfDestination(0, 72, 734), outline[0].Target.Destination);
        Assert.Equal(new PdfDestination(1), outline[1].Target.Destination);
        Assert.Equal("https://example.org/tides", outline[2].Target.Address);

        var tides = Assert.Single(outline[0].Children);
        Assert.Equal(("Tides – 潮汐", false), (tides.Title, tides.IsOpen));
        Assert.Equal(new PdfDestination(0, 72, 672), Assert.Single(tides.Children).Target.Destination);

        using var bare = Fixture.Open("columns");
        Assert.Empty(bare.ReadOutline());
    }

    [Fact]
    public void NamedDestinations()
    {
        using var document = Fixture.Open("almanac");
        Assert.Equal(new Dictionary<string, PdfDestination>
        {
            ["first-entry"] = new(0, 72, 672),
            ["glossary"] = new(2, 72, 712, 1.5),
        }, document.ReadNamedDestinations());
    }
}
