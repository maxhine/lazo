//! Par de prueba para interoperar con C# y Swift por TCP real.
//!
//! `peer serve <puerto>`: atiende una conexión LAZO4, recibe todo hasta el cierre y responde
//!     con el SHA-256 de lo recibido seguido de 3 MB deterministas (`patron(3_000_017)`).
//! `peer send <host> <puerto> <bytes>`: conecta, envía `patron(bytes)`, cierra la escritura y
//!     comprueba la respuesta del otro lado con las mismas reglas.
//! Imprime `OK ...` o termina con código 1.
use std::io::{Read, Write};
use std::net::{Shutdown, TcpListener, TcpStream};
use std::time::Duration;

use lazo_core::net::{accept, connect, RecordReader, RecordWriter};
use lazo_core::protocol::Identity;
use sha2::{Digest, Sha256};

const MY_ID: &str = "11111111-2222-4333-8444-555555555555";
const REPLY: usize = 3_000_017;

fn pattern(len: usize) -> Vec<u8> {
    (0..len).map(|i| (i as u32).wrapping_mul(2_654_435_761).rotate_right(13) as u8).collect()
}

fn main() {
    let args: Vec<String> = std::env::args().collect();
    let me = Identity::generate();
    match args.get(1).map(String::as_str) {
        Some("serve") => {
            let listener = TcpListener::bind(("127.0.0.1", args[2].parse::<u16>().unwrap())).unwrap();
            println!("LISTO {MY_ID} {}", me.fingerprint());
            let (mut s, _) = listener.accept().unwrap();
            s.set_read_timeout(Some(Duration::from_secs(20))).unwrap();
            let (tx, rx, peer) = accept(&mut s, &me, MY_ID, false).unwrap();
            println!("PAR {} {} SAS {:06}", peer.device_id, peer.fingerprint, peer.sas);
            let mut got = Vec::new();
            RecordReader::new(s.try_clone().unwrap(), rx).read_to_end(&mut got).unwrap();
            let mut w = RecordWriter::new(s.try_clone().unwrap(), tx);
            w.write_all(&Sha256::digest(&got)).unwrap();
            w.write_all(&pattern(REPLY)).unwrap();
            w.flush().unwrap();
            s.shutdown(Shutdown::Write).unwrap();
            println!("OK    Rust recibió {} bytes", got.len());
        }
        Some("send") => {
            let mut s = TcpStream::connect((args[2].as_str(), args[3].parse::<u16>().unwrap())).unwrap();
            s.set_read_timeout(Some(Duration::from_secs(20))).unwrap();
            let (tx, rx, peer) = connect(&mut s, &me, MY_ID).unwrap();
            println!("PAR {} {} SAS {:06}", peer.device_id, peer.fingerprint, peer.sas);
            let data = pattern(args[4].parse().unwrap());
            let mut w = RecordWriter::new(s.try_clone().unwrap(), tx);
            w.write_all(&data).unwrap();
            w.flush().unwrap();
            s.shutdown(Shutdown::Write).unwrap();
            let mut got = Vec::new();
            RecordReader::new(s, rx).read_to_end(&mut got).unwrap();
            let ok = got.len() == 32 + REPLY && got[..32] == Sha256::digest(&data)[..] && got[32..] == pattern(REPLY)[..];
            if !ok {
                eprintln!("FALLO respuesta distinta");
                std::process::exit(1);
            }
            println!("OK    Rust → otro: {} bytes confirmados; otro → Rust: {} bytes idénticos", data.len(), REPLY);
        }
        _ => {
            eprintln!("uso: peer serve <puerto> | peer send <host> <puerto> <bytes>");
            std::process::exit(2);
        }
    }
}
