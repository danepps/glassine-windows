// make-icon.swift: draws the app's icon and writes everything in src/Glassine.App/Assets.
//
// On a Mac with Xcode, from the root of the repository:
//   swift tools/make-icon.swift src/Glassine.App/Assets
//
// It writes Glassine.ico, for the exe and its window, and the PNGs the package
// manifest names, replacing those there. To see one size of the app's icon alone:
//   swift tools/make-icon.swift --size 24 icon-24.png
//
// The artwork is the Mac app's, from scripts/make-icon.swift in
// danepps/glassine: four fanned sheets with coloured rims, and four coloured
// rules on the front one. The drawing below is copied from there, in its light
// colours, with these differences:
//   - There is no plate behind the sheets. They are opaque, so that they look
//     the same on a light taskbar and a dark one, and they fill the canvas.
//   - Up to 40 pixels it is a simpler drawing, laid out by the pixel: see `Small`.
//
// The icons for PDF and Markdown files are the Mac app's too, from
// scripts/make-doc-icon.swift there: see `drawDocument`.
//
// Only CoreGraphics and ImageIO, so it runs as a plain script.

import Foundation
import CoreGraphics
import ImageIO
import UniformTypeIdentifiers

let colorSpace = CGColorSpace(name: CGColorSpace.sRGB)!

func rgb(_ r: Int, _ g: Int, _ b: Int, _ a: CGFloat = 1) -> CGColor {
    CGColor(srgbRed: CGFloat(r) / 255, green: CGFloat(g) / 255, blue: CGFloat(b) / 255, alpha: a)
}

func context(width: Int, height: Int) -> CGContext {
    let ctx = CGContext(data: nil, width: width, height: height, bitsPerComponent: 8, bytesPerRow: width * 4,
                        space: colorSpace, bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue)!
    ctx.interpolationQuality = .high
    return ctx
}

func fill(_ path: CGPath, _ color: CGColor, in ctx: CGContext) {
    ctx.addPath(path)
    ctx.setFillColor(color)
    ctx.fillPath()
}

/// A page with its top-right corner cut away.
func pagePath(_ rect: CGRect, fold: CGFloat, radius: CGFloat) -> CGPath {
    let p = CGMutablePath()
    p.move(to: CGPoint(x: rect.minX, y: rect.minY + radius))
    p.addLine(to: CGPoint(x: rect.minX, y: rect.maxY - radius))
    p.addArc(tangent1End: CGPoint(x: rect.minX, y: rect.maxY),
             tangent2End: CGPoint(x: rect.minX + radius, y: rect.maxY), radius: radius)
    p.addLine(to: CGPoint(x: rect.maxX - fold, y: rect.maxY))
    p.addLine(to: CGPoint(x: rect.maxX, y: rect.maxY - fold))
    p.addLine(to: CGPoint(x: rect.maxX, y: rect.minY + radius))
    p.addArc(tangent1End: CGPoint(x: rect.maxX, y: rect.minY),
             tangent2End: CGPoint(x: rect.maxX - radius, y: rect.minY), radius: radius)
    p.addLine(to: CGPoint(x: rect.minX + radius, y: rect.minY))
    p.addArc(tangent1End: CGPoint(x: rect.minX, y: rect.minY),
             tangent2End: CGPoint(x: rect.minX, y: rect.minY + radius), radius: radius)
    p.closeSubpath()
    return p
}

func rotated(_ path: CGPath, by angle: CGFloat, about centre: CGPoint) -> CGPath {
    var spin = CGAffineTransform(translationX: centre.x, y: centre.y)
        .rotated(by: angle)
        .translatedBy(x: -centre.x, y: -centre.y)
    return path.copy(using: &spin)!
}

// MARK: - Colours

/// The rules from the top down, and the rims from the front sheet back. These
/// are the Mac icon's as it is rendered: its script gives them in Apple's
/// Generic RGB, where the same colours have lower numbers.
let accents = [rgb(239, 71, 12),    // red
               rgb(238, 178, 0),    // orange
               rgb(171, 123, 176),  // violet
               rgb(43, 94, 176)]    // blue

let white = rgb(255, 255, 255)
let desk = rgb(240, 242, 245)       // in place of the Mac's plate: what a sheet with nothing under it shows
let ink = rgb(38, 46, 58)           // rules on the sheets below the front one

// MARK: - The full drawing, in the Mac icon's 1024 units

let leafScale: CGFloat = 0.95
let sheet = CGRect(x: 512 - 246 * leafScale, y: 512 - 316 * leafScale, width: 492 * leafScale, height: 632 * leafScale)
let leafFold = 112 * leafScale
let leafRadius: CGFloat = 20
let fanAngles: [CGFloat] = [0.52, 0.27, 0.03, -0.21]   // back sheet first
let fanStep = CGSize(width: 4, height: -2)
let rimWidth: CGFloat = 16
let glowBlur: CGFloat = 11, glowAlpha: CGFloat = 0.42
let shadowAlpha: CGFloat = 0.46
let tintTop: CGFloat = 0.92, tintUnder: CGFloat = 0.60

let ruleInset = 55 * leafScale
let ruleWidths: [CGFloat] = [268, 340, 296, 340]        // top rule first
let ruleOffsets: [CGFloat] = [416, 332, 248, 164]       // from the sheet's foot
let ruleHeight = 34 * leafScale

/// The space around the sheets, as a part of the canvas: enough for the glow, and for most of the shadow.
let margin: CGFloat = 0.03

// A separable box blur, run three times, is close enough to a Gaussian. The
// pixels are premultiplied, which is what averaging wants.
func boxBlur(_ pixels: [UInt8], side: Int, radius: Int) -> [UInt8] {
    var source = pixels
    var output = pixels
    func pass(step: Int, line: Int) {
        for i in 0..<side {
            for channel in 0..<4 {
                func at(_ j: Int) -> Int { i * line + min(max(j, 0), side - 1) * step + channel }
                var total = (-radius...radius).reduce(0) { $0 + Int(source[at($1)]) }
                for j in 0..<side {
                    output[at(j)] = UInt8(total / (radius * 2 + 1))
                    total += Int(source[at(j + radius + 1)]) - Int(source[at(j - radius)])
                }
            }
        }
        swap(&source, &output)
    }
    for _ in 0..<3 {
        pass(step: 4, line: side * 4)
        pass(step: side * 4, line: 4)
    }
    return source
}

/// Everything drawn so far, blurred: what the next sheet shows through itself.
/// Blurred small and drawn back large, which looks no different.
func veiled(_ ctx: CGContext) -> CGImage {
    let side = min(128, ctx.width)
    let small = context(width: side, height: side)
    small.draw(ctx.makeImage()!, in: CGRect(x: 0, y: 0, width: side, height: side))
    let bytes = side * side * 4
    let pixels = [UInt8](UnsafeRawBufferPointer(start: small.data!, count: bytes))
    let blurred = boxBlur(pixels, side: side, radius: max(1, Int((CGFloat(side) * 0.031 * 1.3).rounded())))
    small.data!.copyMemory(from: blurred, byteCount: bytes)
    return small.makeImage()!
}

func drawFull(side: Int) -> CGImage {
    let s = CGFloat(side)
    let ctx = context(width: side, height: side)
    let middle = CGFloat(fanAngles.count - 1) / 2
    let sheets = fanAngles.enumerated().map { index, angle in
        let step = CGFloat(index) - middle
        let rect = sheet.offsetBy(dx: step * fanStep.width, dy: step * fanStep.height)
        let path = pagePath(rect, fold: leafFold, radius: leafRadius)
        return (rect: rect, angle: angle, path: rotated(path, by: angle, about: CGPoint(x: rect.midX, y: rect.midY)))
    }

    // Drawn in the Mac's units, scaled so that the fan with its rims fills the canvas.
    let extent = sheets.map(\.path.boundingBoxOfPath).reduce(CGRect.null) { $0.union($1) }.insetBy(dx: -rimWidth / 2, dy: -rimWidth / 2)
    let scale = s * (1 - 2 * margin) / max(extent.width, extent.height)
    let everything = CGRect(x: extent.midX - s / scale / 2, y: extent.midY - s / scale / 2, width: s / scale, height: s / scale)
    ctx.scaleBy(x: scale, y: scale)
    ctx.translateBy(x: -everything.minX, y: -everything.minY)

    // Rims and rules thinner than this are a blur.
    let rim = max(rimWidth, 1.5 / scale)
    let ruleH = max(ruleHeight, 3 / scale)

    for (index, leaf) in sheets.enumerated() {
        let isFront = index == sheets.count - 1
        let backdrop = veiled(ctx)

        // Shadows and blurs are in pixels whatever the scale.
        ctx.saveGState()
        ctx.setShadow(offset: CGSize(width: 0, height: -18 * leafScale * scale), blur: 34 * leafScale * scale,
                      color: rgb(0, 0, 0, shadowAlpha))
        fill(leaf.path, desk, in: ctx)
        ctx.restoreGState()

        ctx.saveGState()
        ctx.addPath(leaf.path)
        ctx.clip()
        ctx.draw(backdrop, in: everything)
        ctx.setFillColor(white.copy(alpha: isFront ? tintTop : tintUnder)!)
        ctx.fill(everything)
        ctx.restoreGState()

        let color = accents[sheets.count - 1 - index]
        ctx.saveGState()
        ctx.setShadow(offset: .zero, blur: glowBlur * scale, color: color.copy(alpha: glowAlpha)!)
        ctx.addPath(leaf.path)
        ctx.setStrokeColor(color)
        ctx.setLineWidth(rim)
        ctx.strokePath()
        ctx.restoreGState()

        ctx.saveGState()
        ctx.addPath(leaf.path)
        ctx.clip()
        for rule in 0..<ruleWidths.count {
            let offset = ruleOffsets[rule] * leafScale - (ruleH - ruleHeight) / 2
            let rect = CGRect(x: leaf.rect.minX + ruleInset, y: leaf.rect.minY + offset, width: ruleWidths[rule] * leafScale, height: ruleH)
            let bar = CGPath(roundedRect: rect, cornerWidth: ruleH / 2, cornerHeight: ruleH / 2, transform: nil)
            fill(rotated(bar, by: leaf.angle, about: CGPoint(x: leaf.rect.midX, y: leaf.rect.midY)), isFront ? accents[rule] : ink, in: ctx)
        }
        ctx.restoreGState()
    }
    return ctx.makeImage()!
}

// MARK: - The small drawing

/// An upright front sheet with whole-pixel edges, so that its rim and rules are
/// sharp, and one or two sheets fanned behind it. All in pixels.
struct Small {
    let front: CGRect                   // from the bottom left
    let fold: CGFloat
    let rim: CGFloat
    let behind: [(angle: CGFloat, color: Int)]   // back sheet first; the colour is one of the accents
    let rules: [(width: CGFloat, color: Int)]    // top rule first
    let ruleHeight: CGFloat
    let ruleGap: CGFloat
    let ruleTop: CGFloat                // from the top of the front sheet to the first rule
    let ruleLeft: CGFloat               // from its left edge
}

func small(_ side: Int) -> Small? {
    switch side {
    case 16:
        return Small(front: CGRect(x: 3, y: 1, width: 10, height: 14), fold: 3, rim: 1, behind: [(0.45, 3)],
                     rules: [(4, 0), (6, 1), (6, 3)], ruleHeight: 2, ruleGap: 1, ruleTop: 3, ruleLeft: 2)
    case 20:
        return Small(front: CGRect(x: 4, y: 2, width: 12, height: 16), fold: 4, rim: 1, behind: [(0.47, 3)],
                     rules: [(5, 0), (8, 1), (8, 3)], ruleHeight: 2, ruleGap: 2, ruleTop: 4, ruleLeft: 2)
    case 24:
        return Small(front: CGRect(x: 5, y: 2, width: 14, height: 20), fold: 4, rim: 2, behind: [(0.56, 3), (0.28, 1)],
                     rules: [(5, 0), (8, 1), (8, 3)], ruleHeight: 2, ruleGap: 2, ruleTop: 6, ruleLeft: 3)
    case 30:
        return Small(front: CGRect(x: 6, y: 2, width: 18, height: 25), fold: 5, rim: 2, behind: [(0.54, 3), (0.27, 1)],
                     rules: [(7, 0), (10, 1), (10, 3)], ruleHeight: 3, ruleGap: 2, ruleTop: 7, ruleLeft: 4)
    case 32:
        return Small(front: CGRect(x: 6, y: 2, width: 19, height: 27), fold: 6, rim: 2, behind: [(0.54, 3), (0.27, 1)],
                     rules: [(8, 0), (11, 1), (11, 3)], ruleHeight: 3, ruleGap: 2, ruleTop: 8, ruleLeft: 4)
    case 36:
        return Small(front: CGRect(x: 7, y: 3, width: 22, height: 30), fold: 7, rim: 2, behind: [(0.54, 3), (0.27, 1)],
                     rules: [(9, 0), (14, 1), (14, 3)], ruleHeight: 3, ruleGap: 3, ruleTop: 8, ruleLeft: 4)
    case 40:
        return Small(front: CGRect(x: 7, y: 3, width: 25, height: 34), fold: 8, rim: 2, behind: [(0.54, 3), (0.27, 1)],
                     rules: [(11, 0), (15, 1), (12, 2), (15, 3)], ruleHeight: 3, ruleGap: 2, ruleTop: 9, ruleLeft: 5)
    default:
        return nil
    }
}

func drawSmall(_ t: Small, side: Int) -> CGImage {
    let ctx = context(width: side, height: side)
    let radius = t.rim
    let centre = CGPoint(x: t.front.midX, y: t.front.midY)
    let page = pagePath(t.front, fold: t.fold, radius: radius)
    for (angle, color) in t.behind + [(0, 0)] {
        let path = angle == 0 ? page : rotated(page, by: angle, about: centre)
        // The rim is inside the sheet's edge: half of a stroke twice as wide.
        ctx.saveGState()
        ctx.addPath(path)
        ctx.clip()
        ctx.setFillColor(white)
        ctx.fill(CGRect(x: 0, y: 0, width: side, height: side))
        ctx.addPath(path)
        ctx.setStrokeColor(accents[color])
        ctx.setLineWidth(t.rim * 2)
        ctx.strokePath()
        ctx.restoreGState()
    }
    for (index, rule) in t.rules.enumerated() {
        let top = t.front.maxY - t.ruleTop - CGFloat(index) * (t.ruleHeight + t.ruleGap)
        ctx.setFillColor(accents[rule.color])
        ctx.fill(CGRect(x: t.front.minX + t.ruleLeft, y: top - t.ruleHeight, width: rule.width, height: t.ruleHeight))
    }
    return ctx.makeImage()!
}

func draw(_ side: Int) -> CGImage {
    small(side).map { drawSmall($0, side: side) } ?? drawFull(side: side)
}

/// The icon in the middle of a larger picture, as tiles have it.
func drawTile(width: Int, height: Int, icon: Int) -> CGImage {
    let ctx = context(width: width, height: height)
    ctx.draw(draw(icon), in: CGRect(x: (width - icon) / 2, y: (height - icon) / 2, width: icon, height: icon))
    return ctx.makeImage()!
}

// MARK: - Documents, in the 1024 units of the Mac's document icons

enum DocumentKind: String, CaseIterable {
    case pdf = "PdfDocument"
    case markdown = "MarkdownDocument"
}

let documentPage = CGRect(x: 200, y: 112, width: 624, height: 800)
let documentRuleWidths: [CGFloat] = [350, 446, 388, 446]    // top rule first
let documentInk = rgb(50, 61, 75)       // these two also as the Mac's are rendered
let documentFlap = rgb(220, 226, 234)

/// What cannot simply be scaled at one size; heights and widths are in pixels.
struct DocumentTuning {
    var zoom: CGFloat = 1.2             // the Mac leaves more space around the sheet than Windows does
    var letter: CGSize?                 // one bold letter in the middle of the sheet, and no rules
    var stroke: CGFloat?
    var pdfHeight: CGFloat?
    var markdownHeight: CGFloat?
    var rulePitch: CGFloat?
    var ruleHeight: CGFloat?
}

func documentTuning(_ side: Int) -> DocumentTuning {
    switch side {
    case 16: return DocumentTuning(letter: CGSize(width: 8, height: 9), stroke: 2)
    case 20: return DocumentTuning(letter: CGSize(width: 9, height: 11), stroke: 2)
    case 24: return DocumentTuning(letter: CGSize(width: 11, height: 13), stroke: 3)
    case 30: return DocumentTuning(stroke: 2, pdfHeight: 8, markdownHeight: 10, rulePitch: 3, ruleHeight: 2)
    case 32: return DocumentTuning(stroke: 2, pdfHeight: 9, markdownHeight: 10, rulePitch: 3, ruleHeight: 2)
    case 36: return DocumentTuning(stroke: 2, pdfHeight: 9, markdownHeight: 11)
    default: return DocumentTuning()
    }
}

/// One sheet with the app icon's rim and rules, and a mark that says what kind of file it is.
/// Edges are on whole pixels, so that small ones are sharp.
func drawDocument(_ kind: DocumentKind, side: Int) -> CGImage {
    let t = documentTuning(side)
    let s = CGFloat(side)
    let unit = s / 1024 * t.zoom
    let ctx = context(width: side, height: side)
    func at(_ v: CGFloat) -> CGFloat { ((v - 512) * unit + s / 2).rounded() }
    func size(_ v: CGFloat) -> CGFloat { max(1, (v * unit).rounded()) }

    let sheet = CGRect(x: at(documentPage.minX), y: at(documentPage.minY),
                       width: at(documentPage.maxX) - at(documentPage.minX), height: at(documentPage.maxY) - at(documentPage.minY))
    let fold = size(150)
    let page = pagePath(sheet, fold: fold, radius: (24 * unit).rounded())

    ctx.saveGState()
    if side >= 40 { ctx.setShadow(offset: CGSize(width: 0, height: -12 * unit), blur: 30 * unit, color: rgb(0, 0, 0, 0.22)) }
    fill(page, white, in: ctx)
    ctx.restoreGState()

    let flap = CGMutablePath()
    flap.addLines(between: [CGPoint(x: sheet.maxX - fold, y: sheet.maxY), CGPoint(x: sheet.maxX, y: sheet.maxY - fold),
                            CGPoint(x: sheet.maxX - fold, y: sheet.maxY - fold)])
    flap.closeSubpath()
    fill(flap, documentFlap, in: ctx)

    // The rim is inside the sheet's edge: half of a stroke twice as wide.
    ctx.saveGState()
    ctx.addPath(page)
    ctx.clip()
    ctx.addPath(page)
    ctx.setStrokeColor(accents[0])
    ctx.setLineWidth(size(18) * 2)
    ctx.strokePath()
    ctx.restoreGState()

    if t.letter == nil {
        let height = t.ruleHeight ?? size(38)
        let pitch = t.rulePitch ?? size(88)
        let top = (at(339) + (pitch * 3 + height) / 2 - height).rounded()
        for (index, width) in documentRuleWidths.enumerated() {
            let rule = CGRect(x: at(289), y: top - CGFloat(index) * pitch, width: size(width), height: height)
            let radius = height <= 2 ? 0 : height / 2
            fill(CGPath(roundedRect: rule, cornerWidth: radius, cornerHeight: radius, transform: nil), accents[index], in: ctx)
        }
    }
    switch kind {
    case .pdf: drawPdfMark(t, sheet: sheet, centre: t.letter == nil ? at(664) : sheet.midY, height: t.letter?.height ?? t.pdfHeight ?? size(192), in: ctx)
    case .markdown: drawMarkdownMark(t, sheet: sheet, centre: t.letter == nil ? at(700) : sheet.midY, height: t.letter?.height ?? t.markdownHeight ?? size(224), in: ctx)
    }
    return ctx.makeImage()!
}

/// 'PDF', or a P alone.
func drawPdfMark(_ t: DocumentTuning, sheet: CGRect, centre: CGFloat, height h: CGFloat, in ctx: CGContext) {
    let stroke = t.stroke ?? max(1, (h * 0.22).rounded())
    let p = t.letter?.width ?? (h * 0.60).rounded()
    let d = (h * 0.68).rounded()
    let f = (h * 0.55).rounded()
    let gap = max(1, (h * 0.15).rounded())
    let x = (sheet.midX - (t.letter == nil ? p + d + f + 2 * gap : p) / 2).rounded()
    let y = (centre - h / 2).rounded()
    let bowlBottom = max(stroke, (h * 0.38).rounded())

    func bowl(_ rect: CGRect) -> CGPath {
        let path = CGMutablePath()
        let shoulder = rect.minX + rect.width * 0.48
        path.move(to: rect.origin)
        path.addLine(to: CGPoint(x: shoulder, y: rect.minY))
        path.addCurve(to: CGPoint(x: rect.maxX, y: rect.midY), control1: CGPoint(x: rect.maxX, y: rect.minY),
                      control2: CGPoint(x: rect.maxX, y: rect.minY + rect.height * 0.20))
        path.addCurve(to: CGPoint(x: shoulder, y: rect.maxY), control1: CGPoint(x: rect.maxX, y: rect.maxY - rect.height * 0.20),
                      control2: CGPoint(x: rect.maxX, y: rect.maxY))
        path.addLine(to: CGPoint(x: rect.minX, y: rect.maxY))
        path.closeSubpath()
        return path
    }
    func ring(_ rect: CGRect) {
        ctx.addPath(bowl(rect))
        ctx.addPath(bowl(rect.insetBy(dx: stroke, dy: stroke)))
        ctx.fillPath(using: .evenOdd)
    }

    ctx.setFillColor(documentInk)
    ring(CGRect(x: x, y: y + bowlBottom, width: p, height: h - bowlBottom))
    ctx.fill(CGRect(x: x, y: y, width: stroke, height: h))
    guard t.letter == nil else { return }
    ring(CGRect(x: x + p + gap, y: y, width: d, height: h))
    let left = x + p + d + 2 * gap
    ctx.fill(CGRect(x: left, y: y, width: stroke, height: h))
    ctx.fill(CGRect(x: left, y: y + h - stroke, width: f, height: stroke))
    ctx.fill(CGRect(x: left, y: y + bowlBottom, width: max(stroke, (f * 0.82).rounded()), height: stroke))
}

/// An M and a down arrow, or an M alone.
func drawMarkdownMark(_ t: DocumentTuning, sheet: CGRect, centre: CGFloat, height h: CGFloat, in ctx: CGContext) {
    let stroke = t.stroke ?? max(1, (h * 0.25).rounded())
    let width = t.letter?.width ?? (h * 1.02).rounded()
    let gap = max(1, (h * 0.19).rounded())
    let arrow = max(3, (h * 0.62).rounded())
    let head = max(2, (h * 0.46).rounded())
    let x = (sheet.midX - (t.letter == nil ? width + gap + arrow : width) / 2).rounded()
    let y = (centre - h / 2).rounded()

    // A stroke clipped to the letter's box, which keeps its feet flat and its corners square.
    ctx.saveGState()
    ctx.clip(to: CGRect(x: x, y: y, width: width, height: h))
    ctx.addLines(between: [CGPoint(x: x + stroke / 2, y: y - stroke), CGPoint(x: x + stroke / 2, y: y + h),
                           CGPoint(x: x + width / 2, y: (y + h * 0.40).rounded()),
                           CGPoint(x: x + width - stroke / 2, y: y + h), CGPoint(x: x + width - stroke / 2, y: y - stroke)])
    ctx.setStrokeColor(documentInk)
    ctx.setLineWidth(stroke)
    ctx.setMiterLimit(24)
    ctx.strokePath()
    ctx.restoreGState()
    guard t.letter == nil else { return }

    let left = x + width + gap
    let stem = (y + head * 0.76).rounded()
    ctx.setFillColor(documentInk)
    ctx.fill(CGRect(x: (left + arrow / 2 - stroke / 2).rounded(), y: stem, width: stroke, height: y + h - stem))
    ctx.addLines(between: [CGPoint(x: left + arrow / 2, y: y), CGPoint(x: left + arrow, y: y + head), CGPoint(x: left, y: y + head)])
    ctx.fillPath()
}

// MARK: - Files

func png(_ image: CGImage) -> Data {
    let data = NSMutableData()
    let destination = CGImageDestinationCreateWithData(data, UTType.png.identifier as CFString, 1, nil)!
    CGImageDestinationAddImage(destination, image, nil)
    guard CGImageDestinationFinalize(destination) else { fatalError("The PNG could not be made.") }
    return data as Data
}

extension Data {
    mutating func append(_ value: Int, bytes: Int) {
        for byte in 0..<bytes { append(UInt8(truncatingIfNeeded: value >> (byte * 8))) }
    }
}

/// An uncompressed icon picture: a 32-bit bitmap from the bottom row up, then the one-bit mask that old programs use.
func bitmap(_ image: CGImage) -> Data {
    let side = image.width
    let ctx = context(width: side, height: side)
    ctx.draw(image, in: CGRect(x: 0, y: 0, width: side, height: side))
    let pixels = ctx.data!.assumingMemoryBound(to: UInt8.self)
    let maskRow = (side + 31) / 32 * 4
    var data = Data()
    for (value, bytes) in [(40, 4), (side, 4), (side * 2, 4), (1, 2), (32, 2), (0, 4), (side * (side * 4 + maskRow), 4), (0, 4), (0, 4), (0, 4), (0, 4)] {
        data.append(value, bytes: bytes)
    }
    var mask = Data()
    for y in (0..<side).reversed() {
        var row = [UInt8](repeating: 0, count: maskRow)
        for x in 0..<side {
            let pixel = pixels + (y * side + x) * 4
            let alpha = Int(pixel[3])
            for channel in [2, 1, 0] { data.append(alpha == 0 ? 0 : UInt8(min(255, (Int(pixel[channel]) * 255 + alpha / 2) / alpha))) }
            data.append(UInt8(alpha))
            if alpha == 0 { row[x / 8] |= 0x80 >> UInt8(x % 8) }
        }
        mask.append(contentsOf: row)
    }
    return data + mask
}

/// Pictures of 256 pixels are kept as PNGs, as is usual, and the others as bitmaps, which everything reads.
func ico(_ sides: [Int]) -> Data {
    let pictures = sides.map { $0 >= 256 ? png(draw($0)) : bitmap(draw($0)) }
    var data = Data()
    for value in [0, 1, sides.count] { data.append(value, bytes: 2) }
    var offset = 6 + 16 * sides.count
    for (side, picture) in zip(sides, pictures) {
        for (value, bytes) in [(side % 256, 1), (side % 256, 1), (0, 1), (0, 1), (1, 2), (32, 2), (picture.count, 4), (offset, 4)] {
            data.append(value, bytes: bytes)
        }
        offset += picture.count
    }
    return pictures.reduce(data, +)
}

func writeAssets(to folder: URL) throws {
    func write(_ data: Data, _ name: String) throws {
        try data.write(to: folder.appendingPathComponent(name))
        print("\(name)  \(data.count)")
    }
    // The sizes Windows asks for at its scales from 100% to 400%.
    let sides = [16, 20, 24, 30, 32, 36, 40, 48, 60, 64, 72, 80, 96, 256]
    try write(ico(sides), "Glassine.ico")

    // Taskbar, Start, search and File Explorer. Windows puts a plate behind the
    // icon unless there is one for dark themes (unplated) and one for light
    // (lightunplated), though here they are the same picture.
    let pictures: [(name: String, draw: (Int) -> CGImage)] = [("Square44x44Logo", draw)]
        + DocumentKind.allCases.map { kind in (kind.rawValue, { drawDocument(kind, side: $0) }) }
    for (name, draw) in pictures {
        for side in sides {
            let picture = png(draw(side))
            for form in ["", "_altform-unplated", "_altform-lightunplated"] {
                try write(picture, "\(name).targetsize-\(side)\(form).png")
            }
        }
    }
    for scale in [100, 125, 150, 200, 400] {
        func scaled(_ base: Int) -> Int { (base * scale + 50) / 100 }
        try write(png(draw(scaled(44))), "Square44x44Logo.scale-\(scale).png")
        try write(png(draw(scaled(50))), "StoreLogo.scale-\(scale).png")
        // A tile has its icon in the middle, and room for the app's name. The
        // smallest has no name. Windows 11 has no tiles; Windows 10 does.
        for (width, height) in [(150, 150), (310, 150), (310, 310)] {
            let half = scaled(height) / 2
            try write(png(drawTile(width: scaled(width), height: scaled(height), icon: half + half % 2)),
                      "\(width == height ? "Square" : "Wide")\(width)x\(height)Logo.scale-\(scale).png")
        }
        let side = scaled(71), icon = side * 2 / 3
        try write(png(drawTile(width: side, height: side, icon: icon + (side - icon) % 2)), "Square71x71Logo.scale-\(scale).png")
    }
}

let arguments = Array(CommandLine.arguments.dropFirst())
if arguments.count == 1, !arguments[0].hasPrefix("-") {
    try writeAssets(to: URL(fileURLWithPath: arguments[0], isDirectory: true))
} else if arguments.count == 3, arguments[0] == "--size", let side = Int(arguments[1]), side > 0 {
    try png(draw(side)).write(to: URL(fileURLWithPath: arguments[2]))
} else {
    FileHandle.standardError.write(Data("usage: make-icon.swift <assets folder>, or make-icon.swift --size N <out.png>\n".utf8))
    exit(2)
}
