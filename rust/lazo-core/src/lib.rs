//! # lazo-core
//!
//! Prueba de concepto del núcleo compartido de Lazo: el canal cifrado **LAZO4**
//! (Noise `XX_25519_AESGCM_SHA256` con `snow`) para sustituir el saludo propio y los
//! registros AES-256-CBC + HMAC-SHA256 de LAZO3.
//!
//! - [`protocol`]: saludo y registros sin E/S; es lo que exponen C# y Swift.
//! - [`net`]: el mismo canal sobre cualquier `Read + Write` (pruebas, herramientas, fase 2).
//! - [`ffi`]: API en C (`include/lazo_core.h`).

pub mod ffi;
pub mod net;
pub mod protocol;

pub use protocol::{Error, Handshake, Identity, Next, Peer, Receiver, Role, Sender};
