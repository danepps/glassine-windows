using Glassine.Core;

namespace Glassine.Viewer;

/// <summary>When to ask, once, whether highlights and notes should carry the reader's name; and what will be written into the file.</summary>
/// <remarks>
/// Only the reader's own highlight commands lead here. The highlight already
/// exists, without an author, before the question is put; choosing a name adds it.
/// </remarks>
public sealed class AuthorQuestion
{
    public const string Heading = "Add your name to highlights and notes?";
    public const string Explanation = "Glassine automatically saves highlights and notes in the PDF. "
        + "If you add your name, people you share the file with can see it. You can change this in Settings.";
    public const string AddName = "Add My Name";
    public const string Decline = "Don\u2019t Add a Name";
    public const string SettingCaption = "Saved with new highlights and notes in PDFs. Leave empty to add no name.";

    /// <summary>
    /// Set when the question is put, not when it is answered, so that a reader who
    /// dismisses it is not asked again at every highlight until the next launch.
    /// </summary>
    private bool askedThisSession;

    public bool ShouldAsk(AnnotationAuthor author) => author == AnnotationAuthor.NotAsked && !askedThisSession;

    public void MarkAsked() => askedThisSession = true;

    public static string RemovalQuestion(int count) =>
        $"Remove the author name from {count} {(count == 1 ? "highlight or note" : "highlights and notes")} in this document?";

    public static string RemovalDetail(int count) =>
        count == 1 ? "The annotation itself is kept." : "The annotations themselves are kept.";
}
