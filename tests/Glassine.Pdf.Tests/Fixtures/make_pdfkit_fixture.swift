// Marks up columns.pdf with Apple's PDFKit, as the Mac app does, and writes
// pdfkit-marked.pdf. macOS only. Run from anywhere:
//
//     TZ=UTC swift make_pdfkit_fixture.swift
//
// PDFKit signs annotations with the account's full name and the file with the
// system's version unless told otherwise, so both are replaced here.

import AppKit
import PDFKit

let folder = URL(fileURLWithPath: #filePath).deletingLastPathComponent()
let document = PDFDocument(url: folder.appendingPathComponent("columns.pdf"))!
let date = ISO8601DateFormatter().date(from: "2026-02-03T04:05:06Z")!

func mark(_ page: Int, _ words: String, _ type: PDFAnnotationSubtype, _ rgb: (CGFloat, CGFloat, CGFloat), note: String? = nil) {
    let page = document.page(at: page)!
    let range = (page.string! as NSString).range(of: words)
    precondition(range.location != NSNotFound, words)
    let lines = page.selection(for: range)!.selectionsByLine().map { $0.bounds(for: page) }
    let bounds = lines.reduce(CGRect.null) { $0.union($1) }
    let annotation = PDFAnnotation(bounds: bounds, forType: type, withProperties: nil)
    annotation.color = NSColor(srgbRed: rgb.0 / 255, green: rgb.1 / 255, blue: rgb.2 / 255, alpha: 1)
    annotation.quadrilateralPoints = lines.flatMap { line in
        [CGPoint(x: line.minX, y: line.maxY), CGPoint(x: line.maxX, y: line.maxY),
         CGPoint(x: line.minX, y: line.minY), CGPoint(x: line.maxX, y: line.minY)]
            .map { NSValue(point: CGPoint(x: $0.x - bounds.minX, y: $0.y - bounds.minY)) }
    }
    annotation.contents = note
    annotation.userName = "Sample Reader"
    annotation.modificationDate = date
    page.addAnnotation(annotation)
}

mark(0, "whether the consti-\ntution of the ferry company", .highlight, (255, 212, 0), note: "Which article? – 港")
mark(0, "Nothing was decided.", .highlight, (95, 178, 54))
mark(0, "read aloud", .underline, (46, 168, 229), note: "By whom?")
mark(0, "lost them", .strikeOut, (229, 110, 238))
mark(1, "text", .highlight, (46, 168, 229), note: "Second page")

let textNote = PDFAnnotation(bounds: CGRect(x: 300, y: 700, width: 20, height: 20), forType: .text, withProperties: nil)
textNote.contents = "A note on its own"
textNote.color = NSColor(srgbRed: 1, green: 212 / 255, blue: 0, alpha: 1)
textNote.userName = "Sample Reader"
textNote.modificationDate = date
document.page(at: 0)!.addAnnotation(textNote)

document.documentAttributes = [PDFDocumentAttribute.titleAttribute: "Minutes of the Harbour Board"]

/// Blanks a string in place, at the same length, so that no offset moves.
func neutralise(_ data: inout Data, key: String, value: String) {
    guard let start = data.range(of: Data(key.utf8))?.upperBound,
          let open = data[start...].firstIndex(of: UInt8(ascii: "(")),
          // The build number is in brackets of its own.
          let close = data.range(of: Data(")\n".utf8), in: open ..< data.endIndex)?.lowerBound else { return }
    let old = data.distance(from: open, to: close) - 1
    let new = value.utf8.prefix(old) + Array(repeating: UInt8(ascii: " "), count: max(0, old - value.utf8.count))
    data.replaceSubrange(open + 1 ..< close, with: new)
}

var data = document.dataRepresentation()!
neutralise(&data, key: "/Producer", value: "PDFKit")
try data.write(to: folder.appendingPathComponent("pdfkit-marked.pdf"))
print("pdfkit-marked.pdf: \(data.count) bytes")
