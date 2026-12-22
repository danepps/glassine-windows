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
    public static void Write(string path, ReadOnlySpan<byte> contents)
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
            if (existed && !OperatingSystem.IsWindows()) File.SetUnixFileMode(temporary, File.GetUnixFileMode(target));
            if (existed) Replace(temporary, target);
            else File.Move(temporary, target);
            replaced = true;
        }
        finally
        {
            // Kept if the target has gone, because then it is the only copy.
            if (!replaced && (!existed || File.Exists(target))) TryDelete(temporary);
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
