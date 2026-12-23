namespace Glassine.Viewer;

/// <summary>
/// Tells when something happens to one file, by watching the folder it is in: a
/// file that is replaced is another file by the same name. Whether it now says
/// anything else is for <see cref="FileFollower"/> to find out.
/// </summary>
/// <remarks>
/// Watching a folder on a network can fail or end without a word, which is why
/// a file is also looked at whenever its tab or window comes to the front.
/// </remarks>
/// <param name="path">Its full path.</param>
/// <param name="stirred">Told on any thread, and often several times for one save.</param>
public sealed class FileWatch(string path, Action stirred) : IDisposable
{
    private static int count;

    private FileSystemWatcher? watcher;
    private volatile bool isDisposed;

    /// <summary>How many folders are being watched. For tests, which see that none is left behind.</summary>
    public static int Count => Volatile.Read(ref count);

    public string Path => path;

    /// <summary>Sees that the folder is watched, and then looks at the file, so that nothing is missed between. Not for the interface's thread, nor for two at once.</summary>
    /// <param name="anew">Watch it anew even if it seems to be watched: it can have been moved, or made again.</param>
    public FileStamp? Look(bool anew)
    {
        if (anew) End(Interlocked.Exchange(ref watcher, null));
        if (watcher is null) Begin();
        return FileStamp.Of(path);
    }

    private void Begin()
    {
        FileSystemWatcher? made = null;
        try
        {
            // Through a link, it is the file it names that gets written.
            string target = FileStamp.Follow(path).FullName;
            made = new(System.IO.Path.GetDirectoryName(target)!, System.IO.Path.GetFileName(target))
            {
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size,
            };
            Interlocked.Increment(ref count);
            var mine = made;
            made.Changed += (_, _) => stirred();
            made.Created += (_, _) => stirred();
            made.Deleted += (_, _) => stirred();
            made.Renamed += (_, _) => stirred();
            made.Error += (_, _) =>
            {
                // Too much at once, or the folder has gone. The look that follows begins again.
                if (Interlocked.CompareExchange(ref watcher, null, mine) == mine) End(mine);
                stirred();
            };
            watcher = made;
            made.EnableRaisingEvents = true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or PlatformNotSupportedException)
        {
            // There is no such folder now, or it cannot be watched.
            if (made is not null && Interlocked.CompareExchange(ref watcher, null, made) == made) End(made);
        }
        if (isDisposed) End(Interlocked.Exchange(ref watcher, null)); // closed meanwhile
    }

    private static void End(FileSystemWatcher? ended)
    {
        if (ended is null) return;
        ended.Dispose();
        Interlocked.Decrement(ref count);
    }

    public void Dispose()
    {
        isDisposed = true;
        End(Interlocked.Exchange(ref watcher, null));
    }
}
