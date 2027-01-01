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

    /// <summary>Invalid input is distinct from a valid page that is already in view.</summary>
    public bool TryTarget(string typed, out int? target)
    {
        string text = typed.Trim();
        // The number offered can be another page's label. Unchanged, it means this page.
        target = text == Text ? page : Jump.Resolve(text);
        if (target is null) return false;
        if (target == page) target = null;
        return true;
    }

    public static bool TryPercent(string typed, out int percent)
    {
        string text = typed.Trim();
        if (text.EndsWith('%')) text = text[..^1].TrimEnd();
        return int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out percent) && percent is >= 0 and <= 100;
    }
}
