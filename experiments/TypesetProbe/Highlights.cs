using System.Text.Json.Nodes;

namespace TypesetProbe;

/// <summary>Adds a highlight with a note, saves both ways, and reads both files back.</summary>
internal static unsafe class Highlights
{
    public const string Note = "Check this hour against the tide book. Ünïcode “quotes” – and a second line.\nLine two.";
    private const int Highlight = 9;

    /// <param name="drawFirst">Render the page with annotations before saving, to see
    /// whether the appearance PDFium makes for drawing also ends up in the file.</param>
    public static JsonObject Run(string source, string folder, string name, string phrase, bool drawFirst, bool wholeLines = false)
    {
        var result = new JsonObject();
        var original = File.ReadAllBytes(source);
        byte[] incremental, full;
        using (var pdf = new PdfFile(original))
        {
            var quads = 0;
            for (var i = 0; i < pdf.PageCount && quads == 0; i++)
            {
                using var page = pdf.Page(i);
                if (page.Find(phrase) is not [var hit, ..]) continue;
                var rects = wholeLines ? page.Lines(hit.Index, hit.Count) : page.Rects(hit.Index, hit.Count);
                result["page"] = i + 1;
                result["rects"] = new JsonArray([.. rects.Select(r => (JsonNode)$"{r.Left:0.##},{r.Bottom:0.##},{r.Right:0.##},{r.Top:0.##}")]);
                var annot = Native.FPDFPage_CreateAnnot(page.Handle, Highlight);
                result["setColor"] = Native.FPDFAnnot_SetColor(annot, 0, 255, 214, 10, 128) != 0;
                var bounds = new Native.RectF
                {
                    Left = rects.Min(r => r.Left), Bottom = rects.Min(r => r.Bottom),
                    Right = rects.Max(r => r.Right), Top = rects.Max(r => r.Top),
                };
                result["setRect"] = Native.FPDFAnnot_SetRect(annot, &bounds) != 0;
                foreach (var r in rects)
                {
                    // Top left, top right, bottom left, bottom right: the order readers expect.
                    var quad = new Native.Quad { X1 = r.Left, Y1 = r.Top, X2 = r.Right, Y2 = r.Top, X3 = r.Left, Y3 = r.Bottom, X4 = r.Right, Y4 = r.Bottom };
                    if (Native.FPDFAnnot_AppendAttachmentPoints(annot, &quad) != 0) quads++;
                }
                fixed (char* note = Note) result["setContents"] = Native.FPDFAnnot_SetStringValue(annot, "Contents", note) != 0;
                Native.FPDFPage_CloseAnnot(annot);
                if (drawFirst)
                {
                    var tile = page.Tile(page.Height - bounds.Top - 40, 100, 2, annotations: true);
                    Png.Save(Path.Combine(folder, name + "-tile.png"), tile.Pixels, tile.Width, tile.Height);
                }
            }
            result["quadsAdded"] = quads;
            var a = pdf.Save(1);
            var b = pdf.Save(2);
            result["saved"] = $"incremental {a.Ok}, full {b.Ok}";
            (incremental, full) = (a.Bytes, b.Bytes);
        }
        File.WriteAllBytes(Path.Combine(folder, name + "-incremental.pdf"), incremental);
        File.WriteAllBytes(Path.Combine(folder, name + "-full.pdf"), full);
        result["originalBytes"] = original.Length;
        result["incrementalBytes"] = incremental.Length;
        result["fullBytes"] = full.Length;
        result["incrementalStartsWithOriginal"] = incremental.AsSpan().StartsWith(original);
        result["incrementalReadBack"] = ReadBack(incremental);
        result["fullReadBack"] = ReadBack(full);
        return result;
    }

    private static JsonObject ReadBack(byte[] bytes)
    {
        using var pdf = new PdfFile(bytes);
        var result = Analysis.Pages(pdf);
        for (var i = 0; i < pdf.PageCount; i++)
        {
            using var page = pdf.Page(i);
            for (var k = 0; k < Native.FPDFPage_GetAnnotCount(page.Handle); k++)
            {
                var annot = Native.FPDFPage_GetAnnot(page.Handle, k);
                if (Native.FPDFAnnot_GetSubtype(annot) == Highlight)
                {
                    var buffer = new char[512];
                    fixed (char* p = buffer) Native.FPDFAnnot_GetStringValue(annot, "Contents", p, 1024);
                    var points = new JsonArray();
                    for (nuint q = 0; q < Native.FPDFAnnot_CountAttachmentPoints(annot); q++)
                    {
                        Native.Quad quad;
                        Native.FPDFAnnot_GetAttachmentPoints(annot, q, &quad);
                        points.Add($"{quad.X1:0.##},{quad.Y1:0.##} {quad.X2:0.##},{quad.Y2:0.##} {quad.X3:0.##},{quad.Y3:0.##} {quad.X4:0.##},{quad.Y4:0.##}");
                    }
                    uint r, g, b, a;
                    var colour = Native.FPDFAnnot_GetColor(annot, 0, &r, &g, &b, &a) != 0;
                    result["highlight"] = new JsonObject
                    {
                        ["page"] = i + 1, ["quads"] = points,
                        ["noteIntact"] = new string(buffer).TrimEnd('\0') == Note,
                        ["color"] = colour ? $"{r},{g},{b},{a}" : "unreadable (an appearance stream is present)",
                        ["appearanceBytes"] = Native.FPDFAnnot_GetAP(annot, 0, null, 0),
                    };
                }
                Native.FPDFPage_CloseAnnot(annot);
            }
        }
        return result;
    }
}
