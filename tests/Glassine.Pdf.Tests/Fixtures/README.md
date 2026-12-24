# Test PDFs

Everything in these files is invented: names, addresses, dates and text. None
came from a real document.

`make_fixtures.py` writes all but one of them by hand, object by object, so
that each holds exactly what its tests need. It needs Python 3 and, for
`locked.pdf` and `compressed.pdf`, [qpdf](https://qpdf.sourceforge.io).

- `almanac.pdf`: three pages with an outline, named destinations, links of each
  kind, document information, XMP, an attached file, a form, and on page 2
  annotations as if from other programs (a highlight with a pop-up and a reply,
  a square with its own appearance, a locked drawing). The highlight carries a
  key no program knows, to check that saving keeps it.
- `labels.pdf`: seven pages numbered i, ii, iii, 1, 2, A-1, A-2.
- `rotated.pdf`: pages turned by 0, 90, 180 and 270 degrees, each reading
  upright as shown, with a rectangle at a known place.
- `cropped.pdf`: a crop box away from the origin, with words inside and outside
  it. The second page is turned as well.
- `columns.pdf`: two columns with words broken by hyphens, and a second page
  with a single broken word.
- `addresses.pdf`: web addresses in plain text, wrapped over lines.
- `scan.pdf`: a page image with invisible words; an image alone; words painted
  over by an image; an ordinary page with a small picture; an image in strips
  with invisible words; and visible words on a full-page background.
- `scripts.pdf`: Chinese, Japanese, Hebrew, Arabic, accents typed both ways,
  ligatures, and characters outside the basic plane, in a font made by the
  script that draws a box for each.
- `ligatures.pdf`: words with ligatures, each of which the file says is one
  character, U+FB00 to U+FB06.
- `overhang.pdf`: letters drawn one at a time and scaled down, as Chromium does,
  in a font whose f is wider than its advance; a line drawn twice to look bold;
  and the same in a form.
- `signature-field.pdf`: an empty signature field inside another field.
- `locked.pdf`: `labels.pdf` encrypted. It opens with `reader`; the owner's
  password is `owner`.
- `compressed.pdf`: `almanac.pdf` with its objects and cross-references packed into
  compressed streams, as most programs write them today.
- `damaged.pdf`: the first 600 bytes of a PDF.

`make_pdfkit_fixture.swift` makes the last one, on a Mac:

- `pdfkit-marked.pdf`: `columns.pdf` with highlights, an underline, a
  strikethrough and a text note, made and saved by Apple's PDFKit as the Mac app
  does it. Run it with `TZ=UTC`, or the dates carry the time zone.

PDFKit signs annotations with the name of the Mac account and the file with the
version of macOS. The script puts 'Sample Reader' and 'PDFKit' instead. Before
committing a new or remade file, look through it for names and paths:

    qpdf --qdf --object-streams=disable FILE.pdf - | strings
