/* Prueba de humo de la API en C: compila con -Wall -Wextra -Werror y corre con AddressSanitizer.
 * Uso: rust/lazo-core/scripts/test-c.sh */
#include <assert.h>
#include <stdio.h>
#include <string.h>
#include "lazo_core.h"

static const uint8_t ID_A[] = "0f8fad5b-d9cb-469f-a165-70867728950e";
static const uint8_t ID_B[] = "7c9e6679-7425-40de-944b-e07fc1f90ae7";

static void pass(LazoHandshake *from, LazoHandshake *to) {
    uint8_t buf[LAZO_HANDSHAKE_MAX];
    size_t n = 0;
    assert(lazo_handshake_write(from, buf, sizeof buf, &n) == LAZO_OK);
    const uint8_t *w = buf;
    if (n >= 5 && memcmp(w, "LAZO4", 5) == 0) { w += 5; n -= 5; }
    size_t len = ((size_t)w[0] << 8) | w[1];
    assert(len + 2 == n);
    assert(lazo_handshake_read(to, w + 2, len) == LAZO_OK);
}

int main(void) {
    assert(lazo_abi_version() == LAZO_ABI_VERSION);
    assert(lazo_max_plain() == LAZO_MAX_PLAIN && lazo_max_frame() == LAZO_MAX_FRAME);
    assert(sizeof(LazoPeerInfo) == 168);
    uint8_t sa[32], pa[32], sb[32], pb[32];
    assert(lazo_identity_generate(sa, pa) == LAZO_OK);
    assert(lazo_identity_generate(sb, pb) == LAZO_OK);
    int32_t err = 1;
    LazoHandshake *c = lazo_handshake_new(1, sa, ID_A, &err);
    LazoHandshake *s = lazo_handshake_new(0, sb, ID_B, &err);
    assert(c && s && err == LAZO_OK);
    pass(c, s); pass(s, c); pass(c, s);
    LazoPeerInfo ic, is;
    LazoSender *cs, *ss; LazoReceiver *cr, *sr;
    assert(lazo_handshake_finish(c, &ic, &cs, &cr) == LAZO_OK);
    assert(lazo_handshake_finish(s, &is, &ss, &sr) == LAZO_OK);
    assert(ic.sas == is.sas && memcmp(ic.device_id, ID_B, 36) == 0 && memcmp(is.static_key, pa, 32) == 0);

    static uint8_t plain[LAZO_MAX_PLAIN], wire[LAZO_MAX_PLAIN + LAZO_RECORD_OVERHEAD], out[LAZO_MAX_PLAIN];
    for (size_t i = 0; i < sizeof plain; i++) plain[i] = (uint8_t)(i * 7);
    for (int round = 0; round < 100; round++) {
        size_t n, m, len = (size_t)round * 655;
        assert(lazo_seal(cs, plain, len, wire, sizeof wire, &n) == LAZO_OK && n == len + 18);
        assert(lazo_open(sr, wire + 2, n - 2, out, sizeof out, &m) == LAZO_OK && m == len);
        assert(memcmp(out, plain, len) == 0);
    }
    size_t n, m;
    assert(lazo_seal(ss, plain, 10, wire, sizeof wire, &n) == LAZO_OK);
    wire[n - 1] ^= 0x80;
    assert(lazo_open(cr, wire + 2, n - 2, out, sizeof out, &m) == LAZO_ERR_DECRYPT);
    printf("OK    API en C: saludo, 100 registros, alteración detectada (%s)\n", lazo_error_message(LAZO_ERR_DECRYPT));
    lazo_sender_free(cs); lazo_receiver_free(cr); lazo_sender_free(ss); lazo_receiver_free(sr);
    return 0;
}
