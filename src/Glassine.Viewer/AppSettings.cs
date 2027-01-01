using System.Text.Json;
using System.Text.Json.Serialization;
using Glassine.Core;
using Glassine.Pdf;

namespace Glassine.Viewer;

/// <summary>What the reader has chosen, as it is kept.</summary>
public sealed record AppSettings
{
    /// <summary><see cref="Core.AnnotationAuthor.Stored"/>: absent until the reader has been asked, and empty for no name.</summary>
    public string? AnnotationAuthor { get; init; }

    // Kept as words and not as the Mac's numbers. One that is absent, or that this version does not know, means the Mac's default.

    /// <summary><c>light</c>, <c>dark</c>, or to follow Windows.</summary>
    public string? Appearance { get; init; }

    /// <summary>Whether pages are turned dark while the app is; so unless it says no.</summary>
    public bool? InvertInDarkMode { get; init; }

    /// <summary>A paper explicitly selected from View while the app is light.</summary>
    public bool PaperInLightMode { get; init; }

    /// <summary><c>black</c>, <c>charcoal</c> or <c>gray</c>.</summary>
    public string? DarkPaper { get; init; }

    /// <summary>A built-in style's id.</summary>
    public string? MarkdownStyle { get; init; }

    /// <summary>In points.</summary>
    public int? MarkdownFontSize { get; init; }

    /// <summary><c>pages</c> or <c>continuous</c>.</summary>
    public string? MarkdownLayout { get; init; }

    /// <summary>What another version of the app has written, to be kept.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Others { get; init; }
}

[JsonSerializable(typeof(AppSettings))]
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, WriteIndented = true,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
internal sealed partial class SettingsJson : JsonSerializerContext;

/// <summary>
/// The settings, in a small JSON file. It is looked at again whenever another
/// program has written it.
/// </summary>
/// <param name="path">Need not exist, nor its folder.</param>
public sealed class SettingsStore(string path)
{
    private AppSettings current = new();
    private FileStamp? read;
    private bool isUnread; // there is a file, and it cannot be read now
    private readonly List<Func<AppSettings, AppSettings>> owed = []; // changes that are not in the file yet

    /// <summary>A setting has been changed here, and holds from now on.</summary>
    public event Action? Changed;

    public AppSettings Current
    {
        get
        {
            try
            {
                if (FileStamp.Of(path) is { } now && now != read)
                {
                    var kept = JsonSerializer.Deserialize(File.ReadAllBytes(path), SettingsJson.Default.AppSettings) ?? new();
                    current = owed.Aggregate(kept, (settings, change) => change(settings));
                    read = now;
                }
                isUnread = false;
            }
            catch (JsonException)
            {
                isUnread = false; // damaged: go on with what is known, and write over it
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                isUnread = true; // go on with what is known, and leave it alone
            }
            return current;
        }
    }

    /// <summary>Changes the settings. They hold until the app closes even when they cannot be written.</summary>
    /// <returns>Whether they were written.</returns>
    public bool Update(Func<AppSettings, AppSettings> change)
    {
        var changed = change(Current);
        if (changed == current && owed.Count == 0) return true;
        current = changed;
        owed.Add(change);
        bool isKept = Write();
        Changed?.Invoke();
        return isKept;
    }

    private bool Write()
    {
        if (isUnread) return false; // it would be lost
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            AtomicFile.Write(path, JsonSerializer.SerializeToUtf8Bytes(current, SettingsJson.Default.AppSettings));
            read = FileStamp.Of(path);
            owed.Clear();
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    public AnnotationAuthor Author => AnnotationAuthor.FromStored(Current.AnnotationAuthor);

    /// <inheritdoc cref="Update"/>
    public bool SetAuthor(AnnotationAuthor author) => Update(settings => settings with { AnnotationAuthor = author.Stored });
}
