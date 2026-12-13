#!/bin/sh
# Builds the ZDK shim for Linux (testing) and Windows x64 (release).
set -e
cd "$(dirname "$0")/.."
python3 -I tools/gen_gl.py tools/pinvokes.txt >/dev/null
SRC="zdk/zdk_core.c zdk/zdk_state.c zdk/zdk_sys.c zdk/zdk_gl_gen.c"
mkdir -p out/linux out/win-x64
gcc -O2 -shared -fPIC -fvisibility=hidden -Wall -Wno-unused-function -o out/linux/libZDK.so $SRC
x86_64-w64-mingw32-gcc -O2 -shared -Wall -Wno-unused-function -static-libgcc -o out/win-x64/ZDK.dll $SRC
echo built
