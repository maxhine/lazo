#!/bin/zsh
# Los ojos del Descanso Visual están escritos dos veces (src/EyeArt.cs y mac/Sources/LazoCore/EyeArt.swift):
# comprueba que las dos versiones dibujan exactamente lo mismo. Requiere dotnet y Swift. Uso: scripts/test-eyes.sh
set -e
ROOT=${0:A:h:h}
BUILD="$HOME/Library/Caches/lazo-build"
swift build --package-path "$ROOT/mac" --scratch-path "$BUILD" --product lazo-interop -q
dotnet build "$ROOT/tests/eyes/EyesDump.csproj" -nologo -v q -o "$BUILD/eyes" >/dev/null
OUT=$(mktemp /tmp/lazo-eyes.XXXX)
"$BUILD/debug/lazo-interop" eyes > $OUT
dotnet "$BUILD/eyes/EyesDump.dll" $OUT
rm -f $OUT
