using System.Globalization;
using Glassine.Core;

namespace Glassine.Viewer;

/// <summary>Go to Page: what the field opens with, and where what is typed leads.</summary>
/// <param name="page">The page the reader is on, from 0.</param>
public sealed class PageField(ViewerDocument document, int page)
{
    private PageJump Jump { get; } = document.Pdf.PageJump;

    /// <summary>The page's label when typing it leads back here, or else its number.</summary>
    public string Text { get; } = PageReadout.Prefill(page, document.Pdf.PageLabels[page], document.Pdf.PageJump);

    /// <summary>What can be typed, for when the field is empty.</summary>
    public string Placeholder => (Jump.HasLabels ? "label or 1\u2013" : "1\u2013") + Jump.PageCount.ToString(CultureInfo.InvariantCulture);

    /// <returns>The page to go to, from 0; null when there is none, or the reader is on it.</returns>
    public int? Target(string typed)
    {
        string text = typed.Trim();
        // The number offered can be another page's label. Unchanged, it means this page.
        if (text == Text) return null;
        int? target = Jump.Resolve(text)
            ?? (long.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long number)
                ? (int)Math.Clamp(number, 1, Jump.PageCount) - 1 : null);
        return target == page ? null : target;
    }
}
