using System.Globalization;
using Glassine.Core;

namespace Glassine.Viewer;

/// <summary>A line of the list of recent documents.</summary>
public sealed record RecentRow(string Path, string Name, string Detail, string Date, bool IsMissing)
{
    public string Kind => LinkPolicy.IsMarkdown(Path) ? "MD" : "PDF";

    public string Description => IsMissing ? "Not found · Press Enter to retry" : Detail;

    public RecentRow Missing() => this with { IsMissing = true, Detail = "Not found" };

    /// <summary>For a screen reader.</summary>
    public override string ToString() => $"{Name}. {Description}. {Date}".TrimEnd('.', ' ');
}

/// <summary>What the list of recent documents says. Follows the Mac's RecentsModel.</summary>
public static class Recents
{
    /// <summary>Looks for every file, which on a server that is not there can take long: not for the interface's thread.</summary>
    /// <param name="home">The reader's own folder, which is shown as ~.</param>
    /// <param name="checkFiles">Pass false to show the saved list before checking file availability.</param>
    public static List<RecentRow> Rows(ReadingHistory history, string home, DateTime now, bool checkFiles = true) =>
    [
        .. history.Recents.Select(entry =>
        {
            var row = new RecentRow(entry.Path, Path.GetFileName(entry.Path), Detail(entry, history.PositionIn(entry.Path), home),
                DateText(entry.Opened.LocalDateTime, now), false);
            return checkFiles && !File.Exists(entry.Path) ? row.Missing() : row;
        }),
    ];

    /// <summary>Goes by the file's name alone: the whole path would bring in every file of a folder with a matching name.</summary>
    public static List<RecentRow> Filter(IReadOnlyList<RecentRow> rows, string query)
    {
        string wanted = query.Trim();
        return [.. rows.Where(row => wanted.Length == 0 || row.Name.Contains(wanted, StringComparison.CurrentCultureIgnoreCase))];
    }

    /// <summary>The folder it is in and, once a place in it has been kept, how far the reader got.</summary>
    public static string Detail(RecentDocument entry, ReadingPosition? position, string home)
    {
        string folder = Path.GetDirectoryName(entry.Path) ?? "";
        if (ReadingHistory.IsSame(folder, home)) folder = "~";
        else if (home.Length > 0 && folder.StartsWith(home + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) folder = "~" + folder[home.Length..];
        if (position is null) return folder;
        return $"{folder}  \u00B7  p. {position.Page + 1}" + (entry.Pages is > 0 and var count ? $" of {count}" : "");
    }

    /// <summary>Today with the time, yesterday by name, and then the day, with its year when that is another.</summary>
    public static string DateText(DateTime date, DateTime now, CultureInfo? culture = null)
    {
        culture ??= CultureInfo.CurrentCulture;
        if (date.Date == now.Date) return "Today, " + date.ToString("t", culture);
        if (date.Date == now.Date.AddDays(-1)) return "Yesterday";
        string day = culture.DateTimeFormat.MonthDayPattern.Replace("MMMM", "MMM");
        if (date.Year == now.Year) return date.ToString(day, culture);
        // There is a pattern for the day and month, and none for them with a year in short.
        return date.ToString(!day.Contains("MMM") ? "d" : day.StartsWith('M') ? day + ", yyyy" : day + " yyyy", culture);
    }
}
