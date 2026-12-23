namespace Glassine.App.Diagnostics;

/// <summary>
/// Writes down, when the harness asks, what is seen of the files that are open, a line
/// for each: <c>seen</c>, <c>missing</c>, <c>reloaded</c> or <c>locked</c> and a name, and
/// <c>watching</c> with the number of files watched.
/// </summary>
internal static class FollowLog
{
    public static void Note(string line)
    {
        if (Probe.FollowPath is { } path) File.AppendAllText(path, line + "\n");
    }
}
