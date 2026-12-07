#!/usr/bin/env bash
# Compila tests/c/smoke.c contra la biblioteca estática y lo corre con AddressSanitizer.
set -euo pipefail
cd "$(dirname "$0")/.."
cargo build --release -q
OUT=$(mktemp -d)
cc -std=c11 -Wall -Wextra -Werror -g -fsanitize=address,undefined -Iinclude tests/c/smoke.c \
   target/release/liblazo_core.a -lpthread -ldl -lm -o "$OUT/smoke"
"$OUT/smoke"
