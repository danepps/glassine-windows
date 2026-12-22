# Glassine for Windows

The Windows version of [Glassine](https://github.com/danepps/glassine), a
reader for PDFs and Markdown. Private until launch. There is no app yet, only
two C# libraries: one that calls the shared Markdown code, and one with the
Mac app's rules for pages, links, selections and copied text.

The plan: a C# and WinUI 3 app, PDFium for PDFs, an offscreen WebView2 to
typeset Markdown into pages, and the Markdown pipeline shared with the Mac
app from its Swift package.

## Building

Needs the .NET 11 SDK and Swift 6.4 or later. On Windows, Swift also needs the
Visual C++ build tools. The shared Swift package is a submodule:

    git submodule update --init

Build the native library, then run the tests with `GlassineNativeDir` set to
the folder SwiftPM built it in. The build copies the library beside the tests.

PowerShell:

    $build = '-c', 'release', '--package-path', 'external/glassine/Core', '--product', 'GlassineMarkdownC', '--scratch-path', '.build/swift'
    swift build @build
    $env:GlassineNativeDir = swift build @build --show-bin-path
    dotnet test Glassine.slnx

macOS (zsh), for working on the library without a PC:

    build=(-c release --package-path external/glassine/Core --product GlassineMarkdownC --scratch-path .build/swift)
    swift build $build
    GlassineNativeDir=$(swift build $build --show-bin-path) dotnet test Glassine.slnx

- `src/Glassine.Markdown`: the C# wrapper around the C interface.
- `tests/Glassine.Markdown.Tests`: its tests.
- `src/Glassine.Core`: rules translated from the Mac app's Swift, in files
  of the same names. No PDF engine and no Windows calls, so it
  needs neither Swift nor a PC: `dotnet test tests/Glassine.Core.Tests`.
- `tests/Glassine.Core.Tests`: the Mac's tests for them, less those that need its
  PDF view, and more for where C# differs from Swift.
- `src/Glassine.Pdf`: PDF documents, on PDFium: pages, text, search, links,
  annotations and saving. Everything here that uses PDFium goes through it,
  because PDFium allows one call at a time in a process. It also writes what
  PDFium cannot: an outline, and corrected internal links.
- `tests/Glassine.Pdf.Tests`: its tests, with PDFs made for them.
- `tools/Copy-NativeDependencies.ps1`: collects the DLLs `GlassineMarkdownC.dll`
  needs at run time, for shipping.
- `src/Glassine.Typeset`: turns Markdown into a PDF with an offscreen WebView2.
  The PDF has the headings as its bookmarks. Windows only. A Mac compiles it
  but cannot run it.
- `tests/Glassine.Typeset.Tests`: its tests. `dotnet test Glassine.slnx` runs
  them on Windows and passes over them on a Mac. They need the WebView2 runtime.
  `FontPages.cs` there prints a sample of every Markdown style for choosing
  fonts; only the Font pages workflow runs it.
