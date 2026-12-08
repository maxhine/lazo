#!/bin/sh
# Comprueba la interoperabilidad de vídeo (DXGI, Direct3D 11, Media Foundation) sin Windows: compila tests/video-abi/abi.c
# con los encabezados de mingw-w64 (aserciones de posiciones y tamaños) y compara los GUID de src/VideoInterop.cs.
# Requiere gcc-mingw-w64-x86-64 y python3. Uso: scripts/check-video-abi.sh
set -e
ROOT=$(cd "$(dirname "$0")/.." && pwd)
INCLUDE=${MINGW_INCLUDE:-/usr/share/mingw-w64/include}
x86_64-w64-mingw32-gcc -c "$ROOT/tests/video-abi/abi.c" -o /tmp/lazo-video-abi.o
echo "OK    posiciones de las tablas virtuales, tamaños y constantes"
python3 "$ROOT/tests/video-abi/guids.py" "$ROOT/src/VideoInterop.cs" "$INCLUDE" > /tmp/lazo-video-guids.txt || { cat /tmp/lazo-video-guids.txt; exit 1; }
echo "OK    $(grep -c '^OK' /tmp/lazo-video-guids.txt) GUID"
