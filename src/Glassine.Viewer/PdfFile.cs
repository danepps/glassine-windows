using Glassine.Pdf;

namespace Glassine.Viewer;

/// <summary>What tells one version of a file from the next without reading it, as on the Mac.</summary>
public readonly record struct FileStamp(long Size, DateTime Modified)
{
    /// <summary>Null when there is no such file.</summary>
    public static FileStamp? Of(string path)
    {
        var file = new FileInfo(path);
        return file.Exists ? new(file.Length, file.LastWriteTimeUtc) : null;
    }
}

/// <summary>Another program has written the file since it was opened or last saved.</summary>
public sealed class FileChangedException() : IOException("The file was changed by another program.");

/// <summary>
/// The file a PDF was opened from. It saves changes back to it, never over
/// a version it has not seen. For one thread, though the work is done on others.
/// </summary>
/// <param name="path">Its full path.</param>
/// <param name="stamp">Taken before the file was read, so that a change made meanwhile is noticed.</param>
public sealed class PdfFile(string path, FileStamp? stamp)
{
    private Task saving = Task.CompletedTask;

    public string Path { get; private set; } = path;

    public string Name => System.IO.Path.GetFileName(Path);

    /// <summary>
    /// Writes what has changed, if anything has, and what changes during the
    /// writing. When it fails the file is as it was, and the changes still count as unsaved.
    /// </summary>
    /// <exception cref="FileChangedException"/>
    /// <exception cref="IOException"/>
    /// <exception cref="UnauthorizedAccessException"/>
    /// <exception cref="PdfException"/>
    public Task SaveAsync(ViewerDocument document)
    {
        if (saving.IsCompleted) saving = Save();
        return saving;

        async Task Save()
        {
            while (document.Highlights.IsEdited) await Task.Run(() => Write(document, Path, onlyOverKnown: true));
        }
    }

    /// <summary>Writes the document to another file, which is then the one that is open.</summary>
    /// <inheritdoc cref="SaveAsync"/>
    public async Task SaveAsAsync(ViewerDocument document, string newPath)
    {
        try
        {
            await saving;
        }
        catch (Exception)
        {
            // Told to whoever asked for that save. This one may well go better.
        }
        saving = Save();
        await saving;

        async Task Save()
        {
            await Task.Run(() => Write(document, newPath, onlyOverKnown: false));
            Path = newPath;
        }
    }

    private void Write(ViewerDocument document, string target, bool onlyOverKnown)
    {
        Demand();
        var (bytes, point) = document.Highlights.ToBytes();
        document.Pdf.Check(bytes);
        Demand(); // again, since a large file takes a while
        AtomicFile.Write(target, bytes);
        stamp = FileStamp.Of(target);
        document.Highlights.Saved(point);

        // A file that has gone is made anew.
        void Demand()
        {
            if (onlyOverKnown && FileStamp.Of(target) is { } now && now != stamp) throw new FileChangedException();
        }
    }
}
