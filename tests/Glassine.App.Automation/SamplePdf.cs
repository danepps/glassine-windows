using System.Globalization;
using System.Text;

namespace Glassine.App.Automation;

/// <summary>Writes a plain PDF of invented text with a row of known colours at the head of each page.</summary>
public static class SamplePdf
{
    /// <summary>The colours along the top, left to right, as 0xRRGGBB. The first is the wide band the timing looks for.</summary>
    public static readonly uint[] Swatches = [0x0066CC, 0xFF0000, 0x00FF00, 0xFFFF00, 0x808080, 0x1F497D, 0xFAF0C8];

    /// <summary>Points from the top left of the page to the middle of a swatch.</summary>
    public static (double X, double Y) SwatchCentre(int index) => index == 0 ? (306, 36) : (72 + (index - 1) * 80 + 34, 76);

    private static readonly string[] words =
        "harbour tide lantern gull rope mast anchor quay storm chart compass sail keel barrel fog bell wharf net oar drift".Split(' ');

    /// <summary>The lines of text on each page, under its heading, as they are written: each ends in a space.</summary>
    public static string[][] Lines(int pages)
    {
        var random = new Random(7);
        return [.. Enumerable.Range(0, pages).Select(_ => Enumerable.Range(0, 40).Select(_ =>
        {
            var text = new StringBuilder();
            while (text.Length < 80) text.Append(words[random.Next(words.Length)]).Append(' ');
            return text.ToString();
        }).ToArray())];
    }

    /// <summary>How often something is on the pages, headings aside.</summary>
    public static int Count(int pages, string wanted) => Lines(pages).Sum(page => page.Sum(line => line.Split(wanted).Length - 1));

    /// <summary>Points from the top left of the page to the beginning of a line, in the middle of its small letters.</summary>
    public static (double X, double Y) LineStart(int line) => (72, 159.5 + 14 * line);

    public static void Write(string path, int pages) => Write(path, Lines(pages));

    /// <param name="lines">For each page, what to print on it, without brackets or backslashes.</param>
    public static void Write(string path, string[][] lines)
    {
        int pages = lines.Length;
        var file = new StringBuilder("%PDF-1.4\n");
        List<int> offsets = [];
        void Add(string body)
        {
            offsets.Add(file.Length);
            file.Append(CultureInfo.InvariantCulture, $"{offsets.Count} 0 obj\n{body}\nendobj\n");
        }

        Add("<< /Type /Catalog /Pages 2 0 R >>");
        Add($"<< /Type /Pages /Count {pages} /Kids [{string.Join(' ', Enumerable.Range(0, pages).Select(page => $"{4 + 2 * page} 0 R"))}] >>");
        Add("<< /Type /Font /Subtype /Type1 /BaseFont /Times-Roman >>");
        for (int page = 0; page < pages; page++)
        {
            var content = new StringBuilder();
            for (int index = 0; index < Swatches.Length; index++)
            {
                uint color = Swatches[index];
                content.Append(CultureInfo.InvariantCulture, $"{(color >> 16) / 255.0:0.#####} {(color >> 8 & 255) / 255.0:0.#####} {(color & 255) / 255.0:0.#####} rg ");
                content.Append(index == 0 ? "36 742 540 28 re f" : $"{72 + (index - 1) * 80} 702 68 28 re f").Append('\n');
            }
            content.Append($"0 g BT /F 24 Tf 72 660 Td (Page {page + 1}) Tj /F 11 Tf 0 -30 Td 14 TL").Append('\n');
            foreach (string text in lines[page]) content.Append($"({text}) Tj T*").Append('\n');
            content.Append("ET");
            Add($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Resources << /Font << /F 3 0 R >> >> /Contents {5 + 2 * page} 0 R >>");
            Add($"<< /Length {content.Length} >>\nstream\n{content}\nendstream");
        }
        int start = file.Length;
        file.Append($"xref\n0 {offsets.Count + 1}\n0000000000 65535 f \n");
        foreach (int offset in offsets) file.Append($"{offset:0000000000} 00000 n \n");
        file.Append($"trailer\n<< /Size {offsets.Count + 1} /Root 1 0 R >>\nstartxref\n{start}\n%%EOF\n");
        File.WriteAllText(path, file.ToString(), Encoding.ASCII);
    }
}
