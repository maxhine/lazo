import Foundation

/// Ojos del descanso visual. `classic` es el original y lo dibuja EyesView; el resto, EyeArt.
public enum EyeDesign: Int, CaseIterable, Sendable {
    case classic, heroic, villain, moe, sharp, tsundere, lazy, ethereal, realistic, creepy

    public var name: String { self == .classic ? "Clásico" : EyeArt.spec(self).name }
    public var key: String { self == .classic ? "clasico" : EyeArt.spec(self).key }
    /// Instante que muestra la miniatura quieta.
    public var thumb: Double { self == .classic ? 0 : EyeArt.spec(self).thumb }
    public init(key: String) { self = EyeDesign.allCases.first { $0.key == key } ?? .classic }
}

/// Lienzo mínimo para EyeArt. Los puntos van como x0,y0,x1,y1… en píxeles; los colores, 0xAARRGGBB.
public protocol EyeCanvas {
    func fill(_ points: [Double], _ color: UInt32)
    func fillVertical(_ points: [Double], _ y0: Double, _ color0: UInt32, _ y1: Double, _ color1: UInt32)
    func line(_ points: [Double], _ width: Double, _ color: UInt32)
    func ellipse(_ cx: Double, _ cy: Double, _ rx: Double, _ ry: Double, _ color: UInt32)
    func glow(_ cx: Double, _ cy: Double, _ rx: Double, _ ry: Double, _ color: UInt32)
    func pushClip(_ points: [Double])
    func popClip()
}

/// Forma de un ojo. Se define el derecho (el izquierdo es su reflejo) en unidades de cara: x = 0 entre los dos ojos.
struct EyeSpec: Sendable {
    let key: String, name: String
    /// Instante que muestra la miniatura quieta.
    let thumb: Double
    /// Párpado de arriba, del lagrimal a la esquina exterior, y de abajo, de vuelta (cúbicas).
    let upper: [Double], lower: [Double]
    /// Línea de arriba: grosor al inicio, en medio y al final. Línea de abajo: desde, hasta, grosor.
    let upperInk: [Double], lowerInk: [Double]
    /// Punta del delineado (x, y); vacía = sin punta.
    let wing: [Double]
    /// Pestañas: t, dx, dy, grosor…
    let lashes: [Double], lowerLashes: [Double]
    /// Ceja: cúbica + tres grosores; vacía = sin ceja.
    let brow: [Double]
    /// x, y, rx, ry, pupila
    let iris: [Double]
    /// Pliegues y arrugas: cúbica + grosor.
    let folds: [[Double]]
}

struct EyePose {
    var lidLeft = 0.0, lidRight = 0.0, lookX = 0.0, lookY = 0.0, lift = 0.0, browIn = 0.0, browOut = 0.0, squint = 0.0
    var iris = 1.0, pupil = 1.0, blush = 0.0, accent = 0.0, shakeX = 0.0, shakeY = 0.0
}

private struct EyeFrame {
    let cx: Double, cy: Double, unit: Double, lift: Double, side: Double

    /// De unidades de cara a píxeles. `lift` levanta la esquina exterior y deja quieto el lagrimal.
    func put(_ list: inout [Double], _ x: Double, _ y: Double) {
        let outer = min(1, max(0, (x - 0.6) / 1.8))
        list.append(cx + side * (x + abs(lift) * 0.25 * outer) * unit)
        list.append(cy + (y - lift * outer) * unit)
    }
}

/// Dibuja los ojos de estilo anime. La pose depende solo del tiempo.
/// Es gemelo de src/EyeArt.cs: un cambio aquí va también allí (scripts/test-eyes.sh los compara).
public enum EyeArt {
    private static let paper: UInt32 = 0xFFECECEC
    private static let white: UInt32 = 0xFFFFFFFF
    private static let ink: UInt32 = 0xFF121212
    private static let rose: UInt32 = 0xFFE8606C
    private static let steps = 36
    private static let specs = buildSpecs()

    static func spec(_ design: EyeDesign) -> EyeSpec { specs[max(0, design.rawValue - 1)] }

    // ---------- Formas ----------

    private static func buildSpecs() -> [EyeSpec] {
        [
        EyeSpec(
            key: "heroico", name: "Heroico", thumb: 1.6,
            upper: [0.60, 0.14, 0.80, -0.46, 1.35, -0.52, 2.02, -0.24],
            lower: [2.02, -0.24, 1.90, 0.55, 1.00, 0.80, 0.60, 0.14],
            upperInk: [0.05, 0.17, 0.22],
            lowerInk: [0.30, 0.80, 0.045],
            wing: [2.46, -0.50],
            lashes: [0.02, -0.10, 0.12, 0.04, 0.10, -0.12, 0.08, 0.04, 0.76, 0.16, -0.26, 0.08, 0.90, 0.26, -0.20, 0.08],
            lowerLashes: [0.30, 0.12, 0.08, 0.04, 0.38, 0.08, 0.10, 0.04],
            brow: [0.36, -0.28, 0.90, -0.62, 1.40, -0.98, 2.36, -1.14, 0.16, 0.19, 0.01],
            iris: [1.24, 0.04, 0.42, 0.50, 0.44],
            folds: [
                [0.80, -0.46, 1.10, -0.66, 1.50, -0.68, 1.95, -0.52, 0.03]
            ]),
        EyeSpec(
            key: "villano", name: "Villano", thumb: 2.6,
            upper: [0.62, 0.18, 1.00, -0.12, 1.50, -0.30, 2.15, -0.22],
            lower: [2.15, -0.22, 1.95, 0.36, 1.30, 0.50, 0.62, 0.18],
            upperInk: [0.05, 0.10, 0.12],
            lowerInk: [0.00, 0.95, 0.10],
            wing: [2.50, -0.36],
            lashes: [0.02, -0.12, 0.08, 0.04],
            lowerLashes: [],
            brow: [0.32, -0.20, 0.95, -0.24, 1.45, -1.06, 2.46, -0.84, 0.13, 0.13, 0.01],
            iris: [1.30, 0.00, 0.29, 0.29, 0.30],
            folds: [
                [0.92, -0.20, 1.20, -0.44, 1.60, -0.52, 2.00, -0.44, 0.035],
                [0.26, -0.28, 0.14, -0.42, 0.14, -0.62, 0.26, -0.80, 0.035],
                [0.24, -0.16, 0.18, -0.12, 0.14, -0.10, 0.12, -0.02, 0.035],
                [0.52, 0.02, 0.40, 0.10, 0.30, 0.22, 0.26, 0.44, 0.030],
                [0.74, 0.38, 1.05, 0.56, 1.50, 0.58, 1.86, 0.40, 0.040],
                [0.92, 0.56, 1.10, 0.66, 1.30, 0.70, 1.50, 0.68, 0.028],
                [0.62, 0.02, 0.72, -0.06, 0.80, -0.14, 0.88, -0.26, 0.022],
                [0.56, 0.00, 0.64, -0.08, 0.72, -0.16, 0.78, -0.26, 0.022],
                [2.02, 0.12, 1.96, 0.22, 1.88, 0.30, 1.78, 0.36, 0.022],
                [2.10, 0.08, 2.05, 0.20, 1.97, 0.30, 1.88, 0.37, 0.022]
            ]),
        EyeSpec(
            key: "moe", name: "Moe", thumb: 1.7,
            upper: [0.66, -0.12, 0.75, -1.02, 1.90, -1.06, 2.00, 0.30],
            lower: [2.00, 0.30, 1.85, 0.85, 0.95, 0.95, 0.66, -0.12],
            upperInk: [0.05, 0.20, 0.07],
            lowerInk: [0.34, 0.74, 0.040],
            wing: [],
            lashes: [0.46, 0.02, -0.24, 0.08, 0.62, 0.16, -0.24, 0.09, 0.74, 0.24, -0.18, 0.09, 0.85, 0.28, -0.10, 0.09, 0.95, 0.26, -0.02, 0.08],
            lowerLashes: [0.34, 0.09, 0.09, 0.03, 0.72, -0.09, 0.08, 0.03],
            brow: [0.72, -1.46, 1.10, -1.68, 1.75, -1.52, 2.16, -1.06, 0.09, 0.07, 0.01],
            iris: [1.27, 0.00, 0.49, 0.64, 0.46],
            folds: [
                [0.78, -0.82, 1.05, -1.08, 1.45, -1.08, 1.75, -0.84, 0.03]
            ]),
        EyeSpec(
            key: "afilado", name: "Afilado", thumb: 1.2,
            upper: [0.55, 0.20, 0.95, -0.25, 1.50, -0.36, 2.10, -0.22],
            lower: [2.10, -0.22, 1.85, 0.40, 1.10, 0.44, 0.55, 0.20],
            upperInk: [0.03, 0.10, 0.13],
            lowerInk: [0.12, 0.90, 0.035],
            wing: [2.52, -0.32],
            lashes: [0.02, -0.10, 0.09, 0.03, 0.09, -0.12, 0.05, 0.03, 0.86, 0.22, -0.13, 0.05],
            lowerLashes: [0.16, 0.16, 0.06, 0.03, 0.24, 0.12, 0.08, 0.03],
            brow: [0.34, -0.22, 0.90, -0.62, 1.50, -0.86, 2.38, -0.88, 0.11, 0.10, 0.01],
            iris: [1.28, -0.02, 0.33, 0.33, 0.36],
            folds: [
                [0.78, -0.14, 1.10, -0.42, 1.55, -0.50, 2.02, -0.42, 0.028],
                [0.92, -0.32, 1.15, -0.46, 1.35, -0.52, 1.60, -0.54, 0.020]
            ]),
        EyeSpec(
            key: "tsundere", name: "Tsundere", thumb: 5.2,
            upper: [0.55, 0.12, 0.85, -0.44, 1.35, -0.54, 2.05, -0.36],
            lower: [2.05, -0.36, 1.85, 0.55, 1.10, 0.75, 0.55, 0.12],
            upperInk: [0.04, 0.13, 0.20],
            lowerInk: [0.34, 0.80, 0.040],
            wing: [2.46, -0.62],
            lashes: [0.02, -0.10, 0.12, 0.04, 0.09, -0.12, 0.08, 0.04, 0.70, 0.13, -0.22, 0.07, 0.86, 0.24, -0.20, 0.07],
            lowerLashes: [0.34, 0.12, 0.06, 0.03],
            brow: [0.26, -0.40, 0.85, -0.58, 1.40, -0.98, 2.16, -1.26, 0.10, 0.09, 0.01],
            iris: [1.22, 0.02, 0.39, 0.46, 0.42],
            folds: [
                [0.80, -0.42, 1.10, -0.62, 1.40, -0.66, 1.72, -0.62, 0.028],
                [0.18, -0.30, 0.13, -0.34, 0.10, -0.40, 0.08, -0.48, 0.030]
            ]),
        EyeSpec(
            key: "perezoso", name: "Perezoso", thumb: 1.0,
            upper: [0.62, 0.02, 0.90, -0.20, 1.60, -0.24, 2.12, 0.00],
            lower: [2.12, 0.00, 2.00, 0.58, 1.00, 0.72, 0.62, 0.02],
            upperInk: [0.05, 0.11, 0.09],
            lowerInk: [0.02, 0.86, 0.045],
            wing: [2.36, 0.02],
            lashes: [0.03, -0.12, 0.02, 0.04, 0.84, 0.20, -0.09, 0.05, 0.93, 0.22, -0.03, 0.05],
            lowerLashes: [],
            brow: [0.56, -1.04, 1.00, -1.32, 1.80, -1.28, 2.38, -0.84, 0.14, 0.11, 0.01],
            iris: [1.27, 0.00, 0.40, 0.40, 0.42],
            folds: [
                [0.66, -0.26, 0.86, -0.92, 1.50, -0.80, 2.06, -0.40, 0.028],
                [0.76, -0.20, 1.10, -0.34, 1.60, -0.36, 2.02, -0.22, 0.026],
                [0.86, 0.50, 1.15, 0.72, 1.60, 0.70, 1.92, 0.46, 0.028],
                [0.98, 0.68, 1.12, 0.78, 1.30, 0.80, 1.46, 0.77, 0.022]
            ]),
        EyeSpec(
            key: "etereo", name: "Etéreo", thumb: 1.4,
            upper: [0.58, 0.12, 0.80, -0.54, 1.50, -0.64, 2.05, 0.00],
            lower: [2.05, 0.00, 1.80, 0.52, 1.00, 0.68, 0.58, 0.12],
            upperInk: [0.04, 0.14, 0.10],
            lowerInk: [0.36, 0.76, 0.028],
            wing: [2.42, -0.02],
            lashes: [0.02, -0.09, 0.12, 0.03, 0.40, -0.04, -0.16, 0.03, 0.56, 0.06, -0.20, 0.04, 0.68, 0.14, -0.22, 0.05, 0.79, 0.22, -0.20, 0.06, 0.89, 0.30, -0.14, 0.06],
            lowerLashes: [0.24, 0.12, 0.08, 0.02, 0.32, 0.09, 0.10, 0.02, 0.40, 0.06, 0.10, 0.02],
            brow: [0.56, -0.92, 1.00, -1.24, 1.80, -1.12, 2.40, -0.70, 0.07, 0.07, 0.01],
            iris: [1.27, 0.02, 0.42, 0.46, 0.34],
            folds: [
                [0.72, -0.34, 1.00, -0.68, 1.45, -0.70, 1.80, -0.46, 0.024]
            ]),
        EyeSpec(
            key: "realista", name: "Realista", thumb: 1.0,
            upper: [0.58, 0.24, 0.95, -0.46, 1.60, -0.54, 2.10, 0.04],
            lower: [2.10, 0.04, 1.80, 0.52, 1.15, 0.52, 0.58, 0.24],
            upperInk: [0.02, 0.07, 0.08],
            lowerInk: [0.02, 0.96, 0.025],
            wing: [2.24, 0.02],
            lashes: [0.24, -0.06, -0.09, 0.022, 0.32, -0.04, -0.12, 0.024, 0.40, -0.02, -0.14, 0.026, 0.48, 0.02, -0.16, 0.028, 0.56, 0.06, -0.17, 0.030, 0.64, 0.10, -0.17, 0.032, 0.72, 0.14, -0.16, 0.034, 0.79, 0.17, -0.14, 0.034, 0.86, 0.20, -0.11, 0.034, 0.92, 0.21, -0.07, 0.034, 0.98, 0.20, -0.03, 0.030],
            lowerLashes: [0.10, 0.09, 0.05, 0.016, 0.18, 0.08, 0.08, 0.016, 0.26, 0.06, 0.09, 0.016, 0.34, 0.04, 0.09, 0.016, 0.42, 0.02, 0.09, 0.016, 0.50, 0.00, 0.08, 0.014, 0.58, -0.02, 0.07, 0.014],
            brow: [0.48, -0.62, 1.10, -0.92, 1.75, -1.32, 2.44, -0.68, 0.16, 0.20, 0.01],
            iris: [1.32, 0.00, 0.36, 0.36, 0.38],
            folds: [
                [0.62, -0.02, 0.95, -0.66, 1.62, -0.76, 2.14, -0.16, 0.026],
                [0.84, 0.50, 1.10, 0.66, 1.40, 0.68, 1.70, 0.58, 0.020],
                [0.34, -0.42, 0.24, -0.24, 0.18, -0.06, 0.20, 0.10, 0.018],
                [0.18, 0.20, 0.14, 0.40, 0.14, 0.60, 0.18, 0.78, 0.018]
            ]),
        EyeSpec(
            key: "espeluznante", name: "Espeluznante", thumb: 1.0,
            upper: [0.62, 0.17, 0.74, -0.86, 2.02, -0.92, 2.15, 0.00],
            lower: [2.15, 0.00, 2.05, 0.88, 0.98, 0.86, 0.62, 0.17],
            upperInk: [0.04, 0.09, 0.08],
            lowerInk: [0.00, 0.96, 0.075],
            wing: [],
            lashes: [],
            lowerLashes: [],
            brow: [],
            iris: [1.41, 0.00, 0.25, 0.25, 1.00],
            folds: [
                [0.72, -0.44, 0.95, -0.90, 1.70, -0.98, 2.08, -0.52, 0.035],
                [0.86, -0.72, 1.10, -0.92, 1.45, -0.96, 1.75, -0.86, 0.025],
                [0.50, 0.10, 0.44, -0.15, 0.48, -0.42, 0.62, -0.62, 0.026],
                [0.40, 0.14, 0.34, -0.15, 0.36, -0.46, 0.50, -0.70, 0.022],
                [0.31, 0.10, 0.27, -0.12, 0.28, -0.34, 0.36, -0.54, 0.018],
                [0.70, 0.46, 0.92, 0.84, 1.40, 0.96, 1.86, 0.78, 0.035],
                [0.82, 0.70, 1.05, 0.92, 1.35, 1.00, 1.68, 0.94, 0.030],
                [0.98, 0.90, 1.10, 1.00, 1.25, 1.05, 1.42, 1.05, 0.022],
                [2.26, 0.12, 2.26, 0.36, 2.14, 0.62, 1.96, 0.78, 0.026],
                [2.36, 0.22, 2.34, 0.44, 2.24, 0.66, 2.08, 0.82, 0.020]
            ])
        ]
    }

    // ---------- Movimiento ----------

    private static func clamp01(_ v: Double) -> Double { v < 0 ? 0 : v > 1 ? 1 : v }

    private static func smooth(_ v: Double) -> Double { let k = clamp01(v); return k * k * (3 - 2 * k) }

    private static func lerp(_ a: Double, _ b: Double, _ k: Double) -> Double { a + (b - a) * k }

    private static func mod(_ t: Double, _ period: Double) -> Double { t - floor(t / period) * period }

    /// Sube desde «start», se queda y baja: 0 → 1 → 0.
    private static func pulse(_ t: Double, _ start: Double, _ rise: Double, _ hold: Double, _ fall: Double) -> Double {
        return smooth((t - start) / rise) * (1 - smooth((t - start - rise - hold) / fall))
    }

    private static func blink(_ t: Double, _ start: Double) -> Double { pulse(t, start, 0.09, 0.03, 0.15) }

    private static func wave(_ t: Double, _ period: Double) -> Double { sin(t * 2 * .pi / period) }

    /// Ruido repetible entre 0 y 1.
    private static func noise(_ n: Int) -> Double {
        let v = sin(Double(n) * 12.9898 + 4.137) * 4375.5453
        return v - floor(v)
    }

    /// Movimiento propio de cada estilo; el sentido sigue las flechas del dibujo de referencia.
    static func pose(_ design: EyeDesign, _ t: Double) -> EyePose {
        var p = EyePose()
        var lid = 0.0
        let c: Double
        switch design {
        case .heroic:
            // La mirada se enciende: las esquinas suben y la ceja baja con decisión.
            c = mod(t, 5.0)
            p.accent = pulse(c, 1.0, 0.25, 1.9, 0.9)
            p.lift = 0.04 * wave(t, 5.0) + 0.17 * p.accent
            p.browIn = 0.10 * p.accent
            p.browOut = -0.08 * p.accent
            p.squint = 0.14 * p.accent
            p.pupil = 1 - 0.14 * p.accent
            p.lookX = 0.10 * wave(t, 7.0) * (1 - p.accent)
            lid = max(blink(c, 0.62), blink(c, 4.3))
        case .villain:
            // Entrecierra los ojos hacia dentro y repasa la sala de reojo.
            c = mod(t, 8.0)
            p.accent = pulse(c, 1.6, 0.7, 1.7, 0.8)
            p.lookX = 0.62 * pulse(c, 0.4, 0.9, 1.6, 0.7) - 0.66 * pulse(c, 4.0, 0.9, 1.7, 0.7)
            p.lookY = 0.10
            p.lift = -0.05 - 0.10 * p.accent
            p.browIn = 0.05 + 0.09 * p.accent + 0.03 * pulse(c, 5.4, 0.08, 0.05, 0.10) + 0.03 * pulse(c, 5.7, 0.08, 0.05, 0.10)
            p.browOut = -0.10 * pulse(c, 5.0, 0.4, 1.2, 0.5)
            p.squint = 0.12 + 0.16 * p.accent
            p.pupil = 1 - 0.35 * p.accent
            lid = max(0.16 * p.accent, 0.92 * pulse(c, 7.2, 0.20, 0.06, 0.32))
        case .moe:
            // Rebote suave, pupilas que crecen de ilusión y doble parpadeo.
            c = mod(t, 6.0)
            p.accent = pulse(c, 0.8, 0.35, 2.4, 0.8)
            p.shakeY = -0.055 * abs(wave(t, 1.6)) * p.accent
            p.lift = 0.05 + 0.05 * p.accent
            p.browIn = -0.10 * p.accent
            p.browOut = -0.05 * p.accent
            p.iris = 1 + 0.05 * p.accent
            p.pupil = 1 + 0.16 * p.accent + 0.03 * wave(t, 0.8) * p.accent
            p.blush = 0.45 + 0.55 * p.accent
            p.lookX = 0.10 * wave(t, 6.0)
            p.lookY = -0.08 * p.accent
            lid = max(blink(c, 4.5), blink(c, 4.84))
        case .sharp:
            // Quieto y frío; corta de lado a lado con la mirada.
            c = mod(t, 6.0)
            p.lookX = -0.70 * pulse(c, 1.9, 0.22, 0.55, 0.16) + 0.78 * pulse(c, 2.72, 0.14, 1.0, 0.45)
            p.accent = pulse(c, 2.72, 0.12, 0.9, 0.5)
            p.lift = 0.05 * p.accent + 0.02 * wave(t, 6.0)
            p.squint = 0.18 * p.accent
            p.browIn = 0.05 * p.accent
            p.browOut = -0.04 * p.accent
            lid = max(0.12 * p.accent, blink(c, 5.2))
        case .tsundere:
            // Aparta la mirada ofendida, vuelve de reojo y se sonroja.
            c = mod(t, 8.0)
            p.lookX = 0.72 * pulse(c, 1.0, 0.22, 2.4, 0.5)
            p.lookY = -0.30 * pulse(c, 1.0, 0.22, 2.4, 0.5) + 0.12 * pulse(c, 5.8, 0.3, 0.9, 0.4)
            p.accent = pulse(c, 1.1, 0.18, 1.7, 0.3)
            p.blush = 0.30 + 0.70 * pulse(c, 3.9, 0.7, 2.4, 0.9)
            p.browIn = 0.09 * p.accent - 0.12 * pulse(c, 4.2, 0.5, 2.0, 0.6)
            p.browOut = 0.05 * pulse(c, 4.2, 0.5, 2.0, 0.6) - 0.05 * p.accent
            p.lift = 0.10 * p.accent + 0.03 * wave(t, 4.0)
            p.pupil = 1 + 0.15 * pulse(c, 4.2, 0.5, 2.0, 0.6)
            p.shakeX = 0.012 * wave(t, 0.09) * pulse(c, 4.4, 0.2, 1.2, 0.4)
            lid = max(blink(c, 0.94), max(blink(c, 3.6), blink(c, 6.9)))
        case .lazy:
            // Se le cierran los ojos, da un respingo y vuelve a empezar.
            c = mod(t, 9.0)
            p.accent = pulse(c, 4.6, 0.9, 1.5, 0.12)
            lid = 0.10 + 0.30 * pulse(c, 1.6, 0.9, 0.2, 0.5) + 0.86 * p.accent - 0.42 * pulse(c, 7.05, 0.10, 0.35, 1.2)
            p.lookX = 0.30 * wave(t, 9.0)
            p.lookY = 0.22 * pulse(c, 3.6, 1.2, 1.5, 0.3)
            p.browIn = -0.13 * pulse(c, 7.05, 0.10, 0.5, 1.0) - 0.05 * p.accent
            p.browOut = -0.13 * pulse(c, 7.05, 0.10, 0.5, 1.0) + 0.05 * p.accent
            p.lift = -0.06 - 0.04 * p.accent
            p.shakeY = 0.07 * p.accent
            p.pupil = 1 - 0.25 * pulse(c, 7.05, 0.10, 0.4, 1.0)
        case .ethereal:
            // Flota despacio, con el iris encendiéndose como una respiración.
            c = mod(t, 10.0)
            p.accent = 0.5 + 0.5 * wave(t, 5.0)
            p.shakeY = 0.05 * wave(t, 6.5)
            p.lookX = 0.16 * wave(t, 10.0)
            p.lookY = -0.12 * p.accent
            p.lift = 0.05 * wave(t, 5.0)
            p.browIn = -0.04 * p.accent
            p.browOut = -0.04 * p.accent
            p.iris = 1 + 0.03 * p.accent
            lid = 0.05 + 0.95 * pulse(c, 5.6, 0.7, 0.35, 0.9)
        case .realistic:
            // Saltos cortos de la mirada, pupila que respira y parpadeos normales.
            c = mod(t, 7.0)
            p.lookX = lerp(-0.05, 0.34, smooth((c - 1.4) / 0.07)) - 0.62 * smooth((c - 2.9) / 0.08) + 0.20 * smooth((c - 4.0) / 0.05) + 0.08 * smooth((c - 5.6) / 0.06)
            p.lookY = 0.16 * smooth((c - 1.4) / 0.07) - 0.28 * smooth((c - 2.9) / 0.08) + 0.12 * smooth((c - 5.6) / 0.06)
            p.pupil = 1 + 0.10 * wave(t, 3.7)
            p.lift = 0.02 * wave(t, 7.0)
            p.browIn = -0.03 * pulse(c, 2.9, 0.3, 0.8, 0.5)
            p.browOut = -0.05 * pulse(c, 2.9, 0.3, 0.8, 0.5)
            lid = max(blink(c, 2.84), blink(c, 5.5)) + 0.10 * max(0, p.lookY) * 2
        case .classic:
            break
        case .creepy:
            // Mira fijo y tiembla; la pupila se encoge de golpe y cada ojo parpadea por su lado.
            c = mod(t, 7.0)
            p.accent = pulse(c, 2.2, 0.06, 1.5, 0.7)
            p.shakeX = (0.006 + 0.014 * p.accent) * wave(t, 0.083)
            p.shakeY = (0.005 + 0.010 * p.accent) * wave(t, 0.061)
            p.lookX = 0.55 * pulse(c, 4.6, 0.05, 0.45, 0.05) - 0.55 * pulse(c, 5.15, 0.05, 0.45, 0.05)
            p.iris = 1 - 0.48 * p.accent + 0.05 * wave(t, 1.3)
            p.lift = 0.05 * p.accent
            p.squint = -0.10 * p.accent
            p.lidLeft = pulse(c, 1.2, 0.16, 0.05, 0.22)
            p.lidRight = pulse(c, 1.42, 0.16, 0.05, 0.22)
            return p
        }
        p.lidLeft = lid
        p.lidRight = lid
        return p
    }

    // ---------- Dibujo ----------

    /// Franja de papel a lo ancho de la pantalla, sobre el fondo oscuro, con los dos ojos. Se abre al empezar.
    public static func drawScene(_ canvas: EyeCanvas, _ design: EyeDesign, _ w: Double, _ h: Double, _ t: Double) {
        if design == .classic || w < 20 || h < 20 { return }
        let unit = min(w * 0.18, h * 0.235)
        let cx = w / 2
        let cy = h * 0.52
        let open = smooth(t / 0.45)
        let half = unit * 1.78 * open
        if half < 0.5 { return }
        let slant = design == .heroic || design == .tsundere ? 0.030
            : design == .sharp ? 0.045 : design == .villain ? -0.030 : 0
        let tip = w * slant
        let band: [Double] = [-4, cy - half + tip, w + 4, cy - half - tip, w + 4, cy + half - tip, -4, cy + half + tip]
        var pose = EyeArt.pose(design, t)
        let closed = 1 - smooth((t - 0.38) / 0.45)
        if closed > 0 {
            pose.lidLeft = max(pose.lidLeft, closed)
            pose.lidRight = max(pose.lidRight, closed)
        }

        canvas.pushClip(band)
        canvas.fill(band, paper)
        backdrop(canvas, design, pose, w, cx, cy, unit, t)
        eyes(canvas, design, pose, cx, cy + unit * 0.16, unit, t)
        foreground(canvas, design, pose, cx, cy, unit, t)
        canvas.popClip()
        canvas.line([-4, cy - half + tip, w + 4, cy - half - tip], unit * 0.045, 0xFFFFFFFF)
        canvas.line([-4, cy + half + tip, w + 4, cy + half - tip], unit * 0.045, 0xFFFFFFFF)
    }

    /// Miniatura para el selector: solo los ojos sobre papel.
    public static func drawThumb(_ canvas: EyeCanvas, _ design: EyeDesign, _ w: Double, _ h: Double, _ t: Double) {
        if design == .classic || w < 8 || h < 8 { return }
        canvas.fill([0, 0, w, 0, w, h, 0, h], paper)
        eyes(canvas, design, EyeArt.pose(design, t), w / 2, h * 0.58, min(w / 5.4, h / 3.1), t)
    }

    private static func eyes(_ canvas: EyeCanvas, _ design: EyeDesign, _ pose: EyePose, _ cx: Double, _ cy: Double, _ unit: Double, _ t: Double) {
        drawEye(canvas, design, pose, cx, cy, unit, -1, t)
        drawEye(canvas, design, pose, cx, cy, unit, 1, t)
    }

    private static func cubic(_ c: [Double], _ axis: Int, _ t: Double) -> Double {
        let u = 1 - t
        return u * u * u * c[axis] + 3 * u * u * t * c[axis + 2] + 3 * u * t * t * c[axis + 4] + t * t * t * c[axis + 6]
    }

    /// Trazo de tinta con grosor variable a lo largo de una cúbica, entre t0 y t1.
    private static func brush(_ canvas: EyeCanvas, _ f: EyeFrame, _ c: [Double], _ t0: Double, _ t1: Double, _ w0: Double, _ w1: Double, _ w2: Double, _ color: UInt32) {
        var points: [Double] = []
        for pass in 0..<2 {
            for i in 0...steps {
                let k = pass == 0 ? Double(i) / Double(steps) : 1 - Double(i) / Double(steps)
                let t = lerp(t0, t1, k)
                let x = cubic(c, 0, t); let y = cubic(c, 1, t)
                let dx = cubic(c, 0, t + 0.01) - cubic(c, 0, t - 0.01)
                let dy = cubic(c, 1, t + 0.01) - cubic(c, 1, t - 0.01)
                let length = max(1e-6, sqrt(dx * dx + dy * dy))
                let width = k < 0.5 ? lerp(w0, w1, smooth(k * 2)) : lerp(w1, w2, smooth(k * 2 - 1))
                let side = pass == 0 ? 0.5 : -0.5
                f.put(&points, x + dy / length * width * side, y - dx / length * width * side)
            }
        }
        canvas.fill(points, color)
    }

    /// Remate redondo, para que los trazos gruesos no queden cortados en seco.
    private static func cap(_ canvas: EyeCanvas, _ f: EyeFrame, _ x: Double, _ y: Double, _ width: Double) {
        var center: [Double] = []
        f.put(&center, x, y)
        canvas.ellipse(center[0], center[1], width / 2 * f.unit, width / 2 * f.unit, ink)
    }

    private static func spike(_ canvas: EyeCanvas, _ f: EyeFrame, _ x: Double, _ y: Double, _ dx: Double, _ dy: Double, _ width: Double) {
        let length = max(1e-6, sqrt(dx * dx + dy * dy))
        let nx = -dy / length * width / 2; let ny = dx / length * width / 2
        var points: [Double] = []
        for i in 0...8 { spikePoint(f, &points, x, y, dx, dy, nx, ny, Double(i) / 8, 1) }
        for i in (0...8).reversed() { spikePoint(f, &points, x, y, dx, dy, nx, ny, Double(i) / 8, -1) }
        canvas.fill(points, ink)
    }

    private static func spikePoint(_ f: EyeFrame, _ points: inout [Double], _ x: Double, _ y: Double, _ dx: Double, _ dy: Double, _ nx: Double, _ ny: Double, _ k: Double, _ side: Double) {
        // Pestaña curva: nace gruesa y termina en punta.
        let bend = k * (1 - k) * 0.35
        let thick = (1 - k) * side
        f.put(&points, x + dx * k + dy * bend * 0.6 + nx * thick, y + dy * k + abs(dx) * bend + ny * thick)
    }

    private static func oval(_ cx: Double, _ cy: Double, _ rx: Double, _ ry: Double) -> [Double] {
        var points = [Double](repeating: 0, count: 96)
        for i in 0..<48 {
            let a = Double(i) * .pi / 24
            points[i * 2] = cx + cos(a) * rx
            points[i * 2 + 1] = cy + sin(a) * ry
        }
        return points
    }

    private static func fade(_ color: UInt32, _ alpha: Double) -> UInt32 {
        let a = UInt32(floor(Double(color >> 24) * clamp01(alpha) + 0.5))
        return (color & 0x00FFFFFF) | (a << 24)
    }

    private static func drawEye(_ canvas: EyeCanvas, _ design: EyeDesign, _ pose: EyePose, _ cx: Double, _ cy: Double, _ unit: Double, _ side: Double, _ t: Double) {
        let spec = EyeArt.spec(design)
        let lid = clamp01(side < 0 ? pose.lidLeft : pose.lidRight)
        let wide = min(0, side < 0 ? pose.lidLeft : pose.lidRight)
        let f = EyeFrame(cx: cx + pose.shakeX * unit, cy: cy + pose.shakeY * unit, unit: unit, lift: pose.lift, side: side)
        // El párpado de arriba baja hasta casi tocar el de abajo; el de abajo sube un poco.
        var upper = [Double](repeating: 0, count: 8)
        var lower = [Double](repeating: 0, count: 8)
        for i in 0..<4 {
            let back = 3 - i
            let inside = i == 1 || i == 2
            lower[i * 2] = spec.lower[i * 2]
            lower[i * 2 + 1] = spec.lower[i * 2 + 1] - (inside ? pose.squint * 0.75 + lid * 0.10 : 0)
            let shutX = spec.lower[back * 2]
            let shutY = spec.lower[back * 2 + 1] - (inside ? 0.10 : 0)
            upper[i * 2] = lerp(spec.upper[i * 2], shutX, lid)
            upper[i * 2 + 1] = lerp(spec.upper[i * 2 + 1] + (inside ? wide : 0), shutY, lid)
        }

        if pose.blush > 0 { EyeArt.blush(canvas, design, f, pose.blush) }
        var opening: [Double] = []
        for i in 0...steps { f.put(&opening, cubic(upper, 0, Double(i) / Double(steps)), cubic(upper, 1, Double(i) / Double(steps))) }
        for i in 1..<steps { f.put(&opening, cubic(lower, 0, Double(i) / Double(steps)), cubic(lower, 1, Double(i) / Double(steps))) }
        let shape = opening
        if lid < 0.985 {
            canvas.pushClip(shape)
            canvas.fill(shape, white)
            if design == .creepy { veins(canvas, f, pose, unit) }
            let ix = f.cx + side * spec.iris[0] * unit + pose.lookX * unit * 0.42
            let iy = f.cy + (spec.iris[1] - pose.lift * 0.35 + pose.lookY * 0.30) * unit
            drawIris(canvas, design, pose, ix, iy, spec.iris[2] * pose.iris * unit, spec.iris[3] * pose.iris * unit, spec.iris[4] * pose.pupil, t)
            // Sombra del párpado sobre el ojo.
            let shade = design == .creepy ? 0.10 : 0.22
            brush(canvas, f, upper, 0, 1, spec.upperInk[0] + 0.10, spec.upperInk[1] + 0.20, spec.upperInk[2] + 0.12, fade(ink, shade))
            canvas.popClip()
        }

        if design == .realistic || design == .creepy {
            // Lagrimal.
            let tx = spec.upper[0]; let ty = spec.upper[1]
            brush(canvas, f, [tx + 0.10, ty - 0.08, tx - 0.02, ty - 0.02, tx - 0.10, ty + 0.03, tx - 0.09, ty + 0.06], 0, 1, 0.01, 0.025, 0.02, ink)
            brush(canvas, f, [tx - 0.09, ty + 0.06, tx - 0.04, ty + 0.08, tx + 0.04, ty + 0.06, tx + 0.12, ty + 0.07], 0, 1, 0.02, 0.022, 0.01, ink)
        }

        // Línea de abajo y sus pestañas.
        brush(canvas, f, lower, spec.lowerInk[0], spec.lowerInk[1], spec.lowerInk[2] * 0.6, spec.lowerInk[2], spec.lowerInk[2] * 0.2, ink)
        for i in stride(from: 0, to: spec.lowerLashes.count, by: 4) {
            spike(canvas, f, cubic(lower, 0, spec.lowerLashes[i]), cubic(lower, 1, spec.lowerLashes[i]), spec.lowerLashes[i + 1], spec.lowerLashes[i + 2], spec.lowerLashes[i + 3])
        }

        // Línea de arriba, punta y pestañas; al cerrar, las pestañas caen.
        brush(canvas, f, upper, 0, 1, spec.upperInk[0], spec.upperInk[1], spec.upperInk[2], ink)
        cap(canvas, f, upper[6], upper[7], spec.upperInk[2])
        if !spec.wing.isEmpty {
            let ox = upper[6]; let oy = upper[7]
            let wingY = lerp(spec.wing[1] - oy, abs(spec.wing[1] - oy) * 0.25, lid)
            spike(canvas, f, ox - 0.02, oy, spec.wing[0] - ox + 0.02, wingY, spec.upperInk[2])
        }
        for i in stride(from: 0, to: spec.lashes.count, by: 4) {
            var dy = spec.lashes[i + 2]
            if dy < 0 { dy = lerp(dy, -dy * 0.8, lid) }
            spike(canvas, f, cubic(upper, 0, spec.lashes[i]), cubic(upper, 1, spec.lashes[i]), spec.lashes[i + 1], dy, spec.lashes[i + 3])
        }

        // Pliegues: los de encima del ojo bajan un poco con el párpado.
        for fold in spec.folds {
            var moved = fold
            let above = fold[1] < 0 && fold[0] > 0.6
            for i in stride(from: 1, to: 8, by: 2) { moved[i] += above ? lid * 0.10 : -pose.squint * 0.25 }
            brush(canvas, f, moved, 0, 1, fold[8] * 0.15, fold[8], fold[8] * 0.15, ink)
        }

        if !spec.brow.isEmpty { EyeArt.brow(canvas, design, spec, pose, f, lid) }
    }

    private static func brow(_ canvas: EyeCanvas, _ design: EyeDesign, _ spec: EyeSpec, _ pose: EyePose, _ f: EyeFrame, _ lid: Double) {
        var brow = [Double](repeating: 0, count: 8)
        for i in 0..<4 {
            brow[i * 2] = spec.brow[i * 2]
            brow[i * 2 + 1] = spec.brow[i * 2 + 1] + lerp(pose.browIn, pose.browOut, Double(i) / 3) + lid * 0.05
        }
        brush(canvas, f, brow, 0, 1, spec.brow[8], spec.brow[9], spec.brow[10], ink)
        cap(canvas, f, brow[0], brow[1], spec.brow[8])
        if design != .realistic { return }
        // Pelos sueltos en los bordes de la ceja.
        for i in 0..<22 {
            let k = 0.02 + Double(i) * 0.041
            let x = cubic(brow, 0, k); let y = cubic(brow, 1, k)
            let up = i % 2 == 0 ? -1.0 : 0.6
            spike(canvas, f, x, y + up * 0.05, 0.12 + 0.05 * noise(i), (k < 0.6 ? -0.09 : 0.05) + up * 0.04, 0.035)
        }
    }

    private static func blush(_ canvas: EyeCanvas, _ design: EyeDesign, _ f: EyeFrame, _ amount: Double) {
        let strong = design == .tsundere
        let bx = 1.42; let by = strong ? 0.88 : 0.98
        var center: [Double] = []
        f.put(&center, bx, by)
        canvas.glow(center[0], center[1], f.unit * (strong ? 0.80 : 0.62), f.unit * (strong ? 0.42 : 0.28), fade(rose, (strong ? 0.75 : 0.60) * amount))
        for i in 0..<5 {
            let x = bx - 0.34 + Double(i) * 0.16
            // Rayitas siempre inclinadas hacia el mismo lado, como en el manga.
            let px = f.cx + f.side * x * f.unit; let py = center[1]
            canvas.line([px - 0.05 * f.unit, py + 0.08 * f.unit, px + 0.06 * f.unit, py - 0.08 * f.unit], f.unit * 0.018, fade(strong ? ink : rose, 0.35 + 0.55 * amount))
        }
    }

    private static func veins(_ canvas: EyeCanvas, _ f: EyeFrame, _ pose: EyePose, _ unit: Double) {
        let cx = f.cx + f.side * 1.40 * unit; let cy = f.cy
        for i in 0..<11 {
            let a = Double(i) * 2 * .pi / 11 + 0.25
            let reach = 0.30 + 0.16 * noise(i + 40) - 0.10 * pose.accent
            var vein = [Double](repeating: 0, count: 10)
            for k in 0..<5 {
                let r = lerp(0.80, reach, Double(k) / 4)
                let bend = a + (noise(i * 7 + k) - 0.5) * 0.34
                vein[k * 2] = cx + cos(bend) * r * unit
                vein[k * 2 + 1] = cy + sin(bend) * r * 0.90 * unit
            }
            canvas.line(vein, unit * (0.014 + 0.010 * pose.accent), fade(0xFFA01822, 0.45 + 0.45 * pose.accent))
            let fork = a + 0.22
            canvas.line([vein[4], vein[5], cx + cos(fork) * (reach + 0.10) * unit, cy + sin(fork) * (reach + 0.10) * 0.90 * unit], unit * 0.011, fade(0xFFA01822, 0.35 + 0.45 * pose.accent))
        }
    }

    private static func drawIris(_ canvas: EyeCanvas, _ design: EyeDesign, _ pose: EyePose, _ x: Double, _ y: Double, _ rx: Double, _ ry: Double, _ pupil: Double, _ t: Double) {
        if design == .creepy {
            canvas.ellipse(x, y, rx, ry, ink)
            return
        }
        let disc = oval(x, y, rx, ry)
        canvas.fill(disc, ink)
        let inner = oval(x, y, rx * 0.90, ry * 0.91)
        canvas.pushClip(inner)
        switch design {
        case .villain:
            canvas.fillVertical(inner, y - ry, 0xFFB9B9B9, y + ry, 0xFFF4F4F4)
            canvas.ellipse(x, y, rx * pupil * 0.55, ry * 0.62, ink)
            canvas.ellipse(x - rx * 0.36, y - ry * 0.10, rx * 0.12, ry * 0.12, white)
        case .ethereal:
            canvas.fillVertical(inner, y - ry, 0xFF6E6E74, y + ry, 0xFFF2F2F6)
            canvas.glow(x, y + ry * 0.35, rx * 0.95, ry * 0.75, fade(white, 0.45 + 0.55 * pose.accent))
            canvas.ellipse(x, y, rx * pupil, ry * pupil, 0x70808088)
            canvas.ellipse(x, y + ry * 0.06, rx * pupil * 0.62, ry * pupil * 0.62, fade(white, 0.35 + 0.40 * pose.accent))
            canvas.ellipse(x - rx * 0.38, y - ry * 0.34, rx * 0.24, ry * 0.17, 0xE6FFFFFF)
            canvas.ellipse(x + rx * 0.40, y + ry * 0.38, rx * 0.10, ry * 0.10, 0xE6FFFFFF)
        case .realistic:
            canvas.fillVertical(inner, y - ry, 0xFF8A8A8A, y + ry, 0xFFC4C4C4)
            for i in 0..<56 {
                let a = Double(i) * 2 * .pi / 56 + 0.05 * noise(i)
                let r0 = pupil + 0.03; let r1 = 0.62 + 0.30 * noise(i + 90)
                canvas.line([x + cos(a) * rx * r0, y + sin(a) * ry * r0, x + cos(a) * rx * r1, y + sin(a) * ry * r1], rx * 0.022, i % 3 == 0 ? 0xB0FFFFFF : 0xA0202020)
            }
            canvas.ellipse(x, y, rx * pupil, ry * pupil, ink)
            canvas.ellipse(x - rx * 0.30, y - ry * 0.32, rx * 0.17, ry * 0.15, white)
            canvas.ellipse(x + rx * 0.30, y + ry * 0.34, rx * 0.07, ry * 0.07, 0xB0FFFFFF)
        default:
            animeIris(canvas, design, pose, inner, x, y, rx, ry, pupil, t)
        }
        canvas.popClip()
    }

    private static func animeIris(_ canvas: EyeCanvas, _ design: EyeDesign, _ pose: EyePose, _ inner: [Double], _ x: Double, _ y: Double, _ rx: Double, _ ry: Double, _ pupil: Double, _ t: Double) {
        let moe = design == .moe
        canvas.fillVertical(inner, y - ry * 0.75, 0xFF1A1A1A, y + ry, moe ? 0xFFDADADA : 0xFFEDEDED)
        // Trama de rayas en la mitad de abajo.
        for i in 0..<15 {
            let a = .pi * (0.06 + 0.88 * Double(i) / 14)
            let r1 = 0.78 + 0.10 * noise(i + 12)
            canvas.line([x + cos(a) * rx * 0.52, y + sin(a) * ry * 0.52, x + cos(a) * rx * r1, y + sin(a) * ry * r1], rx * 0.022, 0x90202020)
        }
        canvas.ellipse(x, y + ry * 0.02, rx * pupil, ry * pupil, 0xFF0A0A0A)
        let wobble = wave(t, 1.1) * (moe ? 0.035 : 0.012)
        if moe {
            canvas.ellipse(x - rx * (0.36 + wobble), y - ry * (0.40 - wobble), rx * 0.36, ry * 0.27, white)
            canvas.ellipse(x + rx * (0.42 + wobble), y + ry * (0.46 + wobble), rx * 0.20, ry * 0.16, white)
            canvas.ellipse(x + rx * 0.30, y - ry * (0.40 + wobble), rx * 0.08, ry * 0.06, white)
            canvas.ellipse(x - rx * 0.06, y - ry * (0.06 - wobble), rx * 0.09, ry * 0.07, white)
            star(canvas, x + rx * 0.02, y + ry * 0.62, rx * (0.16 + 0.12 * pose.accent + wobble), white)
            return
        }
        let lazy = design == .lazy ? 0.6 : 1.0
        canvas.ellipse(x - rx * (0.42 + wobble), y - ry * 0.36, rx * 0.25 * lazy, ry * 0.21 * lazy, white)
        canvas.ellipse(x + rx * 0.44, y + ry * (0.44 + wobble), rx * 0.12, ry * 0.11, white)
        if design == .heroic && pose.accent > 0.01 { star(canvas, x - rx * 0.42, y - ry * 0.36, rx * 0.62 * pose.accent, white) }
    }

    /// Destello de cuatro puntas.
    private static func star(_ canvas: EyeCanvas, _ x: Double, _ y: Double, _ r: Double, _ color: UInt32) {
        var points = [Double](repeating: 0, count: 16)
        for i in 0..<8 {
            let a = Double(i) * .pi / 4
            let d = i % 2 == 0 ? r : r * 0.20
            points[i * 2] = x + cos(a) * d
            points[i * 2 + 1] = y + sin(a) * d
        }
        canvas.fill(points, color)
    }

    private static func backdrop(_ canvas: EyeCanvas, _ design: EyeDesign, _ pose: EyePose, _ w: Double, _ cx: Double, _ cy: Double, _ unit: Double, _ t: Double) {
        let top = cy - unit * 1.9; let bottom = cy + unit * 1.9
        let all: [Double] = [-4, top - w * 0.05, w + 4, top - w * 0.05, w + 4, bottom + w * 0.05, -4, bottom + w * 0.05]
        switch design {
        case .classic, .realistic:
            break
        case .heroic:
            // Líneas de velocidad desde los bordes.
            let beat = Int(floor(t * 12))
            for i in 0..<44 {
                let left = i % 2 == 0
                let y = lerp(top, bottom, (Double(i) + 0.5) / 44)
                let reach = max(0, w / 2 - unit * 2.55) * (0.25 + 0.75 * noise(i * 3 + beat * 17)) * (0.45 + 0.55 * pose.accent)
                let thick = unit * (0.012 + 0.030 * noise(i + 200))
                let x0 = left ? -4 : w + 4; let x1 = left ? reach : w - reach
                canvas.fill([x0, y - thick, x1, y, x0, y + thick], ink)
            }
        case .villain:
            canvas.fillVertical(all, top, 0x90000000, cy + unit * 0.2, 0x00000000)
            canvas.fillVertical(all, cy, 0x00000000, bottom, 0x50000000)
        case .moe:
            canvas.glow(cx, cy, w * 0.55, unit * 2.2, 0x38F29CB0)
            for i in 0..<18 {
                let x = w * noise(i + 300)
                if abs(x - cx) < unit * 2.5 { continue }
                let y = lerp(bottom, top, mod(noise(i + 330) + t * (0.03 + 0.04 * noise(i + 360)), 1))
                let twinkle = 0.5 + 0.5 * wave(t + Double(i), 1.4 + noise(i))
                star(canvas, x, y, unit * (0.06 + 0.16 * noise(i + 390)) * (0.4 + 0.6 * twinkle), 0xFFEE8FA4)
            }
        case .sharp:
            // Destello que cruza la franja con el golpe de mirada.
            let sweep = mod(t, 6.0)
            let pass = (sweep - 2.68) / 0.42
            if pass > 0 && pass < 1 {
                let x = lerp(-unit, w + unit, pass)
                canvas.fill([x - unit * 0.9, bottom + unit, x + unit * 0.3, top - unit, x + unit * 0.9, top - unit, x - unit * 0.3, bottom + unit], 0x38000000)
                canvas.fill([x + unit * 0.05, bottom + unit, x + unit * 1.25, top - unit, x + unit * 1.33, top - unit, x + unit * 0.13, bottom + unit], 0xA0000000)
            }
        case .tsundere:
            canvas.glow(cx, cy + unit * 0.8, unit * 4.0, unit * 1.6, fade(0xFFF29CA6, 0.34 * pose.blush))
        case .lazy:
            canvas.fillVertical(all, top, fade(0xFF20242E, 0.10 + 0.40 * pose.accent), bottom, fade(0xFF20242E, 0.02 + 0.16 * pose.accent))
        case .ethereal:
            canvas.glow(cx, cy, w * 0.60, unit * 2.4, fade(0xFFA9B6D8, 0.30 + 0.25 * pose.accent))
            for i in 0..<26 {
                let life = mod(noise(i + 500) + t * (0.025 + 0.035 * noise(i + 530)), 1)
                let x = w * noise(i + 560) + unit * 0.12 * wave(t + Double(i) * 1.7, 5.0)
                let r = unit * (0.03 + 0.07 * noise(i + 590))
                canvas.glow(x, lerp(bottom, top, life), r * 2.6, r * 2.6, fade(white, sin(life * .pi)))
                canvas.ellipse(x, lerp(bottom, top, life), r * 0.45, r * 0.45, fade(0xFF8C9AC0, 0.8 * sin(life * .pi)))
            }
        case .creepy:
            let dark = 0.55 + 0.35 * pose.accent
            canvas.fillVertical(all, top, fade(0xFF000000, dark), cy - unit * 0.7, 0x00000000)
            canvas.fillVertical(all, cy + unit * 0.8, 0x00000000, bottom, fade(0xFF000000, dark))
            let jump = Int(floor(t * 8))
            for i in 0..<60 {
                let left = i % 2 == 0
                let y = lerp(top, bottom, (Double(i) + 0.5) / 60)
                let reach = max(0, w / 2 - unit * 2.6) * (0.20 + 0.70 * noise(i * 5 + jump * 13)) * (0.55 + 0.45 * pose.accent)
                let x0 = left ? -4 : w + 4; let x1 = left ? reach : w - reach
                let mid = (x0 + x1) / 2, off = unit * 0.10 * (noise(i + jump * 7) - 0.5)
                canvas.line([x0, y, mid, y + off, x1, y - off], unit * 0.014, 0xC0000000)
            }
        }
    }

    private static func foreground(_ canvas: EyeCanvas, _ design: EyeDesign, _ pose: EyePose, _ cx: Double, _ cy: Double, _ unit: Double, _ t: Double) {
        if design == .tsundere && pose.accent > 0.02 {
            // Vena de enfado.
            let s = unit * 0.30 * (0.85 + 0.15 * wave(t, 0.45)) * pose.accent
            let x = cx + unit * 2.62; let y = cy - unit * 1.02
            for q in 0..<4 {
                let sx = q % 2 == 0 ? 1.0 : -1.0; let sy = q < 2 ? 1.0 : -1.0
                var arc = [Double](repeating: 0, count: 22)
                for i in 0...10 {
                    let k = Double(i) / 10
                    arc[i * 2] = x + sx * s * (0.22 + 0.78 * k * k)
                    arc[i * 2 + 1] = y + sy * s * (0.22 + 0.78 * (1 - k) * (1 - k))
                }
                canvas.line(arc, unit * 0.055, 0xFFD23A48)
            }
        }
        if design == .lazy {
            // Zzz mientras se le cierran los ojos.
            let c = mod(t, 9.0)
            for i in 0..<3 {
                let life = (c - 5.0 - Double(i) * 0.45) / 1.7
                if life <= 0 || life >= 1 { continue }
                let s = unit * (0.13 + 0.06 * Double(i)) * (0.6 + 0.4 * life)
                let x = cx + unit * (2.45 + 0.22 * Double(i) + 0.25 * life) + unit * 0.05 * wave(t + Double(i), 1.2)
                let y = cy - unit * (0.35 + 0.28 * Double(i) + 0.45 * life)
                canvas.line([x - s, y - s, x + s, y - s, x - s, y + s, x + s, y + s], unit * 0.045, fade(ink, sin(life * .pi)))
            }
        }
    }
}
