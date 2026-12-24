using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Glassine.App.Automation;

/// <summary>
/// Starts a program as a reader would, without administrator rights. The machines the tests run
/// on give those to everything, and Windows then does some things differently.
/// </summary>
public static class StandardUser
{
    private const uint NormalUser = 0x20000, UserScope = 2, OpenLevel = 1;
    private const int IntegrityLevel = 25;

    /// <param name="environment">What to add to this process's.</param>
    public static Process Start(string exe, IEnumerable<string> arguments, IEnumerable<KeyValuePair<string, string?>> environment)
    {
        var all = Environment.GetEnvironmentVariables().Cast<System.Collections.DictionaryEntry>().ToDictionary(entry => (string)entry.Key, entry => (string?)entry.Value, StringComparer.OrdinalIgnoreCase);
        foreach (var (name, value) in environment) all[name] = value;
        string block = string.Concat(all.OrderBy(entry => entry.Key, StringComparer.OrdinalIgnoreCase).Select(entry => $"{entry.Key}={entry.Value}\0")) + "\0";
        var start = new StartupInfo { Size = Marshal.SizeOf<StartupInfo>(), Flags = 0x100, Input = GetStdHandle(-10), Output = GetStdHandle(-11), Error = GetStdHandle(-12) };
        string line = string.Join(' ', arguments.Prepend(exe).Select(part => part.Contains(' ') ? $"\"{part}\"" : part));
        nint token = Token();
        Check(CreateProcessAsUser(token, null, new System.Text.StringBuilder(line), 0, 0, true, 0x400, block, null, ref start, out var made));
        var process = Process.GetProcessById(made.Id);
        _ = process.Handle; // or its exit code is lost with it
        CloseHandle(made.Process);
        CloseHandle(made.Thread);
        CloseHandle(token);
        return process;
    }

    /// <summary>This user's token with the administrators' group and privileges taken out, at the medium level of integrity.</summary>
    private static nint Token()
    {
        Check(SaferCreateLevel(UserScope, NormalUser, OpenLevel, out nint level, 0));
        Check(SaferComputeTokenFromLevel(level, 0, out nint token, 0, 0));
        SaferCloseLevel(level);
        Check(ConvertStringSidToSid("S-1-16-8192", out nint medium));
        var label = new Label { Sid = medium, Attributes = 0x20 };
        Check(SetTokenInformation(token, IntegrityLevel, ref label, Marshal.SizeOf<Label>()));
        LocalFree(medium);
        return token;
    }

    private static void Check(bool worked)
    {
        if (!worked) throw new Win32Exception();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Label
    {
        public nint Sid;
        public int Attributes;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct StartupInfo
    {
        public int Size;
        public nint Reserved, Desktop, Title;
        public int X, Y, Width, Height, Columns, Rows, Fill, Flags;
        public short Show, ReservedSize;
        public nint ReservedBytes, Input, Output, Error;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessInformation
    {
        public nint Process, Thread;
        public int Id, ThreadId;
    }

    [DllImport("advapi32", SetLastError = true)]
    private static extern bool SaferCreateLevel(uint scope, uint level, uint flags, out nint handle, nint reserved);

    [DllImport("advapi32", SetLastError = true)]
    private static extern bool SaferComputeTokenFromLevel(nint level, nint from, out nint token, uint flags, nint reserved);

    [DllImport("advapi32")]
    private static extern bool SaferCloseLevel(nint level);

    [DllImport("advapi32", EntryPoint = "ConvertStringSidToSidW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool ConvertStringSidToSid(string text, out nint sid);

    [DllImport("advapi32", SetLastError = true)]
    private static extern bool SetTokenInformation(nint token, int kind, ref Label label, int size);

    [DllImport("advapi32", EntryPoint = "CreateProcessAsUserW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CreateProcessAsUser(nint token, string? exe, System.Text.StringBuilder line, nint processSecurity, nint threadSecurity,
        bool inherit, uint flags, string environment, string? folder, ref StartupInfo start, out ProcessInformation made);

    [DllImport("kernel32")]
    private static extern nint GetStdHandle(int which);

    [DllImport("kernel32")]
    private static extern bool CloseHandle(nint handle);

    [DllImport("kernel32")]
    private static extern nint LocalFree(nint memory);
}
