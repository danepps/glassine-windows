namespace Glassine.Pdf;

/// <summary>Writes a file so that its path always holds either the old contents or the new, whole.</summary>
public static class AtomicFile
{
    /// <summary>
    /// Writes a temporary file beside the target, flushes it to the disk, and
    /// puts it in the target's place in one step. When anything fails the
    /// target is untouched and the temporary file is removed.
    /// </summary>
    /// <remarks>
    /// On Windows the replaced file's permissions, attributes and creation
    /// time carry over. A link is followed, so the file it names is replaced
    /// and not the link.
    /// </remarks>
    /// <param name="demand">
    /// Throws unless the file it is given may be replaced. It is asked about the target once the new contents
    /// are ready, and then about what was in fact replaced, which is put back if another program was quicker.
    /// </param>
    /// <returns>The date of the file as it was written.</returns>
    public static DateTime Write(string path, ReadOnlySpan<byte> contents, Action<string>? demand = null)
    {
        string target = Path.GetFullPath(path);
        if (File.Exists(target)) target = File.ResolveLinkTarget(target, returnFinalTarget: true)?.FullName ?? target;
        string temporary = Path.Combine(Path.GetDirectoryName(target)!, $".{Path.GetFileName(target)}.{Guid.NewGuid():N}.tmp");
        bool existed = File.Exists(target), replaced = false;
        try
        {
            using (var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                file.Write(contents);
                file.Flush(flushToDisk: true);
            }
            var written = File.GetLastWriteTimeUtc(temporary);
            existed = File.Exists(target); // a large file takes a while
            if (existed && !OperatingSystem.IsWindows()) File.SetUnixFileMode(temporary, File.GetUnixFileMode(target));
            if (existed && demand is not null) Exchange(temporary, target, contents, demand);
            else if (existed) Replace(temporary, target);
            else Place(temporary, target, demand);
            replaced = true;
            return written;
        }
        finally
        {
            // Kept if the target has gone, because then it is the only copy.
            if (!replaced && (!existed || File.Exists(target))) TryDelete(temporary);
        }
    }

    /// <summary>Where there was no file. One that has appeared since is not written over.</summary>
    private static void Place(string temporary, string target, Action<string>? demand)
    {
        try
        {
            File.Move(temporary, target);
        }
        catch (IOException) when (demand is not null && File.Exists(target))
        {
            demand(target);
            throw;
        }
    }

    /// <summary>Replaces the target only if it is, to the last moment, a file that may be replaced.</summary>
    private static void Exchange(string temporary, string target, ReadOnlySpan<byte> contents, Action<string> demand)
    {
        demand(target);
        string aside = Path.ChangeExtension(temporary, ".old.tmp");
        try
        {
            File.Replace(temporary, target, aside, ignoreMetadataErrors: true);
        }
        catch (IOException) when (File.Exists(temporary))
        {
            // As in Replace. Such a disk cannot say what was replaced, so it is asked for as late as can be.
            if (File.Exists(aside) && !File.Exists(target)) File.Move(aside, target);
            if (File.Exists(target)) demand(target);
            File.Move(temporary, target, overwrite: true);
            return;
        }
        try
        {
            demand(aside);
        }
        catch
        {
            PutBack(aside, target, contents);
            throw;
        }
        TryDelete(aside);
    }

    /// <summary>Undoes a replacement, unless the target has been written yet again. If it cannot, the file that was replaced stays beside the target.</summary>
    private static void PutBack(string aside, string target, ReadOnlySpan<byte> contents)
    {
        for (int attempt = 0; attempt < 5; attempt++)
        {
            try
            {
                if (File.Exists(target) && !contents.SequenceEqual(File.ReadAllBytes(target))) TryDelete(aside);
                else File.Move(aside, target, overwrite: true);
                return;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                Thread.Sleep(50); // a virus scanner, perhaps
            }
        }
    }

    private static void Replace(string temporary, string target)
    {
        try
        {
            File.Replace(temporary, target, destinationBackupFileName: null, ignoreMetadataErrors: true);
        }
        catch (IOException) when (File.Exists(temporary))
        {
            // Some network and removable disks cannot replace, only rename over;
            // and Windows can fail having already removed the target.
            File.Move(temporary, target, overwrite: true);
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // The failure that brought us here matters more.
        }
    }
}
