using Glassine.Core;

namespace Glassine.Viewer.Tests;

public class RecentsTests
{
    [Fact]
    public void TheSavedListDoesNotDependOnTheFilesBeingAvailable()
    {
        string home = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        var now = DateTime.Now;
        string path = Path.Combine(home, "absent.pdf");
        var history = new ReadingHistory(Path.Combine(home, "history.json"));
        history.Opened(path, 12);
        history.Remember(path, new(4));

        var snapshot = Assert.Single(Recents.Rows(history, home, now, checkFiles: false));
        Assert.False(snapshot.IsMissing);
        Assert.Equal("~  \u00B7  p. 5 of 12", snapshot.Detail);
        Assert.Equal(snapshot.Missing(), Assert.Single(Recents.Rows(history, home, now)));
        Assert.Equal(path, snapshot.Missing().Path);
    }

    [Fact]
    public void PickerDropsAndRecentLabelsAgreeOnFileTypes()
    {
        Assert.Equal([".markdown", ".md", ".mdown", ".mdwn", ".mkd", ".mkdn", ".pdf"], LinkPolicy.DocumentExtensions.Order(StringComparer.Ordinal));
        foreach (string extension in LinkPolicy.DocumentExtensions)
        {
            string name = "PAPER" + extension.ToUpperInvariant();
            Assert.True(LinkPolicy.CanOpen(name));
            var row = new RecentRow(name, name, "", "", false);
            Assert.Equal(extension == ".pdf" ? "PDF" : "MD", row.Kind);
        }
    }
}
