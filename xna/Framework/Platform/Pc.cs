// PC platform services for the Zune port: window + GL context, ZDK shim hookup, presentation mapping, config.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Loader;

namespace Microsoft.Xna.Framework.PcPort
{
    public sealed class Config
    {
        public int Scale = 0;                 // render scale (480x272 * Scale); 0 = auto from the monitor resolution
        public int Anisotropy = 8;            // texture anisotropic filtering (1 = off)
        public int Width = 1280, Height = 720;
        public bool Fullscreen = false;       // borderless desktop fullscreen
        public bool VSync = true;
        public bool Smooth = true;            // bilinear upscale when presenting
        public int Rotation = 1;              // quarter turns applied to the portrait framebuffer
        public bool TiltMode = false;         // true: keep original tilt behaviour driven by the right stick / mouse
        public float SteerSensitivity = 1.0f;
        public float SteerDeadzone = 0.12f;
        public float MaxTiltDegrees = 35f;    // stick fully deflected = this much simulated tilt
        public bool InvertSteer = false;
        public bool CameraTilt = false;       // true: keep the Zune's camera roll that countered physically tilting the device
        public string Language = "";          // "" = game setting (pc.ini); en/fr/es override
        public int MasterVolume = 100;
        readonly Dictionary<string, string> _raw = new(StringComparer.OrdinalIgnoreCase);

        public string Get(string k, string d = null) => _raw.TryGetValue(k, out var v) ? v : d;

        public static Config Load(string path)
        {
            var c = new Config();
            if (!File.Exists(path)) { c.Save(path); return c; }
            foreach (var line in File.ReadAllLines(path))
            {
                var l = line.Trim();
                if (l.Length == 0 || l[0] == ';' || l[0] == '#' || l[0] == '[') continue;
                int sc = l.IndexOf(';'); if (sc >= 0) l = l.Substring(0, sc).Trim();
                int eq = l.IndexOf('='); if (eq < 0) continue;
                c._raw[l.Substring(0, eq).Trim()] = l.Substring(eq + 1).Trim();
            }
            int I(string k, int d) => int.TryParse(c.Get(k), NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : d;
            float F(string k, float d) => float.TryParse(c.Get(k), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : d;
            bool B(string k, bool d) { var s = c.Get(k); if (s == null) return d; return s == "1" || s.Equals("true", StringComparison.OrdinalIgnoreCase) || s.Equals("yes", StringComparison.OrdinalIgnoreCase); }
            { var sv = c.Get("scale"); c.Scale = sv == null || sv.Equals("auto", StringComparison.OrdinalIgnoreCase) ? 0 : Math.Clamp(I("scale", 0), 0, 8); }
            c.Anisotropy = Math.Clamp(I("anisotropy", c.Anisotropy), 1, 16);
            c.Width = I("width", c.Width); c.Height = I("height", c.Height);
            c.Fullscreen = B("fullscreen", c.Fullscreen); c.VSync = B("vsync", c.VSync); c.Smooth = B("smooth", c.Smooth);
            c.Rotation = I("rotation", c.Rotation) & 3;
            c.TiltMode = B("tilt_mode", c.TiltMode);
            c.SteerSensitivity = F("steer_sensitivity", c.SteerSensitivity);
            c.SteerDeadzone = F("steer_deadzone", c.SteerDeadzone);
            c.MaxTiltDegrees = F("max_tilt_degrees", c.MaxTiltDegrees);
            c.InvertSteer = B("invert_steer", c.InvertSteer);
            c.CameraTilt = B("camera_tilt", c.CameraTilt);
            c.Language = c.Get("language", c.Language);
            c.MasterVolume = Math.Clamp(I("volume", c.MasterVolume), 0, 100);
            return c;
        }

        public void Save(string path)
        {
            try
            {
                File.WriteAllText(path, string.Join(Environment.NewLine, new[] {
                    "; PGR: Ferrari Edition PC port settings",
                    $"scale={(Scale == 0 ? "auto" : Scale.ToString())}         ; 3D and HUD resolution = 480x272 x scale; auto matches your monitor (1080p -> 4, 1440p -> 6, 4K -> 8)",
                    $"anisotropy={Anisotropy}       ; texture filtering for surfaces at an angle, 1 = off (original look)",
                    $"width={Width}", $"height={Height}",
                    $"fullscreen={(Fullscreen ? 1 : 0)}       ; borderless fullscreen, aspect preserved (F11 / Alt+Enter toggles)",
                    $"vsync={(VSync ? 1 : 0)}", $"smooth={(Smooth ? 1 : 0)}           ; 0 = sharp pixels",
                    $"rotation={Rotation}         ; 0-3 quarter turns for the portrait framebuffer",
                    $"tilt_mode={(TiltMode ? 1 : 0)}        ; 1 = original tilt steering on the right stick / mouse",
                    $"steer_sensitivity={SteerSensitivity.ToString(CultureInfo.InvariantCulture)}",
                    $"steer_deadzone={SteerDeadzone.ToString(CultureInfo.InvariantCulture)}",
                    $"max_tilt_degrees={MaxTiltDegrees.ToString(CultureInfo.InvariantCulture)}",
                    $"invert_steer={(InvertSteer ? 1 : 0)}",
                    $"camera_tilt={(CameraTilt ? 1 : 0)}       ; 1 = original camera roll when steering (made for a tilting handheld)",
                    $"language={Language}          ; blank = game setting, or en / fr / es",
                    $"volume={MasterVolume}", ""
                }));
            }
            catch { }
        }
    }

    public static unsafe class Pc
    {
        public const int ScreenW = 272, ScreenH = 480;

        public static Config Config = new Config();
        public static string GameDirectory = AppContext.BaseDirectory;   // folder holding PGRZune.exe + Content
        public static string SaveDirectory = Path.Combine(AppContext.BaseDirectory, "saves");
        public static IntPtr Window, GlContext;
        public static int WinW, WinH;
        public static bool HasFocus = true, QuitRequested;
        public static event Action<Sdl.Event> RawEvent;

        static IntPtr _zdk;
        static delegate* unmanaged<IntPtr, IntPtr, int, int, int, int> _zInit;
        static delegate* unmanaged<int, int, void> _zSetWin;
        static delegate* unmanaged<int, void> _zSetRot, _zSetSmooth, _zSetScale;
        static delegate* unmanaged<IntPtr, int, IntPtr, void> _zReg;
        static delegate* unmanaged<IntPtr, int, uint, uint, uint, uint, uint, uint, void> _zBlend;
        static delegate* unmanaged<uint> _zOrient;
        static delegate* unmanaged<IntPtr, void> _zSetBind;
        static delegate* unmanaged<void> _zCapture;
        static delegate* unmanaged<int, void> _zHide;
        static delegate* unmanaged<void> _zSweep;
        static delegate* unmanaged<IntPtr, int, IntPtr, void> _zName;
        public static void NameShader(byte[] bin, string name)
        {
            if (_zName == null || bin == null || bin.Length == 0) return;
            var n = System.Runtime.InteropServices.Marshal.StringToHGlobalAnsi(name);
            fixed (byte* b = bin) _zName((IntPtr)b, bin.Length, n);
            System.Runtime.InteropServices.Marshal.FreeHGlobal(n);
        }
        static delegate* unmanaged<int, float, float, void> _zCursor;
        /// Set by the launcher: true while the game is in a race (pointer hidden, pad drives the car).
        public static Func<bool> InRace = () => false;
        public static volatile string CurrentState = "";
        public static void SetCursor(bool visible, Vector2 rawScreen) { if (_zCursor != null) _zCursor(visible ? 1 : 0, rawScreen.X, rawScreen.Y); }
        static IntPtr[] _workerCtx = Array.Empty<IntPtr>();
        static System.Threading.Thread[] _ctxOwner = Array.Empty<System.Threading.Thread>();
        static readonly object _ctxLock = new object();
        static delegate* unmanaged<void> _zThreadDone;

        /// Hands the calling thread one of the shared worker contexts. Returns its 1-based slot, 0 when none is free.
        [UnmanagedCallersOnly]
        static int BindThreadCb()
        {
            var me = System.Threading.Thread.CurrentThread;
            lock (_ctxLock)
            {
                int i = Array.IndexOf(_ctxOwner, null);
                if (i < 0) i = Array.FindIndex(_ctxOwner, t => !t.IsAlive);   // a thread that ended without releasing
                if (i < 0) { Log("no spare GL context for thread " + Environment.CurrentManagedThreadId); return 0; }
                int r = Sdl.SDL_GL_MakeCurrent(Window, _workerCtx[i]);
                if (r != 0) { Log("SDL_GL_MakeCurrent(worker) failed: " + Sdl.GetError()); return 0; }
                _ctxOwner[i] = me;
                Log($"GL worker context {i} bound to thread {Environment.CurrentManagedThreadId}");
                return i + 1;
            }
        }

        /// Called when a game thread finishes: give its GL context back to the pool.
        public static void ReleaseThreadGl()
        {
            var me = System.Threading.Thread.CurrentThread;
            lock (_ctxLock)
            {
                int i = Array.IndexOf(_ctxOwner, me);
                if (i < 0) return;
                if (_zThreadDone != null) _zThreadDone();
                Sdl.SDL_GL_MakeCurrent(Window, IntPtr.Zero);
                _ctxOwner[i] = null;
                Log($"GL worker context {i} released by thread {Environment.CurrentManagedThreadId}");
            }
        }

        public static void Log(string s)
        {
            try { File.AppendAllText(Path.Combine(AppContext.BaseDirectory, "pgr.log"), DateTime.Now.ToString("HH:mm:ss.fff ") + s + Environment.NewLine); } catch { }
            Console.WriteLine(s);
        }

        /// Load the ZDK shim and route the Zune wrapper's "ZDK"/"MEDIA" imports to it.
        public static void LoadZdk()
        {
            if (_zdk != IntPtr.Zero) return;
            foreach (var n in new[] { Path.Combine(AppContext.BaseDirectory, "ZDK.dll"), Path.Combine(AppContext.BaseDirectory, "libZDK.so"), "ZDK" })
                if (NativeLibrary.TryLoad(n, out _zdk)) break;
            if (_zdk == IntPtr.Zero) throw new DllNotFoundException("ZDK shim (ZDK.dll / libZDK.so) not found next to the launcher");
            AssemblyLoadContext.Default.ResolvingUnmanagedDll += (asm, name) =>
                name.Equals("ZDK", StringComparison.OrdinalIgnoreCase) || name.Equals("MEDIA", StringComparison.OrdinalIgnoreCase) ? _zdk : IntPtr.Zero;
            _zInit = (delegate* unmanaged<IntPtr, IntPtr, int, int, int, int>)NativeLibrary.GetExport(_zdk, "ZDKShim_Init");
            _zSetWin = (delegate* unmanaged<int, int, void>)NativeLibrary.GetExport(_zdk, "ZDKShim_SetWindowSize");
            _zSetRot = (delegate* unmanaged<int, void>)NativeLibrary.GetExport(_zdk, "ZDKShim_SetRotation");
            _zSetSmooth = (delegate* unmanaged<int, void>)NativeLibrary.GetExport(_zdk, "ZDKShim_SetSmooth");
            _zSetScale = (delegate* unmanaged<int, void>)NativeLibrary.GetExport(_zdk, "ZDKShim_SetScale");
            _zReg = (delegate* unmanaged<IntPtr, int, IntPtr, void>)NativeLibrary.GetExport(_zdk, "ZDKShim_RegisterShaderSource");
            _zBlend = (delegate* unmanaged<IntPtr, int, uint, uint, uint, uint, uint, uint, void>)NativeLibrary.GetExport(_zdk, "ZDKShim_RegisterShaderBlend");
            _zOrient = (delegate* unmanaged<uint>)NativeLibrary.GetExport(_zdk, "ZDKShim_GetOrientation");
            _zSetBind = (delegate* unmanaged<IntPtr, void>)NativeLibrary.GetExport(_zdk, "ZDKShim_SetBindThread");
            _zCapture = (delegate* unmanaged<void>)NativeLibrary.GetExport(_zdk, "ZDKShim_RequestCapture");
            _zHide = (delegate* unmanaged<int, void>)NativeLibrary.GetExport(_zdk, "ZDKShim_CycleHide");
            _zSweep = (delegate* unmanaged<void>)NativeLibrary.GetExport(_zdk, "ZDKShim_RequestSweep");
            _zThreadDone = (delegate* unmanaged<void>)NativeLibrary.GetExport(_zdk, "ZDKShim_ThreadDone");
            _zName = (delegate* unmanaged<IntPtr, int, IntPtr, void>)NativeLibrary.GetExport(_zdk, "ZDKShim_NameShader");
            _zCursor = (delegate* unmanaged<int, float, float, void>)NativeLibrary.GetExport(_zdk, "ZDKShim_SetCursor");
        }

        /// Tegra applied blending inside the fragment program; register the effect's blend so the shim can emulate it.
        public static void RegisterShaderBlend(byte[] fragBinary, uint eqRGB, uint srcRGB, uint dstRGB, uint eqA, uint srcA, uint dstA)
        {
            if (fragBinary == null || fragBinary.Length == 0) return;
            fixed (byte* b = fragBinary) _zBlend((IntPtr)b, fragBinary.Length, eqRGB, srcRGB, dstRGB, eqA, srcA, dstA);
        }

        public static void RegisterShaderSource(byte[] binary, string source, bool fragment)
        {
            if (binary == null || binary.Length == 0 || string.IsNullOrEmpty(source)) return;
            LoadZdk();
            try
            {
                source = Glsl.Translate(source, fragment);
                string fog = Environment.GetEnvironmentVariable("PGR_FOGEXPR");
                if (!string.IsNullOrEmpty(fog)) source = source.Replace("gl_FragCoord.z / gl_FragCoord.w", fog);
                if (Environment.GetEnvironmentVariable("PGR_NOSHADOW") == "1" && fragment)
                    source = System.Text.RegularExpressions.Regex.Replace(source, @"(vec3 texShadow = mix\(vec3\(1\.0, 1\.0, 1\.0\), texture2D\(u_SampTex1, v_TexCoord2\)\.rgb, )([^;]+)\);", "${1}0.0001 * ${2});");
                string dv = Environment.GetEnvironmentVariable("PGR_DEBUGVAR");
                if (fragment && !string.IsNullOrEmpty(dv) && source.Contains("varying vec4 " + dv + ";"))
                    source = source.Replace("gl_FragColor = ", "gl_FragColor = vec4(" + dv + ".rgb, 1.0) + 0.0001 * ");
                string dbg = Environment.GetEnvironmentVariable("PGR_DEBUGUV");
                if (fragment && !string.IsNullOrEmpty(dbg) && System.Text.RegularExpressions.Regex.IsMatch(source, @"varying vec2 " + dbg + ";"))
                    source = System.Text.RegularExpressions.Regex.Replace(source, @"gl_FragColor = ", "gl_FragColor = vec4(fract(" + dbg + "), 0.0, 1.0) + 0.001 * ");
            }
            catch (Exception e) { Log("GLSL translate failed (" + (fragment ? "frag" : "vert") + "): " + e.Message + " - using raw source"); }
            IntPtr s = Marshal.StringToCoTaskMemUTF8(source);
            fixed (byte* b = binary) _zReg((IntPtr)b, binary.Length, s);
            Marshal.FreeCoTaskMem(s);
        }

        [UnmanagedCallersOnly] static void SwapCb() => Sdl.SDL_GL_SwapWindow(Window);

        public static void CreateWindow(string title)
        {
            LoadZdk();
            Sdl.SDL_SetHint("SDL_WINDOWS_DPI_AWARENESS", "permonitorv2");
            Sdl.SDL_SetHint("SDL_JOYSTICK_ALLOW_BACKGROUND_EVENTS", "1");
            if (Sdl.SDL_Init(Sdl.INIT_VIDEO | Sdl.INIT_AUDIO | Sdl.INIT_GAMECONTROLLER | Sdl.INIT_JOYSTICK | Sdl.INIT_EVENTS | Sdl.INIT_TIMER) != 0)
                throw new Exception("SDL_Init failed: " + Sdl.GetError());
            Sdl.SDL_GL_SetAttribute(Sdl.GLattr.CONTEXT_PROFILE_MASK, Sdl.GL_CONTEXT_PROFILE_COMPATIBILITY);
            Sdl.SDL_GL_SetAttribute(Sdl.GLattr.CONTEXT_MAJOR_VERSION, 2);
            Sdl.SDL_GL_SetAttribute(Sdl.GLattr.CONTEXT_MINOR_VERSION, 1);
            Sdl.SDL_GL_SetAttribute(Sdl.GLattr.DOUBLEBUFFER, 1);
            Sdl.SDL_GL_SetAttribute(Sdl.GLattr.DEPTH_SIZE, 0);
            uint flags = Sdl.WINDOW_OPENGL | Sdl.WINDOW_SHOWN | Sdl.WINDOW_RESIZABLE | Sdl.WINDOW_ALLOW_HIGHDPI;
            Window = Sdl.SDL_CreateWindow(title, Sdl.WINDOWPOS_CENTERED, Sdl.WINDOWPOS_CENTERED, Config.Width, Config.Height, flags);
            if (Window == IntPtr.Zero) throw new Exception("SDL_CreateWindow failed: " + Sdl.GetError());
            GlContext = Sdl.SDL_GL_CreateContext(Window);
            if (GlContext == IntPtr.Zero) throw new Exception("OpenGL context creation failed: " + Sdl.GetError());
            // shared contexts for the game's loader threads (textures/buffers/shaders are shared)
            Sdl.SDL_GL_SetAttribute(Sdl.GLattr.SHARE_WITH_CURRENT_CONTEXT, 1);
            var wc = new List<IntPtr>();
            int nWorkers = int.TryParse(Environment.GetEnvironmentVariable("PGR_WORKERCTX"), out var nw) && nw > 0 ? nw : 4;
            for (int i = 0; i < nWorkers; i++) { var c = Sdl.SDL_GL_CreateContext(Window); if (c != IntPtr.Zero) wc.Add(c); Sdl.SDL_GL_MakeCurrent(Window, GlContext); }
            _workerCtx = wc.ToArray();
            _ctxOwner = new System.Threading.Thread[_workerCtx.Length];
            Sdl.SDL_GL_SetAttribute(Sdl.GLattr.SHARE_WITH_CURRENT_CONTEXT, 0);
            Sdl.SDL_GL_MakeCurrent(Window, GlContext);
            Sdl.SDL_GL_SetSwapInterval(Config.VSync ? 1 : 0);
            if (Config.Fullscreen) Sdl.SDL_SetWindowFullscreen(Window, Sdl.WINDOW_FULLSCREEN_DESKTOP);
            Sdl.SDL_GL_GetDrawableSize(Window, out WinW, out WinH);

            IntPtr getProc = NativeLibrary.GetExport(Sdl.Handle, "SDL_GL_GetProcAddress");
            delegate* unmanaged<void> swap = &SwapCb;
            int scale = Config.Scale;
            if (scale == 0)
            {
                int dw = WinW, dh = WinH;
                if (Sdl.SDL_GetDesktopDisplayMode(Math.Max(0, Sdl.SDL_GetWindowDisplayIndex(Window)), out var dm) == 0) { dw = Math.Max(dw, dm.w); dh = Math.Max(dh, dm.h); }
                scale = Math.Clamp(Math.Max((dw + 479) / 480, (dh + 271) / 272), 1, 8);
                Log($"scale auto: display {dw}x{dh} -> {scale} (3D at {480 * scale}x{272 * scale})");
            }
            else Log($"scale {scale} (3D at {480 * scale}x{272 * scale})");
            if (_zInit(getProc, (IntPtr)swap, scale, WinW, WinH) == 0)
                throw new Exception("ZDK shim could not initialise OpenGL (needs OpenGL 2.1 + framebuffer objects); see zdk.log");
            delegate* unmanaged<int> bind = &BindThreadCb;
            _zSetBind((IntPtr)bind);
            _zSetRot(Config.Rotation);
            ((delegate* unmanaged<int, void>)NativeLibrary.GetExport(_zdk, "ZDKShim_SetAnisotropy"))(Config.Anisotropy);
            _zSetSmooth(Config.Smooth ? 1 : 0);
            Audio.Mixer.Init();
            Input.PcInput.Init();
        }

        public static void ToggleFullscreen()
        {
            Config.Fullscreen = !Config.Fullscreen;
            Sdl.SDL_SetWindowFullscreen(Window, Config.Fullscreen ? Sdl.WINDOW_FULLSCREEN_DESKTOP : 0);
            UpdateWindowSize();
        }

        public static void SetScale(int s) { Config.Scale = Math.Clamp(s, 1, 8); _zSetScale(Config.Scale); }  // runtime change: HUD only, 3D targets keep their size
        public static uint GameOrientation => _zOrient == null ? 0 : _zOrient();

        static void UpdateWindowSize()
        {
            Sdl.SDL_GL_GetDrawableSize(Window, out WinW, out WinH);
            _zSetWin(WinW, WinH);
        }

        /// Pump SDL events. Returns false when the app should quit.
        public static bool PumpEvents()
        {
            while (Sdl.SDL_PollEvent(out var e) != 0)
            {
                switch (e.type)
                {
                    case Sdl.QUIT: QuitRequested = true; break;
                    case Sdl.WINDOWEVENT:
                        if (e.windowEvent == Sdl.WINDOWEVENT_SIZE_CHANGED) UpdateWindowSize();
                        else if (e.windowEvent == Sdl.WINDOWEVENT_FOCUS_GAINED) HasFocus = true;
                        else if (e.windowEvent == Sdl.WINDOWEVENT_FOCUS_LOST) HasFocus = false;
                        break;
                    case Sdl.KEYDOWN:
                        if (e.keyRepeat == 0)
                        {
                            bool alt = Input.PcInput.KeyHeld(Sdl.Sc.LALT) || Input.PcInput.KeyHeld(Sdl.Sc.RALT);
                            if (e.scancode == Sdl.Sc.F1 + 10 || (alt && e.scancode == Sdl.Sc.RETURN)) ToggleFullscreen();  // F11
                            if (e.scancode == Sdl.Sc.F12) { Log("F12: graphics capture requested"); _zCapture(); }
                            if (e.scancode == Sdl.Sc.F1 + 9) _zHide((Sdl.SDL_GetModState() & 0x3) != 0 ? -1 : 1);
                            if (e.scancode == Sdl.Sc.F1 + 8) _zHide(0);
                            if (e.scancode == Sdl.Sc.F1 + 7) { Log("F8: shader sweep requested"); _zSweep(); }
                        }
                        break;
                    case Sdl.CONTROLLERDEVICEADDED: case Sdl.CONTROLLERDEVICEREMOVED: Input.PcInput.RefreshControllers(); break;
                }
                RawEvent?.Invoke(e);
            }
            return !QuitRequested;
        }

        /// Map a window pixel to portrait Zune screen coordinates (top-left origin). Mirrors the shim's present transform.
        public static bool WindowToScreen(int mx, int my, out Vector2 p)
        {
            Sdl.SDL_GetWindowSize(Window, out int lw, out int lh);
            float fx = lw > 0 ? (float)WinW / lw : 1, fy = lh > 0 ? (float)WinH / lh : 1;
            float px = mx * fx, py = my * fy;
            int rot = Config.Rotation & 3;
            float imgW = (rot & 1) != 0 ? ScreenH : ScreenW, imgH = (rot & 1) != 0 ? ScreenW : ScreenH;
            float sx = 1, sy = 1, wa = (float)WinW / WinH, ia = imgW / imgH;
            if (wa > ia) sx = ia / wa; else sy = wa / ia;
            float cx = (px / WinW * 2 - 1) / sx, cy = -(py / WinH * 2 - 1) / sy;
            float[][] rots = { new float[] { 1, 0, 0, 1 }, new float[] { 0, -1, 1, 0 }, new float[] { -1, 0, 0, -1 }, new float[] { 0, 1, -1, 0 } };
            var r = rots[rot];
            float u = (r[0] * cx + r[1] * cy) * 0.5f + 0.5f, v = (r[2] * cx + r[3] * cy) * 0.5f + 0.5f;
            p = new Vector2(u * ScreenW, (1 - v) * ScreenH);
            return Math.Abs(cx) <= 1 && Math.Abs(cy) <= 1;
        }
    }
}
