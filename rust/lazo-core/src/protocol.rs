//! Protocolo LAZO4 sin E/S ("sans-IO"): el saludo Noise XX y los registros cifrados.
//!
//! Esta capa no toca sockets. Recibe y devuelve bytes, así que la misma lógica sirve
//! para Windows (C#), macOS (Swift) y las pruebas en Rust, y se puede probar sin red.
//!
//! Formato en el cable (todos los enteros en *big endian*, como recomienda Noise):
//!
//! ```text
//! cliente → servidor   "LAZO4" · u16 len · msg1   (msg1 = e; carga en claro: u8 versión)
//! servidor → cliente   u16 len · msg2             (msg2 = e, ee, s, es; carga cifrada: u8 versión · id 36)
//! cliente → servidor   u16 len · msg3             (msg3 = s, se; carga cifrada: id 36)
//! después, en cada sentido:  u16 len · cifrado (texto ≤ 65 519 bytes + 16 de etiqueta)
//! ```

use std::fmt;
use std::sync::Arc;

use sha2::{Digest, Sha256};
use snow::params::NoiseParams;
use snow::{HandshakeState, StatelessTransportState};
use zeroize::Zeroizing;

/// Cabecera en claro que abre la conexión; permite que el mismo puerto atienda LAZO3 y LAZO4.
pub const MAGIC: &[u8; 5] = b"LAZO4";
/// Versión del protocolo dentro de LAZO4.
pub const VERSION: u8 = 1;
/// Suite Noise. AES-256-GCM: 2,6× más rápido que ChaCha20-Poly1305 con AES-NI / ARMv8 (ver examples/bench.rs);
/// sin esas instrucciones, la crate `aes` usa una versión por software en tiempo constante.
pub const NOISE_PARAMS: &str = "Noise_XX_25519_AESGCM_SHA256";
/// Prólogo: liga el saludo a LAZO4 para que no se pueda reutilizar en otro protocolo.
const PROLOGUE: &[u8] = b"LAZO4 prologue v1";
/// Longitud máxima de un mensaje Noise (sin los 2 bytes de longitud).
pub const MAX_FRAME: usize = 65535;
/// Etiqueta de autenticación AEAD.
pub const TAG_LEN: usize = 16;
/// Texto máximo por registro.
pub const MAX_PLAIN: usize = MAX_FRAME - TAG_LEN;
/// Identificador de equipo: GUID en formato `D`, minúsculas.
pub const DEVICE_ID_LEN: usize = 36;
/// Claves X25519.
pub const KEY_LEN: usize = 32;
/// Hueco suficiente para cualquier mensaje del saludo (el mayor ocupa ~140 bytes).
pub const HANDSHAKE_MAX: usize = 256;

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum Error {
    /// Un argumento no es válido (clave, identificador, tamaño de texto).
    BadArgument,
    /// El búfer de salida es demasiado pequeño.
    BufferTooSmall,
    /// El otro lado envió algo que no sigue el protocolo (versión, cabecera, identificador).
    Protocol,
    /// Registro alterado, repetido o fuera de orden. La conexión debe cerrarse.
    Decrypt,
    /// Llamada fuera de orden o sobre un canal que ya falló.
    State,
}

impl fmt::Display for Error {
    fn fmt(&self, f: &mut fmt::Formatter<'_>) -> fmt::Result {
        f.write_str(match self {
            Error::BadArgument => "argumento no válido",
            Error::BufferTooSmall => "búfer demasiado pequeño",
            Error::Protocol => "el otro equipo no sigue el protocolo LAZO4",
            Error::Decrypt => "registro alterado o fuera de orden",
            Error::State => "operación fuera de orden o canal cerrado por un error previo",
        })
    }
}

impl std::error::Error for Error {}

fn params() -> NoiseParams {
    NOISE_PARAMS.parse().expect("parámetros Noise válidos")
}

/// Identidad del equipo: par X25519 estático. La clave privada nunca sale del equipo;
/// el anfitrión la guarda (DPAPI en Windows, llavero o 0600 en macOS).
pub struct Identity {
    secret: Zeroizing<[u8; KEY_LEN]>,
    public: [u8; KEY_LEN],
}

impl Identity {
    pub fn generate() -> Identity {
        let pair = snow::Builder::new(params()).generate_keypair().expect("generador de claves");
        let mut secret = Zeroizing::new([0u8; KEY_LEN]);
        secret.copy_from_slice(&pair.private);
        let mut public = [0u8; KEY_LEN];
        public.copy_from_slice(&pair.public);
        drop(Zeroizing::new(pair.private));
        Identity { secret, public }
    }

    pub fn from_secret(secret: &[u8]) -> Result<Identity, Error> {
        if secret.len() != KEY_LEN {
            return Err(Error::BadArgument);
        }
        let mut key = Zeroizing::new([0u8; KEY_LEN]);
        key.copy_from_slice(secret);
        let public = x25519_public(&key);
        Ok(Identity { secret: key, public })
    }

    pub fn secret(&self) -> &[u8; KEY_LEN] {
        &self.secret
    }

    pub fn public(&self) -> &[u8; KEY_LEN] {
        &self.public
    }

    pub fn fingerprint(&self) -> String {
        fingerprint(&self.public)
    }
}

/// Clave pública X25519 a partir de la privada (misma curva y misma biblioteca que usa snow).
fn x25519_public(secret: &[u8; KEY_LEN]) -> [u8; KEY_LEN] {
    curve25519_dalek::MontgomeryPoint::mul_base_clamped(*secret).to_bytes()
}

/// Huella: SHA-256 de la clave pública en hexadecimal minúscula (64 caracteres), como en LAZO3.
pub fn fingerprint(public: &[u8]) -> String {
    hex(&Sha256::digest(public))
}

fn hex(bytes: &[u8]) -> String {
    const DIGITS: &[u8; 16] = b"0123456789abcdef";
    let mut s = String::with_capacity(bytes.len() * 2);
    for b in bytes {
        s.push(DIGITS[(b >> 4) as usize] as char);
        s.push(DIGITS[(b & 15) as usize] as char);
    }
    s
}

/// Código de 6 cifras para comparar a viva voz: `u32 BE(SHA256("LAZO4 SAS" ‖ h)[0..4]) mod 10⁶`.
pub fn sas(handshake_hash: &[u8]) -> u32 {
    let d = Sha256::new().chain_update(b"LAZO4 SAS").chain_update(handshake_hash).finalize();
    u32::from_be_bytes([d[0], d[1], d[2], d[3]]) % 1_000_000
}

/// GUID `D` en minúsculas: 8-4-4-4-12 dígitos hexadecimales.
pub fn valid_device_id(id: &[u8]) -> bool {
    id.len() == DEVICE_ID_LEN
        && id.iter().enumerate().all(|(i, &c)| match i {
            8 | 13 | 18 | 23 => c == b'-',
            _ => c.is_ascii_digit() || (b'a'..=b'f').contains(&c),
        })
}

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum Role {
    /// Quien conecta (cliente).
    Initiator,
    /// Quien escucha (servidor).
    Responder,
}

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum Next {
    /// Toca escribir un mensaje con [`Handshake::write_message`].
    Write,
    /// Toca leer un mensaje (sin los 2 bytes de longitud) con [`Handshake::read_message`].
    Read,
    /// Saludo completo: llamar a [`Handshake::finish`].
    Done,
}

/// Quién es el otro equipo, ya autenticado por el saludo.
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct Peer {
    /// Clave estática X25519 del otro equipo (su identidad).
    pub static_key: [u8; KEY_LEN],
    pub device_id: String,
    pub fingerprint: String,
    /// Resumen del saludo (SHA-256): igual en los dos lados solo si nadie se interpuso.
    pub handshake_hash: [u8; 32],
    /// Código de verificación de 6 cifras derivado de `handshake_hash`.
    pub sas: u32,
}

/// Saludo Noise XX con las cargas de LAZO4.
pub struct Handshake {
    state: HandshakeState,
    role: Role,
    my_id: [u8; DEVICE_ID_LEN],
    my_static: [u8; KEY_LEN],
    peer_id: Option<[u8; DEVICE_ID_LEN]>,
    step: u8,
    failed: bool,
}

impl Handshake {
    pub fn new(role: Role, identity: &Identity, device_id: &str) -> Result<Handshake, Error> {
        let id = device_id.as_bytes();
        if !valid_device_id(id) {
            return Err(Error::BadArgument);
        }
        let builder = snow::Builder::new(params())
            .local_private_key(identity.secret())
            .and_then(|b| b.prologue(PROLOGUE))
            .map_err(|_| Error::BadArgument)?;
        let state = match role {
            Role::Initiator => builder.build_initiator(),
            Role::Responder => builder.build_responder(),
        }
        .map_err(|_| Error::BadArgument)?;
        let mut my_id = [0u8; DEVICE_ID_LEN];
        my_id.copy_from_slice(id);
        Ok(Handshake { state, role, my_id, my_static: *identity.public(), peer_id: None, step: 0, failed: false })
    }

    pub fn role(&self) -> Role {
        self.role
    }

    pub fn next(&self) -> Next {
        if self.failed {
            return Next::Done;
        }
        match (self.role, self.step) {
            (_, 3) => Next::Done,
            (Role::Initiator, 0) | (Role::Initiator, 2) | (Role::Responder, 1) => Next::Write,
            _ => Next::Read,
        }
    }

    /// Escribe el siguiente mensaje, ya enmarcado (`[MAGIC] · u16 len · mensaje`), al final de `out`.
    pub fn write_message(&mut self, out: &mut Vec<u8>) -> Result<(), Error> {
        let mut buf = [0u8; HANDSHAKE_MAX];
        let mut used = 0;
        if self.write_into(&mut buf, &mut used).is_err() {
            return Err(self.fail(Error::State));
        }
        out.extend_from_slice(&buf[..used]);
        Ok(())
    }

    /// Igual que [`write_message`](Self::write_message), sin reservar memoria. Devuelve los bytes escritos.
    pub fn write_into_slice(&mut self, out: &mut [u8]) -> Result<usize, Error> {
        let mut buf = [0u8; HANDSHAKE_MAX];
        let mut used = 0;
        self.write_into(&mut buf, &mut used)?;
        if out.len() < used {
            return Err(Error::BufferTooSmall);
        }
        out[..used].copy_from_slice(&buf[..used]);
        Ok(used)
    }

    fn write_into(&mut self, buf: &mut [u8; HANDSHAKE_MAX], used: &mut usize) -> Result<(), Error> {
        if self.failed || self.next() != Next::Write {
            return Err(Error::State);
        }
        let mut payload = [0u8; 1 + DEVICE_ID_LEN];
        let payload: &[u8] = match self.step {
            0 => {
                payload[0] = VERSION;
                &payload[..1]
            }
            1 => {
                payload[0] = VERSION;
                payload[1..].copy_from_slice(&self.my_id);
                &payload[..]
            }
            _ => &self.my_id,
        };
        let mut start = 0;
        if self.step == 0 {
            buf[..MAGIC.len()].copy_from_slice(MAGIC);
            start = MAGIC.len();
        }
        let n = match self.state.write_message(payload, &mut buf[start + 2..]) {
            Ok(n) => n,
            Err(_) => return Err(self.fail(Error::State)),
        };
        buf[start..start + 2].copy_from_slice(&(n as u16).to_be_bytes());
        *used = start + 2 + n;
        self.step += 1;
        Ok(())
    }

    /// Lee un mensaje del otro lado. `message` es el cuerpo, sin los 2 bytes de longitud
    /// (y, para el servidor, sin la cabecera `LAZO4`, que el anfitrión ya leyó para elegir protocolo).
    pub fn read_message(&mut self, message: &[u8]) -> Result<(), Error> {
        if self.failed || self.next() != Next::Read {
            return Err(Error::State);
        }
        if message.len() > HANDSHAKE_MAX {
            return Err(self.fail(Error::Protocol));
        }
        let mut payload = [0u8; HANDSHAKE_MAX];
        let n = match self.state.read_message(message, &mut payload) {
            Ok(n) => n,
            Err(_) => return Err(self.fail(Error::Protocol)),
        };
        let payload = &payload[..n];
        let ok = match self.step {
            0 => payload == [VERSION],
            1 => payload.len() == 1 + DEVICE_ID_LEN && payload[0] == VERSION && self.take_peer_id(&payload[1..]),
            _ => payload.len() == DEVICE_ID_LEN && self.take_peer_id(payload),
        };
        if !ok {
            return Err(self.fail(Error::Protocol));
        }
        self.step += 1;
        Ok(())
    }

    fn take_peer_id(&mut self, id: &[u8]) -> bool {
        if !valid_device_id(id) {
            return false;
        }
        let mut peer = [0u8; DEVICE_ID_LEN];
        peer.copy_from_slice(id);
        self.peer_id = Some(peer);
        true
    }

    fn fail(&mut self, e: Error) -> Error {
        self.failed = true;
        e
    }

    /// Termina el saludo y devuelve las dos mitades del canal y quién es el otro equipo.
    pub fn finish(self) -> Result<(Sender, Receiver, Peer), Error> {
        if self.failed || self.step != 3 {
            return Err(Error::State);
        }
        let peer_id = self.peer_id.ok_or(Error::Protocol)?;
        let mut static_key = [0u8; KEY_LEN];
        static_key.copy_from_slice(self.state.get_remote_static().ok_or(Error::Protocol)?);
        // Un equipo que se habla a sí mismo (o un reflejo de nuestros propios mensajes) no es válido.
        if static_key == self.my_static || peer_id == self.my_id {
            return Err(Error::Protocol);
        }
        let mut handshake_hash = [0u8; 32];
        handshake_hash.copy_from_slice(self.state.get_handshake_hash());
        let transport = Arc::new(self.state.into_stateless_transport_mode().map_err(|_| Error::State)?);
        let peer = Peer {
            static_key,
            device_id: String::from_utf8(peer_id.to_vec()).map_err(|_| Error::Protocol)?,
            fingerprint: fingerprint(&static_key),
            sas: sas(&handshake_hash),
            handshake_hash,
        };
        Ok((
            Sender { transport: transport.clone(), nonce: 0, failed: false },
            Receiver { transport, nonce: 0, failed: false },
            peer,
        ))
    }
}

/// Mitad de escritura del canal. Se puede usar desde un hilo mientras otro usa el [`Receiver`].
pub struct Sender {
    transport: Arc<StatelessTransportState>,
    nonce: u64,
    failed: bool,
}

impl Sender {
    /// Bytes que ocupa en el cable un registro con `plain_len` bytes de texto.
    pub const fn sealed_len(plain_len: usize) -> usize {
        2 + plain_len + TAG_LEN
    }

    /// Cifra `plain` (≤ [`MAX_PLAIN`]) y escribe `u16 len · cifrado` en `out`. Devuelve los bytes escritos.
    pub fn seal(&mut self, plain: &[u8], out: &mut [u8]) -> Result<usize, Error> {
        if self.failed {
            return Err(Error::State);
        }
        if plain.len() > MAX_PLAIN {
            return Err(Error::BadArgument);
        }
        let total = Self::sealed_len(plain.len());
        if out.len() < total {
            return Err(Error::BufferTooSmall);
        }
        // El nonce u64::MAX está reservado por Noise; a 1 registro por nanosegundo serían 584 años.
        if self.nonce == u64::MAX {
            self.failed = true;
            return Err(Error::State);
        }
        match self.transport.write_message(self.nonce, plain, &mut out[2..total]) {
            Ok(n) if n == plain.len() + TAG_LEN => {}
            _ => {
                self.failed = true;
                return Err(Error::State);
            }
        }
        out[..2].copy_from_slice(&((plain.len() + TAG_LEN) as u16).to_be_bytes());
        self.nonce += 1;
        Ok(total)
    }

    /// Cifra y añade el registro al final de `out`.
    pub fn seal_to_vec(&mut self, plain: &[u8], out: &mut Vec<u8>) -> Result<(), Error> {
        let start = out.len();
        out.resize(start + Self::sealed_len(plain.len()), 0);
        match self.seal(plain, &mut out[start..]) {
            Ok(_) => Ok(()),
            Err(e) => {
                out.truncate(start);
                Err(e)
            }
        }
    }

    pub fn records_sent(&self) -> u64 {
        self.nonce
    }
}

/// Mitad de lectura del canal.
pub struct Receiver {
    transport: Arc<StatelessTransportState>,
    nonce: u64,
    failed: bool,
}

impl Receiver {
    /// Longitud del cuerpo a partir de los 2 bytes de cabecera. Error si no puede ser un registro.
    pub fn body_len(header: [u8; 2]) -> Result<usize, Error> {
        let n = u16::from_be_bytes(header) as usize;
        if n < TAG_LEN {
            return Err(Error::Protocol);
        }
        Ok(n)
    }

    /// Descifra un registro (`body` sin los 2 bytes de longitud). Un fallo deja el canal inservible.
    pub fn open(&mut self, body: &[u8], out: &mut [u8]) -> Result<usize, Error> {
        if self.failed {
            return Err(Error::State);
        }
        if body.len() < TAG_LEN || body.len() > MAX_FRAME {
            self.failed = true;
            return Err(Error::Protocol);
        }
        if out.len() < body.len() - TAG_LEN {
            return Err(Error::BufferTooSmall);
        }
        if self.nonce == u64::MAX {
            self.failed = true;
            return Err(Error::State);
        }
        match self.transport.read_message(self.nonce, body, out) {
            Ok(n) => {
                self.nonce += 1;
                Ok(n)
            }
            Err(_) => {
                self.failed = true;
                Err(Error::Decrypt)
            }
        }
    }

    pub fn records_received(&self) -> u64 {
        self.nonce
    }
}
