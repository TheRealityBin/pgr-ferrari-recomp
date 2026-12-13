# Project Gotham Racing: Ferrari Edition - Windows PC port

An unofficial native Windows PC port of the Zune HD game **Project Gotham Racing: Ferrari Edition**.
The game is a managed XNA 3.1 (.NET Compact Framework) program, so this port runs the player's own,
unmodified game assemblies on modern .NET, with replacements for everything underneath them:
the XNA framework, the Zune's native graphics/system layer, and the Tegra-specific shader dialect.
Nothing is emulated.

**This repository and the release download contain no game code or game data.** You need your own
decrypted copy of the Zune HD game folder (`gametitle\584E07D1`).

## Playing

1. Install the [.NET Runtime 8 or newer](https://dotnet.microsoft.com/download) (x64).
2. Download `PGR-Ferrari-PC-beta1-win64.zip` from [Releases](../../releases) and unzip it anywhere.
3. Copy your game folder (with `PGRZune.exe`, `Microsoft.Xna.Zune.dll` and `Content`) into its `game` folder.
4. Run `PGRFerrari.bat`.

Features: 3D rendered at your monitor's resolution (`scale=auto`), anisotropic filtering, gamepad and
keyboard controls including an on-screen pointer for the touch menus, analog steering with the original
tilt curve as an option, level horizon instead of the tilt-compensating camera roll, borderless fullscreen.
Controls and `pgr.ini` options are in [`release/README.txt`](release/README.txt).

## How it works

- **`launcher/`** finds the game folder, loads `PGRZune.exe` and `Microsoft.Xna.Zune.dll`, and applies
  small in-memory patches with Mono.Cecil before running the game's entry point:
  - Compact Framework char casing and 64-bit pointer casts
  - the camera roll filter and thread start wrappers (so loader threads hand back their GL context)
  - It also reads the sprite shader source from the player's `Microsoft.Xna.Zune.dll`.
- **`xna/`** is a replacement for `Microsoft.Xna.Framework` / `.Game` 3.1:
  - math, XNB v4 content loading, SoundEffect with an MS-ADPCM mixer
  - touch and accelerometer input synthesized from keyboard, mouse and gamepad
  - storage, an offline network stub, and the SDL2 window and GL context
  - `Platform/Glsl.cs` translates the Tegra GLSL ES dialect to desktop GLSL 1.20.
- **`zdk/`** is a C shim for the 208 native ZDK functions the Zune library calls. It runs OpenGL ES 2.0 on
  desktop GL (`tools/gen_gl.py` generates the passthrough) and adds:
  - Tegra per-shader blending
  - Tegra vertex-layout semantics (layouts follow the buffer bound at draw time)
  - virtual framebuffers and a single-logical-context state tracker, because the game loads on worker threads
  - high-resolution render targets and a rotated, letterboxed present
  - capture and diagnostic tools (F8 shader sweep, F12 capture)
- **`third_party/cecil/`** is [Mono.Cecil](https://github.com/jbevain/cecil) source (MIT), built by `cecil/`.

## Building from source

On Linux, with the .NET 8 SDK, python3, gcc and `x86_64-w64-mingw32-gcc`:

1. Put `SDL2.dll` from [SDL2-2.30.9-win32-x64.zip](https://github.com/libsdl-org/SDL/releases/tag/release-2.30.9)
   in `third_party/sdl2/`.
2. Run `tools/make_release.sh beta1`, which writes `dist/PGR-Ferrari-PC-beta1-win64.zip`.

No NuGet packages are needed (`nuget.config` disables the online feed). `zdk/build.sh` alone builds
`libZDK.so` for Linux testing and `ZDK.dll` for Windows.

## Licences

The port's own source is by the project author. Third-party components keep their own licences;
the texts are in `release/licenses/`:

- SDL2 (zlib)
- Mono.Cecil (MIT)

Project Gotham Racing and Ferrari are trademarks of their respective owners. This is an unofficial fan
project, not affiliated with or endorsed by Microsoft, Bizarre Creations or Ferrari.
