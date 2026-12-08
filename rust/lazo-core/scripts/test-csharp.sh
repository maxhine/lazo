#!/usr/bin/env bash
# C# (Mono o .NET Framework, C# 5) contra Rust por TCP, en los dos papeles. Requiere mcs y mono.
set -euo pipefail
export LANG=C.UTF-8 LC_ALL=C.UTF-8
cd "$(dirname "$0")/.."
cargo build --release -q --example peer
OUT=$(mktemp -d)
cp target/release/liblazo_core.so "$OUT/" 2>/dev/null || cp target/release/liblazo_core.dylib "$OUT/"
mcs -langversion:5 -nologo -warnaserror -out:"$OUT/Lazo4Interop.exe" bindings/csharp/LazoCoreNative.cs bindings/csharp/test/Lazo4Interop.cs
PEER=target/release/examples/peer
# 1) C# conecta, Rust escucha.
"$PEER" serve 48651 > "$OUT/rust.log" & P=$!; sleep 0.5
FP=$(grep LISTO "$OUT/rust.log" | cut -d' ' -f3)
(cd "$OUT" && LD_LIBRARY_PATH=. mono Lazo4Interop.exe send 48651 5000017 "$FP")
wait $P; grep '^OK' "$OUT/rust.log"
# 2) Rust conecta, C# escucha.
(cd "$OUT" && LD_LIBRARY_PATH=. mono Lazo4Interop.exe serve 48652 > csharp.log) & P=$!; sleep 1.5
"$PEER" send 127.0.0.1 48652 4000003
wait $P; grep '^OK' "$OUT/csharp.log"
