//! El canal LAZO4 sobre TCP real: saludo, 8 MB en cada sentido a la vez, cierre limpio.

use std::io::{Read, Write};
use std::net::{TcpListener, TcpStream};
use std::thread;
use std::time::Duration;

use lazo_core::net::{accept, connect, RecordReader, RecordWriter};
use lazo_core::protocol::{Identity, MAGIC};
use sha2::{Digest, Sha256};

const ID_A: &str = "0f8fad5b-d9cb-469f-a165-70867728950e";
const ID_B: &str = "7c9e6679-7425-40de-944b-e07fc1f90ae7";

fn data(len: usize, seed: u64) -> Vec<u8> {
    let mut x = seed | 1;
    (0..len)
        .map(|_| {
            x ^= x << 13;
            x ^= x >> 7;
            x ^= x << 17;
            x as u8
        })
        .collect()
}

/// Envía `out` en trozos irregulares y lee todo lo que llega, a la vez, en dos hilos.
fn exchange(stream: TcpStream, sender: lazo_core::Sender, receiver: lazo_core::Receiver, out: Vec<u8>) -> Vec<u8> {
    let write_half = stream.try_clone().unwrap();
    let writer = thread::spawn(move || {
        let mut w = RecordWriter::new(write_half, sender);
        let mut rest = &out[..];
        let mut k = 1usize;
        while !rest.is_empty() {
            let take = (k * 7919 % 150_000 + 1).min(rest.len());
            w.write_all(&rest[..take]).unwrap();
            if k % 5 == 0 {
                w.flush().unwrap();
            }
            rest = &rest[take..];
            k += 1;
        }
        w.flush().unwrap();
        w.get_ref().shutdown(std::net::Shutdown::Write).unwrap();
    });
    let mut r = RecordReader::new(stream, receiver);
    let mut got = Vec::new();
    r.read_to_end(&mut got).unwrap();
    writer.join().unwrap();
    got
}

#[test]
fn ocho_megas_en_cada_sentido_a_la_vez() {
    let listener = TcpListener::bind("127.0.0.1:0").unwrap();
    let addr = listener.local_addr().unwrap();
    let (a, b) = (Identity::generate(), Identity::generate());
    let (a_pub, b_pub) = (*a.public(), *b.public());
    let from_client = data(8 << 20, 1);
    let from_server = data(8 << 20 | 12345, 2);
    let (fc, fs) = (from_client.clone(), from_server.clone());

    let server = thread::spawn(move || {
        let (mut s, _) = listener.accept().unwrap();
        s.set_read_timeout(Some(Duration::from_secs(10))).unwrap();
        let mut magic = [0u8; 5];
        s.read_exact(&mut magic).unwrap();
        assert_eq!(&magic, MAGIC, "el anfitrión elige LAZO3 o LAZO4 por la cabecera");
        let (tx, rx, peer) = accept(&mut s, &b, ID_B, true).unwrap();
        assert_eq!(peer.device_id, ID_A);
        assert_eq!(peer.static_key, a_pub);
        (exchange(s, tx, rx, fs), peer.sas)
    });

    let mut c = TcpStream::connect(addr).unwrap();
    c.set_read_timeout(Some(Duration::from_secs(10))).unwrap();
    let (tx, rx, peer) = connect(&mut c, &a, ID_A).unwrap();
    assert_eq!(peer.device_id, ID_B);
    assert_eq!(peer.static_key, b_pub);
    let got_by_client = exchange(c, tx, rx, fc);
    let (got_by_server, server_sas) = server.join().unwrap();

    assert_eq!(server_sas, peer.sas);
    assert_eq!(Sha256::digest(&got_by_server), Sha256::digest(&from_client));
    assert_eq!(Sha256::digest(&got_by_client), Sha256::digest(&from_server));
}

#[test]
fn cabecera_equivocada_se_rechaza() {
    let listener = TcpListener::bind("127.0.0.1:0").unwrap();
    let addr = listener.local_addr().unwrap();
    let server = thread::spawn(move || {
        let (mut s, _) = listener.accept().unwrap();
        accept(&mut s, &Identity::generate(), ID_B, false).map(|_| ())
    });
    let mut c = TcpStream::connect(addr).unwrap();
    c.write_all(b"LAZO3\x01").unwrap();
    assert!(server.join().unwrap().is_err());
}

#[test]
fn corte_a_mitad_de_registro_es_error() {
    let listener = TcpListener::bind("127.0.0.1:0").unwrap();
    let addr = listener.local_addr().unwrap();
    let b = Identity::generate();
    let server = thread::spawn(move || {
        let (mut s, _) = listener.accept().unwrap();
        let (_, rx, _) = accept(&mut s, &b, ID_B, false).unwrap();
        let mut r = RecordReader::new(s, rx);
        let mut got = Vec::new();
        r.read_to_end(&mut got).map(|_| got)
    });
    let mut c = TcpStream::connect(addr).unwrap();
    let (mut tx, _, _) = connect(&mut c, &Identity::generate(), ID_A).unwrap();
    let mut rec = vec![0u8; 64];
    let n = tx.seal(b"mitad", &mut rec).unwrap();
    c.write_all(&rec[..n - 3]).unwrap();
    c.shutdown(std::net::Shutdown::Write).unwrap();
    assert!(server.join().unwrap().is_err(), "un registro truncado no puede parecer un cierre limpio");
}
