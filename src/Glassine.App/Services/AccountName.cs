using System.Runtime.InteropServices;

namespace Glassine.App.Services;

internal static partial class AccountName
{
    /// <summary>
    /// The full name on the Windows account, only to suggest in the author
    /// question; empty when it has none. Never the name used to sign in.
    /// </summary>
    public static unsafe string Suggested()
    {
        const int display = 3;
        const int size = 256;
        char* buffer = stackalloc char[size];
        uint length = size;
        string name = GetUserName(display, buffer, &length) != 0 ? new string(buffer) : "";
        return name == Environment.UserName ? "" : name;
    }

    [LibraryImport("secur32", EntryPoint = "GetUserNameExW")]
    private static unsafe partial byte GetUserName(int format, char* name, uint* length);
}
