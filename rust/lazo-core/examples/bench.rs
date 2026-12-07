//! Rendimiento de los registros: LAZO3 (AES-256-CBC + HMAC-SHA256) frente a LAZO4 con
//! ChaCha20-Poly1305 y con AES-256-GCM, cifrando y descifrando 256 MiB en registros de 64 KiB.
//!
//! `cargo run --release --example bench`
use std::hint::black_box;
use std::time::Instant;

use aes::cipher::{block_padding::Pkcs7, BlockDecryptMut, BlockEncryptMut, KeyIvInit};
use hmac::{Hmac, Mac};
use lazo_core::protocol::{Handshake, Identity, Role, MAX_PLAIN};
use sha2::Sha256;

const TOTAL: usize = 256 << 20;

fn report(name: &str, secs: f64) {
    println!("{name:<44} {:>7.0} MiB/s", (TOTAL as f64 / (1 << 20) as f64) / secs);
}

fn lazo3() -> f64 {
    let (key, mac_key, iv) = ([7u8; 32], [9u8; 32], [3u8; 16]);
    let plain = vec![0x5au8; 65536];
    let mut buf = vec![0u8; 65536 + 16];
    let t = Instant::now();
    for seq in 0..(TOTAL / 65536) as u64 {
        let ct = cbc::Encryptor::<aes::Aes256>::new(&key.into(), &iv.into()).encrypt_padded_b2b_mut::<Pkcs7>(&plain, &mut buf).unwrap();
        let mut m = <Hmac<Sha256>>::new_from_slice(&mac_key).unwrap();
        m.update(&seq.to_le_bytes());
        m.update(&(ct.len() as u32).to_le_bytes());
        m.update(&iv);
        m.update(ct);
        let tag = m.finalize().into_bytes();
        let mut v = <Hmac<Sha256>>::new_from_slice(&mac_key).unwrap();
        v.update(&seq.to_le_bytes());
        v.update(&(ct.len() as u32).to_le_bytes());
        v.update(&iv);
        v.update(ct);
        v.verify_slice(&tag).unwrap();
        let mut copy = ct.to_vec();
        let pt = cbc::Decryptor::<aes::Aes256>::new(&key.into(), &iv.into()).decrypt_padded_mut::<Pkcs7>(&mut copy).unwrap();
        black_box(pt);
    }
    t.elapsed().as_secs_f64()
}

fn noise(params: &str) -> f64 {
    let p: snow::params::NoiseParams = params.parse().unwrap();
    let (a, b) = (Identity::generate(), Identity::generate());
    let mut i = snow::Builder::new(p.clone()).local_private_key(a.secret()).unwrap().build_initiator().unwrap();
    let mut r = snow::Builder::new(p).local_private_key(b.secret()).unwrap().build_responder().unwrap();
    let (mut m, mut x) = ([0u8; 512], [0u8; 512]);
    let n = i.write_message(&[], &mut m).unwrap();
    r.read_message(&m[..n], &mut x).unwrap();
    let n = r.write_message(&[], &mut m).unwrap();
    i.read_message(&m[..n], &mut x).unwrap();
    let n = i.write_message(&[], &mut m).unwrap();
    r.read_message(&m[..n], &mut x).unwrap();
    let (i, r) = (i.into_stateless_transport_mode().unwrap(), r.into_stateless_transport_mode().unwrap());
    let plain = vec![0x5au8; MAX_PLAIN];
    let (mut wire, mut out) = (vec![0u8; 65535], vec![0u8; MAX_PLAIN]);
    let t = Instant::now();
    for nonce in 0..(TOTAL / MAX_PLAIN) as u64 {
        let n = i.write_message(nonce, &plain, &mut wire).unwrap();
        black_box(r.read_message(nonce, &wire[..n], &mut out).unwrap());
    }
    t.elapsed().as_secs_f64() * TOTAL as f64 / ((TOTAL / MAX_PLAIN) * MAX_PLAIN) as f64
}

fn handshake() -> f64 {
    let (a, b) = (Identity::generate(), Identity::generate());
    let t = Instant::now();
    let rounds = 500;
    for _ in 0..rounds {
        let mut c = Handshake::new(Role::Initiator, &a, "0f8fad5b-d9cb-469f-a165-70867728950e").unwrap();
        let mut s = Handshake::new(Role::Responder, &b, "7c9e6679-7425-40de-944b-e07fc1f90ae7").unwrap();
        for (from, to) in [(&mut c as *mut Handshake, &mut s as *mut Handshake), (&mut s, &mut c), (&mut c, &mut s)] {
            let (from, to) = unsafe { (&mut *from, &mut *to) };
            let mut w = Vec::new();
            from.write_message(&mut w).unwrap();
            let w = w.strip_prefix(b"LAZO4".as_slice()).unwrap_or(&w);
            to.read_message(&w[2..]).unwrap();
        }
        black_box((c.finish().unwrap(), s.finish().unwrap()));
    }
    t.elapsed().as_secs_f64() * 1e6 / rounds as f64
}

fn main() {
    println!("Cifrar + descifrar {} MiB, registros de 64 KiB, un núcleo:", TOTAL >> 20);
    report("LAZO3  AES-256-CBC + HMAC-SHA256", lazo3());
    report("LAZO4  ChaCha20-Poly1305 (alternativa)", noise("Noise_XX_25519_ChaChaPoly_SHA256"));
    report("LAZO4  AES-256-GCM (elegido)", noise("Noise_XX_25519_AESGCM_SHA256"));
    println!("Saludo LAZO4 completo (los dos lados):        {:>7.0} µs", handshake());
}
