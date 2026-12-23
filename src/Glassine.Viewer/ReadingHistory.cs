using System.Text.Json;
using System.Text.Json.Serialization;
using Glassine.Pdf;

namespace Glassine.Viewer;

/// <summary>Where the reader was in a document, in terms that hold in a window of another size.</summary>
/// <param name="Page">From 0.</param>
/// <param name="Top">Points from the top of the page; null for its head, with the gap above it.</param>
/// <param name="Left">Points from the left of the page; null when all of its width was in sight.</param>
/// <param name="Zoom">Null when pages were fitted to the window's width.</param>
/// <param name="Sidebar">Whether it was open; null when that says nothing, as while finding.</param>
public sealed record ReadingPosition(int Page, double? Top = null, double? Left = null, double? Zoom = null, bool? Sidebar = null);

/// <summary>A document that has been opened.</summary>
/// <param name="Pages">How many it had; null for Markdown, whose pages depend on how it is typeset.</param>
public sealed record RecentDocument(string Path, DateTimeOffset Opened, int? Pages = null);

/// <param name="At">When it was last written.</param>
internal sealed record KeptPosition(ReadingPosition Position, DateTimeOffset At);

/// <remarks>Entries are read one at a time, so that a damaged one costs only itself.</remarks>
internal sealed record KeptHistory(List<JsonElement>? Recents = null, Dictionary<string, JsonElement>? Positions = null);

[JsonSerializable(typeof(KeptHistory))]
[JsonSerializable(typeof(RecentDocument))]
[JsonSerializable(typeof(KeptPosition))]
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, WriteIndented = true,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull, RespectRequiredConstructorParameters = true, RespectNullableAnnotations = true)]
internal sealed partial class HistoryJson : JsonSerializerContext;

/// <summary>
/// The documents opened lately and the place reached in each, with the Mac's
/// limits. They are paths and numbers, and nothing of what the documents say.
/// Kept in a file of its own, because it changes all the time and settings
/// hardly ever. Safe to use from several threads.
/// </summary>
/// <param name="path">Need not exist, nor its folder. Read on first use.</param>
public sealed class ReadingHistory(string path, TimeProvider? time = null)
{
    public const int MostRecents = 30, MostPositions = 500;

    private readonly Lock gate = new(), writing = new();
    private readonly TimeProvider time = time ?? TimeProvider.System;
    private List<RecentDocument>? recents;
    private Dictionary<string, KeptPosition> positions = new(StringComparer.OrdinalIgnoreCase);
    private bool isChanged;

    /// <summary>The history that goes with a settings file: beside it, and named after it.</summary>
    public static string PathFor(string settingsPath) => Path.ChangeExtension(settingsPath, ".history.json");

    /// <summary>The last opened first.</summary>
    public IReadOnlyList<RecentDocument> Recents
    {
        get { lock (gate) return [.. Read()]; }
    }

    /// <param name="document">Its full path.</param>
    public void Opened(string document, int? pages)
    {
        lock (gate)
        {
            var list = Read();
            list.RemoveAll(known => IsSame(known.Path, document));
            list.Insert(0, new(document, time.GetLocalNow(), pages));
            if (list.Count > MostRecents) list.RemoveRange(MostRecents, list.Count - MostRecents);
            isChanged = true;
        }
    }

    /// <summary>Takes a document off the list. As on the Mac, the place reached in it is kept.</summary>
    public void Forget(string document)
    {
        lock (gate) isChanged |= Read().RemoveAll(known => IsSame(known.Path, document)) > 0;
    }

    /// <summary>
    /// Forgets every document and the place reached in each. The next save
    /// writes over what was kept, even where that could not be read.
    /// </summary>
    public void Clear()
    {
        lock (gate)
        {
            recents = [];
            positions.Clear();
            isChanged = true;
        }
    }

    public ReadingPosition? PositionIn(string document)
    {
        lock (gate)
        {
            Read();
            return positions.GetValueOrDefault(document)?.Position;
        }
    }

    public void Remember(string document, ReadingPosition position)
    {
        lock (gate)
        {
            Read();
            if (positions.TryGetValue(document, out var known) && known.Position == position) return;
            positions[document] = new(position, time.GetLocalNow());
            foreach (var (oldest, _) in positions.OrderBy(entry => entry.Value.At).Take(positions.Count - MostPositions).ToList()) positions.Remove(oldest);
            isChanged = true;
        }
    }

    /// <summary>Writes what has changed since it was last written, if anything has.</summary>
    /// <returns>False when it could not be. It is tried again next time.</returns>
    public bool Save()
    {
        lock (writing)
        {
            byte[] bytes;
            lock (gate)
            {
                if (!isChanged) return true;
                bytes = JsonSerializer.SerializeToUtf8Bytes(new(
                    [.. Read().Select(entry => JsonSerializer.SerializeToElement(entry, HistoryJson.Default.RecentDocument))],
                    positions.ToDictionary(entry => entry.Key, entry => JsonSerializer.SerializeToElement(entry.Value, HistoryJson.Default.KeptPosition))),
                    HistoryJson.Default.KeptHistory);
                isChanged = false;
            }
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                AtomicFile.Write(path, bytes);
                return true;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                lock (gate) isChanged = true;
                return false;
            }
        }
    }

    /// <summary>Whether two full paths name one file, as Windows has it.</summary>
    public static bool IsSame(string? one, string? other) => string.Equals(one, other, StringComparison.OrdinalIgnoreCase);

    private List<RecentDocument> Read()
    {
        if (recents is not null) return recents;
        recents = [];
        try
        {
            if (!File.Exists(path) || JsonSerializer.Deserialize(File.ReadAllBytes(path), HistoryJson.Default.KeptHistory) is not { } kept) return recents;
            foreach (var entry in kept.Recents ?? [])
                if (Sound(() => entry.Deserialize(HistoryJson.Default.RecentDocument)) is { Path.Length: > 0 } known
                    && !recents.Any(other => IsSame(other.Path, known.Path))) recents.Add(known);
            foreach (var (document, entry) in kept.Positions ?? [])
                if (Sound(() => entry.Deserialize(HistoryJson.Default.KeptPosition)) is { Position.Page: >= 0 } known) positions[document] = known;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            // Unreadable: begin again.
        }
        return recents;

        static T? Sound<T>(Func<T?> read) where T : class
        {
            try { return read(); }
            catch (JsonException) { return null; }
        }
    }
}
