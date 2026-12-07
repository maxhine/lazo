/*
 * lazo_core.h — API en C del núcleo compartido de Lazo (prueba de concepto, ABI 1).
 *
 * Canal LAZO4: saludo Noise_XX_25519_AESGCM_SHA256 y registros AEAD. Sin E/S: el
 * anfitrión (C# en Windows, Swift en macOS) mueve los bytes por su socket.
 *
 * Formato en el cable (enteros big endian):
 *   cliente  → "LAZO4" · u16 len · msg1
 *   servidor → u16 len · msg2
 *   cliente  → u16 len · msg3
 *   luego, en cada sentido: u16 len · cifrado (≤ 65 535; texto ≤ 65 519)
 *
 * lazo_handshake_write devuelve el mensaje ya enmarcado (con "LAZO4" en el primero):
 * se envía tal cual. Para leer, el anfitrión lee u16 len y len bytes y pasa solo el cuerpo.
 * El servidor lee "LAZO4" antes, para elegir entre LAZO3 y LAZO4 en el mismo puerto.
 *
 * Hilos: un objeto no se usa desde dos hilos a la vez, pero el emisor y el receptor de un
 * mismo canal sí pueden usarse en paralelo (lectura y escritura independientes, como LAZO3).
 */
#ifndef LAZO_CORE_H
#define LAZO_CORE_H

#include <stddef.h>
#include <stdint.h>

#ifdef __cplusplus
extern "C" {
#endif

#define LAZO_ABI_VERSION 1
#define LAZO_KEY_LEN 32
#define LAZO_DEVICE_ID_LEN 36
#define LAZO_HANDSHAKE_MAX 256
#define LAZO_MAX_FRAME 65535
#define LAZO_MAX_PLAIN 65519
#define LAZO_RECORD_OVERHEAD 18 /* u16 de longitud + 16 de etiqueta */

#define LAZO_OK 0
#define LAZO_ERR_NULL (-1)      /* puntero nulo */
#define LAZO_ERR_ARGUMENT (-2)  /* clave, identificador o tamaño no válidos */
#define LAZO_ERR_BUFFER (-3)    /* búfer de salida corto; se puede reintentar */
#define LAZO_ERR_PROTOCOL (-4)  /* el otro lado no sigue LAZO4: cerrar */
#define LAZO_ERR_DECRYPT (-5)   /* registro alterado o fuera de orden: cerrar */
#define LAZO_ERR_STATE (-6)     /* llamada fuera de orden o canal ya fallido: cerrar */
#define LAZO_ERR_PANIC (-7)     /* error interno: cerrar */

typedef struct LazoHandshake LazoHandshake;
typedef struct LazoSender LazoSender;
typedef struct LazoReceiver LazoReceiver;

/* Datos del otro equipo, ya autenticado. 168 bytes, sin relleno. Las cadenas no llevan NUL. */
typedef struct LazoPeerInfo {
    uint32_t sas;                     /* código de 6 cifras (0–999 999) para comparar a viva voz */
    uint8_t static_key[32];           /* clave X25519 del otro equipo: su identidad */
    uint8_t handshake_hash[32];       /* igual en los dos lados si nadie se interpuso */
    uint8_t device_id[36];            /* GUID "D" en minúsculas, ASCII */
    uint8_t fingerprint_hex[64];      /* SHA-256(static_key) en hexadecimal minúscula */
} LazoPeerInfo;

uint32_t lazo_abi_version(void);
size_t lazo_max_plain(void);
size_t lazo_max_frame(void);
/* Texto fijo en UTF-8 para un código; nunca NULL. */
const char *lazo_error_message(int32_t code);

/* Identidad: par X25519. El anfitrión guarda la privada (DPAPI, llavero o archivo 0600). */
int32_t lazo_identity_generate(uint8_t secret_out[32], uint8_t public_out[32]);
int32_t lazo_identity_public(const uint8_t secret[32], uint8_t public_out[32]);
int32_t lazo_fingerprint(const uint8_t public_key[32], uint8_t hex_out[64]);

/* Saludo. initiator != 0: quien conecta. Devuelve NULL si falla (motivo en *error_out). */
LazoHandshake *lazo_handshake_new(int32_t initiator, const uint8_t secret[32],
                                  const uint8_t device_id[36], int32_t *error_out);
/* 0 escribir · 1 leer · 2 terminado · <0 error */
int32_t lazo_handshake_next(const LazoHandshake *hs);
int32_t lazo_handshake_write(LazoHandshake *hs, uint8_t *out, size_t cap, size_t *written);
int32_t lazo_handshake_read(LazoHandshake *hs, const uint8_t *body, size_t len);
/* Libera hs siempre. Si va bien, entrega emisor y receptor. */
int32_t lazo_handshake_finish(LazoHandshake *hs, LazoPeerInfo *peer_out,
                              LazoSender **sender_out, LazoReceiver **receiver_out);
void lazo_handshake_free(LazoHandshake *hs);

/* Registros. seal escribe "u16 len · cifrado" (cap ≥ len + 18); open recibe solo el cuerpo. */
int32_t lazo_seal(LazoSender *sender, const uint8_t *plain, size_t len,
                  uint8_t *out, size_t cap, size_t *written);
int32_t lazo_open(LazoReceiver *receiver, const uint8_t *body, size_t len,
                  uint8_t *out, size_t cap, size_t *written);
void lazo_sender_free(LazoSender *sender);
void lazo_receiver_free(LazoReceiver *receiver);

#ifdef __cplusplus
}
#endif

#endif /* LAZO_CORE_H */
