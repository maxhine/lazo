//! Pruebas del protocolo sin red: saludo, registros, errores y entradas hostiles.

use lazo_core::protocol::*;

const ID_A: &str = "0f8fad5b-d9cb-469f-a165-70867728950e";
const ID_B: &str = "7c9e6679-7425-40de-944b-e07fc1f90ae7";

/// Saca el primer mensaje enmarcado de `wire` (quitando la cabecera LAZO4 si está).
fn body(wire: &[u8]) -> &[u8] {
    let w = wire.strip_prefix(MAGIC.as_slice()).unwrap_or(wire);
    let n = u16::from_be_bytes([w[0], w[1]]) as usize;
    assert_eq!(w.len(), n + 2, "un mensaje por escritura");
    &w[2..]
}

fn step(from: &mut Handshake, to: &mut Handshake) -> Result<(), Error> {
    let mut wire = Vec::new();
    from.write_message(&mut wire)?;
    to.read_message(body(&wire))
}

type Side = (Sender, Receiver, Peer);

fn pair() -> (Side, Side, Identity, Identity) {
    let (a, b) = (Identity::generate(), Identity::generate());
    let mut c = Handshake::new(Role::Initiator, &a, ID_A).unwrap();
    let mut s = Handshake::new(Role::Responder, &b, ID_B).unwrap();
    assert_eq!((c.next(), s.next()), (Next::Write, Next::Read));
    step(&mut c, &mut s).unwrap();
    assert_eq!((c.next(), s.next()), (Next::Read, Next::Write));
    step(&mut s, &mut c).unwrap();
    step(&mut c, &mut s).unwrap();
    assert_eq!((c.next(), s.next()), (Next::Done, Next::Done));
    (c.finish().unwrap(), s.finish().unwrap(), a, b)
}

#[test]
fn saludo_autentica_a_los_dos_lados() {
    let ((_, _, seen_by_client), (_, _, seen_by_server), a, b) = pair();
    assert_eq!(seen_by_client.device_id, ID_B);
    assert_eq!(seen_by_server.device_id, ID_A);
    assert_eq!(&seen_by_client.static_key, b.public());
    assert_eq!(&seen_by_server.static_key, a.public());
    assert_eq!(seen_by_client.fingerprint, b.fingerprint());
    assert_eq!(seen_by_client.handshake_hash, seen_by_server.handshake_hash);
    assert_eq!(seen_by_client.sas, seen_by_server.sas);
    assert!(seen_by_client.sas < 1_000_000);
}

#[test]
fn primer_mensaje_lleva_la_cabecera() {
    let a = Identity::generate();
    let mut c = Handshake::new(Role::Initiator, &a, ID_A).unwrap();
    let mut wire = Vec::new();
    c.write_message(&mut wire).unwrap();
    assert_eq!(&wire[..5], MAGIC);
}

#[test]
fn clave_publica_derivada_coincide_con_la_generada() {
    for _ in 0..32 {
        let a = Identity::generate();
        let b = Identity::from_secret(a.secret()).unwrap();
        assert_eq!(a.public(), b.public());
    }
    assert_eq!(Identity::from_secret(&[1u8; 31]).err(), Some(Error::BadArgument));
}

#[test]
fn registros_en_los_dos_sentidos() {
    let ((mut cs, mut cr, _), (mut ss, mut sr, _), _, _) = pair();
    let mut wire = vec![0u8; Sender::sealed_len(MAX_PLAIN)];
    let mut plain = vec![0u8; MAX_PLAIN];
    for (i, len) in [0usize, 1, 15, 16, 17, 1000, MAX_PLAIN].into_iter().enumerate() {
        let msg: Vec<u8> = (0..len).map(|j| (i * 31 + j) as u8).collect();
        let n = cs.seal(&msg, &mut wire).unwrap();
        assert_eq!(n, len + 18);
        let got = sr.open(&wire[2..n], &mut plain).unwrap();
        assert_eq!(&plain[..got], &msg[..]);
        let n = ss.seal(&msg, &mut wire).unwrap();
        let got = cr.open(&wire[2..n], &mut plain).unwrap();
        assert_eq!(&plain[..got], &msg[..]);
    }
    assert_eq!(cs.records_sent(), 7);
    assert_eq!(sr.records_received(), 7);
}

#[test]
fn texto_demasiado_grande_o_bufer_corto() {
    let ((mut cs, _, _), _, _, _) = pair();
    let mut wire = vec![0u8; MAX_FRAME + 2];
    assert_eq!(cs.seal(&vec![0u8; MAX_PLAIN + 1], &mut wire), Err(Error::BadArgument));
    assert_eq!(cs.seal(b"hola", &mut wire[..21]), Err(Error::BufferTooSmall));
    // Los errores de argumento no consumen nonce ni rompen el canal.
    assert!(cs.seal(b"hola", &mut wire).is_ok());
}

#[test]
fn registro_alterado_cierra_el_canal() {
    let mut out = [0u8; 64];
    for pos in [0usize, 5, 12, 13, 28] {
        // pos < 13: texto cifrado; pos ≥ 13: etiqueta de autenticación.
        let ((mut cs, _, _), (_, mut sr, _), _, _) = pair();
        let mut wire = [0u8; 64];
        let n = cs.seal(b"transferencia", &mut wire).unwrap();
        assert_eq!(n, 2 + 13 + 16);
        wire[2 + pos] ^= 0x01;
        assert_eq!(sr.open(&wire[2..n], &mut out), Err(Error::Decrypt), "byte {pos}");
        // Tras un fallo, ni siquiera un registro bueno pasa.
        let n = cs.seal(b"otro", &mut wire).unwrap();
        assert_eq!(sr.open(&wire[2..n], &mut out), Err(Error::State));
    }
}

#[test]
fn repeticion_y_desorden_se_rechazan() {
    let ((mut cs, _, _), (_, mut sr, _), _, _) = pair();
    let (mut a, mut b, mut out) = ([0u8; 64], [0u8; 64], [0u8; 64]);
    let na = cs.seal(b"uno", &mut a).unwrap();
    let nb = cs.seal(b"dos", &mut b).unwrap();
    assert_eq!(sr.open(&b[2..nb], &mut out), Err(Error::Decrypt), "fuera de orden");
    let ((mut cs, _, _), (_, mut sr, _), _, _) = pair();
    let na2 = cs.seal(b"uno", &mut a).unwrap();
    assert_eq!(na, na2);
    sr.open(&a[2..na2], &mut out).unwrap();
    assert_eq!(sr.open(&a[2..na2], &mut out), Err(Error::Decrypt), "repetido");
}

#[test]
fn registros_de_otro_canal_no_sirven() {
    let ((mut cs, _, _), _, _, _) = pair();
    let (_, (_, mut sr, _), _, _) = pair();
    let (mut w, mut out) = ([0u8; 64], [0u8; 64]);
    let n = cs.seal(b"hola", &mut w).unwrap();
    assert_eq!(sr.open(&w[2..n], &mut out), Err(Error::Decrypt));
}

#[test]
fn version_distinta_se_rechaza() {
    let (a, b) = (Identity::generate(), Identity::generate());
    let mut c = Handshake::new(Role::Initiator, &a, ID_A).unwrap();
    let mut s = Handshake::new(Role::Responder, &b, ID_B).unwrap();
    let mut wire = Vec::new();
    c.write_message(&mut wire).unwrap();
    let mut msg = body(&wire).to_vec();
    *msg.last_mut().unwrap() = 2; // msg1 = e (32) · versión en claro
    assert_eq!(s.read_message(&msg), Err(Error::Protocol));
    assert_eq!(s.next(), Next::Done);
    assert!(s.finish().is_err());
}

#[test]
fn identificador_no_valido() {
    let a = Identity::generate();
    for bad in ["", "0F8FAD5B-D9CB-469F-A165-70867728950E", "0f8fad5b_d9cb_469f_a165_70867728950e", "0f8fad5b-d9cb-469f-a165-70867728950", "0f8fad5b-d9cb-469f-a165-70867728950g"] {
        assert_eq!(Handshake::new(Role::Initiator, &a, bad).err(), Some(Error::BadArgument), "{bad}");
    }
}

#[test]
fn hablar_consigo_mismo_se_rechaza() {
    let a = Identity::generate();
    let mut c = Handshake::new(Role::Initiator, &a, ID_A).unwrap();
    let mut s = Handshake::new(Role::Responder, &a, ID_B).unwrap();
    step(&mut c, &mut s).unwrap();
    step(&mut s, &mut c).unwrap();
    step(&mut c, &mut s).unwrap();
    assert_eq!(c.finish().err(), Some(Error::Protocol));
}

#[test]
fn mensaje_del_saludo_alterado() {
    let (a, b) = (Identity::generate(), Identity::generate());
    for i in 0..60 {
        let mut c = Handshake::new(Role::Initiator, &a, ID_A).unwrap();
        let mut s = Handshake::new(Role::Responder, &b, ID_B).unwrap();
        step(&mut c, &mut s).unwrap();
        let mut wire = Vec::new();
        s.write_message(&mut wire).unwrap();
        let mut msg = body(&wire).to_vec();
        let idx = i * msg.len() / 60;
        msg[idx] ^= 0x40;
        // Los primeros 32 bytes son la clave efímera: alterarla cambia todo lo que sigue.
        assert_eq!(c.read_message(&msg), Err(Error::Protocol), "byte {idx}");
    }
}

#[test]
fn llamadas_fuera_de_orden() {
    let a = Identity::generate();
    let mut c = Handshake::new(Role::Initiator, &a, ID_A).unwrap();
    assert_eq!(c.read_message(&[0u8; 48]), Err(Error::State));
    let mut s = Handshake::new(Role::Responder, &a, ID_B).unwrap();
    let mut w = Vec::new();
    assert_eq!(s.write_message(&mut w), Err(Error::State));
    let c = Handshake::new(Role::Initiator, &a, ID_A).unwrap();
    assert_eq!(c.finish().err(), Some(Error::State));
}

/// Basura aleatoria en cada punto de entrada: nunca debe entrar en pánico.
#[test]
fn entradas_aleatorias_no_rompen_nada() {
    let mut seed = 0x9e3779b97f4a7c15u64;
    let mut rnd = move || {
        seed ^= seed << 13;
        seed ^= seed >> 7;
        seed ^= seed << 17;
        seed
    };
    let (a, b) = (Identity::generate(), Identity::generate());
    for _ in 0..2000 {
        let len = (rnd() % 300) as usize;
        let junk: Vec<u8> = (0..len).map(|_| rnd() as u8).collect();
        let mut s = Handshake::new(Role::Responder, &b, ID_B).unwrap();
        let _ = s.read_message(&junk);
        let mut c = Handshake::new(Role::Initiator, &a, ID_A).unwrap();
        let mut w = Vec::new();
        c.write_message(&mut w).unwrap();
        let _ = c.read_message(&junk);
    }
    let ((_, _, _), (_, mut sr, _), _, _) = pair();
    let mut out = vec![0u8; MAX_PLAIN];
    for _ in 0..2000 {
        let len = (rnd() % 400) as usize;
        let junk: Vec<u8> = (0..len).map(|_| rnd() as u8).collect();
        assert!(sr.open(&junk, &mut out).is_err());
    }
    assert!(sr.open(&vec![0u8; MAX_FRAME + 1], &mut out).is_err());
}

#[test]
fn sas_y_huella_estables() {
    assert_eq!(fingerprint(&[0u8; 32]), "66687aadf862bd776c8fc18b8e9f8e20089714856ee233b3902a591d0d5f2925");
    assert_eq!(sas(&[0u8; 32]), sas(&[0u8; 32]));
    assert_ne!(sas(&[0u8; 32]), sas(&[1u8; 32]));
}
