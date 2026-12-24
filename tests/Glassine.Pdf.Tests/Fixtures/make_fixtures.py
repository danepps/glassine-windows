#!/usr/bin/env python3
"""Writes the hand-made fixture PDFs beside this script. See README.md.

Every word is invented. The files are written object by object, so they carry
only the metadata spelled out here, and come out byte for byte
the same on every run (except locked.pdf, whose encryption uses random keys).
"""
import struct
import os
import subprocess
import sys
import zlib

HERE = os.path.dirname(os.path.abspath(__file__))

# Helvetica's advance widths for codes 32 to 126, in thousandths of the size.
WIDTHS = [
    278, 278, 355, 556, 556, 889, 667, 191, 333, 333, 389, 584, 278, 333, 278, 278,
    556, 556, 556, 556, 556, 556, 556, 556, 556, 556, 278, 278, 584, 584, 584, 556,
    1015, 667, 667, 722, 722, 667, 611, 778, 722, 278, 500, 667, 556, 833, 722, 778,
    667, 778, 722, 667, 611, 722, 667, 944, 667, 667, 611, 278, 278, 278, 469, 556,
    333, 556, 556, 500, 556, 556, 278, 556, 556, 222, 222, 500, 222, 833, 556, 556,
    556, 556, 333, 500, 278, 556, 500, 722, 500, 500, 500, 334, 260, 334, 584]


def width(text, size):
    return sum(WIDTHS[ord(c) - 32] if 32 <= ord(c) < 127 else 556 for c in text) * size / 1000


def literal(text):
    """A PDF string: WinAnsi inside page content, UTF-16 where it does not fit."""
    data = text.encode("cp1252")
    out = b"("
    for byte in data:
        if byte in b"()\\":
            out += b"\\" + bytes([byte])
        elif 32 <= byte < 127:
            out += bytes([byte])
        else:
            out += b"\\%03o" % byte
    return (out + b")").decode("ascii")


def unicode_string(text):
    return "<FEFF" + text.encode("utf-16-be").hex().upper() + ">"


class Pdf:
    def __init__(self, version="1.7"):
        self.version = version
        self.objects = [None]

    def reserve(self):
        self.objects.append(None)
        return len(self.objects) - 1

    def add(self, body, number=None):
        number = number or self.reserve()
        self.objects[number] = body.encode("latin-1") if isinstance(body, str) else body
        return number

    def stream(self, data, extra="", number=None, compress=False):
        data = data.encode("latin-1") if isinstance(data, str) else data
        if compress:
            data = zlib.compress(data, 9)
            extra += " /Filter /FlateDecode"
        head = f"<< /Length {len(data)} {extra} >>\nstream\n".encode("latin-1")
        return self.add(head + data + b"\nendstream", number)

    def bytes(self, root, info=None):
        out = f"%PDF-{self.version}\n%\xe2\xe3\xcf\xd3\n".encode("latin-1")
        offsets = []
        for number, body in enumerate(self.objects[1:], 1):
            offsets.append(len(out))
            out += f"{number} 0 obj\n".encode() + body + b"\nendobj\n"
        xref = len(out)
        out += f"xref\n0 {len(self.objects)}\n0000000000 65535 f \n".encode()
        for offset in offsets:
            out += f"{offset:010d} 00000 n \n".encode()
        trailer = f"<< /Size {len(self.objects)} /Root {root} 0 R"
        if info:
            trailer += f" /Info {info} 0 R"
        return out + f"trailer\n{trailer} >>\nstartxref\n{xref}\n%%EOF\n".encode()


def show(x, y, text, size=12, mode=0, font="F1"):
    render = f"{mode} Tr " if mode else ""
    return f"BT /{font} {size} Tf {render}{x} {y} Td {literal(text)} Tj ET\n"


def wrap(text, limit, size=12):
    """Lines no wider than the limit, broken at spaces and after the marks a
    word processor breaks an address on."""
    pieces, piece = [], ""
    for c in text:
        piece += c
        if c in " -/":
            pieces.append(piece)
            piece = ""
    pieces.append(piece)
    lines, line = [], ""
    for piece in pieces:
        if line and width((line + piece).rstrip(), size) > limit:
            lines.append(line.rstrip())
            line = ""
        line += piece
    return lines + ([line.rstrip()] if line.strip() else [])


class Pages:
    """A document of plain pages sharing Helvetica."""

    def __init__(self, version="1.7"):
        self.pdf = Pdf(version)
        self.catalog = self.pdf.reserve()
        self.tree = self.pdf.reserve()
        self.font = self.pdf.add(
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>")
        self.numbers = []

    def reserve(self, count):
        self.numbers = [self.pdf.reserve() for _ in range(count)]

    def page(self, index, content, extra="", resources="", box="0 0 612 792"):
        body = self.pdf.stream(content)
        self.pdf.add(
            f"<< /Type /Page /Parent {self.tree} 0 R /MediaBox [{box}] /Contents {body} 0 R"
            f" /Resources << /Font << /F1 {self.font} 0 R >> {resources} >> {extra} >>",
            self.numbers[index])

    def finish(self, extra="", info=None):
        kids = " ".join(f"{n} 0 R" for n in self.numbers)
        self.pdf.add(f"<< /Type /Pages /Count {len(self.numbers)} /Kids [{kids}] >>", self.tree)
        self.pdf.add(f"<< /Type /Catalog /Pages {self.tree} 0 R {extra} >>", self.catalog)
        return self.pdf.bytes(self.catalog, info)


def save(name, data):
    with open(os.path.join(HERE, name), "wb") as file:
        file.write(data)
    print(f"{name}: {len(data)} bytes")


# ---------------------------------------------------------------- almanac.pdf

PARAGRAPHS = [
    ["The keeper of the harbour writes down the tide twice a day. The ledger is older than",
     "the lighthouse, and its first pages are ruled by hand. Nobody has ever found a missing",
     "entry, though several are smudged by rain.",
     "",
     "See the tide tables, the glossary, the last chapter or the plan for next season."],
    ["Chapter two concerns the ferry. It leaves at nine, unless the wind is from the east,",
     "in which case it leaves when the captain says so. A caf\xe9 on the pier sells tea to those",
     "who are waiting, and the Caf\xe9 Bell rings before each departure.",
     "",
     "The ferry carries bicycles, post, and on Thursdays a piano."],
    ["Glossary. Neap: the smallest tide of the fortnight. Spring: the largest, which has",
     "nothing to do with the season. Slack: the quiet between the two."],
]


def almanac():
    doc = Pages()
    pdf = doc.pdf
    doc.reserve(3)
    one, two, three = doc.numbers
    titles = ["Chapter One: The Ledger", "Chapter Two: The Ferry", "Chapter Three: Glossary"]
    annotations = [[], [], []]

    def link(page, rect, target):
        annotations[page].append(pdf.add(
            f"<< /Type /Annot /Subtype /Link /Rect [{rect}] /Border [0 0 0] {target} >>"))

    link(0, "94 640 154 654", "/A << /S /URI /URI (https://example.org/tides?table=2) >>")
    link(0, "175 640 224 654", "/Dest (glossary)")
    link(0, "245 640 312 654", f"/A << /S /GoTo /D [{three} 0 R /XYZ 72 700 0] >>")
    link(0, "330 640 376 654", "/A << /S /URI /URI (plans/next%20season.md) >>")
    link(1, "72 100 200 114", f"/Dest [{one} 0 R /FitH 720]")

    # Marks another program left, with keys this library knows nothing about.
    popup, marked, reply = pdf.reserve(), pdf.reserve(), pdf.reserve()
    pdf.add(f"<< /Type /Annot /Subtype /Highlight /Rect [72 666 170 680] /QuadPoints"
            f" [72 680 170 680 72 666 170 666] /C [0.5 1 0.5] /CA 0.5 /F 4 /T (Second Reader)"
            f" /NM (mark-0001) /CreationDate (D:20260102030405Z) /M (D:20260203040506+01'00')"
            f" /Subj (Highlight) /RC (<p>Rich</p>) /Contents (Compare the 1902 ledger)"
            f" /Popup {popup} 0 R /ZZKept (untouched) >>", marked)
    pdf.add(f"<< /Type /Annot /Subtype /Popup /Rect [400 600 580 700] /Parent {marked} 0 R"
            f" /Open false >>", popup)
    pdf.add(f"<< /Type /Annot /Subtype /Text /Rect [72 666 90 684] /IRT {marked} 0 R"
            f" /T (Third Reader) /Contents (Agreed) /NM (mark-0002) /F 28 >>", reply)
    annotations[1] += [marked, popup, reply]
    appearance = pdf.stream("1 0 0 RG 2 w 1 1 98 48 re S",
                            "/Type /XObject /Subtype /Form /BBox [0 0 100 50]")
    annotations[1].append(pdf.add(
        f"<< /Type /Annot /Subtype /Square /Rect [300 200 400 250] /C [1 0 0] /F 4 /BS << /W 2 >>"
        f" /AP << /N {appearance} 0 R >> /ZZKept (untouched) >>"))
    annotations[1].append(pdf.add(
        "<< /Type /Annot /Subtype /Ink /Rect [300 100 400 150] /C [0 0 1] /F 132"
        " /InkList [[305 105 350 145 395 105]] /Contents (Locked scribble) >>"))

    # A small form.
    field_look = pdf.stream("/Tx BMC q BT /F1 12 Tf 2 4 Td (Harbour) Tj ET Q EMC",
                            "/Type /XObject /Subtype /Form /BBox [0 0 150 18]"
                            f" /Resources << /Font << /F1 {doc.font} 0 R >> >>")
    field = pdf.add(
        "<< /Type /Annot /Subtype /Widget /FT /Tx /T (place) /V (Harbour) /Rect [72 200 222 218]"
        f" /F 4 /DA (/F1 12 Tf 0 g) /AP << /N {field_look} 0 R >> /P {three} 0 R >>")
    tick_on = pdf.stream("q 0 0 0 rg 3 3 8 8 re f Q", "/Type /XObject /Subtype /Form /BBox [0 0 14 14]")
    tick_off = pdf.stream("", "/Type /XObject /Subtype /Form /BBox [0 0 14 14]")
    tick = pdf.add(
        "<< /Type /Annot /Subtype /Widget /FT /Btn /T (insured) /V /Yes /AS /Yes /F 4"
        f" /Rect [72 170 86 184] /AP << /N << /Yes {tick_on} 0 R /Off {tick_off} 0 R >> >>"
        f" /P {three} 0 R >>")
    annotations[2] += [field, tick]
    form = (f"/AcroForm << /Fields [{field} 0 R {tick} 0 R] /DA (/F1 12 Tf 0 g)"
            f" /DR << /Font << /F1 {doc.font} 0 R >> >> >>")

    for index, lines in enumerate(PARAGRAPHS):
        content = show(72, 720, titles[index], 18)
        for row, line in enumerate(lines):
            if line:
                content += show(72, 700 - 14 * row, line)
        listed = " ".join(f"{n} 0 R" for n in annotations[index])
        doc.page(index, content, f"/Annots [{listed}]")

    # Chapter One open, with a closed section inside it; Chapter Two; a web link.
    root, first, section, detail, second, web = (pdf.reserve() for _ in range(6))
    pdf.add(f"<< /Type /Outlines /First {first} 0 R /Last {web} 0 R /Count 4 >>", root)
    pdf.add(f"<< /Title (Chapter One) /Parent {root} 0 R /Next {second} 0 R /First {section} 0 R"
            f" /Last {section} 0 R /Count 1 /Dest [{one} 0 R /XYZ 72 734 0] >>", first)
    pdf.add(f"<< /Title {unicode_string('Tides – 潮汐')} /Parent {first} 0 R /First {detail} 0 R"
            f" /Last {detail} 0 R /Count -1 /Dest [{one} 0 R /XYZ null 690 null] >>", section)
    pdf.add(f"<< /Title (The first entry) /Parent {section} 0 R"
            f" /A << /S /GoTo /D (first-entry) >> >>", detail)
    pdf.add(f"<< /Title (Chapter Two) /Parent {root} 0 R /Prev {first} 0 R /Next {web} 0 R"
            f" /Dest [{two} 0 R /Fit] >>", second)
    pdf.add(f"<< /Title (Tide tables online) /Parent {root} 0 R /Prev {second} 0 R"
            f" /A << /S /URI /URI (https://example.org/tides) >> >>", web)

    attachment = pdf.stream("tide,hour\nneap,4\n", "/Type /EmbeddedFile")
    names = (f"/Names << /Dests << /Names [(first-entry) [{one} 0 R /XYZ 72 672 0]"
             f" (glossary) << /D [{three} 0 R /XYZ 72 712 1.5] >>] >>"
             f" /EmbeddedFiles << /Names [(tides.csv) << /Type /Filespec /F (tides.csv)"
             f" /EF << /F {attachment} 0 R >> >>] >> >>")
    xmp = pdf.stream(
        '<?xpacket begin="" id="W5M0MpCehiHzreSzNTczkc9d"?>\n'
        '<x:xmpmeta xmlns:x="adobe:ns:meta/"><rdf:RDF xmlns:rdf="http://www.w3.org/1999/02/22-rdf-syntax-ns#">'
        '<rdf:Description rdf:about="" xmlns:dc="http://purl.org/dc/elements/1.1/"><dc:title><rdf:Alt>'
        '<rdf:li xml:lang="x-default">The Harbour Almanac</rdf:li></rdf:Alt></dc:title>'
        '</rdf:Description></rdf:RDF></x:xmpmeta>\n<?xpacket end="r"?>',
        "/Type /Metadata /Subtype /XML")
    info = pdf.add(f"<< /Title {unicode_string('The Harbour Almanac — 港')} /Author (Sample Author)"
                   " /Subject (Tides and ferries) /Keywords (tide, ferry) /Creator (make_fixtures.py)"
                   " /Producer (make_fixtures.py) /CreationDate (D:20260102030405-05'00')"
                   " /ModDate (D:20260203040506Z) >>")
    return doc.finish(f"/Outlines {root} 0 R {form} {names} /Metadata {xmp} 0 R /Lang (en)"
                      " /PageMode /UseOutlines", info)


# ---------------------------------------------------------------- small files

def labels():
    doc = Pages()
    doc.reserve(7)
    for index in range(7):
        doc.page(index, show(72, 720, f"Sheet {index + 1}"))
    return doc.finish("/PageLabels << /Nums [0 << /S /r >> 3 << /S /D >> 5 << /S /D /P (A-) >>] >>")


def rotated():
    """The same page turned four ways, each page's words set to read upright."""
    doc = Pages()
    doc.reserve(4)
    turns = {0: "1 0 0 1 72 700", 90: "0 1 -1 0 112 72", 180: "-1 0 0 -1 540 92", 270: "0 -1 1 0 500 720"}
    for index, (angle, matrix) in enumerate(turns.items()):
        lines = [f"Turned by {angle} degrees", "the second line reads on", "and the third ends here"]
        content = "BT /F1 14 Tf " + matrix + " Tm 18 TL " + " T* ".join(f"{literal(t)} Tj" for t in lines) + " ET\n"
        doc.page(index, content + "0.9 0.2 0.2 rg 20 30 40 10 re f\n", f"/Rotate {angle}")
    return doc.finish()


def cropped():
    """A page box away from the origin and a crop box inside it; the second page is also turned."""
    doc = Pages()
    doc.reserve(2)
    content = (show(150, 400, "Inside the crop box") + show(60, 60, "Outside the crop box")
               + "0 0 1 rg 100 150 20 10 re f\n")
    for index, extra in enumerate(["", "/Rotate 90"]):
        doc.page(index, content, f"/CropBox [100 150 400 550] {extra}", box="50 50 650 850")
    return doc.finish()


def columns():
    """Two justified-looking columns with words broken at line ends, and a second page
    holding only the broken word the Mac's own test uses."""
    left = ["The harbour board met on the first", "Monday to consider whether the consti-",
            "tution of the ferry company allowed a", "second boat. The well-", "known objections were read aloud, and",
            "the chair asked for calm."]
    right = ["Nothing was decided. The minutes were", "sent to the printer, who lost them, and",
             "the matter was taken up again the fol-", "lowing spring by a new board."]
    doc = Pages()
    doc.reserve(2)
    content = "".join(show(72, 700 - 14 * i, t, 11) for i, t in enumerate(left))
    content += "".join(show(320, 700 - 14 * i, t, 11) for i, t in enumerate(right))
    doc.page(0, content)
    doc.page(1, show(48, 730, "The text of the consti-", 14) + show(48, 713, "tution says otherwise.", 14))
    return doc.finish()


ADDRESS_ENDING_IN_SLASH = ("https://example.org/2026/11/09/the-reverse-lighthouse-scenario-keepers-may-only-"
                           "need-to-wait-rather-than-paint-it/")
ADDRESS_LONG = ("https://www.example.com/news/harbour/article/final-2026-ferry-timetable-results-islands-"
                "clinch-6-sailings-with-the-new-pier-what-they-can--and-cant--do-next-184618858.html")


def addresses():
    """Printed addresses that are not links, wrapped at hyphens and slashes. The first ends
    its paragraph in a slash and the next paragraph begins with a word."""
    doc = Pages()
    doc.reserve(1)
    paragraphs = [f"Lighthouse Weekly, Nov. 9, 2026: {ADDRESS_ENDING_IN_SLASH}",
                  "Marquee Poll of Ferry Riders, Nov. 2026.",
                  f"Harbour News, Nov. 20, 2026: {ADDRESS_LONG}",
                  "Closing paragraph with enough words in it to run onto a second line of the page, so the "
                  "column has an ordinary right margin to measure."]
    content, y = "", 720
    for paragraph in paragraphs:
        for line in wrap(paragraph, 468):
            content += show(72, y, line)
            y -= 14
        y -= 12
    doc.page(0, content)
    return doc.finish()


def scan():
    """Pages like a scanner's: a picture of the page with its words over it, unseen. Page 1:
    invisible words over the picture. Page 2: a picture alone. Page 3: ordinary words painted
    over by the picture. Page 4: an ordinary page with a small picture. Page 5: the picture in
    four strips. Page 6: ordinary visible words on a full-page background."""
    doc = Pages()
    pdf = doc.pdf
    doc.reserve(6)
    rows = []
    for y in range(99):
        ink = 8 <= y < 92 and y % 3 == 1
        rows.append(bytes(0x60 if ink and 8 <= x < 66 else 0xFF for x in range(76)))
    picture = pdf.stream(b"".join(rows), "/Type /XObject /Subtype /Image /Width 76 /Height 99"
                         " /ColorSpace /DeviceGray /BitsPerComponent 8", compress=True)
    images = f"/XObject << /Im1 {picture} 0 R >>"
    full = "q 612 0 0 792 0 0 cm /Im1 Do Q\n"

    def words(mode):
        return "".join(show(72, 700 - 14 * i, f"Line {i} where scholars argue the point.", 11, mode)
                       for i in range(20))
    figure = "/Figure << /MCID 0 >> BDC\n" + full + "EMC\n"
    doc.page(0, figure + words(3), "/StructParents 0", images)
    doc.page(1, full, "", images)
    doc.page(2, words(0) + full, "", images)
    doc.page(3, words(0) + "q 80 0 0 60 400 100 cm /Im1 Do Q\n", "", images)
    doc.page(4, "".join(f"q 612 0 0 198 0 {198 * i} cm /Im1 Do Q\n" for i in range(4)) + words(3), "", images)
    doc.page(5, full + words(0), "", images)
    root, element = pdf.reserve(), pdf.reserve()
    pdf.add(f"<< /Type /StructTreeRoot /K {element} 0 R /ParentTree << /Nums [0 [{element} 0 R]] >> >>", root)
    pdf.add(f"<< /Type /StructElem /S /Figure /P {root} 0 R /Pg {doc.numbers[0]} 0 R /K 0 >>", element)
    return doc.finish(f"/MarkInfo << /Marked true >> /StructTreeRoot {root} 0 R")


def box_font(advances, blank, boxes={}):
    """A TrueType font of plain boxes: the least a renderer will accept. `boxes`
    has the left and right edges of glyphs that do not keep to their advance."""
    def table_sum(data):
        data += b"\0" * (-len(data) % 4)
        return sum(struct.unpack(f">{len(data) // 4}I", data)) & 0xFFFFFFFF

    glyf, loca, hmtx = b"", [0], b""
    for glyph, advance in enumerate(advances):
        # A mark that takes no room sits over the letter before it.
        left, right, bottom, top = (50, advance - 50, 0, 700) if advance else (-300, -200, 720, 790)
        left, right = boxes.get(glyph, (left, right))
        if glyph not in blank:
            glyf += struct.pack(">hhhhhHH4B4h4h", 1, left, bottom, right, top, 3, 0, 1, 1, 1, 1,
                                left, 0, right - left, 0, bottom, top - bottom, 0, bottom - top)
        glyf += b"\0" * (-len(glyf) % 4)
        loca.append(len(glyf))
        hmtx += struct.pack(">Hh", advance, left)
    count = len(advances)
    tables = {
        b"glyf": glyf,
        b"head": struct.pack(">IIIIHHQQhhhhHHhhh", 0x10000, 0x10000, 0, 0x5F0F3CF5, 0, 1000, 0, 0,
                             -300, 0, 950, 790, 0, 8, 2, 1, 0),
        b"hhea": struct.pack(">IhhhHhhhhhhhhhhhH", 0x10000, 800, -200, 0, 1000, -300, 0, 950, 1, 0, 0,
                             0, 0, 0, 0, 0, count),
        b"hmtx": hmtx,
        b"loca": struct.pack(f">{len(loca)}I", *loca),
        b"maxp": struct.pack(">IH13H", 0x10000, count, 4, 1, 0, 0, 1, 0, 0, 0, 0, 0, 0, 0, 0),
    }
    directory, body, offset = b"", b"", 12 + 16 * len(tables)
    for tag, data in sorted(tables.items()):
        directory += tag + struct.pack(">III", table_sum(data), offset + len(body), len(data))
        body += data + b"\0" * (-len(data) % 4)
    return struct.pack(">IHHHH", 0x10000, len(tables), 64, 2, 32) + directory + body


def scripts():
    """Chinese, Japanese, Hebrew, Arabic, accents typed both ways, ligatures and characters outside
    the basic plane. The font embedded is made here and draws a box for every character: a composite
    font names its characters in a ToUnicode map, which is all that text extraction needs. It has
    to be embedded because PDFium leaves out characters its substitute font has no shape for."""
    size = 20
    # Text in reading order, and whether it runs right to left.
    lines = [("港口在早晨很安静", False), ("みなとの朝は静かです", False),
             ("שלום לנמל", True), ("مرحبا بالميناء", True),
             ("\U0001D400\U0001D401 maths \U0001F6A2 ship", False),
             ("e\u0301te\u0301 \xe9t\xe9 co\ufb00ee o\ufb03ce stra\xdfe", False)]
    codes, content, y = {}, "", 700
    for text, rtl in lines:
        advance = 0
        clusters = []
        for c in text:
            code = codes.setdefault(c, len(codes) + 1)
            clusters.append((code, 0 if c == "\u0301" else 500 if ord(c) < 0x2000 else 1000))
        total = sum(w for _, w in clusters) * size / 1000
        for code, w in clusters:
            w = w * size / 1000
            x = 540 - advance - w if rtl else 72 + advance
            content += f"BT /F2 {size} Tf {x:g} {y} Td <{code:04X}> Tj ET\n"
            advance += w
        assert abs(advance - total) < 0.001
        y -= 30
    doc = Pages()
    pdf = doc.pdf
    doc.reserve(1)
    pairs = "\n".join(f"<{code:04X}> <{c.encode('utf-16-be').hex().upper()}>" for c, code in codes.items())
    cmap = pdf.stream(
        "/CIDInit /ProcSet findresource begin\n12 dict begin\nbegincmap\n/CMapName /Fixture def\n"
        "/CMapType 2 def\n1 begincodespacerange\n<0000> <FFFF>\nendcodespacerange\n"
        f"{len(codes)} beginbfchar\n{pairs}\nendbfchar\nendcmap\nend\nend\n")
    advances = {code: 0 if c == "\u0301" else 500 if ord(c) < 0x2000 else 1000 for c, code in codes.items()}
    font_file = pdf.stream(box_font([500] + [advances[code] for code in sorted(advances)], {codes[" "]}))
    widths = " ".join(f"{code} [{0 if c == chr(0x301) else 500 if ord(c) < 0x2000 else 1000}]"
                      for c, code in codes.items())
    descriptor = pdf.add("<< /Type /FontDescriptor /FontName /FixtureSans /Flags 4 /FontBBox [0 -200 1000 800]"
                         " /ItalicAngle 0 /Ascent 800 /Descent -200 /CapHeight 700 /StemV 80"
                         f" /FontFile2 {font_file} 0 R >>")
    child = pdf.add("<< /Type /Font /Subtype /CIDFontType2 /BaseFont /FixtureSans /CIDToGIDMap /Identity"
                    " /CIDSystemInfo << /Registry (Adobe) /Ordering (Identity) /Supplement 0 >>"
                    f" /DW 1000 /W [{widths}] /FontDescriptor {descriptor} 0 R >>")
    font = pdf.add("<< /Type /Font /Subtype /Type0 /BaseFont /FixtureSans /Encoding /Identity-H"
                   f" /DescendantFonts [{child} 0 R] /ToUnicode {cmap} 0 R >>")
    body = pdf.stream(content)
    pdf.add(f"<< /Type /Page /Parent {doc.tree} 0 R /MediaBox [0 0 612 792] /Contents {body} 0 R"
            f" /Resources << /Font << /F2 {font} 0 R >> >> >>", doc.numbers[0])
    return doc.finish()


def ligatures():
    """Glyphs that stand for one ligature character each, as the Mac's typesetting and many other
    programs write them: a ToUnicode map gives U+FB00 to U+FB06. The shapes are Helvetica's fi and fl."""
    joined = "\ufb00\ufb01\ufb02\ufb03\ufb04\ufb05\ufb06"
    lines = [("An o\ufb03cial o\ufb00er to \ufb01nish the wa\ufb04es on the e\ufb03-", 700), ("cient \ufb02ight.", 686),
             ("Fa\ufb06 to the pier.", 640), ("The lo\ufb05 bell.", 594)]
    doc = Pages()
    pdf = doc.pdf
    doc.reserve(1)
    pairs = "\n".join(f"<{code:02X}> <{ord(c):04X}>" for code, c in enumerate(joined, 1))
    cmap = pdf.stream(
        "/CIDInit /ProcSet findresource begin\n12 dict begin\nbegincmap\n/CMapName /Fixture def\n"
        "/CMapType 2 def\n1 begincodespacerange\n<00> <FF>\nendcodespacerange\n"
        f"{len(joined)} beginbfchar\n{pairs}\nendbfchar\nendcmap\nend\nend\n")
    pdf.add("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding << /Type /Encoding"
            f" /Differences [1 /fi /fi /fl /fi /fl /fi /fi] >> /ToUnicode {cmap} 0 R >>", doc.font)
    codes = {c: f"\\{code:03o}" for code, c in enumerate(joined, 1)}
    doc.page(0, "".join(f"BT /F1 12 Tf 72 {y} Td ({''.join(codes.get(c, c) for c in text)}) Tj ET\n" for text, y in lines))
    return doc.finish()


def overhang():
    """Text drawn as Chromium draws it: every letter a piece of its own, in a space of 1/300 inch,
    at four fifths of the size asked for. The f is that of an italic, far wider than its advance."""
    size = 15
    advances = {"f": 278, "i": 278, "l": 278, " ": 250}

    def line(text, x, y, repeat=0.0):
        """`repeat` draws each word again that far to the right, in ems, as programs without a bold font do."""
        out = "BT\n/F2 %d Tf\n" % size
        for word in text.split(" "):
            start = x
            for shift in (0, repeat * size) if repeat else (0,):
                x = start + shift
                for c in word:
                    out += f"1 0 0 -1 {x:g} {y} Tm <{codes[c]:04X}> Tj\n"
                    x += advances.get(c, 500) * size / 1000
                x -= shift
            out += f"1 0 0 -1 {x:g} {y} Tm <{codes[' ']:04X}> Tj\n"
            x += advances[" "] * size / 1000
        return out + "ET\n"

    first = ["An official offer", "off the cliff", "pfff said she"]
    codes = {c: code for code, c in enumerate(sorted(set("".join(first) + "bold in a form")), 1)}
    scale = "q .24 0 0 -.24 0 792 cm q 3.3333333 0 0 3.3333333 300 300 cm\n"
    content = scale + "".join(line(text, 0, 30 * at) for at, text in enumerate(first))
    content += line("bold off", 0, 90, repeat=0.03) + "Q Q\nq 1 0 0 1 0 -120 cm /X1 Do Q\n"

    doc = Pages()
    pdf = doc.pdf
    doc.reserve(1)
    pairs = "\n".join(f"<{code:04X}> <{ord(c):04X}>" for c, code in codes.items())
    cmap = pdf.stream(
        "/CIDInit /ProcSet findresource begin\n12 dict begin\nbegincmap\n/CMapName /Fixture def\n"
        "/CMapType 2 def\n1 begincodespacerange\n<0000> <FFFF>\nendcodespacerange\n"
        f"{len(codes)} beginbfchar\n{pairs}\nendbfchar\nendcmap\nend\nend\n")
    widths = [advances.get(c, 500) for c in codes]
    font_file = pdf.stream(box_font([500] + widths, {codes[" "]}, {codes["f"]: (-170, 470)}))
    descriptor = pdf.add("<< /Type /FontDescriptor /FontName /FixtureItalic /Flags 68 /FontBBox [-200 -200 1000 800]"
                         " /ItalicAngle -16 /Ascent 800 /Descent -200 /CapHeight 700 /StemV 80"
                         f" /FontFile2 {font_file} 0 R >>")
    child = pdf.add("<< /Type /Font /Subtype /CIDFontType2 /BaseFont /FixtureItalic /CIDToGIDMap /Identity"
                    " /CIDSystemInfo << /Registry (Adobe) /Ordering (Identity) /Supplement 0 >>"
                    f" /DW 500 /W [1 [{' '.join(map(str, widths))}]] /FontDescriptor {descriptor} 0 R >>")
    font = pdf.add("<< /Type /Font /Subtype /Type0 /BaseFont /FixtureItalic /Encoding /Identity-H"
                   f" /DescendantFonts [{child} 0 R] /ToUnicode {cmap} 0 R >>")
    fonts = f"/Resources << /Font << /F2 {font} 0 R >>"
    form = pdf.stream(scale + line("official in a form", 0, 0) + "Q Q\n",
                      f"/Type /XObject /Subtype /Form /BBox [0 0 612 792] {fonts} >>")
    body = pdf.stream(content)
    pdf.add(f"<< /Type /Page /Parent {doc.tree} 0 R /MediaBox [0 0 612 792] /Contents {body} 0 R"
            f" {fonts} /XObject << /X1 {form} 0 R >> >> >>", doc.numbers[0])
    return doc.finish()


def signed():
    """A form with an unsigned signature field two levels down, which must stay read-only."""
    doc = Pages()
    pdf = doc.pdf
    doc.reserve(1)
    parent, kid = pdf.reserve(), pdf.reserve()
    pdf.add(f"<< /T (approval) /FT /Sig /Kids [{kid} 0 R] >>", parent)
    pdf.add(f"<< /Type /Annot /Subtype /Widget /T (harbourmaster) /Parent {parent} 0 R"
            f" /Rect [72 100 200 130] /F 4 /P {doc.numbers[0]} 0 R >>", kid)
    doc.page(0, show(72, 720, "Sign below."), f"/Annots [{kid} 0 R]")
    return doc.finish(f"/AcroForm << /Fields [{parent} 0 R] >>")


def main():
    book = almanac()
    save("almanac.pdf", book)
    save("labels.pdf", labels())
    save("rotated.pdf", rotated())
    save("cropped.pdf", cropped())
    save("columns.pdf", columns())
    save("addresses.pdf", addresses())
    save("scan.pdf", scan())
    save("scripts.pdf", scripts())
    save("ligatures.pdf", ligatures())
    save("overhang.pdf", overhang())
    save("signature-field.pdf", signed())
    # Cut off in the first page's text: no pages, no cross-reference table.
    save("damaged.pdf", book[:600])
    plain = os.path.join(HERE, "labels.pdf")
    locked = os.path.join(HERE, "locked.pdf")
    subprocess.run(["qpdf", "--encrypt", "reader", "owner", "256", "--extract=n", "--modify=none", "--",
                    plain, locked], check=True)
    print(f"locked.pdf: {os.path.getsize(locked)} bytes")
    compressed = os.path.join(HERE, "compressed.pdf")
    subprocess.run(["qpdf", "--object-streams=generate", "--deterministic-id",
                    os.path.join(HERE, "almanac.pdf"), compressed], check=True)
    print(f"compressed.pdf: {os.path.getsize(compressed)} bytes")


if __name__ == "__main__":
    sys.exit(main())
