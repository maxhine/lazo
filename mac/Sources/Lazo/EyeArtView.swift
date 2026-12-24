import AppKit
import LazoCore
import SwiftUI

/// Lleva los trazos de EyeArt a Core Graphics (origen arriba a la izquierda, como el Canvas de SwiftUI).
struct CGEyeCanvas: EyeCanvas {
    let cg: CGContext

    func fill(_ points: [Double], _ color: UInt32) {
        cg.setFillColor(Self.color(color))
        cg.addPath(Self.path(points, closed: true))
        cg.fillPath()
    }

    func fillVertical(_ points: [Double], _ y0: Double, _ color0: UInt32, _ y1: Double, _ color1: UInt32) {
        guard let gradient = Self.gradient(color0, color1) else { return }
        cg.saveGState()
        cg.addPath(Self.path(points, closed: true))
        cg.clip()
        cg.drawLinearGradient(gradient, start: CGPoint(x: 0, y: y0), end: CGPoint(x: 0, y: y1), options: [.drawsBeforeStartLocation, .drawsAfterEndLocation])
        cg.restoreGState()
    }

    func line(_ points: [Double], _ width: Double, _ color: UInt32) {
        cg.setStrokeColor(Self.color(color))
        cg.setLineWidth(width)
        cg.setLineCap(.round)
        cg.setLineJoin(.round)
        cg.addPath(Self.path(points, closed: false))
        cg.strokePath()
    }

    func ellipse(_ cx: Double, _ cy: Double, _ rx: Double, _ ry: Double, _ color: UInt32) {
        guard rx > 0, ry > 0 else { return }
        cg.setFillColor(Self.color(color))
        cg.fillEllipse(in: CGRect(x: cx - rx, y: cy - ry, width: rx * 2, height: ry * 2))
    }

    func glow(_ cx: Double, _ cy: Double, _ rx: Double, _ ry: Double, _ color: UInt32) {
        guard rx > 0, ry > 0, let gradient = Self.gradient(color, color & 0x00FFFFFF) else { return }
        cg.saveGState()
        cg.translateBy(x: cx, y: cy)
        cg.scaleBy(x: rx, y: ry)
        cg.drawRadialGradient(gradient, startCenter: .zero, startRadius: 0, endCenter: .zero, endRadius: 1, options: [])
        cg.restoreGState()
    }

    func pushClip(_ points: [Double]) {
        cg.saveGState()
        cg.addPath(Self.path(points, closed: true))
        cg.clip()
    }

    func popClip() { cg.restoreGState() }

    private static func path(_ points: [Double], closed: Bool) -> CGPath {
        let path = CGMutablePath()
        path.move(to: CGPoint(x: points[0], y: points[1]))
        for i in stride(from: 2, to: points.count - 1, by: 2) { path.addLine(to: CGPoint(x: points[i], y: points[i + 1])) }
        if closed { path.closeSubpath() }
        return path
    }

    private static func color(_ c: UInt32) -> CGColor {
        CGColor(srgbRed: CGFloat(c >> 16 & 255) / 255, green: CGFloat(c >> 8 & 255) / 255, blue: CGFloat(c & 255) / 255, alpha: CGFloat(c >> 24) / 255)
    }

    private static func gradient(_ a: UInt32, _ b: UInt32) -> CGGradient? {
        CGGradient(colorsSpace: CGColorSpace(name: CGColorSpace.sRGB), colors: [color(a), color(b)] as CFArray, locations: [0, 1])
    }
}

/// Un estilo de ojos en un instante: la escena a pantalla completa o la miniatura.
struct EyeSketch: View {
    let design: EyeDesign
    let time: Double
    var scene = false

    var body: some View {
        Canvas { g, size in
            g.withCGContext { cg in
                let canvas = CGEyeCanvas(cg: cg)
                if scene { EyeArt.drawScene(canvas, design, size.width, size.height, time) }
                else { EyeArt.drawThumb(canvas, design, size.width, size.height, time) }
            }
        }
    }
}

/// Selector de ojos del Descanso Visual: miniaturas que se animan al pasar el mouse y mientras están elegidas.
struct EyePicker: View {
    @Binding var selection: EyeDesign
    @State private var hovered: EyeDesign?
    @ObservedObject var prefs = Prefs.shared

    var body: some View {
        VStack(alignment: .leading, spacing: 6) {
            SectionLabel(text: "Ojos: " + (hovered ?? selection).name)
            LazyVGrid(columns: Array(repeating: GridItem(.flexible(), spacing: 5), count: 5), spacing: 5) {
                ForEach(EyeDesign.allCases, id: \.self) { design in
                    Button { selection = design } label: { thumb(design) }
                        .buttonStyle(.plain)
                        .help(design.name)
                        .accessibilityLabel("Ojos: " + design.name)
                        .onHover { inside in
                            if inside { hovered = design } else if hovered == design { hovered = nil }
                        }
                }
            }
        }
    }

    private func thumb(_ design: EyeDesign) -> some View {
        let chosen = selection == design
        return TimelineView(.animation(minimumInterval: 1 / 25, paused: !chosen && hovered != design)) { context in
            let live = chosen || hovered == design
            // Módulo de un minuto: basta para la miniatura y conserva la precisión.
            let clock = live ? context.date.timeIntervalSinceReferenceDate.truncatingRemainder(dividingBy: 60) : design.thumb
            if design == .classic { ClassicThumb(look: live ? sin(clock * 0.7) * 0.35 : 0) } else { EyeSketch(design: design, time: clock) }
        }
        .frame(height: 42)
        .clipShape(RoundedRectangle(cornerRadius: 7))
        .overlay(RoundedRectangle(cornerRadius: 7).strokeBorder(chosen ? prefs.palette.ink : prefs.palette.line, lineWidth: chosen ? 2 : 1))
        .contentShape(Rectangle())
    }
}

private struct ClassicThumb: View {
    let look: Double
    @ObservedObject var prefs = Prefs.shared

    var body: some View {
        HStack(spacing: 5) { eye; eye }.frame(maxWidth: .infinity, maxHeight: .infinity).background(prefs.palette.shell2)
    }

    private var eye: some View {
        ZStack {
            Ellipse().fill(Color.white).frame(width: 22, height: 14)
            Circle().fill(prefs.palette.ink).frame(width: 7, height: 7).offset(x: look * 7)
        }
    }
}
