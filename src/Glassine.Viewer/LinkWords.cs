using System.Globalization;
using System.Text;
using Glassine.Core;

namespace Glassine.Viewer;

/// <summary>What the reader is told of a link. The question is the Mac's; the Mac refuses nothing, so the rest is Windows' own.</summary>
public static class LinkWords
{
    public const string Question = "Open this link?";
    public const string Warning = "It is not a web page or an email address, so it may open another app. Open it only if you trust this document.";

    public const string Refused = "This link was not opened.";

    public static string Reason(LinkRefusal refusal) => refusal switch
    {
        LinkRefusal.Network => "It leads to a file on another computer. Even looking for it could give that computer your Windows sign-in, so Glassine does not follow such links.",
        LinkRefusal.Shortcut => "It leads to a shortcut, which can start a program or reach another computer.",
        LinkRefusal.NotAFile => "It does not name an ordinary file.",
        _ => "Links of this kind can change Windows settings or run commands, so Glassine does not follow them.",
    };

    /// <summary>
    /// An address with nothing in it unseen: characters that do not show, or
    /// that turn the text around them, are percent-encoded.
    /// </summary>
    public static string Visible(string address)
    {
        var shown = new StringBuilder(address.Length);
        foreach (var rune in address.EnumerateRunes())
        {
            bool hides = Rune.GetUnicodeCategory(rune) is UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.LineSeparator
                or UnicodeCategory.ParagraphSeparator or UnicodeCategory.PrivateUse or UnicodeCategory.OtherNotAssigned
                || (Rune.IsWhiteSpace(rune) && rune.Value != ' ');
            shown.Append(hides ? Uri.EscapeDataString(rune.ToString()) : rune.ToString());
        }
        return shown.ToString();
    }
}
