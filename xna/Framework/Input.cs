// XNA 3.1 (Zune) input API, driven by SDL: mouse -> touch, controller/keyboard -> touch zones + simulated accelerometer.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Microsoft.Xna.Framework.PcPort;

namespace Microsoft.Xna.Framework.Input
{
    public enum ButtonState { Released, Pressed }
    public enum TouchLocationState { Invalid = 0, Released = 1, Pressed = 2, Moved = 3 }   // Zune XNA 3.1 ordering

    public enum Keys
    {
        None = 0, Back = 8, Tab = 9, Enter = 13, Pause = 19, CapsLock = 20, Escape = 27, Space = 32, PageUp = 33, PageDown = 34, End = 35, Home = 36,
        Left = 37, Up = 38, Right = 39, Down = 40, Insert = 45, Delete = 46,
        D0 = 48, D1, D2, D3, D4, D5, D6, D7, D8, D9,
        A = 65, B, C, D, E, F, G, H, I, J, K, L, M, N, O, P, Q, R, S, T, U, V, W, X, Y, Z,
        F1 = 112, F2, F3, F4, F5, F6, F7, F8, F9, F10, F11, F12,
        LeftShift = 160, RightShift = 161, LeftControl = 162, RightControl = 163, LeftAlt = 164, RightAlt = 165
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct KeyboardState
    {
        readonly Keys[] _down;
        public KeyboardState(params Keys[] keys) { _down = keys; }
        public bool IsKeyDown(Keys k) { if (_down == null) return false; foreach (var d in _down) if (d == k) return true; return false; }
        public bool IsKeyUp(Keys k) => !IsKeyDown(k);
        public Keys[] GetPressedKeys() => _down ?? Array.Empty<Keys>();
        public ButtonState this[Keys k] => IsKeyDown(k) ? ButtonState.Pressed : ButtonState.Released;
    }

    public static class Keyboard
    {
        public static KeyboardState GetState() => PcInput.KeyboardXna();
        public static KeyboardState GetState(PlayerIndex p) => GetState();
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct MouseState
    {
        int _x, _y; ButtonState _l, _r, _m; int _wheel;
        public MouseState(int x, int y, int wheel, ButtonState l, ButtonState m, ButtonState r) { _x = x; _y = y; _wheel = wheel; _l = l; _m = m; _r = r; }
        public int X => _x; public int Y => _y;
        public ButtonState LeftButton => _l; public ButtonState RightButton => _r; public ButtonState MiddleButton => _m;
        public int ScrollWheelValue => _wheel;
    }

    public static class Mouse
    {
        public static MouseState GetState()
        {
            Sdl.SDL_GetMouseState(out int x, out int y);
            Pc.WindowToScreen(x, y, out var p);
            return new MouseState((int)p.X, (int)p.Y, 0, ButtonState.Released, ButtonState.Released, ButtonState.Released);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct TouchLocation : IEquatable<TouchLocation>
    {
        int _id; Vector2 _pos; float _pressure; TouchLocationState _state;
        public TouchLocation(int id, TouchLocationState state, Vector2 pos, float pressure) { _id = id; _state = state; _pos = pos; _pressure = pressure; }
        public int Id => _id;
        public Vector2 Position => _pos;
        public float Pressure => _pressure;
        public TouchLocationState State => _state;
        public bool Equals(TouchLocation o) => _id == o._id && _pos == o._pos && _state == o._state;
        public override bool Equals(object o) => o is TouchLocation t && Equals(t);
        public override int GetHashCode() => _id;
    }

    public struct TouchCollection : IEnumerable<TouchLocation>
    {
        readonly TouchLocation[] _t;
        public TouchCollection(TouchLocation[] t) { _t = t; }
        public int Count => _t == null ? 0 : _t.Length;
        public TouchLocation this[int i] => _t[i];
        public IEnumerator<TouchLocation> GetEnumerator() => ((IEnumerable<TouchLocation>)(_t ?? Array.Empty<TouchLocation>())).GetEnumerator();
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }

    public static class TouchPanel
    {
        public static TouchCollection GetState() => PcInput.Touches();
        public static int DisplayWidth => Pc.ScreenW;
        public static int DisplayHeight => Pc.ScreenH;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct AccelerometerState
    {
        Vector3 _a; bool _connected;
        public AccelerometerState(Vector3 a, bool connected) { _a = a; _connected = connected; }
        public Vector3 Acceleration => _a;
        public bool IsConnected => _connected;
    }

    public static class Accelerometer
    {
        public static AccelerometerState GetState() => new AccelerometerState(PcInput.Accel(), true);
    }

    /// Aggregates PC devices into what the Zune game expects.
    public static unsafe class PcInput
    {
        static readonly List<IntPtr> _pads = new();
        static int _frame = -1;
        static float _steer;          // -1..1 (positive = right)
        static Vector3 _accel = new Vector3(1, 0, 0);
        static TouchLocation[] _touches = Array.Empty<TouchLocation>();
        static readonly Dictionary<int, (Vector2 pos, bool down)> _prev = new();
        static int _mouseId = 1;
        static bool _mouseWasDown;

        // touch-zone centres in raw portrait coordinates (game converts with landscape = (480 - y, x))
        static readonly Vector2 GasPoint = new Vector2(197, 65);
        static readonly Vector2 BrakePoint = new Vector2(197, 425);
        static readonly Vector2 EBrakePoint = new Vector2(197, 305);
        const int IdGas = 101, IdBrake = 102, IdEBrake = 103, IdMouse = 1;

        public static void Init()
        {
            RefreshControllers();
            Pc.RawEvent += e =>
            {
                if (e.type == Sdl.MOUSEBUTTONDOWN && e.mouseButton == 1) { _clickQueued = true; _clickPos = (e.mouseX, e.mouseY); }
                if (e.type == Sdl.KEYDOWN && e.keyRepeat == 0 && e.scancode == Sdl.Sc.RETURN) _enterHold = 3;
                if (e.type == Sdl.KEYDOWN && e.keyRepeat == 0 && e.scancode == Sdl.Sc.BACKSPACE) _backHold = 4;
                if (e.type == Sdl.KEYDOWN && e.keyRepeat == 0 && e.scancode == Sdl.Sc.ESCAPE) _escQueued = true;
            };
        }
        static bool _clickQueued; static int _enterHold; static (int x, int y) _clickPos; static int _holdFrames;

        public static void RefreshControllers()
        {
            foreach (var p in _pads) Sdl.SDL_GameControllerClose(p);
            _pads.Clear();
            for (int i = 0; i < Sdl.SDL_NumJoysticks(); i++)
                if (Sdl.SDL_IsGameController(i) != 0) { var c = Sdl.SDL_GameControllerOpen(i); if (c != IntPtr.Zero) _pads.Add(c); }
        }

        public static bool KeyHeld(int sc)
        {
            byte* k = (byte*)Sdl.SDL_GetKeyboardState(out int n);
            return k != null && sc < n && k[sc] != 0;
        }

        static float Axis(Sdl.Axis a)
        {
            float best = 0;
            foreach (var p in _pads) { float v = Sdl.SDL_GameControllerGetAxis(p, a) / 32767f; if (Math.Abs(v) > Math.Abs(best)) best = v; }
            return Math.Clamp(best, -1, 1);
        }

        static bool Btn(Sdl.Button b) { foreach (var p in _pads) if (Sdl.SDL_GameControllerGetButton(p, b) != 0) return true; return false; }

        public static bool AnyPadButton(Sdl.Button b) => Btn(b);

        /// Called once per game Update by the Game loop.
        public static void Update(int frame)
        {
            if (_frame == frame) return;
            _frame = frame;
            var cfg = Pc.Config;

            // ---- steering ----
            float stick = Pc.InRace() ? Axis(Sdl.Axis.LeftX) : 0;
            if (cfg.TiltMode) { float r = Axis(Sdl.Axis.RightX); if (Math.Abs(r) > Math.Abs(stick)) stick = r; }
            if (Math.Abs(stick) < cfg.SteerDeadzone) stick = 0;
            else stick = Math.Sign(stick) * (Math.Abs(stick) - cfg.SteerDeadzone) / (1 - cfg.SteerDeadzone);
            float key = 0;
            if (KeyHeld(Sdl.Sc.LEFT) || KeyHeld(Sdl.Sc.A + ('a' - 'a'))) key -= 1;     // Left / A
            if (KeyHeld(Sdl.Sc.RIGHT) || KeyHeld(Sdl.Sc.A + ('d' - 'a'))) key += 1;    // Right / D
            if (Btn(Sdl.Button.DPadLeft)) key -= 1;
            if (Btn(Sdl.Button.DPadRight)) key += 1;
            if (key != 0)
            {   // digital steering ramps like a stick so the car doesn't snap
                float target = Math.Clamp(key, -1, 1);
                _keySteer += Math.Sign(target - _keySteer) * Math.Min(Math.Abs(target - _keySteer), 0.12f);
                stick = _keySteer;
            }
            else _keySteer = 0;
            _steer = Math.Clamp(stick * cfg.SteerSensitivity, -1, 1) * (cfg.InvertSteer ? -1 : 1);

            // game: steer = -accel.Y (LandscapeLeft), deadzone 0.05, curve; stick mode inverts the curve for linear response
            float y;
            if (cfg.TiltMode)
                y = (float)Math.Sin(_steer * MathHelper.ToRadians(cfg.MaxTiltDegrees));
            else
                y = Math.Sign(_steer) * InvertSteerCurve(Math.Abs(_steer));
            // (no extra negation: the game negates accel.Y itself in LandscapeLeft; verified on hardware)
            float x = (float)Math.Sqrt(Math.Max(0, 1 - y * y));   // gravity stays on +X: keeps LandscapeLeft
            _accel = new Vector3(Math.Max(x, 0.5f), y, 0);

            // ---- touches ----
            var list = new List<TouchLocation>();
            bool inRace = false; try { inRace = Pc.InRace(); } catch { }
            MenuPointer(list, inRace);
            // Start in a race = the on-screen pause button
            bool start = Btn(Sdl.Button.Start) || (inRace && KeyHeld(Sdl.Sc.ESCAPE));
            bool inPause = Pc.CurrentState == "StatePause";
            if (inPause && ((start && !_startWas) || _escQueued)) { _resumeHold = 4; }
            Zone(list, IdResumeTap, ResumePoint, _resumeHold > 0); if (_resumeHold > 0) _resumeHold--;
            if (inRace && ((start && !_startWas) || _escQueued)) _startHold = 4;
            _escQueued = false;
            Zone(list, IdStartTap, PausePoint, _startHold > 0); if (_startHold > 0) _startHold--;
            _startWas = start;
            bool back = !inRace && (Btn(Sdl.Button.B) || KeyHeld(Sdl.Sc.BACKSPACE));
            if (back && !_backWas) _backHold = 4;
            Zone(list, IdBackTap, BackPoint, _backHold > 0); if (_backHold > 0) _backHold--;
            _backWas = back;
            bool padA = inRace && Btn(Sdl.Button.A);
            float gas = Math.Max(Axis(Sdl.Axis.TriggerRight), (KeyHeld(Sdl.Sc.UP) || KeyHeld(Sdl.Sc.A + ('w' - 'a')) || padA) ? 1 : 0);
            float brake = Math.Max(Axis(Sdl.Axis.TriggerLeft), (KeyHeld(Sdl.Sc.DOWN) || KeyHeld(Sdl.Sc.A + ('s' - 'a')) || Btn(Sdl.Button.X)) ? 1 : 0);
            bool ebrake = KeyHeld(Sdl.Sc.SPACE) || Btn(Sdl.Button.B) || Btn(Sdl.Button.RightShoulder);
            Zone(list, IdGas, GasPoint, inRace && gas > 0.3f);
            Zone(list, IdBrake, BrakePoint, inRace && brake > 0.3f);
            Zone(list, IdEBrake, EBrakePoint, inRace && ebrake);

            // mouse = finger
            uint mb = Sdl.SDL_GetMouseState(out int mx, out int my);
            bool down = (mb & 1) != 0;
            // a click shorter than a frame still produces a press (held for 2 game frames)
            if (_clickQueued) { _clickQueued = false; _holdFrames = 2; if (!down) { mx = _clickPos.x; my = _clickPos.y; } }
            if (_holdFrames > 0) { _holdFrames--; if (!down) { down = true; mx = _clickPos.x; my = _clickPos.y; } }
            bool inside = Pc.WindowToScreen(mx, my, out var mp);
            mp = new Vector2(Math.Clamp(mp.X, 0, Pc.ScreenW - 1), Math.Clamp(mp.Y, 0, Pc.ScreenH - 1));
            if (down && (inside || _mouseWasDown))
            {
                if (!_mouseWasDown) { _mouseId++; if (Pc.Config.Get("log_touch") == "1") Pc.Log($"touch down at window ({mx},{my}) -> screen {mp}"); }
                list.Add(new TouchLocation(_mouseId, _mouseWasDown ? TouchLocationState.Moved : TouchLocationState.Pressed, mp, 1));
                _mouseWasDown = true;
            }
            else if (_mouseWasDown)
            {
                list.Add(new TouchLocation(_mouseId, TouchLocationState.Released, mp, 0));
                _mouseWasDown = false;
            }
            _touches = list.ToArray();
        }
        static float _keySteer;

        // ---- controller pointer for the touch menus ----
        static Vector2 _ptr = new Vector2(240, 136);          // landscape coords (480x272)
        static bool _ptrWasDown, _startWas, _ptrActive;
        static int _ptrId = 5000;
        static readonly System.Diagnostics.Stopwatch _ptrClock = System.Diagnostics.Stopwatch.StartNew(); static double _ptrLast;
        const int IdStartTap = 104, IdBackTap = 105;
        static bool _backWas; static int _startHold, _backHold, _resumeHold; const int IdResumeTap = 106;
        static readonly Vector2 ResumePoint = new Vector2(60, 480 - 280);   // landscape (280,60): RESUME
        static bool _escQueued;
        static readonly Vector2 BackPoint = new Vector2(14, 480 - 28);    // raw coords of the menu BACK label (landscape ~ (28,14))
        static readonly Vector2 PausePoint = new Vector2(22, 480 - 26);   // raw coords of the in-race pause button
        static Vector2 LandscapeToRaw(Vector2 l) => new Vector2(l.Y, 480 - l.X);

        static void MenuPointer(List<TouchLocation> list, bool inRace)
        {
            float lx = Axis(Sdl.Axis.LeftX), ly = Axis(Sdl.Axis.LeftY);
            if (Math.Abs(lx) < 0.15f) lx = 0; if (Math.Abs(ly) < 0.15f) ly = 0;
            if (Btn(Sdl.Button.DPadLeft)) lx = -0.6f; if (Btn(Sdl.Button.DPadRight)) lx = 0.6f;
            if (Btn(Sdl.Button.DPadUp)) ly = -0.6f; if (Btn(Sdl.Button.DPadDown)) ly = 0.6f;
            if (!inRace)
            {
                if (KeyHeld(Sdl.Sc.LEFT)) lx = -0.6f; if (KeyHeld(Sdl.Sc.RIGHT)) lx = 0.6f;
                if (KeyHeld(Sdl.Sc.UP)) ly = -0.6f; if (KeyHeld(Sdl.Sc.DOWN)) ly = 0.6f;
            }
            bool enter = (KeyHeld(Sdl.Sc.RETURN) || _enterHold > 0) && !KeyHeld(Sdl.Sc.LALT) && !KeyHeld(Sdl.Sc.RALT);
            if (_enterHold > 0) _enterHold--;
            bool a = Btn(Sdl.Button.A) || (!inRace && enter);
            if (inRace) { _ptrActive = false; Pc.SetCursor(false, default); if (_ptrWasDown) { list.Add(new TouchLocation(_ptrId, TouchLocationState.Released, LandscapeToRaw(_ptr), 0)); _ptrWasDown = false; } return; }
            if (lx != 0 || ly != 0 || a) _ptrActive = true;
            if (!_ptrActive) { Pc.SetCursor(false, default); return; }
            // ~300 px/s at full deflection on the 480x272 screen (time-based), quadratic for precision near centre
            double now = _ptrClock.Elapsed.TotalSeconds; float dt = (float)Math.Clamp(now - _ptrLast, 0, 0.1); _ptrLast = now;
            float speed = 300f * dt;
            _ptr.X = Math.Clamp(_ptr.X + Math.Sign(lx) * lx * lx * speed, 0, 479);
            _ptr.Y = Math.Clamp(_ptr.Y + Math.Sign(ly) * ly * ly * speed, 0, 271);
            var raw = LandscapeToRaw(_ptr);
            Pc.SetCursor(true, raw);
            if (a) { if (!_ptrWasDown) { _ptrId++; if (Pc.Config.Get("log_touch") == "1") Pc.Log($"pointer tap at landscape {_ptr} raw {raw}"); } list.Add(new TouchLocation(_ptrId, _ptrWasDown ? TouchLocationState.Moved : TouchLocationState.Pressed, raw, 1)); _ptrWasDown = true; }
            else if (_ptrWasDown) { list.Add(new TouchLocation(_ptrId, TouchLocationState.Released, raw, 0)); _ptrWasDown = false; }
        }

        static void Zone(List<TouchLocation> list, int id, Vector2 p, bool down)
        {
            bool was = _prev.TryGetValue(id, out var s) && s.down;
            if (down) list.Add(new TouchLocation(id, was ? TouchLocationState.Moved : TouchLocationState.Pressed, p, 1));
            else if (was) list.Add(new TouchLocation(id, TouchLocationState.Released, p, 0));
            _prev[id] = (p, down);
        }

        // the game's response: s = |y| - 0.05; a = clamp(s/0.3); b = clamp(2(s-0.3)/0.7); out = lerp(a^2, b^3, 0.72)
        static float GameCurve(float y)
        {
            float s = Math.Max(0, y - 0.05f);
            float a = Math.Clamp(s / 0.3f, 0, 1), b = Math.Clamp(2 * (s - 0.3f) / 0.7f, 0, 1);
            return a * a + (b * b * b - a * a) * 0.72f;
        }
        static float InvertSteerCurve(float target)
        {
            if (target <= 0) return 0;
            float lo = 0, hi = 1;
            for (int i = 0; i < 24; i++) { float m = (lo + hi) * 0.5f; if (GameCurve(m) < target) lo = m; else hi = m; }
            return hi;
        }

        public static Vector3 Accel() => _accel;
        public static TouchCollection Touches() => new TouchCollection(_touches);
        public static float Steer => _steer;

        public static KeyboardState KeyboardXna()
        {
            byte* k = (byte*)Sdl.SDL_GetKeyboardState(out int n);
            var down = new List<Keys>();
            if (k != null)
            {
                for (int i = 0; i < 26; i++) if (k[Sdl.Sc.A + i] != 0) down.Add(Keys.A + i);
                if (k[Sdl.Sc.ESCAPE] != 0) down.Add(Keys.Escape);
                if (k[Sdl.Sc.RETURN] != 0) down.Add(Keys.Enter);
                if (k[Sdl.Sc.SPACE] != 0) down.Add(Keys.Space);
                if (k[Sdl.Sc.LEFT] != 0) down.Add(Keys.Left);
                if (k[Sdl.Sc.RIGHT] != 0) down.Add(Keys.Right);
                if (k[Sdl.Sc.UP] != 0) down.Add(Keys.Up);
                if (k[Sdl.Sc.DOWN] != 0) down.Add(Keys.Down);
            }
            return new KeyboardState(down.ToArray());
        }
    }
}
