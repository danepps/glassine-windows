namespace Glassine.Viewer;

/// <summary>What came of reading a file again.</summary>
public enum FollowResult
{
    /// <summary>The new version is shown, or the file says what it did before.</summary>
    Done,

    /// <summary>The reader is in the middle of something. <see cref="FileFollower.Look"/> is called when that is over.</summary>
    Later,

    /// <summary>The file cannot be read yet: it is being written, held by another program, or only half there.</summary>
    Unready,
}

/// <summary>Whether the displayed document still represents the file on disk, after waiting out a save.</summary>
public enum FollowStatus { Current, Missing, Unreadable }

/// <summary>An open document whose file is followed.</summary>
public interface IFollowed
{
    /// <summary>The version of the file that is shown, or that the app itself wrote last.</summary>
    FileStamp? Shown { get; }

    /// <summary>
    /// The document must stay as it is for now: it is being saved, or a dialog is open, or
    /// the like. Whoever ends that calls <see cref="FileFollower.Look"/>.
    /// </summary>
    bool IsBusy { get; }

    /// <summary>Looks which version there is now, off the interface's thread: a network can take its time. Null when there is no file.</summary>
    /// <param name="anew">Begin the watching anew as well, since it can have ended without a word.</param>
    Task<FileStamp?> LookAsync(bool anew);

    /// <summary>Reads the file again and shows it. What is shown stays until the new version is ready.</summary>
    /// <param name="mayBeEmpty">The file has been empty for a while, so that is what it says, and not a save half done.</param>
    Task<FollowResult> ReloadAsync(bool mayBeEmpty);

    /// <summary>Reports a persistent problem or its resolution, even when the document has no edits.</summary>
    void StatusChanged(FollowStatus status);

    /// <summary>The new version could not be read after all.</summary>
    void GaveUp();
}

/// <summary>
/// Decides when a file that has been written is read again. The rules are the
/// Mac's FileWatcher's: a flurry of writes counts once, when it has stopped for
/// a moment; an ordinary focus check needs only the size and date, but after a
/// write the contents are checked too. A missing file is waited for, as an editor
/// may delete it before writing it anew. There is one thing done at a time, so
/// an older version can never come after a newer.
/// </summary>
/// <remarks>Everything but <see cref="Stir"/> is for the interface's thread. No timer runs unless there is something to wait for.</remarks>
/// <param name="post">Queues work for the interface's thread.</param>
public sealed class FileFollower(IFollowed file, TimeProvider time, Action<Action> post) : IDisposable
{
    /// <summary>How long a file has to be left alone before it is read.</summary>
    public static readonly TimeSpan Pause = TimeSpan.FromMilliseconds(250);

    /// <summary>The waits between tries to read a file that cannot be read yet.</summary>
    public static IReadOnlyList<TimeSpan> Retries { get; } = [.. ((double[])[0.25, 0.5, 1, 2, 4]).Select(TimeSpan.FromSeconds)];

    /// <summary>How many tries find an empty file before it is taken at its word.</summary>
    public const int TriesWhileEmpty = 3;

    /// <summary>
    /// The waits for a file that is missing: often at first, for a save that deletes it, and then
    /// slowly for a minute, for a build that makes its whole folder anew.
    /// </summary>
    public static IReadOnlyList<TimeSpan> Returns { get; } =
        [.. Enumerable.Repeat(TimeSpan.FromSeconds(0.2), 5), .. Enumerable.Repeat(TimeSpan.FromSeconds(1.5), 40)];

    private ITimer? timer;
    private long turn; // of the timer, so that one stopped too late does nothing
    private bool isWaiting, isWorking, again, isDisposed, checkContents;
    private int tries, absences;
    private FileStamp? refused; // the version that could not be read
    private FollowStatus status;

    private void Report(FollowStatus value)
    {
        if (status == value) return;
        status = value;
        file.StatusChanged(value);
    }

    /// <summary>Something has happened to the file. For any thread.</summary>
    public void Stir() => post(() =>
    {
        (tries, absences, refused) = (0, 0, null);
        checkContents = true;
        if (isWorking) again = true;
        else Wait(Pause, anew: false);
    });

    /// <summary>Looks at the file at once: its tab or window has come to the front, or the document is no longer busy.</summary>
    public void Look()
    {
        if (isWaiting) return; // it is about to be looked at, once it has been left alone
        if (isWorking) again = true;
        else Check(anew: true);
    }

    public void Dispose()
    {
        isDisposed = true;
        Stop();
    }

    private void Stop()
    {
        turn++;
        isWaiting = false;
        timer?.Dispose();
        timer = null;
    }

    private void Wait(TimeSpan delay, bool anew)
    {
        Stop();
        if (isDisposed) return;
        isWaiting = true;
        long mine = turn;
        timer = time.CreateTimer(_ => post(() =>
        {
            if (mine != turn) return;
            Stop();
            Check(anew);
        }), null, delay, Timeout.InfiniteTimeSpan);
    }

    private async void Check(bool anew)
    {
        if (isDisposed || file.IsBusy) return;
        isWorking = true;
        TimeSpan? next = null;
        bool nextAnew = false;
        try
        {
            var now = await file.LookAsync(anew);
            if (isDisposed) return;
            if (now is null)
            {
                // A file that comes back may have the same size and date but different contents.
                checkContents = true;
                (tries, refused) = (0, null);
                (next, nextAnew) = (absences < Returns.Count ? Returns[absences++] : null, true);
                if (next is null && !again) Report(FollowStatus.Missing);
                return;
            }
            absences = 0;
            if (!checkContents && now == file.Shown && status == FollowStatus.Current) tries = 0;
            else if (now != refused && !file.IsBusy)
            {
                // Events received during the read must trigger another check even for the same stamp.
                checkContents = false;
                var result = await file.ReloadAsync(mayBeEmpty: tries >= TriesWhileEmpty);
                if (isDisposed) return;
                if (result == FollowResult.Done)
                {
                    (tries, refused) = (0, null);
                    if (!checkContents) Report(FollowStatus.Current);
                }
                else if (result == FollowResult.Later) checkContents = true;
                else if (result == FollowResult.Unready)
                {
                    if (tries < Retries.Count)
                    {
                        checkContents = true;
                        next = Retries[tries++];
                    }
                    else if (!again)
                    {
                        (tries, refused) = (0, now);
                        Report(FollowStatus.Unreadable);
                        file.GaveUp();
                    }
                }
            }
        }
        finally
        {
            isWorking = false;
            if (again) (next, nextAnew) = (Pause, false);
            again = false;
            if (next is { } delay) Wait(delay, nextAnew);
        }
    }
}
