# lazo-core (prueba de concepto)

Núcleo compartido en Rust para la red cifrada de Lazo. Propone **LAZO4**: el saludo y los
registros de LAZO3 (ECDSA P‑256 + ECDH hechos a mano, AES‑256‑CBC + HMAC‑SHA256) se sustituyen
por **Noise `XX_25519_AESGCM_SHA256`** con la biblioteca [`snow`](https://github.com/mcginty/snow),
escrito una sola vez y usado desde C# (Windows) y Swift (macOS) por una API en C.

Está aislado en `rust/lazo-core/`: **la app no cambia** y nada de `src/` ni `mac/` lo usa todavía.

## Qué hay

| Ruta | Qué es |
|---|---|
| `src/protocol.rs` | Saludo y registros **sin E/S**: recibe y devuelve bytes. Es lo que se expone a C# y Swift. |
| `src/net.rs` | El mismo canal sobre cualquier `Read + Write` (pruebas, herramientas, futura red en Rust). |
| `src/ffi.rs`, `include/lazo_core.h` | API en C (ABI 1). Nunca deja escapar un pánico; los punteros nulos dan error. |
| `bindings/csharp/LazoCoreNative.cs` | P/Invoke en C# 5 para .NET Framework 4.8, sin `/unsafe`. `Lazo4Session` y `Lazo4Stream` tienen la misma forma que `SecureSession` y `SecureStream`. |
| `bindings/swift/` | Módulo C (`CLazoCore`) y `Lazo4Channel.swift`, que implementa `ByteStream`. |
| `tests/` | 20 pruebas en Rust (protocolo, TCP, API en C) y `tests/c/smoke.c`. |
| `examples/peer.rs` | Par de prueba por TCP para interoperar con C# y Swift. |
| `examples/bench.rs` | Rendimiento de LAZO3 frente a LAZO4. |

## Protocolo LAZO4

```
cliente  → "LAZO4" · u16 len · msg1     msg1 = e              carga en claro: u8 versión (1)
servidor → u16 len · msg2               msg2 = e, ee, s, es   carga cifrada:  u8 versión · id (36)
cliente  → u16 len · msg3               msg3 = s, se          carga cifrada:  id (36)
después, en cada sentido: u16 len · AES-256-GCM (texto ≤ 65 519 bytes + 16 de etiqueta)
```

- Enteros en *big endian*, como recomienda Noise. Prólogo `"LAZO4 prologue v1"`.
- **Identidad**: la clave estática X25519 del equipo. Huella = SHA‑256 de la clave pública, en hexadecimal (igual que en LAZO3), así que `paired.txt`/`paired.json` y la lógica de primer contacto no cambian de forma.
- **Código de 6 cifras**: `u32 BE(SHA256("LAZO4 SAS" ‖ hash del saludo)[0..4]) mod 10⁶`.
- La cabecera `"LAZO4"` permite atender LAZO3 y LAZO4 en el mismo puerto 48352: el servidor lee 5 bytes y elige, como ya hace hoy con `"LAZO3"`.
- Nonce implícito por sentido (TCP entrega en orden). Un registro alterado, repetido o fuera de orden cierra el canal; después, el emisor o receptor afectado rechaza todo.
- Se rechaza hablar con uno mismo (misma clave o mismo identificador), versiones distintas e identificadores que no sean GUID en minúsculas.

## Resultados (medidos aquí, Linux x86‑64)

- `cargo test`: **20 pruebas pasan** (saludo, registros de 0 a 65 519 bytes, alteración de cualquier byte, repetición, desorden, registros de otro canal, versión distinta, identificadores malos, llamadas fuera de orden, 4 000 entradas aleatorias sin pánico, 8 MB en cada sentido a la vez por TCP, corte a mitad de registro, API en C con punteros nulos).
- `scripts/test-c.sh`: la API en C compila con `-Wall -Wextra -Werror` y pasa con AddressSanitizer y UBSan.
- `scripts/test-csharp.sh`: **C# ↔ Rust por TCP en los dos papeles** (C# conecta / C# escucha), 5 MB y 4 MB con escritura en trozos irregulares desde otro hilo mientras se lee. Probado con Mono (`mcs -langversion:5`), que compila el mismo C# 5 que `csc` de .NET Framework.
- `cargo check` pasa para `x86_64-pc-windows-msvc` y `aarch64-apple-darwin` (solo comprobación de tipos: aquí no se puede enlazar para Windows ni macOS).
- **Swift: no compilado aquí** (no hay Swift en este entorno). Falta probarlo en el Mac.
- Biblioteca dinámica: 510 KB (release, LTO, sin símbolos).

`cargo run --release --example bench` (cifrar + descifrar 256 MiB, registros de 64 KiB, un núcleo, Xeon 2,3 GHz):

| Registros | MiB/s |
|---|---|
| LAZO3: AES‑256‑CBC + HMAC‑SHA256 (réplica en Rust) | 461 |
| LAZO4: ChaCha20‑Poly1305 | 709 |
| **LAZO4: AES‑256‑GCM (elegido)** | **1 945** |

Saludo LAZO4 completo, los dos lados: ~0,3 ms.

La fila de LAZO3 es una réplica en Rust del formato, no el C# real. Es probable que el C# de
.NET Framework sea más lento (su `HMACSHA256` es código administrado), pero **no está medido**:
el siguiente paso es medirlo en Windows. AES‑GCM se eligió frente a ChaCha20 por los números:
la crate `aes` detecta AES‑NI (x86) y las extensiones de ARMv8 (Apple Silicon); sin ellas usa una
versión por software en tiempo constante.

## Por qué Noise y no rustls (TLS)

- Lazo es entre pares, sin servidor ni autoridad de certificados. Con TLS habría que inventar certificados autofirmados y un verificador propio para la confianza en el primer uso, que es justo la parte delicada.
- Noise XX hace exactamente lo que LAZO3 hace a mano (dos claves de identidad, efímeras, autenticación mutua y resumen para el código de 6 cifras), con un patrón estándar y analizado formalmente.
- `snow` es pequeño (≈ 500 KB con todo) frente a rustls + certificados.
- rustls sigue siendo la opción si más adelante se usa **QUIC** (`quinn`) para la pantalla compartida: varios flujos sin bloqueo en cabeza de línea. Eso es una fase posterior y aparte.

## Ventajas y desventajas

**A favor**
- Cifrado autenticado estándar (AEAD) en vez de componer CBC + HMAC a mano; ~4× más rápido que la réplica de LAZO3.
- Una sola implementación del protocolo en vez de dos que deben coincidir byte a byte (`SecureChannel.cs` y `SecureChannel.swift`).
- Pruebas de errores y entradas hostiles que hoy no existen para LAZO3.
- Las claves e identificadores de los dos equipos viajan cifrados, ocultos para quien solo escucha la red. (Ganancia pequeña: el anuncio UDP ya publica identificadores y huellas.)

**En contra**
- **Compilación**: hace falta Rust en la cadena de Windows (`x86_64-pc-windows-msvc` y `aarch64-pc-windows-msvc`) y en el Mac (`aarch64-apple-darwin`). Hoy Windows se compila solo con `csc`.
- **Distribución**: `lazo_core.dll` debe ir en el instalador y en el actualizador. Si falta o no carga, Lazo no conecta: hay que comprobarlo al arrancar (`lazo_abi_version`).
- **Frontera FFI**: los errores de memoria en la frontera no los detecta ni C# ni Rust. Se mitiga con una API pequeña (17 funciones), búferes del anfitrión y pruebas con ASan.
- **Cambio de identidad**: las claves pasan de ECDSA P‑256 a X25519, así que cambian las huellas. Requiere el paso de confianza del plan (abajo) para no pedir verificar de nuevo a todos.
- Depurar entre dos lenguajes es más incómodo que depurar solo C#.
- La firma de versiones (`.sig`, ECDSA P‑256) no cambia: no forma parte de esta prueba.

## Plan de migración

1. **Prueba de concepto** (esta PR): núcleo, API en C, enlaces, pruebas y medidas.
2. **Medir y compilar en las dos plataformas**: compilar `lazo_core.dll` (x64 y ARM64) y `liblazo_core.a` (Apple Silicon); correr el par de `examples/peer.rs` contra Windows y Mac; medir el C# real de LAZO3 frente a LAZO4 en un equipo de la oficina. Si LAZO4 no mejora de forma clara, se para aquí.
3. **Doble protocolo (versión 0.7)**: el servidor elige por la cabecera (`LAZO3` o `LAZO4`). El anuncio UDP añade una línea `LAZO4|<id>|<huella X25519>`; el cliente usa LAZO4 solo si el otro lo anuncia. Los equipos sin actualizar siguen funcionando con LAZO3.
4. **Pasar la confianza sin volver a verificar**: en la primera conexión LAZO3 entre dos equipos ya emparejados, cada uno envía su nueva clave X25519 firmada con su clave ECDSA de siempre (operación nueva). Si la firma es válida, se guarda la huella nueva conservando «verificado». Los equipos nuevos solo usan LAZO4 con confianza en el primer uso, como hoy.
5. **Más lógica al núcleo**: lectura y escritura de las operaciones (`F`, `C`, `D`, `S`…), el flujo de pantalla y, después, los sockets y el descubrimiento. Así cada función se escribe y se prueba una vez.
6. **Retirar LAZO3** cuando todos los equipos tengan una versión con LAZO4 (el actualizador lo permite saber).

## Integrar (cuando toque, no en esta PR)

**Windows**: `cargo build --release --target x86_64-pc-windows-msvc`, copiar `lazo_core.dll` junto a `Lazo.exe`, añadir `bindings/csharp/LazoCoreNative.cs` a `src/` y, en `NetworkEngine.cs`, elegir `Lazo4Session.Accept` cuando la cabecera sea `"LAZO4"`. La clave X25519 se guarda con DPAPI igual que `identity.key`. `build.ps1` compila como `anycpu`, que en Windows de 64 bits carga la DLL de 64 bits.

**macOS**: `cargo build --release --target aarch64-apple-darwin`; en `mac/Package.swift`, un `systemLibrary` con `bindings/swift/CLazoCore` y `linkerSettings: [.unsafeFlags(["-L<ruta>/target/aarch64-apple-darwin/release"])]`; `Lazo4Channel.swift` va en `Sources/LazoCore`.

## Comandos

```bash
cd rust/lazo-core
cargo test                                # 20 pruebas
cargo clippy --all-targets                # sin avisos
scripts/test-c.sh                         # API en C con ASan/UBSan
scripts/test-csharp.sh                    # C# ↔ Rust por TCP (necesita mcs y mono)
cargo run --release --example bench       # rendimiento
```

Pendiente fuera de esta prueba: compilar y probar Swift en el Mac, compilar la DLL de Windows,
renovar claves en conexiones muy largas (Noise `rekey`) y una prueba de *fuzzing* continua (`cargo fuzz`).
