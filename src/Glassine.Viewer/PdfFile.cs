using System.Security.Cryptography;
using Glassine.Pdf;

namespace Glassine.Viewer;

/// <summary>What tells one version of a file from the next without reading it, as on the Mac.</summary>
public readonly record struct FileStamp(long Size, DateTime Modified)
{
    /// <summary>Null when there is no such file.</summary>
    public static FileStamp? Of(string path)
    {
        var file = Follow(path);
        return file.Exists ? new(file.Length, file.LastWriteTimeUtc) : null;
    }

    /// <summary>The file a path leads to: of a link, not the link itself, which has a size and date of its own.</summary>
    internal static FileInfo Follow(string path)
    {
        var file = new FileInfo(path);
        try
        {
            return file.Exists ? file.ResolveLinkTarget(returnFinalTarget: true) as FileInfo ?? file : file;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return file; // it leads nowhere, or in a circle
        }
    }

    /// <summary>Reads a file that has just been written, whole or not at all.</summary>
    /// <exception cref="FileChangedException">It was written during the reading.</exception>
    /// <exception cref="IOException">It has gone, or another program is still writing it.</exception>
    /// <exception cref="UnauthorizedAccessException"/>
    public static (byte[] Bytes, FileStamp Stamp) Read(string path)
    {
        var before = Of(path);
        byte[] bytes;
        // Not while another program has it open to write. It may be replaced meanwhile, which would show below.
        using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
        {
            bytes = new byte[stream.Length];
            stream.ReadExactly(bytes);
        }
        return before is { } stamp && Of(path) == before ? (bytes, stamp) : throw new FileChangedException();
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
    private bool isElsewhere; // what is being saved is another file
    private byte[]? saved; // the hash of what was last written, once something has been

    public string Path { get; private set; } = path;

    public string Name => System.IO.Path.GetFileName(Path);

    /// <summary>The version that was opened or last saved. Not to be asked while saving.</summary>
    public FileStamp? Stamp => stamp;

    public bool IsSaving => !saving.IsCompleted;

    /// <summary>Whether these are the bytes that were opened or last saved.</summary>
    public bool Holds(ViewerDocument document, byte[] bytes) =>
        saved is null ? document.Pdf.WasOpenedFrom(bytes) : saved.AsSpan().SequenceEqual(SHA256.HashData(bytes));

    /// <summary>The file has another date, and says what it did.</summary>
    internal void Accept(FileStamp now) => stamp = now;

    /// <summary>
    /// Writes what has changed, if anything has, and what changes during the
    /// writing. When it fails the file is as it was, and the changes still count as unsaved.
    /// Asked for while the document is being saved as another file, it follows that, and goes
    /// to whichever file is then the document's.
    /// </summary>
    /// <exception cref="FileChangedException"/>
    /// <exception cref="IOException"/>
    /// <exception cref="UnauthorizedAccessException"/>
    /// <exception cref="PdfException"/>
    public Task SaveAsync(ViewerDocument document)
    {
        if (saving.IsCompleted) saving = Save();
        else if (isElsewhere) saving = After(saving);
        isElsewhere = false;
        return saving;

        async Task After(Task other)
        {
            await Settle(other);
            await Save();
        }

        async Task Save()
        {
            while (document.Highlights.IsEdited) await Task.Run(() => Write(document, Path, onlyOverKnown: true));
        }
    }

    /// <summary>Writes the document to another file, which is then the one that is open.</summary>
    /// <inheritdoc cref="SaveAsync"/>
    public async Task SaveAsAsync(ViewerDocument document, string newPath)
    {
        while (IsSaving) await Settle(saving);
        var mine = saving = Save();
        isElsewhere = true;
        await mine;

        async Task Save()
        {
            // A recovery picker can lead straight back to the conflicting file, even by another name.
            await Task.Run(() => Write(document, newPath, onlyOverKnown: FileIdentity.AreSame(Path, newPath)));
            Path = newPath;
        }
    }

    /// <summary>Waits for a save to end, well or not. What went wrong is told to whoever asked for it, and the next may go better.</summary>
    private static async Task Settle(Task other)
    {
        try
        {
            await other;
        }
        catch (Exception)
        {
        }
    }

    private void Write(ViewerDocument document, string target, bool onlyOverKnown)
    {
        Demand();
        var (bytes, point) = document.Highlights.ToBytes();
        document.Pdf.Check(bytes);
        Demand(); // again, since a large file takes a while
        FileStamp mine = new(bytes.LongLength, AtomicFile.Write(target, bytes, onlyOverKnown ? DemandKnown : DemandOther));
        saved = SHA256.HashData(bytes);
        // Not simply the date there is now: another program can have written the file since, and that has to show.
        stamp = FileStamp.Of(target) is { } now && now != mine && IsKnown(target) ? now : mine;
        document.Highlights.Saved(point);

        // A file that has gone is made anew.
        void Demand()
        {
            if (onlyOverKnown && FileStamp.Of(target) is { } now && now != stamp) throw new FileChangedException();
        }

        // Size and date can be the same and the contents not.
        void DemandKnown(string found)
        {
            if (IsKnown(found)) return;
            stamp = null; // whatever date it has, it is not the version that is open
            throw new FileChangedException();
        }

        // The destination of Save As may have become a link while the PDF was being prepared.
        void DemandOther(string found)
        {
            if (FileIdentity.AreSame(Path, found)) throw new FileChangedException();
        }

        bool IsKnown(string found)
        {
            using var stream = new FileStream(found, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            byte[] there = new byte[stream.Length];
            stream.ReadExactly(there);
            return Holds(document, there);
        }
    }
}
