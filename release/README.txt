Project Gotham Racing: Ferrari Edition - Windows PC port (Beta 1)
==================================================================

An unofficial native Windows PC port of the Zune HD game. It runs your own copy of
the game's files on .NET with OpenGL; nothing is emulated and your game files are
never modified (compatibility patches are applied in memory when the game loads).

THIS DOWNLOAD CONTAINS NO GAME CODE OR DATA. You need your own decrypted Zune HD
game folder (gametitle\584E07D1).

Requirements
  - Windows 10/11 x64
  - .NET Runtime 8 or newer (x64): https://dotnet.microsoft.com/download
  - A GPU with OpenGL 2.1 or newer

Setup
  1. Copy your game folder (the one with PGRZune.exe, Microsoft.Xna.Zune.dll and the
     Content folder) into the "game" folder here. Any sub-folder depth is fine; the
     launcher searches for PGRZune.exe.
  2. Run PGRFerrari.bat. Settings are in pgr.ini, created on first run.

Resolution (pgr.ini)
  scale=auto       3D, HUD and menus render at 480x272 x scale. auto picks it from your
                   monitor: 1080p -> 4 (1920x1088), 1440p -> 6, 4K -> 8. Set a number 1-8
                   to override (1 = the Zune's original resolution).
  anisotropy=8     sharper textures on surfaces at an angle (road); 1 = original look.

Controls - menus
  Left stick / D-pad, or arrow keys   move the on-screen pointer (yellow ring)
  Gamepad A, or Enter                  tap (hold A to drag)
  Gamepad B, or Backspace              BACK
  Mouse                                tap / drag directly

Controls - racing
  Up / W, Gamepad A or RT     accelerate
  Down / S, Gamepad X or LT   brake
  Space, Gamepad B or RB      handbrake
  Left/Right, A/D, left stick steering
  Start or Esc                pause / resume (the pause menu uses the pointer)

  Steering on the stick is linear. tilt_mode=1 in pgr.ini restores the original tilt
  response curve; invert_steer=1 flips the direction. The camera no longer rolls when you
  steer (the Zune rolled it to cancel out tilting the device); camera_tilt=1 brings it back.

Other
  F11 or Alt+Enter   borderless fullscreen

Reporting problems
  Please include pgr.log and zdk.log from this folder. For graphics problems, press F8
  once during a race (it takes about a second), quit, and also send the "captures" folder.
  F12 saves a single capture.

Known issues in this beta
  - Online/wireless multiplayer is disabled (LAN play is planned).
  - Audio has had little testing; please report missing or broken sounds.

Unofficial fan project, not affiliated with or endorsed by Microsoft, Bizarre Creations
or Ferrari. Third-party licences are in the "licenses" folder.
