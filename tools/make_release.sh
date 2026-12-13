#!/bin/sh
# Builds the Windows x64 release zip.
# Needs: .NET 8 SDK, python3, gcc + x86_64-w64-mingw32-gcc, and SDL2.dll (2.30.x, x64)
# in third_party/sdl2/ (from SDL2-2.30.9-win32-x64.zip on github.com/libsdl-org/SDL/releases).
set -e
VER="${1:-beta1}"
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
cd "$ROOT"
[ -f third_party/sdl2/SDL2.dll ] || { echo "missing third_party/sdl2/SDL2.dll (see header)"; exit 1; }
sh zdk/build.sh
dotnet build launcher/PGRFerrari.csproj -c Release -o out/managed
NAME="PGR-Ferrari-PC-$VER"
OUT="dist/$NAME"
rm -rf "$OUT" "dist/$NAME-win64.zip"; mkdir -p "$OUT/game" "$OUT/licenses"
for f in PGRFerrari.dll PGRFerrari.deps.json PGRFerrari.runtimeconfig.json Microsoft.Xna.Framework.dll Microsoft.Xna.Framework.Game.dll Mono.Cecil.dll; do
  cp "out/managed/$f" "$OUT/"
done
cp out/win-x64/ZDK.dll third_party/sdl2/SDL2.dll "$OUT/"
sed 's/\r*$/\r/' release/README.txt > "$OUT/README.txt"            # CRLF for Notepad
sed 's/\r*$/\r/' release/PGRFerrari.bat > "$OUT/PGRFerrari.bat"
for f in release/licenses/*.txt; do sed 's/\r*$/\r/' "$f" > "$OUT/licenses/$(basename "$f")"; done
printf 'Put your Zune HD game folder (gametitle\\584E07D1) in here.\r\n' > "$OUT/game/PUT-GAME-FOLDER-HERE.txt"
(cd dist && zip -qr -9 "$NAME-win64.zip" "$NAME")
echo "dist/$NAME-win64.zip"
