using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Glassine.Markdown;

/// <summary>
/// The C interface of the shared Swift package. Its contract is the header
/// comment of <c>GlassineMarkdownC.swift</c> in <c>external/glassine</c>.
/// </summary>
internal static unsafe partial class NativeMethods
{
    // No prefix or extension: .NET tries GlassineMarkdownC.dll on Windows and
    // libGlassineMarkdownC.dylib on macOS, beside this assembly first.
    private const string Library = "GlassineMarkdownC";

    [LibraryImport(Library, EntryPoint = "glassine_markdown_version")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial int Version();

    /// <summary>Returns a NUL-terminated UTF-8 string that must be passed to <see cref="Free"/> once.</summary>
    [LibraryImport(Library, EntryPoint = "glassine_markdown_render")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial byte* Render(byte* markdown, nint markdownLength, byte* optionsJson, nint optionsLength);

    [LibraryImport(Library, EntryPoint = "glassine_markdown_free")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial void Free(byte* text);
}
