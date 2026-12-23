using System.Reflection;

namespace Glassine.Viewer;

/// <summary>Which build of the app this is, for About and for the error log.</summary>
/// <param name="Commit">What it was built from, in full; null when whoever built it did not say.</param>
/// <param name="Date">The day it was built, by Greenwich.</param>
public sealed record BuildStamp(string Version, string? Commit, string? Date)
{
    /// <summary>Reads what Glassine.App.csproj writes into the app.</summary>
    public static BuildStamp Of(Assembly app)
    {
        string? Read(string key) => app.GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(known => known.Key == key)?.Value is { Length: > 0 } value ? value : null;
        return new(app.GetName().Version?.ToString(3) ?? "", Read("Commit"), Read("Built"));
    }

    /// <summary>A line each for the name and version, the commit, and the date.</summary>
    public string Text => string.Join('\n', (string[])
        [$"Glassine {Version}", Commit is null ? "Local build" : $"Commit {Commit[..Math.Min(7, Commit.Length)]}", .. Date is null ? (string[])[] : [$"Built {Date}"]]);

    /// <summary>A path as File Explorer also takes it, without the name of the account it is in.</summary>
    /// <param name="localData">The account's folder for what apps keep.</param>
    public static string Shown(string path, string localData)
    {
        string folder = localData.TrimEnd('\\') + '\\';
        return folder.Length > 1 && path.StartsWith(folder, StringComparison.OrdinalIgnoreCase) ? @"%LOCALAPPDATA%\" + path[folder.Length..] : path;
    }
}
