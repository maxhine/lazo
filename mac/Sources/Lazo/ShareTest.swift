import CoreVideo
import Foundation
import LazoCore

/// `Lazo --share-test <carpeta>`: comparte una imagen que no vuelve a cambiar, por la red real de este Mac, y comprueba que todos
/// los que entran la reciben entera. Cubre lo que ScreenCaptureKit hace con una pantalla quieta: entregar una sola imagen.
enum ShareTest {
    /// Lee la transmisión como lo haría cualquier versión de Lazo y anota lo que llega.
    private final class Recorder: ScreenSink {
        private let lock = NSLock()
        private var order: [Character] = []
        private var size = (w: 0, h: 0)
        private var covered = 0
        private var problem: String?

        /// Texto con el fallo, o nil si llegó la imagen entera y en orden.
        func failure(_ w: Int, _ h: Int) -> String? {
            lock.lock(); defer { lock.unlock() }
            if let problem { return problem }
            guard size == (w, h) else { return "tamaño recibido \(size.w)×\(size.h)" }
            return covered >= w * h ? nil : "solo llegaron \(covered) de \(w * h) píxeles"
        }

        var ended: Bool { lock.lock(); defer { lock.unlock() }; return order.last == "E" }

        func run(_ stream: SecureStream) {
            let input = BinaryIn(stream)
            do {
                while true {
                    let type = Character(UnicodeScalar(try input.u8()))
                    switch type {
                    case "S":
                        let w = Int(try input.i32()), h = Int(try input.i32())
                        lock.lock(); size = (w, h); covered = 0; lock.unlock()
                    case "F":
                        _ = try input.i32(); _ = try input.i32()
                        for _ in 0..<Int(try input.i32()) {
                            let x = Int(try input.u16()), y = Int(try input.u16()), w = Int(try input.u16()), h = Int(try input.u16())
                            _ = try input.bytes(Int(try input.i32()))
                            lock.lock()
                            if x + w > size.w || y + h > size.h { problem = "llegó un bloque antes que el tamaño" }
                            covered += w * h
                            lock.unlock()
                        }
                    case "K", "E": break
                    default: lock.lock(); problem = "paquete inesperado \(type)"; lock.unlock()
                    }
                    lock.lock(); order.append(type); lock.unlock()
                    if type == "E" { return }
                }
            } catch { lock.lock(); if problem == nil { problem = error.localizedDescription }; lock.unlock() }
        }
    }

    static func run(_ folder: URL) -> Bool {
        var good = true
        func check(_ ok: Bool, _ text: String) { print((ok ? "OK    " : "FALLO ") + text); if !ok { good = false } }
        func wait(_ seconds: Double, _ condition: () -> Bool) -> Bool {
            let limit = Date().addingTimeInterval(seconds)
            while Date() < limit { if condition() { return true }; Thread.sleep(forTimeInterval: 0.05) }
            return condition()
        }
        guard let address = IPv4.interfaces().first.map({ IPv4.text($0.address) }) else { print("FALLO sin IPv4 privada"); return false }
        let w = 1000, h = 700
        let viewerSide = NetworkEngine(receiveDirectory: folder, discoveryPort: 48591, transferPort: 48592, profile: folder.appendingPathComponent("visor"))
        let sharer = NetworkEngine(receiveDirectory: folder, discoveryPort: 0, transferPort: 48592, profile: folder.appendingPathComponent("emisor"))
        viewerSide.displayName = { "Visor" }
        sharer.displayName = { "Emisor" }
        let lock = NSLock()
        var recorders: [Recorder] = []
        viewerSide.screenOffered = { _, answer in
            let recorder = Recorder()
            lock.lock(); recorders.append(recorder); lock.unlock()
            answer(recorder)
        }
        func recorder(_ index: Int) -> Recorder? { lock.lock(); defer { lock.unlock() }; return index < recorders.count ? recorders[index] : nil }
        do { try viewerSide.start() } catch { print("FALLO " + error.localizedDescription); return false }
        defer { viewerSide.stop() }

        var made: CVPixelBuffer?
        CVPixelBufferCreate(nil, w, h, kCVPixelFormatType_32BGRA, nil, &made)
        guard let buffer = made else { print("FALLO sin imagen"); return false }
        CVPixelBufferLockBaseAddress(buffer, [])
        memset(CVPixelBufferGetBaseAddress(buffer)!, 180, CVPixelBufferGetBytesPerRow(buffer) * h)
        CVPixelBufferUnlockBaseAddress(buffer, [])

        let session = ScreenShareSession(engine: sharer, source: ShareSource(testLabel: "Pantalla de prueba"))
        let peer = Peer(id: viewerSide.selfId, name: "Visor", address: address, port: 48592, fingerprint: viewerSide.identity.fingerprint)
        session.startForTest()
        session.deliver(buffer)
        check(sharer.sharing == "Pantalla de prueba", "al compartir se anuncia a los demás")
        Thread.sleep(forTimeInterval: 2.5)
        check(sharer.sharing != nil, "sin nadie mirando se sigue compartiendo para que alguien pueda unirse")
        for index in 0..<3 {
            session.invite(peer)
            let whole = wait(6) { recorder(index)?.failure(w, h) == nil && recorder(index) != nil }
            check(whole, "la persona \(index + 1) entra con la pantalla quieta y recibe la imagen entera"
                + (whole ? "" : " (\(recorder(index)?.failure(w, h) ?? "no llegó la invitación"))"))
        }
        session.stop()
        check(wait(3) { (0..<3).allSatisfy { recorder($0)?.ended == true } }, "al terminar se avisa a todos")
        check(wait(2) { sharer.sharing == nil }, "al terminar deja de anunciarse")
        return good
    }
}
