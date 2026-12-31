# Trying Glassine for Windows

Glassine reads PDFs and Markdown. This is an early build. It has run only on
test machines, so expect faults. Work on copies of files that matter: highlights
are written into the PDF itself.

## Get it

You need Windows 11 and a GitHub account. Markdown also needs the WebView2
runtime, which Windows 11 includes.

1. Sign in to GitHub. Without that the downloads cannot be clicked.
2. Open the [newest good builds](https://github.com/danepps/glassine-windows/actions/workflows/app.yml?query=branch%3Amain+is%3Asuccess)
   and click the one at the top.
3. At the bottom of its page, under Artifacts, click `Glassine-x64`. For a PC with
   an ARM processor, such as a Snapdragon, click `Glassine-arm64`. Settings >
   System > About says which you have. Builds are kept for 30 days.
4. Right-click the zip file, choose Extract All, and run `Glassine.exe` in the
   new folder. Keep the folder together: the app needs the files beside it.

Windows will probably say 'Windows protected your PC', because the app is not
signed yet. Click More info, then Run anyway. If there is no Run anyway, Smart
App Control or your organization blocks unsigned apps. Please do not turn that
off for this; just say so in a report.

Nothing is installed. To remove Glassine, delete its folder and the one under
'What it keeps'.

## What works

- PDFs and Markdown in tabs, and a list of recent documents.
- Selecting, copying and finding text.
- Menus on the right button: on a page, a tab, a highlight and a recent document.
- Highlights in several colours, with notes, saved in the PDF.
- Links, the table of contents, back and forward, going to a page.
- Password-protected PDFs, to read but not to highlight.
- Exporting Markdown, or a PDF with its highlights, as a PDF.
- Printing, with a preview, from Windows' print dialog.
- Dark mode, dark paper, zoom, and the style and size of Markdown.
- It opens a document where you left it, and the window as large and where it was.
- When another program saves an open file, Glassine shows the new version.

Open files with Ctrl+O, or drop them on the list of recent documents. The
[README](README.md#keyboard-shortcuts) has all the keys.

## What is missing

- Images from the web in Markdown. Glassine does not go online for a document.
- Updates. Download a newer build instead.
- Opening a file by double-clicking it in File Explorer. For now, right-click
  the file, choose Open with, then Choose another app, and find `Glassine.exe`
  in its folder. This has not been tried on a real PC yet.
- Dragging a tab out to make a window.

## Worth trying

- A long PDF, a scanned one, and one with a password.
- Markdown with tables, and with images from its own folder.
- Highlights and notes: save, then open the PDF in another reader.
- Printing on a real printer, which has not been tried yet: a PDF, Markdown, a
  range of pages, both sides, and a page larger than the paper.
- Exporting Markdown as a PDF, then opening it in another reader.
- Dark mode, with highlights in every colour.
- A display with high scaling, or a second display.
- Editing an open Markdown file in your usual editor and saving it.
- Closing and opening it again quickly.

## Reporting

Write an [issue](https://github.com/danepps/glassine-windows/issues). Issues are
public, so leave out anything private. Please include:

- What you did, what you expected, and what happened.
- The lines in Help > About Glassine. Copy Details copies them.
- The error log, if there is one. About shows where it is. It can contain the
  names and folders of your files, your account name among them, so read it
  and take those out first.
- A screenshot, if it shows the fault and nothing private.

## What it keeps

In `%LOCALAPPDATA%\Glassine` (paste that into File Explorer):

- `settings.json`: your settings.
- `settings.history.json`: the paths of files you opened lately, and your place
  in each, and where the window was. File > Clear History takes the files out.
- `errors.log`: errors that ended the app, or that it got over, if there were any.
- `Typesetter`: files of the WebView2 runtime, which lays out Markdown. Your
  documents are not in it.

It never stores passwords.
