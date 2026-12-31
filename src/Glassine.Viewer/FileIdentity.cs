using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Glassine.Viewer;

/// <summary>Whether two paths lead to one file, by whatever links, junctions, drive letters or shares.</summary>
internal static partial class FileIdentity
{
    public static bool AreSame(string one, string other)
    {
        if (string.Equals(Resolve(one), Resolve(other), StringComparison.OrdinalIgnoreCase)) return true;
        return OperatingSystem.IsWindows() && Of(one) is { } identity && identity == Of(other);
    }

    /// <summary>The path with every link in it followed, those of its folders too.</summary>
    private static string Resolve(string path)
    {
        string full = Path.GetFullPath(path);
        string at = Path.GetPathRoot(full)!;
        foreach (string part in full[at.Length..].Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
        {
            at = Path.Combine(at, part);
            try
            {
                FileSystemInfo there = Directory.Exists(at) ? new DirectoryInfo(at) : new FileInfo(at);
                if (there.Exists && there.ResolveLinkTarget(returnFinalTarget: true) is { } target) at = target.FullName;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                // It leads nowhere, or may not be read: its name will have to do.
            }
        }
        return at;
    }

    /// <summary>The volume and the number Windows gives the file on it. Null when there is no such file, or it will not say.</summary>
    private static (uint Volume, uint High, uint Low)? Of(string path)
    {
        try
        {
            using var file = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return GetFileInformationByHandle(file, out var about) ? (about.Volume, about.IndexHigh, about.IndexLow) : null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>BY_HANDLE_FILE_INFORMATION.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct Information
    {
        public uint Attributes;
        public uint CreatedLow, CreatedHigh, ReadLow, ReadHigh, WrittenLow, WrittenHigh;
        public uint Volume, SizeHigh, SizeLow, Links, IndexHigh, IndexLow;
    }

    [LibraryImport("kernel32")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetFileInformationByHandle(SafeFileHandle file, out Information information);
}
