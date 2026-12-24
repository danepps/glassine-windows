using System.Text;

namespace Glassine.Core;

/// <summary>The Latin ligatures that Unicode has characters for, taken apart.</summary>
/// <remarks>
/// A font with a glyph for "ffi" may have it stand in a PDF for the single
/// character U+FB03 rather than for the three letters. Passed on, the text
/// looks right and is not: pasted elsewhere, a spelling checker rejects it and
/// a search for "official" may not find it.
///
/// Only these seven. Full compatibility normalisation would also flatten
/// superscripts, fractions and full-width letters, which mean something.
///
/// PDFium takes them apart itself as it reads a page, so in text from a PDF
/// this finds nothing left to do. It makes U+FB05 a long s and a t, where this
/// and the Mac make it "st"; by then nothing tells it from a long s that the
/// file spelled out, so it stays.
/// </remarks>
public static class JoinedLetters
{
    public static string Apart(string text)
    {
        if (!text.AsSpan().ContainsAnyInRange('\uFB00', '\uFB06')) return text;
        var apart = new StringBuilder(text.Length + 8);
        foreach (char c in text)
        {
            if (Letters(c) is { } letters) apart.Append(letters);
            else apart.Append(c);
        }
        return apart.ToString();
    }

    private static string? Letters(char c) => c switch
    {
        '\uFB00' => "ff",
        '\uFB01' => "fi",
        '\uFB02' => "fl",
        '\uFB03' => "ffi",
        '\uFB04' => "ffl",
        '\uFB05' or '\uFB06' => "st",
        _ => null,
    };
}
