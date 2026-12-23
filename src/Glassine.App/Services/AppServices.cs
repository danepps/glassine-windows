using Glassine.Viewer;

namespace Glassine.App.Services;

/// <summary>What every tab shares.</summary>
internal sealed record AppServices(DocumentOpener Opener, SettingsStore Settings, ReadingHistory History)
{
    /// <summary>Put once, whichever tab the first highlight is made in.</summary>
    public AuthorQuestion Question { get; } = new();

    /// <summary>Writes the history without holding up the interface.</summary>
    public void SaveHistory() => Task.Run(History.Save);
}
