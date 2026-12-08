//! La API en C, llamada desde Rust tal como la llamarán C# y Swift.

use std::ffi::CStr;
use std::ptr;

use lazo_core::ffi::*;

const ID_A: &[u8; 36] = b"0f8fad5b-d9cb-469f-a165-70867728950e";
const ID_B: &[u8; 36] = b"7c9e6679-7425-40de-944b-e07fc1f90ae7";

fn identity() -> ([u8; 32], [u8; 32]) {
    let (mut s, mut p) = ([0u8; 32], [0u8; 32]);
    assert_eq!(unsafe { lazo_identity_generate(s.as_mut_ptr(), p.as_mut_ptr()) }, LAZO_OK);
    let mut p2 = [0u8; 32];
    assert_eq!(unsafe { lazo_identity_public(s.as_ptr(), p2.as_mut_ptr()) }, LAZO_OK);
    assert_eq!(p, p2);
    (s, p)
}

/// Mueve un mensaje del saludo de `from` a `to` quitando cabecera y longitud, como haría el anfitrión.
unsafe fn pass(from: *mut LazoHandshake, to: *mut LazoHandshake) {
    let mut buf = [0u8; 256];
    let mut n = 0usize;
    assert_eq!(lazo_handshake_write(from, buf.as_mut_ptr(), buf.len(), &mut n), LAZO_OK);
    let mut w = &buf[..n];
    if w.starts_with(b"LAZO4") {
        w = &w[5..];
    }
    let len = u16::from_be_bytes([w[0], w[1]]) as usize;
    assert_eq!(lazo_handshake_read(to, w[2..].as_ptr(), len), LAZO_OK);
}

#[test]
fn canal_completo_por_la_api_en_c() {
    unsafe {
        assert_eq!(lazo_abi_version(), 1);
        assert_eq!(lazo_max_plain(), 65519);
        let ((sa, pa), (sb, pb)) = (identity(), identity());
        let mut err = 0;
        let c = lazo_handshake_new(1, sa.as_ptr(), ID_A.as_ptr(), &mut err);
        let s = lazo_handshake_new(0, sb.as_ptr(), ID_B.as_ptr(), &mut err);
        assert!(!c.is_null() && !s.is_null() && err == LAZO_OK);
        assert_eq!((lazo_handshake_next(c), lazo_handshake_next(s)), (0, 1));
        pass(c, s);
        pass(s, c);
        pass(c, s);
        assert_eq!((lazo_handshake_next(c), lazo_handshake_next(s)), (2, 2));

        let mut ic: LazoPeerInfo = std::mem::zeroed();
        let mut is: LazoPeerInfo = std::mem::zeroed();
        let (mut cs, mut cr, mut ss, mut sr) = (ptr::null_mut(), ptr::null_mut(), ptr::null_mut(), ptr::null_mut());
        assert_eq!(lazo_handshake_finish(c, &mut ic, &mut cs, &mut cr), LAZO_OK);
        assert_eq!(lazo_handshake_finish(s, &mut is, &mut ss, &mut sr), LAZO_OK);
        assert_eq!(&ic.device_id, ID_B);
        assert_eq!(&is.device_id, ID_A);
        assert_eq!(ic.static_key, pb);
        assert_eq!(is.static_key, pa);
        assert_eq!(ic.sas, is.sas);
        let mut fp = [0u8; 64];
        assert_eq!(lazo_fingerprint(pb.as_ptr(), fp.as_mut_ptr()), LAZO_OK);
        assert_eq!(fp, ic.fingerprint_hex);
        assert_eq!(std::mem::size_of::<LazoPeerInfo>(), 168);

        let msg = b"hola desde Windows \xc3\xb1";
        let mut wire = [0u8; 128];
        let mut n = 0;
        assert_eq!(lazo_seal(cs, msg.as_ptr(), msg.len(), wire.as_mut_ptr(), wire.len(), &mut n), LAZO_OK);
        let mut out = [0u8; 128];
        let mut m = 0;
        assert_eq!(lazo_open(sr, wire[2..].as_ptr(), n - 2, out.as_mut_ptr(), out.len(), &mut m), LAZO_OK);
        assert_eq!(&out[..m], msg);
        // Búfer corto: error recuperable.
        assert_eq!(lazo_seal(cs, msg.as_ptr(), msg.len(), wire.as_mut_ptr(), 10, &mut n), LAZO_ERR_BUFFER);
        // Registro alterado: error definitivo.
        assert_eq!(lazo_seal(ss, msg.as_ptr(), msg.len(), wire.as_mut_ptr(), wire.len(), &mut n), LAZO_OK);
        wire[5] ^= 1;
        assert_eq!(lazo_open(cr, wire[2..].as_ptr(), n - 2, out.as_mut_ptr(), out.len(), &mut m), LAZO_ERR_DECRYPT);
        wire[5] ^= 1;
        assert_eq!(lazo_open(cr, wire[2..].as_ptr(), n - 2, out.as_mut_ptr(), out.len(), &mut m), LAZO_ERR_STATE);

        lazo_sender_free(cs);
        lazo_receiver_free(cr);
        lazo_sender_free(ss);
        lazo_receiver_free(sr);
    }
}

#[test]
fn punteros_nulos_y_argumentos_malos() {
    unsafe {
        let (s, _) = identity();
        let mut err = 0;
        assert!(lazo_handshake_new(1, ptr::null(), ID_A.as_ptr(), &mut err).is_null());
        assert_eq!(err, LAZO_ERR_NULL);
        assert!(lazo_handshake_new(1, s.as_ptr(), b"no-es-un-guid-no-es-un-guid-no-es-un".as_ptr(), &mut err).is_null());
        assert_eq!(err, LAZO_ERR_ARGUMENT);
        assert_eq!(lazo_handshake_next(ptr::null()), LAZO_ERR_NULL);
        assert_eq!(lazo_handshake_finish(ptr::null_mut(), ptr::null_mut(), ptr::null_mut(), ptr::null_mut()), LAZO_ERR_NULL);
        let mut n = 0;
        assert_eq!(lazo_seal(ptr::null_mut(), ptr::null(), 0, ptr::null_mut(), 0, &mut n), LAZO_ERR_NULL);
        lazo_handshake_free(ptr::null_mut());
        lazo_sender_free(ptr::null_mut());
        lazo_receiver_free(ptr::null_mut());
        // Saludo terminado antes de tiempo: se libera igual y devuelve error de estado.
        let h = lazo_handshake_new(1, s.as_ptr(), ID_A.as_ptr(), &mut err);
        let mut info: LazoPeerInfo = std::mem::zeroed();
        let (mut a, mut b) = (ptr::null_mut(), ptr::null_mut());
        assert_eq!(lazo_handshake_finish(h, &mut info, &mut a, &mut b), LAZO_ERR_STATE);
        assert!(a.is_null() && b.is_null());
        for code in [0, -1, -2, -3, -4, -5, -6, -7, -99] {
            assert!(!CStr::from_ptr(lazo_error_message(code)).to_str().unwrap().is_empty());
        }
    }
}
