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

    /// <summary>What another version of the app has written, to be kept.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Others { get; init; }
}

[JsonSerializable(typeof(AppSettings))]
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, WriteIndented = true,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
internal sealed partial class SettingsJson : JsonSerializerContext;

/// <summary>
/// The settings, in a small JSON file. Every open document is a process of its
/// own, so the file is looked at again whenever another has written it.
/// </summary>
/// <param name="path">Need not exist, nor its folder.</param>
public sealed class SettingsStore(string path)
{
    private AppSettings current = new();
    private FileStamp? read;

    public AppSettings Current
    {
        get
        {
            try
            {
                if (FileStamp.Of(path) is { } now && now != read)
                {
                    current = JsonSerializer.Deserialize(File.ReadAllBytes(path), SettingsJson.Default.AppSettings) ?? new();
                    read = now;
                }
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
            {
                // Unreadable: go on with what is known.
            }
            return current;
        }
    }

    /// <summary>Changes the settings. They hold until the app closes even when they cannot be written.</summary>
    /// <returns>Whether they were written.</returns>
    public bool Update(Func<AppSettings, AppSettings> change)
    {
        var changed = change(Current);
        if (changed == current) return true;
        current = changed;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            AtomicFile.Write(path, JsonSerializer.SerializeToUtf8Bytes(current, SettingsJson.Default.AppSettings));
            read = FileStamp.Of(path);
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
