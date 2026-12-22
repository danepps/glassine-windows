# Typeset probe

An experiment, not app code. It checks whether WebView2 can typeset Glassine's
Markdown HTML into PDFs, and whether PDFium can read back what the app needs:
heading links, text, fonts and highlights. Nothing here ships, and nothing in
`src` may depend on it.

It is outside `Glassine.slnx` and runs from `.github/workflows/experiment.yml`,
which uploads the PDFs and a `results.json`. On Windows, with
`GlassineNativeDir` set as the main README describes:

    dotnet run --project experiments/TypesetProbe -- run <output folder>

`analyze <file.pdf>` prints what PDFium reads from one PDF.
