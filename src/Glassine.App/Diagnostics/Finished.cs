namespace Glassine.App.Diagnostics;

internal static class Finished
{
    /// <summary>Writes a file that appears only once it is whole, since the harness is watching for it.</summary>
    public static void Write(string path, string text)
    {
        File.WriteAllText(path + ".part", text);
        File.Move(path + ".part", path);
    }
}
