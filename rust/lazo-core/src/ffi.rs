//! API en C para C# (P/Invoke) y Swift (módulo C). Contrato en `include/lazo_core.h`.
//!
//! Reglas comunes:
//! - Todas las funciones devuelven `LAZO_OK` (0) o un código negativo; nunca dejan escapar un pánico.
//! - Los punteros nulos se rechazan con `LAZO_ERR_NULL`.
//! - Un `LazoHandshake`, un `LazoSender` y un `LazoReceiver` no se comparten entre hilos a la vez;
//!   el emisor y el receptor de un mismo canal sí pueden usarse en paralelo desde hilos distintos.

use std::panic::{catch_unwind, AssertUnwindSafe};
use std::ptr;
use std::slice;

use crate::protocol::{fingerprint, Error, Handshake, Identity, Next, Receiver, Role, Sender, DEVICE_ID_LEN, KEY_LEN, MAX_FRAME, MAX_PLAIN, TAG_LEN};

pub const LAZO_OK: i32 = 0;
pub const LAZO_ERR_NULL: i32 = -1;
pub const LAZO_ERR_ARGUMENT: i32 = -2;
pub const LAZO_ERR_BUFFER: i32 = -3;
pub const LAZO_ERR_PROTOCOL: i32 = -4;
pub const LAZO_ERR_DECRYPT: i32 = -5;
pub const LAZO_ERR_STATE: i32 = -6;
pub const LAZO_ERR_PANIC: i32 = -7;

/// Versión del contrato binario. Sube si cambia cualquier firma o estructura.
pub const LAZO_ABI_VERSION: u32 = 1;

fn code(e: Error) -> i32 {
    match e {
        Error::BadArgument => LAZO_ERR_ARGUMENT,
        Error::BufferTooSmall => LAZO_ERR_BUFFER,
        Error::Protocol => LAZO_ERR_PROTOCOL,
        Error::Decrypt => LAZO_ERR_DECRYPT,
        Error::State => LAZO_ERR_STATE,
    }
}

fn guard<F: FnOnce() -> i32>(f: F) -> i32 {
    catch_unwind(AssertUnwindSafe(f)).unwrap_or(LAZO_ERR_PANIC)
}

unsafe fn input<'a>(p: *const u8, len: usize) -> Option<&'a [u8]> {
    if len == 0 {
        return Some(&[]);
    }
    if p.is_null() {
        None
    } else {
        Some(slice::from_raw_parts(p, len))
    }
}

unsafe fn output<'a>(p: *mut u8, len: usize) -> Option<&'a mut [u8]> {
    if p.is_null() {
        None
    } else {
        Some(slice::from_raw_parts_mut(p, len))
    }
}

/// Datos del otro equipo tras el saludo. 168 bytes, sin relleno.
#[repr(C)]
pub struct LazoPeerInfo {
    pub sas: u32,
    pub static_key: [u8; KEY_LEN],
    pub handshake_hash: [u8; 32],
    pub device_id: [u8; DEVICE_ID_LEN],
    pub fingerprint_hex: [u8; 64],
}

pub struct LazoHandshake(Handshake);
pub struct LazoSender(Sender);
pub struct LazoReceiver(Receiver);

#[no_mangle]
pub extern "C" fn lazo_abi_version() -> u32 {
    LAZO_ABI_VERSION
}

#[no_mangle]
pub extern "C" fn lazo_max_plain() -> usize {
    MAX_PLAIN
}

#[no_mangle]
pub extern "C" fn lazo_max_frame() -> usize {
    MAX_FRAME
}

/// Texto fijo (UTF-8, terminado en NUL) que describe un código. Nunca devuelve NULL.
#[no_mangle]
pub extern "C" fn lazo_error_message(code: i32) -> *const std::os::raw::c_char {
    let s: &'static [u8] = match code {
        LAZO_OK => b"correcto\0",
        LAZO_ERR_NULL => b"puntero nulo\0",
        LAZO_ERR_ARGUMENT => b"argumento no v\xc3\xa1lido\0",
        LAZO_ERR_BUFFER => b"b\xc3\xbafer demasiado peque\xc3\xb1o\0",
        LAZO_ERR_PROTOCOL => b"el otro equipo no sigue el protocolo LAZO4\0",
        LAZO_ERR_DECRYPT => b"registro alterado o fuera de orden\0",
        LAZO_ERR_STATE => b"operaci\xc3\xb3n fuera de orden o canal cerrado por un error previo\0",
        LAZO_ERR_PANIC => b"error interno del n\xc3\xbacleo\0",
        _ => b"c\xc3\xb3digo desconocido\0",
    };
    s.as_ptr().cast()
}

/// Genera una identidad nueva. `secret_out` y `public_out`: 32 bytes cada uno.
///
/// # Safety
/// Los punteros deben apuntar a 32 bytes escribibles.
#[no_mangle]
pub unsafe extern "C" fn lazo_identity_generate(secret_out: *mut u8, public_out: *mut u8) -> i32 {
    guard(|| {
        let (Some(s), Some(p)) = (output(secret_out, KEY_LEN), output(public_out, KEY_LEN)) else { return LAZO_ERR_NULL };
        let id = Identity::generate();
        s.copy_from_slice(id.secret());
        p.copy_from_slice(id.public());
        LAZO_OK
    })
}

/// Clave pública de una privada guardada.
///
/// # Safety
/// `secret`: 32 bytes legibles; `public_out`: 32 bytes escribibles.
#[no_mangle]
pub unsafe extern "C" fn lazo_identity_public(secret: *const u8, public_out: *mut u8) -> i32 {
    guard(|| {
        let (Some(s), Some(p)) = (input(secret, KEY_LEN), output(public_out, KEY_LEN)) else { return LAZO_ERR_NULL };
        match Identity::from_secret(s) {
            Ok(id) => {
                p.copy_from_slice(id.public());
                LAZO_OK
            }
            Err(e) => code(e),
        }
    })
}

/// Huella de una clave pública: 64 caracteres hexadecimales en `hex_out` (sin NUL).
///
/// # Safety
/// `public_key`: 32 bytes legibles; `hex_out`: 64 bytes escribibles.
#[no_mangle]
pub unsafe extern "C" fn lazo_fingerprint(public_key: *const u8, hex_out: *mut u8) -> i32 {
    guard(|| {
        let (Some(k), Some(out)) = (input(public_key, KEY_LEN), output(hex_out, 64)) else { return LAZO_ERR_NULL };
        out.copy_from_slice(fingerprint(k).as_bytes());
        LAZO_OK
    })
}

/// Empieza un saludo. `initiator` ≠ 0: quien conecta. `device_id`: 36 bytes ASCII (GUID `D`, minúsculas).
/// Devuelve NULL si falla; el motivo queda en `*error_out` si no es NULL.
///
/// # Safety
/// `secret`: 32 bytes; `device_id`: 36 bytes; `error_out`: NULL o un `int32_t` escribible.
#[no_mangle]
pub unsafe extern "C" fn lazo_handshake_new(initiator: i32, secret: *const u8, device_id: *const u8, error_out: *mut i32) -> *mut LazoHandshake {
    let mut result: *mut LazoHandshake = ptr::null_mut();
    let rc = guard(|| {
        let (Some(s), Some(id)) = (input(secret, KEY_LEN), input(device_id, DEVICE_ID_LEN)) else { return LAZO_ERR_NULL };
        let Ok(id) = std::str::from_utf8(id) else { return LAZO_ERR_ARGUMENT };
        let identity = match Identity::from_secret(s) {
            Ok(i) => i,
            Err(e) => return code(e),
        };
        let role = if initiator != 0 { Role::Initiator } else { Role::Responder };
        match Handshake::new(role, &identity, id) {
            Ok(h) => {
                result = Box::into_raw(Box::new(LazoHandshake(h)));
                LAZO_OK
            }
            Err(e) => code(e),
        }
    });
    if !error_out.is_null() {
        *error_out = rc;
    }
    result
}

/// 0: toca escribir · 1: toca leer · 2: terminado (llamar a `lazo_handshake_finish`) · <0: error.
///
/// # Safety
/// `hs` debe venir de `lazo_handshake_new` y no estar liberado.
#[no_mangle]
pub unsafe extern "C" fn lazo_handshake_next(hs: *const LazoHandshake) -> i32 {
    guard(|| match hs.as_ref() {
        None => LAZO_ERR_NULL,
        Some(h) => match h.0.next() {
            Next::Write => 0,
            Next::Read => 1,
            Next::Done => 2,
        },
    })
}

/// Escribe el siguiente mensaje ya enmarcado en `out` (basta con 256 bytes). Enviar tal cual.
///
/// # Safety
/// `out`: `cap` bytes escribibles; `written`: un `size_t` escribible.
#[no_mangle]
pub unsafe extern "C" fn lazo_handshake_write(hs: *mut LazoHandshake, out: *mut u8, cap: usize, written: *mut usize) -> i32 {
    guard(|| {
        let (Some(h), Some(out), false) = (hs.as_mut(), output(out, cap), written.is_null()) else { return LAZO_ERR_NULL };
        match h.0.write_into_slice(out) {
            Ok(n) => {
                *written = n;
                LAZO_OK
            }
            Err(e) => code(e),
        }
    })
}

/// Lee un mensaje del otro lado: el cuerpo, sin los 2 bytes de longitud (ni la cabecera `LAZO4`).
///
/// # Safety
/// `body`: `len` bytes legibles.
#[no_mangle]
pub unsafe extern "C" fn lazo_handshake_read(hs: *mut LazoHandshake, body: *const u8, len: usize) -> i32 {
    guard(|| {
        let (Some(h), Some(body)) = (hs.as_mut(), input(body, len)) else { return LAZO_ERR_NULL };
        match h.0.read_message(body) {
            Ok(()) => LAZO_OK,
            Err(e) => code(e),
        }
    })
}

/// Termina el saludo. Libera `hs` siempre, incluso si falla. Si va bien, rellena `peer_out`
/// y entrega el emisor y el receptor, que se liberan con sus funciones `_free`.
///
/// # Safety
/// `hs` no se puede usar después. `peer_out`, `sender_out` y `receiver_out` deben ser escribibles.
#[no_mangle]
pub unsafe extern "C" fn lazo_handshake_finish(hs: *mut LazoHandshake, peer_out: *mut LazoPeerInfo, sender_out: *mut *mut LazoSender, receiver_out: *mut *mut LazoReceiver) -> i32 {
    guard(|| {
        if hs.is_null() {
            return LAZO_ERR_NULL;
        }
        let h = Box::from_raw(hs);
        if peer_out.is_null() || sender_out.is_null() || receiver_out.is_null() {
            return LAZO_ERR_NULL;
        }
        match h.0.finish() {
            Ok((s, r, peer)) => {
                let mut info = LazoPeerInfo { sas: peer.sas, static_key: peer.static_key, handshake_hash: peer.handshake_hash, device_id: [0; DEVICE_ID_LEN], fingerprint_hex: [0; 64] };
                info.device_id.copy_from_slice(peer.device_id.as_bytes());
                info.fingerprint_hex.copy_from_slice(peer.fingerprint.as_bytes());
                ptr::write(peer_out, info);
                *sender_out = Box::into_raw(Box::new(LazoSender(s)));
                *receiver_out = Box::into_raw(Box::new(LazoReceiver(r)));
                LAZO_OK
            }
            Err(e) => code(e),
        }
    })
}

/// # Safety
/// `hs` debe venir de `lazo_handshake_new` (o ser NULL) y no usarse después.
#[no_mangle]
pub unsafe extern "C" fn lazo_handshake_free(hs: *mut LazoHandshake) {
    if !hs.is_null() {
        let _ = catch_unwind(AssertUnwindSafe(|| drop(Box::from_raw(hs))));
    }
}

/// Cifra `len` bytes (≤ `lazo_max_plain()`) y escribe `u16 len · cifrado` en `out`.
/// `cap` debe ser al menos `len + 18`.
///
/// # Safety
/// `plain`: `len` bytes legibles; `out`: `cap` bytes escribibles; `written`: escribible.
#[no_mangle]
pub unsafe extern "C" fn lazo_seal(sender: *mut LazoSender, plain: *const u8, len: usize, out: *mut u8, cap: usize, written: *mut usize) -> i32 {
    guard(|| {
        let (Some(s), Some(plain), Some(out), false) = (sender.as_mut(), input(plain, len), output(out, cap), written.is_null()) else { return LAZO_ERR_NULL };
        match s.0.seal(plain, out) {
            Ok(n) => {
                *written = n;
                LAZO_OK
            }
            Err(e) => code(e),
        }
    })
}

/// Descifra un registro: `body` sin los 2 bytes de longitud. `cap` ≥ `len − 16`.
/// Cualquier error deja el receptor inservible: cerrar la conexión.
///
/// # Safety
/// `body`: `len` bytes legibles; `out`: `cap` bytes escribibles; `written`: escribible.
#[no_mangle]
pub unsafe extern "C" fn lazo_open(receiver: *mut LazoReceiver, body: *const u8, len: usize, out: *mut u8, cap: usize, written: *mut usize) -> i32 {
    guard(|| {
        let needed = len.saturating_sub(TAG_LEN);
        let out = if needed == 0 && out.is_null() { Some(&mut [][..]) } else { output(out, cap) };
        let (Some(r), Some(body), Some(out), false) = (receiver.as_mut(), input(body, len), out, written.is_null()) else { return LAZO_ERR_NULL };
        match r.0.open(body, out) {
            Ok(n) => {
                *written = n;
                LAZO_OK
            }
            Err(e) => code(e),
        }
    })
}

/// # Safety
/// `s` debe venir de `lazo_handshake_finish` (o ser NULL) y no usarse después.
#[no_mangle]
pub unsafe extern "C" fn lazo_sender_free(s: *mut LazoSender) {
    if !s.is_null() {
        let _ = catch_unwind(AssertUnwindSafe(|| drop(Box::from_raw(s))));
    }
}

/// # Safety
/// `r` debe venir de `lazo_handshake_finish` (o ser NULL) y no usarse después.
#[no_mangle]
pub unsafe extern "C" fn lazo_receiver_free(r: *mut LazoReceiver) {
    if !r.is_null() {
        let _ = catch_unwind(AssertUnwindSafe(|| drop(Box::from_raw(r))));
    }
}
