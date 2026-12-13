# PGR: Ferrari Edition - Windows PC port, Beta 1

A native Windows PC port of the Zune HD game Project Gotham Racing: Ferrari Edition. It runs your own copy of the game's files on modern .NET with OpenGL; nothing is emulated and your files are never modified.

**This download contains no game code or data.** Copy your own decrypted Zune HD game folder (`gametitle\584E07D1`, with `PGRZune.exe`, `Microsoft.Xna.Zune.dll` and `Content`) into the `game` folder and run `PGRFerrari.bat`.

## Features
- 3D rendered at your monitor's resolution (`scale=auto`: 1080p, 1440p and 4K), with anisotropic filtering
- Gamepad and keyboard controls; an on-screen pointer drives the touch menus (stick/D-pad + A, B for Back)
- Analog steering, with the original tilt response curve as an option
- Level horizon (the Zune's tilt-compensating camera roll is off by default, `camera_tilt=1` restores it)
- Start/Esc pauses and resumes races; borderless fullscreen with F11 or Alt+Enter

## Requirements
- Windows 10/11 x64
- .NET Runtime 8 or newer (x64)
- OpenGL 2.1 capable GPU

## Known issues
- Online/wireless multiplayer is disabled (LAN play is planned)
- Audio has had little testing

## Reporting problems
Include `pgr.log` and `zdk.log` from the game folder. For graphics problems, press F8 once during a race, quit, and also send the `captures` folder.

Unofficial fan project, not affiliated with Microsoft, Bizarre Creations or Ferrari.
