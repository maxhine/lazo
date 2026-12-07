import CLazoCore
import Foundation

// Enlace Swift con lazo_core (rust/lazo-core). Pensado para mac/Sources/LazoCore junto a SecureChannel.swift:
// usa ByteStream y LazoError de Sockets.swift. Ver rust/lazo-core/README.md › «Integrar en macOS».

private func check(_ code: Int32) throws {
    guard code == LAZO_OK else {
        let text = String(cString: lazo_error_message(code))
        throw LazoError.invalid(text)
    }
}

/// Identidad LAZO4: par X25519. La privada se guarda como hoy identity.key (archivo 0600 o llavero).
public final class Lazo4Identity {
    public let id: String
    public let publicKey: Data
    public let fingerprint: String
    let secret: [UInt8]

    public init(id: String, secret: Data) throws {
        guard secret.count == Int(LAZO_KEY_LEN) else { throw LazoError.invalid("Clave privada no válida.") }
        self.id = id
        self.secret = [UInt8](secret)
        var pub = [UInt8](repeating: 0, count: Int(LAZO_KEY_LEN))
        try check(lazo_identity_public(self.secret, &pub))
        var hex = [UInt8](repeating: 0, count: 64)
        try check(lazo_fingerprint(pub, &hex))
        publicKey = Data(pub)
        fingerprint = String(decoding: hex, as: UTF8.self)
    }

    public static func newSecret() throws -> Data {
        var secret = [UInt8](repeating: 0, count: Int(LAZO_KEY_LEN))
        var pub = [UInt8](repeating: 0, count: Int(LAZO_KEY_LEN))
        try check(lazo_identity_generate(&secret, &pub))
        return Data(secret)
    }
}

/// Saludo LAZO4 terminado. Misma forma que SecureSession para cambiar una por otra en NetworkEngine.
public final class Lazo4Session {
    public let stream: Lazo4Stream
    public let peerId: String
    public let peerKey: Data
    public let peerFingerprint: String
    public let transcript: Data
    public let sas: String

    private init(stream: Lazo4Stream, peer: LazoPeerInfo) {
        var p = peer
        self.stream = stream
        peerId = withUnsafeBytes(of: &p.device_id) { String(decoding: $0, as: UTF8.self) }
        peerKey = withUnsafeBytes(of: &p.static_key) { Data($0) }
        peerFingerprint = withUnsafeBytes(of: &p.fingerprint_hex) { String(decoding: $0, as: UTF8.self) }
        transcript = withUnsafeBytes(of: &p.handshake_hash) { Data($0) }
        sas = String(format: "%06u", p.sas)
    }

    /// Lado que conecta: envía la cabecera "LAZO4".
    public static func connect(_ network: ByteStream, me: Lazo4Identity) throws -> Lazo4Session {
        try run(network, me: me, initiator: true)
    }

    /// Lado que escucha, después de leer la cabecera "LAZO4".
    public static func accept(_ network: ByteStream, me: Lazo4Identity) throws -> Lazo4Session {
        try run(network, me: me, initiator: false)
    }

    private static func run(_ network: ByteStream, me: Lazo4Identity, initiator: Bool) throws -> Lazo4Session {
        let id = [UInt8](me.id.utf8)
        guard id.count == Int(LAZO_DEVICE_ID_LEN) else { throw LazoError.invalid("Identificador no válido.") }
        var error: Int32 = 0
        guard let hs = lazo_handshake_new(initiator ? 1 : 0, me.secret, id, &error) else { try check(error); throw LazoError.closed }
        var finished = false
        defer { if !finished { lazo_handshake_free(hs) } }
        var buffer = [UInt8](repeating: 0, count: Int(LAZO_HANDSHAKE_MAX))
        while true {
            switch lazo_handshake_next(hs) {
            case 0:
                var written = 0
                try check(lazo_handshake_write(hs, &buffer, buffer.count, &written))
                try network.write(Data(buffer[0 ..< written]))
                try network.flush()
            case 1:
                let header = try network.readExactly(2)
                let length = Int(header[header.startIndex]) << 8 | Int(header[header.startIndex + 1])
                guard length <= Int(LAZO_HANDSHAKE_MAX) else { throw LazoError.invalid("Mensaje de saludo demasiado largo.") }
                let body = [UInt8](try network.readExactly(length))
                try check(lazo_handshake_read(hs, body, body.count))
            case 2:
                var peer = LazoPeerInfo()
                var sender: OpaquePointer?
                var receiver: OpaquePointer?
                finished = true // finish libera hs pase lo que pase
                try check(lazo_handshake_finish(hs, &peer, &sender, &receiver))
                return Lazo4Session(stream: Lazo4Stream(inner: network, sender: sender!, receiver: receiver!), peer: peer)
            case let code:
                try check(code)
            }
        }
    }
}

/// Registros LAZO4. Sustituye a SecureStream: lectura y escritura independientes, escritura agrupada hasta flush.
public final class Lazo4Stream: ByteStream {
    public static let maxPlain = Int(LAZO_MAX_PLAIN)
    public let inner: ByteStream
    private var sender: OpaquePointer?
    private var receiver: OpaquePointer?
    private let readLock = NSLock(), writeLock = NSLock()
    private var pending = [UInt8](), wire = [UInt8](repeating: 0, count: Int(LAZO_MAX_PLAIN + LAZO_RECORD_OVERHEAD))
    private var body = [UInt8](repeating: 0, count: Int(LAZO_MAX_FRAME))
    private var plain = [UInt8](repeating: 0, count: Int(LAZO_MAX_PLAIN))
    private var plainOffset = 0, plainLength = 0
    private var ended = false

    init(inner: ByteStream, sender: OpaquePointer, receiver: OpaquePointer) {
        self.inner = inner
        self.sender = sender
        self.receiver = receiver
        pending.reserveCapacity(Lazo4Stream.maxPlain)
    }

    deinit {
        lazo_sender_free(sender)
        lazo_receiver_free(receiver)
    }

    public func read(into buffer: UnsafeMutableRawPointer, count: Int) throws -> Int {
        if count == 0 { return 0 }
        readLock.lock(); defer { readLock.unlock() }
        while plainOffset >= plainLength {
            if ended { return 0 }
            if try !readRecord() { ended = true; return 0 }
        }
        let take = min(count, plainLength - plainOffset)
        plain.withUnsafeBytes { raw in buffer.copyMemory(from: raw.baseAddress! + plainOffset, byteCount: take) }
        plainOffset += take
        return take
    }

    private func readRecord() throws -> Bool {
        guard let receiver else { throw LazoError.closed }
        var header: [UInt8] = [0, 0]
        var got = 0
        while got < 2 {
            let n = try header.withUnsafeMutableBytes { try inner.read(into: $0.baseAddress! + got, count: 2 - got) }
            if n <= 0 { if got == 0 { return false }; throw LazoError.closed }
            got += n
        }
        let length = Int(header[0]) << 8 | Int(header[1])
        var done = 0
        while done < length {
            let n = try body.withUnsafeMutableBytes { try inner.read(into: $0.baseAddress! + done, count: length - done) }
            if n <= 0 { throw LazoError.closed }
            done += n
        }
        var written = 0
        try check(lazo_open(receiver, body, length, &plain, plain.count, &written))
        plainOffset = 0
        plainLength = written
        return true
    }

    public func write(_ data: Data) throws {
        writeLock.lock(); defer { writeLock.unlock() }
        var offset = data.startIndex
        while offset < data.endIndex {
            let take = min(data.endIndex - offset, Lazo4Stream.maxPlain - pending.count)
            pending.append(contentsOf: data[offset ..< offset + take])
            offset += take
            if pending.count >= Lazo4Stream.maxPlain { try emit() }
        }
    }

    public func flush() throws {
        writeLock.lock(); defer { writeLock.unlock() }
        try emit()
        try inner.flush()
    }

    private func emit() throws {
        if pending.isEmpty { return }
        guard let sender else { throw LazoError.closed }
        var written = 0
        try check(lazo_seal(sender, pending, pending.count, &wire, wire.count, &written))
        pending.removeAll(keepingCapacity: true)
        try inner.write(Data(wire[0 ..< written]))
    }

    public func close() { inner.close() }
}
