//! Canal LAZO4 sobre cualquier flujo de bytes (`Read + Write`), para pruebas, herramientas
//! y, más adelante, para que el propio núcleo lleve la red (fase 2 del plan de migración).
//!
//! El anfitrión fija los tiempos de espera del socket (el saludo de LAZO3 da 10 s).

use std::io::{self, Read, Write};

use crate::protocol::{Error, Handshake, Identity, Next, Peer, Receiver, Role, Sender, MAGIC, MAX_FRAME, MAX_PLAIN};

fn io_err(e: Error) -> io::Error {
    let kind = match e {
        Error::BadArgument | Error::BufferTooSmall => io::ErrorKind::InvalidInput,
        _ => io::ErrorKind::InvalidData,
    };
    io::Error::new(kind, e)
}

fn read_body<R: Read>(r: &mut R, buf: &mut [u8]) -> io::Result<usize> {
    let mut header = [0u8; 2];
    r.read_exact(&mut header)?;
    let n = u16::from_be_bytes(header) as usize;
    r.read_exact(&mut buf[..n])?;
    Ok(n)
}

fn run<S: Read + Write>(stream: &mut S, mut hs: Handshake) -> io::Result<(Sender, Receiver, Peer)> {
    let mut out = Vec::with_capacity(256);
    let mut body = vec![0u8; MAX_FRAME];
    loop {
        match hs.next() {
            Next::Write => {
                out.clear();
                hs.write_message(&mut out).map_err(io_err)?;
                stream.write_all(&out)?;
                stream.flush()?;
            }
            Next::Read => {
                let n = read_body(stream, &mut body)?;
                hs.read_message(&body[..n]).map_err(io_err)?;
            }
            Next::Done => return hs.finish().map_err(io_err),
        }
    }
}

/// Lado que conecta. Escribe `LAZO4` y hace el saludo.
pub fn connect<S: Read + Write>(stream: &mut S, me: &Identity, device_id: &str) -> io::Result<(Sender, Receiver, Peer)> {
    run(stream, Handshake::new(Role::Initiator, me, device_id).map_err(io_err)?)
}

/// Lado que escucha. Si `magic_consumed` es falso, lee y comprueba primero la cabecera `LAZO4`.
pub fn accept<S: Read + Write>(stream: &mut S, me: &Identity, device_id: &str, magic_consumed: bool) -> io::Result<(Sender, Receiver, Peer)> {
    if !magic_consumed {
        let mut magic = [0u8; 5];
        stream.read_exact(&mut magic)?;
        if &magic != MAGIC {
            return Err(io_err(Error::Protocol));
        }
    }
    run(stream, Handshake::new(Role::Responder, me, device_id).map_err(io_err)?)
}

/// Escritor que agrupa lo escrito en registros de hasta 65 519 bytes. Se envían al llenarse
/// un registro o con `flush`, igual que `SecureStream` en LAZO3.
pub struct RecordWriter<W: Write> {
    inner: W,
    sender: Sender,
    pending: Vec<u8>,
    wire: Vec<u8>,
}

impl<W: Write> RecordWriter<W> {
    pub fn new(inner: W, sender: Sender) -> Self {
        RecordWriter { inner, sender, pending: Vec::with_capacity(MAX_PLAIN), wire: vec![0u8; Sender::sealed_len(MAX_PLAIN)] }
    }

    fn emit(&mut self) -> io::Result<()> {
        if self.pending.is_empty() {
            return Ok(());
        }
        let n = self.sender.seal(&self.pending, &mut self.wire).map_err(io_err)?;
        self.pending.clear();
        self.inner.write_all(&self.wire[..n])
    }

    pub fn get_ref(&self) -> &W {
        &self.inner
    }
}

impl<W: Write> Write for RecordWriter<W> {
    fn write(&mut self, mut buf: &[u8]) -> io::Result<usize> {
        let total = buf.len();
        // Atajo sin copia para bloques grandes cuando no hay nada pendiente.
        while self.pending.is_empty() && buf.len() >= MAX_PLAIN {
            let n = self.sender.seal(&buf[..MAX_PLAIN], &mut self.wire).map_err(io_err)?;
            self.inner.write_all(&self.wire[..n])?;
            buf = &buf[MAX_PLAIN..];
        }
        while !buf.is_empty() {
            let take = (MAX_PLAIN - self.pending.len()).min(buf.len());
            self.pending.extend_from_slice(&buf[..take]);
            buf = &buf[take..];
            if self.pending.len() == MAX_PLAIN {
                self.emit()?;
            }
        }
        Ok(total)
    }

    fn flush(&mut self) -> io::Result<()> {
        self.emit()?;
        self.inner.flush()
    }
}

/// Lector que descifra registro a registro. Cualquier registro alterado cierra el canal con error.
pub struct RecordReader<R: Read> {
    inner: R,
    receiver: Receiver,
    body: Vec<u8>,
    plain: Vec<u8>,
    pos: usize,
    len: usize,
}

impl<R: Read> RecordReader<R> {
    pub fn new(inner: R, receiver: Receiver) -> Self {
        RecordReader { inner, receiver, body: vec![0u8; MAX_FRAME], plain: vec![0u8; MAX_PLAIN], pos: 0, len: 0 }
    }

    /// Lee el siguiente registro. `Ok(false)` si el otro lado cerró limpiamente entre registros.
    fn next_record(&mut self) -> io::Result<bool> {
        let mut header = [0u8; 2];
        let mut got = 0;
        while got < 2 {
            match self.inner.read(&mut header[got..]) {
                Ok(0) if got == 0 => return Ok(false),
                Ok(0) => return Err(io::ErrorKind::UnexpectedEof.into()),
                Ok(n) => got += n,
                Err(e) if e.kind() == io::ErrorKind::Interrupted => {}
                Err(e) => return Err(e),
            }
        }
        let n = Receiver::body_len(header).map_err(io_err)?;
        self.inner.read_exact(&mut self.body[..n])?;
        self.len = self.receiver.open(&self.body[..n], &mut self.plain).map_err(io_err)?;
        self.pos = 0;
        Ok(true)
    }
}

impl<R: Read> Read for RecordReader<R> {
    fn read(&mut self, buf: &mut [u8]) -> io::Result<usize> {
        if buf.is_empty() {
            return Ok(0);
        }
        while self.pos >= self.len {
            if !self.next_record()? {
                return Ok(0);
            }
        }
        let take = (self.len - self.pos).min(buf.len());
        buf[..take].copy_from_slice(&self.plain[self.pos..self.pos + take]);
        self.pos += take;
        Ok(take)
    }
}
