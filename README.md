# Glassine for Windows

The Windows version of [Glassine](https://github.com/danepps/glassine), a
reader for PDFs and Markdown. It is unfinished and not yet released: there is
an app that opens PDFs and Markdown in tabs, selects, copies, highlights and
finds text, and follows links and outlines, over the libraries listed below.

The plan: a C# and WinUI 3 app, PDFium for PDFs, an offscreen WebView2 to
typeset Markdown into pages, and the Markdown pipeline shared with the Mac
app from its Swift package.

To try it without building it, see [TESTING.md](TESTING.md).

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
  needs at run time, for shipping. On an ARM64 PC add `-Architecture arm64`.
- `tools/Test-Architecture.ps1`: fails if a DLL is for the wrong processor. The
  collecting and publishing scripts run it.
- `tools/make-icon.swift`: draws the app's icon and those of its files, from the
  Mac app's artwork, and writes everything in `src/Glassine.App/Assets`. Needs a
  Mac with Xcode: `swift tools/make-icon.swift src/Glassine.App/Assets`.
- `src/Glassine.Typeset`: turns Markdown into a PDF with an offscreen WebView2.
  The PDF has the headings as its bookmarks. Windows only. A Mac compiles it
  but cannot run it.
- `tests/Glassine.Typeset.Tests`: its tests. `dotnet test Glassine.slnx` runs
  them on Windows and passes over them on a Mac. They need the WebView2 runtime.
  `FontPages.cs` there prints a sample of every Markdown style for choosing
  fonts; only the Font pages workflow runs it.
- `src/Glassine.Viewer`: the rules of the viewer: page layout, tiles and their
  cache, zoom, scrolling, dark paper, selecting, finding, links, outlines,
  highlights, saving, settings, recent documents, places kept and following files
  that change. Needs no PC.
- `tests/Glassine.Viewer.Tests`: its tests.
- `src/Glassine.App`: the app. See below.
- `tests/Glassine.App.Automation`: drives the app from outside: photographs,
  launch times, scrolling.
- `tests/Glassine.App.SmokeTests`: opens the app, uses it, and sees that it quits.

## The app

`Glassine.App.slnx` holds the app and what it needs. It is apart from
`Glassine.slnx` because the XAML compiler runs only on Windows.

    ./tools/Publish-App.ps1 -Variants aot -Destination artifacts/app
    artifacts/app/aot/Glassine.exe sample.pdf

Help > About Glassine names the commit if `GlassineCommit` was set to it for the
build, as the App workflow does. Otherwise it says 'Local build'.

By default it is an ordinary folder with an exe, carrying the Windows App SDK.
`-p:WindowsPackageType=MSIX` makes a package from the same project. The identity
in the package manifest is a placeholder.

For ARM64 add `-Runtime win-arm64`, with `GlassineNativeDir` set to DLLs
collected on an ARM64 PC. Sizes:

| | x64 | ARM64 |
| --- | ---: | ---: |
| Swift Markdown library and its runtime | 65.5 MB, 19 DLLs | 64.7 MB, 18 DLLs |
| Package (MSIX, Native AOT) | 33.0 MB | 32.1 MB |
| Folder with the exe (Native AOT) | 136.5 MiB | 142.6 MiB |

To test and time a build, on a PC that nobody is using meanwhile:

    $env:GLASSINE_APP = "$PWD/artifacts/app/aot/Glassine.exe"
    dotnet test tests/Glassine.App.SmokeTests

The tests that look at printed pages are left out unless `GLASSINE_PRINTED` names a
file that the default printer prints to. The App workflow adds such a printer.

    dotnet run --project tests/Glassine.App.Automation -c Release -- measure $env:GLASSINE_APP aot artifacts/measured
    dotnet run --project tests/Glassine.App.Automation -c Release -- scroll $env:GLASSINE_APP aot artifacts/measured

A first or cold launch that shows no window within 25 seconds is listed in the
timings with what it was doing, and left out of the median; a warm one ends the
timing as a failure.

### Keyboard shortcuts

| Action | Windows | Mac |
| --- | --- | --- |
| Open | Ctrl+O | ⌘O |
| New tab | Ctrl+T | ⌘T |
| Recent documents | Ctrl+Shift+O | ⇧⌘O |
| Close the tab, and the window with the last | Ctrl+W | ⌘W |
| Close the window | Alt+F4 | its close button |
| Next tab | Ctrl+Tab | ⌃Tab |
| Previous tab | Ctrl+Shift+Tab | ⌃⇧Tab |
| Open the chosen recent document | Enter, or click it twice | the same |
| Take it off the list | Delete | Delete |
| Save now | Ctrl+S | ⌘S |
| Save as | Ctrl+Shift+S | ⇧⌘S |
| Print | Ctrl+P | ⌘P |
| Export as PDF | Ctrl+Shift+E | ⇧⌘E |
| Settings | Ctrl+, | ⌘, |
| Undo | Ctrl+Z | ⌘Z |
| Redo | Ctrl+Y, Ctrl+Shift+Z | ⇧⌘Z |
| Copy | Ctrl+C | ⌘C |
| Copy without cleanup | Ctrl+Shift+C | ⌥⌘C |
| Select all | Ctrl+A | ⌘A |
| Highlight the selection in yellow | Ctrl+Shift+H | ⇧⌘H |
| Go to the highlight chosen in the sidebar | Click it, or move to it with the arrows | the same, or Return |
| Delete the highlights chosen in the sidebar | Delete | Delete |
| Copy the highlights chosen in the sidebar | Ctrl+C | ⌘C |
| Finish a note | Ctrl+Enter | ⌘Return |
| Show the highlights | (View menu) | ⌥⌘5 |
| Find | Ctrl+F | ⌘F |
| Next match | F3, or Enter in the find field | ⌘G, or Return in the search field |
| Previous match | Shift+F3, or Shift+Enter in the find field | ⇧⌘G, or ⇧Return in the search field |
| Find what is selected | Ctrl+E | ⌘E |
| End finding | Esc in the find field or the results | Esc in the search field |
| Extend the selection | Shift+click | Shift+click |
| Open the menu of the selection or the chosen row | Shift+F10, or the menu key | |
| Keyboard shortcuts | F1 | |
| Move between the toolbar, Find, the sidebar and the document | F6, Shift+F6 | |
| Read or select the page as text when copying is allowed | Ctrl+Shift+R | |
| Show or hide the sidebar | F4 | ⌃⌘S |
| Zoom in | Ctrl+=, Ctrl+Shift+=, Ctrl+numpad +, Ctrl+wheel up | ⌘= |
| Zoom out | Ctrl+-, Ctrl+numpad -, Ctrl+wheel down | ⌘- |
| Fit width | Ctrl+0 | ⌘0 (Zoom to Fit) |
| Actual size | Ctrl+1 | ⌘1 |
| Next page | Down, Right | ↓, → |
| Previous page | Up, Left | ↑, ← |
| First page | Ctrl+Up, Home | ⌘↑ |
| Last page | Ctrl+Down, End | ⌘↓ |
| A window down | Page Down, Space | Page Down, Space |
| A window up | Page Up, Shift+Space | Page Up, Shift+Space |
| Go to a page by number or label, or a percentage in continuous Markdown | Ctrl+G, or click the page number | ⌥⌘G, or click the page number |
| Back to where the last jump began | Alt+Left, or the mouse's back button | ⌘[ |
| Forward again | Alt+Right, or the mouse's forward button | ⌘] |
| Go to a heading in the sidebar | Click it, or move to it with the arrows | the same |
| Close or open a heading in the sidebar | Left, Right, or click its arrow | ←, → |

With a mouse or pen, drag to select. With the mouse, click twice for a word and three times for a
line.

Copy joins the lines of a paragraph and the words broken at their ends. Copy
Without Cleanup gives the text line by line, as it is on the page.

The right button opens a menu on the page, a tab, a recent document and a
highlight in the sidebar. It leaves the selection as it is. Unlike the Mac's, the
page's menu has nothing for looking words up or searching the web, because
Glassine hands Windows only links and files.

A click on a link follows it. Links within a document, and the headings in the
sidebar, bring their place to the top of the window. What happens to a link that
leads elsewhere depends on its address:

- Web and mail addresses open in the browser or mail app.
- A link to a PDF or Markdown file opens it in a tab. Any other file or folder
  is shown in File Explorer and not opened.
- An address for another app is shown in full, with a question first.
- Glassine refuses, and says so: files on other computers (except from a document
  on the same network share), shortcuts, device names, and addresses that
  change Windows settings, search or run scripts.

The rules are in `src/Glassine.Core/LinkPolicy.cs`.

Highlights are written into the PDF itself a moment after each change, and on
closing. The page's own menu (right button, or the menu key) has the other
colours, notes and deleting. On dark paper a highlight is drawn in a darker tint of
its colour, so that the light letters on it can be read; the PDF keeps the colour
itself. The Mac app has no such tints.

Export as PDF, in the File menu, writes a PDF where you choose. As on the Mac:

- Markdown is exported from what is on screen, with its headings as bookmarks and
  its links. It is always in Letter pages, also if it is read as one continuous page.
- A PDF is exported as it is, highlights included, saved or not. If nothing was
  changed since it was opened, the copy is the same byte for byte. A protected PDF stays
  protected.

An export never replaces the document it is made from. For a PDF the name suggested is that
of the document with 'copy' after it; the Mac suggests the document's own name.

Print opens Windows' own print dialog, with a preview. On paper are the pages
in their own colours, whatever paper they have on screen, and highlights, but not the
text of notes or what is selected or found. Highlights and other marks that their
PDF says not to print are left out. As on the Mac, a page is printed at its own size, in
the middle of the sheet, and turned if it lies the other way. What is larger
than the sheet is cut off, unless 'Fit to paper' is chosen under Scaling, which the
Mac does not have. Glassine draws the pages at 300 dots to the inch and
gives Windows those pictures, so no other program is handed the file. (The Mac sends
text as text.) A PDF that does not allow printing cannot be printed. Nor can
anything while Glassine runs as administrator, because Windows then does not show
its dialog.

When another program writes an open file, Glassine reads it again by itself:
Markdown is typeset anew and stays at the same heading, a PDF stays at the same
page, and what was searched for is searched for again. What was open stays in
sight until the new version is ready, and also when the file is deleted or cannot
be read. A warning offers a retry if the file stays unavailable. If part of
a page fails to draw, a separate warning identifies the page and offers a retry.

- The file on disk wins over highlights that are not saved yet. Glassine does not
  write over it, and offers those that are not in it as Markdown. Escape and
  cancelling the picker keep the recovery available. Discard asks for confirmation.
- Only the document itself is watched, not the pictures in a Markdown file. They are
  read again when it is saved.

A file is also looked at whenever its tab or window comes to the front, because
Windows does not tell of every change on a network drive.

The first highlight brings a question: whether to put a name on highlights and
notes, and which. The answer is in Settings.

A file opens in a tab, or in the tab it is in already. Opening one while
Glassine is running gives it to the window there is. A new tab lists the
documents opened lately. Drop PDF and Markdown files from Explorer onto
the reader or use Open file. A document opens where it was left, at the same zoom.
Settings links to Windows Default apps for choosing file associations.

Find can match a phrase across a line break. It borrows the sidebar for results,
then restores the previous pane. In a narrow window the sidebar overlays the
document. Open it with F4 to see the results. The zoom value opens a menu.
Page Text exposes the current page's extracted text to keyboard and screen
reader users. Reading order depends on the PDF. Scans need a text layer.

The File menu exports all highlights and notes. To export only certain
passages and their notes, select them in Highlights and use Export Selected
from the context menu. Save As warns if the destination is already open.

Settings also has the app's appearance, the dark paper, and the style, text size
and layout of Markdown. Everything chosen there is seen at once. Choosing
a paper in View leaves the window appearance alone. Original Colors restores
the page colours. Changing appearance or inversion in Settings clears a light
window's explicit paper override.

A protected PDF asks for its password in its tab. The password is kept in memory
until the tab closes and is never written down. Highlights cannot be made in a
protected PDF.

What Glassine keeps is in `%LOCALAPPDATA%\Glassine`:

- `settings.json`: the settings.
- `settings.history.json`: the paths of the last 30 documents opened, when, and
  how many pages they had; and for the last 500 read, the path, page, place on
  it, zoom, whether the sidebar was open, and when. Also where the window was.
- `errors.log`: the errors that ended the app, if any did, and a few that it got
  over. They can name files.
- `Typesetter`: the WebView2 runtime's own files. It runs in private mode, so
  no document is among them.

Clear History, in the File menu, in Settings and on the list of recent documents,
takes all but the window out of the second file. The documents are not touched. Those that are open stay
open, and the place in them is kept again. (On the Mac, Clear Menu empties only the
system's list of recent files.)

The sidebar key is F4, since Ctrl+Win+S is not an app's to take. Arrows move
by a page, as on the Mac.

## License

MIT. See [LICENSE](LICENSE).
