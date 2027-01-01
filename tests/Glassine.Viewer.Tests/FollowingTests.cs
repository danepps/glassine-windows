using Glassine.Core;
using Glassine.Pdf;

namespace Glassine.Viewer.Tests;

/// <summary>When a file that has been written is read again.</summary>
public sealed class FileFollowerTests : IFollowed, IDisposable
{
    /// <summary>A clock that is moved by hand, and sets off what falls due on the way.</summary>
    private sealed class Clock : TimeProvider
    {
        private sealed class Timer(Clock clock, Action work, TimeSpan due) : ITimer
        {
            public TimeSpan Due { get; } = due;
            public void Fire() => work();
            public bool Change(TimeSpan dueTime, TimeSpan period) => throw new NotSupportedException();
            public void Dispose() => clock.timers.Remove(this);
            public ValueTask DisposeAsync() => throw new NotSupportedException();
        }

        private readonly List<Timer> timers = [];
        private TimeSpan now;

        /// <summary>How many timers are running.</summary>
        public int Waiting => timers.Count;

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            var timer = new Timer(this, () => callback(state), now + dueTime);
            timers.Add(timer);
            return timer;
        }

        public void Pass(double milliseconds)
        {
            var until = now + TimeSpan.FromMilliseconds(milliseconds);
            while (timers.Where(timer => timer.Due <= until).MinBy(timer => timer.Due) is { } next)
            {
                now = next.Due;
                timers.Remove(next);
                next.Fire();
            }
            now = until;
        }
    }

    private readonly Clock clock = new();
    private readonly FileFollower follower;
    private FileStamp? onDisk = Version(1);
    private bool isLocked, isEmpty;
    private int reloads, tries, looks, looksAnew, gaveUp;
    private readonly List<FollowStatus> reports = [];
    private TaskCompletionSource<FollowResult>? slow;

    public FileFollowerTests() => follower = new(this, clock, work => work());

    public void Dispose() => follower.Dispose();

    private static FileStamp Version(int number) => new(100 + number, DateTime.UnixEpoch.AddSeconds(number));

    public FileStamp? Shown { get; private set; } = Version(1);
    public bool IsBusy { get; private set; }

    public Task<FileStamp?> LookAsync(bool anew)
    {
        looks++;
        if (anew) looksAnew++;
        return Task.FromResult(onDisk);
    }

    public async Task<FollowResult> ReloadAsync(bool mayBeEmpty)
    {
        tries++;
        var read = onDisk;
        if (slow is not null && await slow.Task is not FollowResult.Done and var other) return other;
        if (isLocked || isEmpty && !mayBeEmpty) return FollowResult.Unready;
        Shown = read;
        reloads++;
        return FollowResult.Done;
    }

    void IFollowed.GaveUp() => gaveUp++;
    void IFollowed.StatusChanged(FollowStatus status) => reports.Add(status);

    private void Write(int version)
    {
        onDisk = Version(version);
        follower.Stir();
    }

    [Fact]
    public void AFlurryOfWritesCountsOnceWhenItHasStopped()
    {
        for (int version = 2; version < 12; version++)
        {
            Write(version);
            clock.Pass(200);
        }
        Assert.Equal((0, 0), (reloads, looks));
        clock.Pass(50);
        Assert.Equal((1, Version(11)), (reloads, Shown));
        clock.Pass(60_000);
        Assert.Equal((1, 1, 0), (reloads, looks, clock.Waiting)); // and no timer runs on
    }

    [Fact]
    public void SameStampIsCheapOnFocusButWritesStillCheckTheContents()
    {
        follower.Look();
        Assert.Equal(0, tries);
        IsBusy = true;
        follower.Stir();
        follower.Stir();
        clock.Pass(1000);
        IsBusy = false;
        follower.Look();
        Assert.Equal(1, tries);
        follower.Look();
        Assert.Equal((1, 3, 0), (tries, looks, clock.Waiting));
    }

    [Fact]
    public void SameStampChangesAreRetriedAndNewWritesSurviveARead()
    {
        isLocked = true;
        follower.Stir();
        clock.Pass(250);
        Assert.Equal(1, tries);
        isLocked = false;
        slow = new();
        clock.Pass(250);
        follower.Stir();
        slow.SetResult(FollowResult.Done);
        clock.Pass(250);
        Assert.Equal((3, 2), (tries, reloads));
    }

    [Fact]
    public void WhileBusyItWaitsToBeAsked()
    {
        IsBusy = true;
        Write(2);
        clock.Pass(60_000);
        Assert.Equal((0, 0, 0), (tries, looks, clock.Waiting));
        IsBusy = false;
        follower.Look();
        Assert.Equal((1, Version(2)), (reloads, Shown));
    }

    [Fact]
    public void WhatBecameBusyMeanwhileIsReadAgainAfterwards()
    {
        slow = new();
        Write(2);
        clock.Pass(250);
        slow.SetResult(FollowResult.Later);
        slow = null;
        clock.Pass(60_000);
        Assert.Equal((0, 0, 0), (reloads, gaveUp, clock.Waiting));
        follower.Look();
        Assert.Equal(1, reloads);
    }

    [Fact]
    public void AWriteDuringTheReadingIsReadAfterIt()
    {
        slow = new();
        Write(2);
        clock.Pass(250);
        Write(3);
        clock.Pass(1000);
        Assert.Equal(1, tries); // one at a time
        slow.SetResult(FollowResult.Done);
        Assert.Equal(Version(2), Shown);
        clock.Pass(250);
        Assert.Equal((2, Version(3)), (reloads, Shown));
    }

    [Fact]
    public void ALockedFileIsTriedAFewTimes()
    {
        isLocked = true;
        Write(2);
        clock.Pass(250 + 250 + 500);
        Assert.Equal(3, tries);
        isLocked = false;
        clock.Pass(1000);
        Assert.Equal((1, 0), (reloads, gaveUp));

        isLocked = true;
        tries = 0;
        Write(3);
        clock.Pass(60_000);
        Assert.Equal((1 + FileFollower.Retries.Count, 1, 0), (tries, gaveUp, clock.Waiting));
        Assert.Equal(Version(2), Shown);
        follower.Look(); // the same version is not tried again for nothing
        Assert.Equal((1 + FileFollower.Retries.Count, 1), (tries, gaveUp));

        isLocked = false;
        follower.Stir(); // but it has been let go
        clock.Pass(250);
        Assert.Equal(Version(3), Shown);
    }

    [Fact]
    public void AnUnreadableReplacementWarnsUntilItsContentsAreVerified()
    {
        isLocked = true;
        follower.Stir(); // even though its size and date are the same
        clock.Pass(4_000);
        Assert.Empty(reports);
        clock.Pass(5_000);
        Assert.Equal([FollowStatus.Unreadable], reports);
        follower.Look(); // a matching stamp alone must not clear the warning
        Assert.Equal([FollowStatus.Unreadable], reports);
        isLocked = false;
        follower.Stir(); // Retry
        clock.Pass(250);
        Assert.Equal(1, reloads);
        Assert.Equal([FollowStatus.Unreadable, FollowStatus.Current], reports);
    }

    [Fact]
    public void MoreWritesBringMoreTries()
    {
        isLocked = true;
        for (int version = 2; version < 40; version++)
        {
            Write(version);
            clock.Pass(3000); // a program that writes a little at a time
        }
        Assert.Equal(0, gaveUp);
        isLocked = false;
        clock.Pass(4000);
        Assert.Equal((1, Version(39)), (reloads, Shown));
    }

    [Fact]
    public void AnEmptyFileIsGivenAMoment()
    {
        isEmpty = true; // cut short, to be written next
        Write(2);
        clock.Pass(500);
        Assert.Equal((2, 0), (tries, reloads));
        isEmpty = false;
        Write(3);
        clock.Pass(250);
        Assert.Equal((1, Version(3)), (reloads, Shown));

        isEmpty = true; // and this one is meant
        Write(4);
        clock.Pass(5000);
        Assert.Equal((2, 0, Version(4)), (reloads, gaveUp, Shown));
    }

    [Fact]
    public void AFileDeletedAndMadeAgainIsRead()
    {
        onDisk = null;
        follower.Stir();
        clock.Pass(700);
        Assert.Equal((0, Version(1)), (tries, Shown));
        Write(2);
        clock.Pass(250);
        Assert.Equal((1, Version(2)), (reloads, Shown));

        onDisk = null; // its folder is made anew, and nothing says so
        follower.Stir();
        clock.Pass(20_000);
        onDisk = Version(3);
        clock.Pass(1500);
        Assert.Equal((2, Version(3)), (reloads, Shown));
        Assert.True(looksAnew > 5);
        Assert.Empty(reports);
    }

    [Fact]
    public void ReconnectionWithTheSameDateChecksTheFileBeforeClearingTheWarning()
    {
        onDisk = null;
        follower.Look(); // no write event on a disconnected drive
        clock.Pass(60_000);
        Assert.Empty(reports);
        clock.Pass(2_000);
        follower.Look();
        Assert.Equal([FollowStatus.Missing], reports);
        onDisk = Version(1);
        isLocked = true;
        follower.Look();
        Assert.Equal([FollowStatus.Missing], reports);
        clock.Pass(8_000);
        Assert.Equal([FollowStatus.Missing, FollowStatus.Unreadable], reports);
        isLocked = false;
        follower.Stir();
        clock.Pass(250);
        Assert.Equal([FollowStatus.Missing, FollowStatus.Unreadable, FollowStatus.Current], reports);
    }

    [Fact]
    public void AFileThatStaysAwayIsNotWaitedForForEver()
    {
        onDisk = null;
        follower.Stir();
        clock.Pass(120_000);
        Assert.Equal((0, 0, 1 + FileFollower.Returns.Count), (clock.Waiting, gaveUp, looks));
        onDisk = Version(2);
        follower.Look(); // the window comes to the front
        Assert.Equal(1, reloads);
        Assert.Equal([FollowStatus.Missing, FollowStatus.Current], reports);
    }

    [Fact]
    public void ComingToTheFrontDoesNotBreakIntoAFlurry()
    {
        Write(2);
        clock.Pass(100);
        follower.Look();
        Assert.Equal(0, looks);
        clock.Pass(150);
        Assert.Equal((1, 1), (looks, reloads));

        onDisk = Version(3); // which nothing told of
        follower.Look();
        Assert.Equal((2, 1), (reloads, looksAnew));
    }

    [Fact]
    public void NothingHappensOnceItIsClosed()
    {
        Write(2);
        follower.Dispose();
        clock.Pass(1000);
        follower.Stir();
        follower.Look();
        clock.Pass(1000);
        Assert.Equal((0, 0), (looks, clock.Waiting));
    }

    [Fact]
    public void ClosedDuringAReadingItAsksForNoMore()
    {
        isLocked = true;
        slow = new();
        Write(2);
        clock.Pass(250);
        follower.Dispose();
        slow.SetResult(FollowResult.Unready);
        clock.Pass(60_000);
        Assert.Equal((1, 0, 0), (tries, gaveUp, clock.Waiting));
    }
}

/// <summary>Watching real files. The count of watchers is the process's, so these run by themselves.</summary>
[CollectionDefinition(nameof(FileWatchTests), DisableParallelization = true)]
[Collection(nameof(FileWatchTests))]
public sealed class FileWatchTests : IDisposable
{
    private readonly DirectoryInfo folder = Directory.CreateTempSubdirectory("glassine-watch-");
    private readonly SemaphoreSlim stirred = new(0);

    public void Dispose() => folder.Delete(recursive: true);

    private string In(string name) => Path.Combine(folder.FullName, name);

    /// <summary>Waits until something is told of, and forgets it.</summary>
    private async Task Told(string what)
    {
        Assert.True(await stirred.WaitAsync(TimeSpan.FromSeconds(30)), $"Nothing was told of {what}.");
        while (await stirred.WaitAsync(TimeSpan.FromMilliseconds(500))) { }
    }

    private FileWatch Watch(string path) => new(path, () => stirred.Release());

    [Fact]
    public async Task EveryWayOfSavingIsToldOf()
    {
        string path = In("tides.md");
        File.WriteAllText(path, "one");
        using var watch = Watch(path);
        Assert.Equal(FileStamp.Of(path), watch.Look(anew: false));

        File.WriteAllText(path, "one, two");
        await Told("writing in place");
        File.WriteAllText(In("tides.md.tmp"), "one, two, three");
        File.Move(In("tides.md.tmp"), path, overwrite: true);
        await Told("another file put in its place");
        File.Delete(path);
        await Told("deleting");
        Assert.Null(watch.Look(anew: false));
        File.WriteAllText(path, "four");
        await Told("making it again");
        File.Move(path, In("old.md"));
        await Told("moving it away");
    }

    [Fact]
    public async Task AFolderMadeAnewIsWatchedAgain()
    {
        var output = folder.CreateSubdirectory("out");
        string path = Path.Combine(output.FullName, "report.pdf");
        using var watch = Watch(path);
        Assert.Null(watch.Look(anew: false));
        output.Delete();
        Assert.Null(watch.Look(anew: true)); // nor is there a folder now
        output.Create();
        watch.Look(anew: true);
        File.WriteAllText(path, "made again");
        await Told("a file in the new folder");
    }

    [Fact]
    public async Task ThroughALinkTheFileItNamesIsWatched()
    {
        if (OperatingSystem.IsWindows()) return; // making a link needs a right there that a test may not have
        string path = In("link.md"), target = Path.Combine(folder.CreateSubdirectory("elsewhere").FullName, "tides.md");
        File.WriteAllText(target, "one");
        File.CreateSymbolicLink(path, target);
        Assert.Equal(3, FileStamp.Of(path)!.Value.Size);
        using var watch = Watch(path);
        watch.Look(anew: false);
        File.WriteAllText(target, "one, two");
        await Told("writing what the link names");
        Assert.Equal(8, FileStamp.Of(path)!.Value.Size);
    }

    [Fact]
    public void NoWatcherIsLeftBehind()
    {
        int before = FileWatch.Count;
        var watches = Enumerable.Range(0, 5).Select(number => Watch(In($"{number}.md"))).ToList();
        Assert.Equal(before, FileWatch.Count);
        for (int time = 0; time < 4; time++) watches.ForEach(watch => watch.Look(anew: time % 2 == 1));
        Assert.Equal(before + 5, FileWatch.Count);
        watches[0].Dispose();
        watches[0].Dispose();
        Assert.Equal(before + 4, FileWatch.Count);
        watches.ForEach(watch => watch.Dispose());
        watches[1].Look(anew: false); // a look that was on its way when the tab closed
        Assert.Equal(before, FileWatch.Count);

        using var nowhere = Watch(In(Path.Combine("nowhere", "tides.md")));
        nowhere.Look(anew: false);
        Assert.Equal(before, FileWatch.Count);
    }
}

/// <summary>What is made of a new version of a file.</summary>
public class NewVersionTests
{
    private const string Words = "harbour board";

    [Fact]
    public void AFileIsReadWholeWithItsStamp()
    {
        using var copy = new Copy();
        var (bytes, stamp) = FileStamp.Read(copy.Path);
        Assert.Equal(File.ReadAllBytes(copy.Path), bytes);
        Assert.Equal(FileStamp.Of(copy.Path), stamp);
        Assert.ThrowsAny<IOException>(() => FileStamp.Read(copy.In("missing.pdf")));
        if (!OperatingSystem.IsWindows()) return; // elsewhere files are not held
        using var held = new FileStream(copy.Path, FileMode.Open, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
        Assert.ThrowsAny<IOException>(() => FileStamp.Read(copy.Path));
    }

    [Fact]
    public async Task ItKnowsItsOwnBytes()
    {
        using var copy = new Copy();
        var file = copy.Document.File!;
        byte[] opened = File.ReadAllBytes(copy.Path);
        Assert.True(file.Holds(copy.Document, opened));
        Assert.False(file.Holds(copy.Document, [.. opened, .. "\n% theirs\n"u8]));

        copy.Mark(Words);
        await copy.Save();
        Assert.Equal(FileStamp.Of(copy.Path), file.Stamp);
        Assert.True(file.Holds(copy.Document, File.ReadAllBytes(copy.Path)));
        Assert.False(file.Holds(copy.Document, opened)); // put back by another program

        // Another date alone neither loses what is unsaved nor stops its being saved.
        copy.Mark("ferry company");
        File.SetLastWriteTimeUtc(copy.Path, DateTime.UtcNow.AddMinutes(5));
        await Assert.ThrowsAsync<FileChangedException>(copy.Save);
        var (bytes, stamp) = FileStamp.Read(copy.Path);
        Assert.True(file.Holds(copy.Document, bytes));
        copy.Document.Accept(stamp);
        await copy.Save();
        Assert.Equal(2, copy.Saved().Count);
    }

    [Fact]
    public async Task OnlyWhatTheNewVersionLacksIsLost()
    {
        using var copy = new Copy();
        copy.Mark(Words);
        await copy.Save();
        using var theirs = new ViewerDocument(copy.Document.Pdf.OpenAgain(File.ReadAllBytes(copy.Path)), "columns.pdf", file: new(copy.Path, FileStamp.Of(copy.Path)));
        Assert.Empty(copy.Edits.MissingFrom(theirs)); // nothing is unsaved
        copy.Mark("ferry company");
        var lost = Assert.Single(copy.Edits.MissingFrom(theirs));
        Assert.Equal("ferry company", lost.Text);
        Assert.Contains("> ferry company", copy.Edits.Markdown([lost]));
        Assert.Equal(2, copy.Edits.MissingFrom(null).Count);
        copy.Edits.Undo();
        Assert.Empty(copy.Edits.MissingFrom(null));
    }

    [Fact]
    public async Task EachIdenticalHighlightAccountsForOnlyOneExcerpt()
    {
        using var copy = new Copy();
        var first = copy.Mark(Words);
        await copy.Save();
        using var theirs = new ViewerDocument(PdfDocument.Open(copy.Path), "columns.pdf", file: new(copy.Path, FileStamp.Of(copy.Path)));
        copy.Mark(Words);
        Assert.Equal(Words, Assert.Single(copy.Edits.MissingFrom(theirs)).Text);
        Assert.True(copy.Edits.Undo());
        Assert.True(copy.Edits.Remove([first]));
        Assert.True(copy.Edits.IsEdited);
        Assert.Empty(copy.Edits.MissingFrom(theirs)); // a deletion still needs a warning
    }

    [Fact]
    public async Task AuthorRemovalCanBeLostWithoutLosingAnExcerpt()
    {
        using var copy = new Copy();
        copy.Mark(Words, AnnotationAuthor.FromAnswer("Reader"));
        await copy.Save();
        using var theirs = new ViewerDocument(PdfDocument.Open(copy.Path), "columns.pdf", file: new(copy.Path, FileStamp.Of(copy.Path)));
        Assert.True(copy.Edits.RemoveAuthors());
        Assert.True(copy.Edits.HasUnsavedAuthorRemoval);
        Assert.Empty(copy.Edits.MissingFrom(theirs));
        Assert.True(copy.Edits.Undo());
        Assert.False(copy.Edits.HasUnsavedAuthorRemoval);
        Assert.True(copy.Edits.Redo());
        copy.Mark("ferry company");
        Assert.True(copy.Edits.HasUnsavedAuthorRemoval);
        await copy.Save();
        Assert.False(copy.Edits.HasUnsavedAuthorRemoval);
    }

    [Fact]
    public void TheNewVersionOpensWithTheSamePassword()
    {
        byte[] locked = File.ReadAllBytes(Fixture.Path("locked.pdf"));
        using var first = PdfDocument.Open(locked, "reader");
        using var again = first.OpenAgain([.. locked, .. "\n% theirs\n"u8]);
        Assert.Equal(first.PageCount, again.PageCount);
        using var plain = PdfDocument.Open(Fixture.Path("columns.pdf"));
        Assert.False(Assert.Throws<PdfPasswordException>(() => plain.OpenAgain(locked)).PasswordWasGiven);
        using var opened = first.OpenAgain(File.ReadAllBytes(Fixture.Path("columns.pdf"))); // protected no longer
        Assert.False(opened.IsEncrypted);
    }

    [Fact]
    public void WhatWasClosedInTheContentsStaysClosed()
    {
        OutlineRow[] rows = [new(1, "Tides", 0, 10), new(2, "Notes", 0, 90), new(1, "Winds", 1, 10), new(2, "Notes", 1, 90)];
        var tree = new OutlineTree(rows);
        tree.Collapse(tree.Visible[2]);
        Assert.Same(tree, tree.With([.. rows]));
        var next = tree.With([new(1, "Preface", 0, 10), .. rows.Select(row => row with { Page = row.Page + 1 })]);
        Assert.Equal(["Preface", "Tides", "Notes", "Winds"], next.Visible.Select(entry => entry.Title));
        next.Expand(next.Visible[3]);
        Assert.Equal(5, next.Visible.Count);
    }

    [Fact]
    public void AShorterVersionKeepsTheReaderInIt()
    {
        using var document = Fixture.Open("almanac.pdf");
        using var shorter = Fixture.Open("columns.pdf");
        var model = new ReaderModel();
        model.Show(document);
        model.PageChanged(document.PageSizes.Count - 1);
        model.ShowAgain(shorter);
        Assert.Equal(shorter.PageSizes.Count - 1, model.Page);
        Assert.StartsWith($"Page {shorter.PageSizes.Count} of ", model.Readout);

        model.AskPassword(wasWrong: false); // the version after that is protected
        Assert.Equal((false, "", true), (model.HasDocument, model.Readout, model.IsLocked));
        Assert.True(model.Outline.IsEmpty);
    }
}
