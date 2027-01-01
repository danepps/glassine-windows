using Glassine.App.Diagnostics;
using Glassine.App.Services;
using Glassine.Core;
using Glassine.Pdf;
using Glassine.Viewer;
using Microsoft.UI.Xaml.Controls;

namespace Glassine.App;

/// <summary>
/// Following the file: when another program writes it, it is read again and the
/// reader stays where they were. When that happens is for <see cref="FileFollower"/>.
/// </summary>
public sealed partial class ReaderView : IFollowed
{
    private FileWatch? watch;
    private FileFollower? follower;
    private CancellationTokenSource? reopening;

    /// <summary>Follows the document's file, if it is not followed already.</summary>
    private void FollowFile(ViewerDocument document)
    {
        if (document != Pages.Document || document.Path is not { } path) return;
        if (watch?.Path != path)
        {
            UnfollowFile();
            follower = new(this, TimeProvider.System, work => DispatcherQueue.TryEnqueue(() => work()));
            watch = new(path, follower.Stir);
            Pages.Released += LookAtFile;
        }
        LookAtFile();
    }

    private void UnfollowFile()
    {
        CancelReload();
        Pages.Released -= LookAtFile;
        follower?.Dispose();
        watch?.Dispose();
        Stale.IsOpen = false;
        if (watch is not null) FollowLog.Note($"watching {FileWatch.Count}");
        (follower, watch) = (null, null);
    }

    private void CancelReload() => reopening?.Cancel();

    /// <summary>
    /// Sees whether the file has changed. Windows says so itself, but not always on a
    /// network, nor for what happened while the document could not be replaced.
    /// </summary>
    internal void LookAtFile() => follower?.Look();

    FileStamp? IFollowed.Shown => Pages.Document?.Stamp;

    // A note being written or a file being chosen is about the document as it is, and a drag selects in it.
    bool IFollowed.IsBusy => Pages.Document is not { } document || document.File is { IsSaving: true }
        || pendingOpen is not null || !output.IsCompleted || leaving || Dialogs.IsOpen || Pages.IsPressed;

    private bool IsBusy => ((IFollowed)this).IsBusy;

    async Task<FileStamp?> IFollowed.LookAsync(bool anew)
    {
        if (watch is not { } mine) return null;
        var now = await Task.Run(() => mine.Look(anew));
        FollowLog.Note($"{(now is null ? "missing" : "seen")} {Path.GetFileName(mine.Path)}");
        if (anew) FollowLog.Note($"watching {FileWatch.Count}");
        return now;
    }

    async Task<FollowResult> IFollowed.ReloadAsync(bool mayBeEmpty)
    {
        if (Pages.Document is not { } shown || latest is not { } opening || IsBusy) return FollowResult.Later;
        var (path, stamp) = (shown.Path, shown.Stamp);
        using var pending = reopening = new CancellationTokenSource();
        // Neither replaced nor saved meanwhile, here or elsewhere, nor busy, so that this can take its place.
        bool CanGo() => !pending.IsCancellationRequested && shown == Pages.Document && !IsBusy && shown.Path == path && shown.Stamp == stamp;

        Reopened read;
        try
        {
            read = await app.Opener.ReopenAsync(shown, opening.Look, mayBeEmpty, pending.Token);
        }
        catch (PdfPasswordException locked)
        {
            if (!CanGo()) return FollowResult.Later;
            Lock(shown, locked.PasswordWasGiven);
            return FollowResult.Done;
        }
        catch (Exception)
        {
            // Half written, usually, and there will be more. What is open stays.
            return CanGo() ? FollowResult.Unready : FollowResult.Later;
        }
        finally
        {
            if (reopening == pending) reopening = null;
        }

        if (read.Document is not { } next)
        {
            if (!CanGo()) return FollowResult.Later;
            shown.Accept(read.Stamp);
            if (HasUnsaved) savingSoon.Start(); // it can have been put off because of the date
            return FollowResult.Done;
        }

        IReadOnlyList<HighlightExcerpt> lost = [];
        for (HighlightEditor.SavePoint? counted = null; CanGo() && HasUnsaved && counted != shown.Highlights.Point;)
        {
            counted = shown.Highlights.Point;
            try
            {
                lost = await Task.Run(() => shown.Highlights.MissingFrom(next));
            }
            catch (ObjectDisposedException)
            {
                break; // closed meanwhile
            }
        }
        if (!CanGo())
        {
            next.Dispose();
            return FollowResult.Later;
        }
        bool displaced = HasUnsaved, removedNames = shown.Highlights.HasUnsavedAuthorRemoval;
        string markdown = !displaced || lost.Count == 0 ? "" : shown.Highlights.Markdown(lost);
        Put(next);
        FollowLog.Note($"reloaded {next.Name}");
        if (displaced) OfferLost(next, markdown, lost.Count, removedNames);
        return FollowResult.Done;
    }

    void IFollowed.StatusChanged(FollowStatus status)
    {
        if (status == FollowStatus.Current)
        {
            Stale.IsOpen = false;
            return;
        }
        Stale.Message = status == FollowStatus.Missing
            ? "The file is unavailable. You\u2019re seeing the last version Glassine could open."
            : "Glassine couldn\u2019t read the updated file. You\u2019re seeing the previous version.";
        if (Stale.ActionButton is null)
        {
            var retry = new Button { Content = "Retry" };
            retry.Click += (_, _) => follower?.Stir(); // recheck contents even at the same size and date
            Stale.ActionButton = retry;
        }
        Stale.IsOpen = true;
    }

    void IFollowed.GaveUp()
    {
        if (Pages.Document is { } document && HasUnsaved && !IsBusy) _ = TellNotSavedAsync(document, new FileChangedException());
    }

    /// <summary>The new version of the file has another password. As it is no longer the reader's to see, it is asked for, as on opening.</summary>
    private void Lock(ViewerDocument shown, bool wasWrong)
    {
        // Protected from now on, but the highlights not yet saved are the reader's own.
        bool displaced = HasUnsaved, removedNames = shown.Highlights.HasUnsavedAuthorRemoval;
        var lost = shown.Highlights.MissingFrom(null);
        string markdown = lost.Count == 0 ? "" : shown.Highlights.Markdown(lost);
        KeepPlace();
        savingSoon.Stop();
        FindField.Text = "";
        typing.Stop();
        Find.SetDocument(null);
        Pages.Close();
        ForgetHighlights();
        AskPassword(wasWrong);
        FollowLog.Note($"locked {shown.Name}");
        if (displaced) OfferLost(shown, markdown, lost.Count, removedNames);
    }

    /// <summary>
    /// Tells of displaced edits, including deletions and author changes, which have no excerpt to recover.
    /// When there is text, asks until it is somewhere else or the reader lets it go.
    /// </summary>
    /// <param name="document">Only its name and folder are used, for it can have been closed.</param>
    private async void OfferLost(ViewerDocument document, string markdown, int count, bool removedNames) =>
        await DuringOutputAsync(() => OfferLostAsync(document, markdown, count, removedNames));

    private async Task OfferLostAsync(ViewerDocument document, string markdown, int count, bool removedNames)
    {
        string? source = document.Path;
        string heading = $"\u201C{document.Name}\u201D was changed by another program.";
        string text = count switch
        {
            0 => "Your latest edits were not saved. The version on disk has replaced them.",
            1 => "A highlight or note you had just made was not yet saved and is not in the new version.",
            _ => $"{count} highlights or notes you had just made were not yet saved and are not in the new version.",
        };
        if (removedNames) text += "\n\nAuthor names you removed may still be in the PDF. Check them before sharing it.";
        if (count == 0)
        {
            await Dialogs.AskAsync(heading, text, null, null, "OK");
            return;
        }
        string problem = "";
        while (true)
        {
            switch (await Dialogs.AskAsync(heading, problem + text, "Copy as Markdown", "Save to File\u2026", "Discard\u2026"))
            {
                case ContentDialogResult.Primary:
                    if (await TextClipboard.SetAsync(markdown)) return;
                    problem = "They could not be copied, because another program is using the clipboard.\n\n";
                    break;
                case ContentDialogResult.Secondary:
                    problem = "";
                    if (await PickNewFileAsync(document, HighlightsName(document), "Markdown", ".md") is not { } path) break;
                    try
                    {
                        await Task.Run(() => PdfExport.WriteHighlights(path, source, markdown));
                        return;
                    }
                    catch (Exception error) when (DocumentOpener.IsExpected(error))
                    {
                        OutputPath = null;
                        problem = $"They could not be saved. {DocumentOpener.SaveReason(error)}\n\n";
                    }
                    break;
                default:
                    // Escape and Back give the same result as the close button.
                    // Only an explicit choice in the second dialog can discard the edits.
                    if (await Dialogs.AskAsync("Discard unsaved highlights and notes?",
                        $"You won\u2019t be able to recover these edits to \u201C{document.Name}\u201D.",
                        "Discard", null, "Return to Recovery", ContentDialogButton.Close) == ContentDialogResult.Primary) return;
                    break;
            }
        }
    }
}
