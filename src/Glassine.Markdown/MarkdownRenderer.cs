using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace Glassine.Markdown;

/// <summary>Converts Markdown to HTML with the Swift code the Mac app uses.</summary>
public static unsafe class MarkdownRenderer
{
    /// <summary>The built-in style used when the options name neither a style nor a stylesheet.</summary>
    public const string DefaultStyleId = "manuscript";

    /// <summary>The version of the C interface the loaded library implements.</summary>
    public static int InterfaceVersion => NativeMethods.Version();

    /// <exception cref="MarkdownRenderException">The renderer rejected the options or the text.</exception>
    public static MarkdownResult Render(string markdown, MarkdownOptions options)
    {
        ArgumentNullException.ThrowIfNull(markdown);
        ArgumentNullException.ThrowIfNull(options);

        // One spare byte: C# pins an empty array as a null pointer, and the
        // interface wants a real one even for an empty document.
        var length = Encoding.UTF8.GetByteCount(markdown);
        var text = new byte[length + 1];
        Encoding.UTF8.GetBytes(markdown, text);
        var json = JsonSerializer.SerializeToUtf8Bytes(options, WireContext.Default.MarkdownOptions);

        fixed (byte* textPointer = text, jsonPointer = json)
        {
            var returned = NativeMethods.Render(textPointer, length, jsonPointer, json.Length);
            try
            {
                return Read(MemoryMarshal.CreateReadOnlySpanFromNullTerminated(returned))
                    with { StyleId = options.Css is null ? options.StyleId ?? DefaultStyleId : null };
            }
            finally
            {
                NativeMethods.Free(returned);
            }
        }
    }

    private static MarkdownResult Read(ReadOnlySpan<byte> json)
    {
        var response = JsonSerializer.Deserialize(json, WireContext.Default.WireResponse);
        return response switch
        {
            { Error: { } error } => throw new MarkdownRenderException(error),
            { Html: { } html, Headings: { } headings, Stats: { } stats } => new(html, headings, stats.Words),
            _ => throw new MarkdownRenderException("The renderer returned an incomplete result."),
        };
    }
}
