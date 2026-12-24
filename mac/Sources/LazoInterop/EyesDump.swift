import Foundation
import LazoCore

/// `lazo-interop eyes`: escribe los trazos de cada estilo de ojos para compararlos con src/EyeArt.cs (scripts/test-eyes.sh).
final class EyeRecorder: EyeCanvas {
    private var text = ""

    private func add(_ name: String, _ values: [Double]) {
        text += name
        for v in values { text += " \((v * 100_000).rounded() / 100_000)" }
        text += "\n"
    }

    func fill(_ p: [Double], _ c: UInt32) { add("fill", p + [Double(c)]) }
    func fillVertical(_ p: [Double], _ y0: Double, _ c0: UInt32, _ y1: Double, _ c1: UInt32) { add("vertical", p + [y0, Double(c0), y1, Double(c1)]) }
    func line(_ p: [Double], _ width: Double, _ c: UInt32) { add("line", p + [width, Double(c)]) }
    func ellipse(_ cx: Double, _ cy: Double, _ rx: Double, _ ry: Double, _ c: UInt32) { add("ellipse", [cx, cy, rx, ry, Double(c)]) }
    func glow(_ cx: Double, _ cy: Double, _ rx: Double, _ ry: Double, _ c: UInt32) { add("glow", [cx, cy, rx, ry, Double(c)]) }
    func pushClip(_ p: [Double]) { add("clip", p) }
    func popClip() { add("pop", []) }

    static func run() {
        for design in EyeDesign.allCases where design != .classic {
            for step in 0..<45 {
                let recorder = EyeRecorder()
                let t = Double(step) * 0.47
                EyeArt.drawScene(recorder, design, 1920, 900, t)
                EyeArt.drawThumb(recorder, design, 56, 40, t)
                FileHandle.standardOutput.write(Data(recorder.text.utf8))
            }
        }
    }
}
