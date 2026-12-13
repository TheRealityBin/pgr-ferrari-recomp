// Minimal SDL2 bindings (no NuGet). SDL2 is loaded from the app directory (SDL2.dll / libSDL2-2.0.so.0).
using System;
using System.Runtime.InteropServices;

namespace Microsoft.Xna.Framework.PcPort
{
    public static unsafe class Sdl
    {
        const string L = "SDL2";

        static Sdl()
        {
            NativeLibrary.SetDllImportResolver(typeof(Sdl).Assembly, (name, asm, path) =>
            {
                if (name != L) return IntPtr.Zero;
                foreach (var n in new[] { "SDL2", "SDL2.dll", "libSDL2-2.0.so.0", "libSDL2.so", "libSDL2-2.0.0.dylib" })
                    if (NativeLibrary.TryLoad(n, asm, path, out var h)) return h;
                return IntPtr.Zero;
            });
        }

        public const uint INIT_TIMER = 0x1, INIT_AUDIO = 0x10, INIT_VIDEO = 0x20, INIT_JOYSTICK = 0x200, INIT_HAPTIC = 0x1000, INIT_GAMECONTROLLER = 0x2000, INIT_EVENTS = 0x4000;
        public const uint WINDOW_FULLSCREEN = 0x1, WINDOW_OPENGL = 0x2, WINDOW_SHOWN = 0x4, WINDOW_RESIZABLE = 0x20, WINDOW_ALLOW_HIGHDPI = 0x2000, WINDOW_FULLSCREEN_DESKTOP = 0x1001;
        public const int WINDOWPOS_CENTERED = 0x2FFF0000;

        public enum GLattr
        {
            RED_SIZE, GREEN_SIZE, BLUE_SIZE, ALPHA_SIZE, BUFFER_SIZE, DOUBLEBUFFER, DEPTH_SIZE, STENCIL_SIZE,
            ACCUM_RED_SIZE, ACCUM_GREEN_SIZE, ACCUM_BLUE_SIZE, ACCUM_ALPHA_SIZE, STEREO, MULTISAMPLEBUFFERS, MULTISAMPLESAMPLES,
            ACCELERATED_VISUAL, RETAINED_BACKING, CONTEXT_MAJOR_VERSION, CONTEXT_MINOR_VERSION, CONTEXT_EGL, CONTEXT_FLAGS,
            CONTEXT_PROFILE_MASK, SHARE_WITH_CURRENT_CONTEXT, FRAMEBUFFER_SRGB_CAPABLE, CONTEXT_RELEASE_BEHAVIOR
        }
        public const int GL_CONTEXT_PROFILE_COMPATIBILITY = 0x2;

        // events
        public const uint QUIT = 0x100, WINDOWEVENT = 0x200, KEYDOWN = 0x300, KEYUP = 0x301, TEXTINPUT = 0x303,
            MOUSEMOTION = 0x400, MOUSEBUTTONDOWN = 0x401, MOUSEBUTTONUP = 0x402, MOUSEWHEEL = 0x403,
            CONTROLLERDEVICEADDED = 0x653, CONTROLLERDEVICEREMOVED = 0x654;
        public const byte WINDOWEVENT_SIZE_CHANGED = 6, WINDOWEVENT_FOCUS_GAINED = 12, WINDOWEVENT_FOCUS_LOST = 13, WINDOWEVENT_CLOSE = 14;

        [StructLayout(LayoutKind.Explicit, Size = 56)]
        public struct Event
        {
            [FieldOffset(0)] public uint type;
            [FieldOffset(12)] public byte windowEvent;     // SDL_WindowEvent.event
            [FieldOffset(16)] public int data1;            // window data1 / mouse button x etc. (see accessors)
            [FieldOffset(20)] public int data2;
            [FieldOffset(12)] public byte keyState;        // SDL_KeyboardEvent.state
            [FieldOffset(13)] public byte keyRepeat;
            [FieldOffset(16)] public int scancode;         // keysym.scancode
            [FieldOffset(20)] public int sym;
            [FieldOffset(8)] public int which;             // controller device events
            [FieldOffset(16)] public byte mouseButton;     // SDL_MouseButtonEvent.button
            [FieldOffset(20)] public int mouseX;           // SDL_MouseButtonEvent.x
            [FieldOffset(24)] public int mouseY;
        }

        // game controller
        public enum Axis { LeftX, LeftY, RightX, RightY, TriggerLeft, TriggerRight }
        public enum Button { A, B, X, Y, Back, Guide, Start, LeftStick, RightStick, LeftShoulder, RightShoulder, DPadUp, DPadDown, DPadLeft, DPadRight }

        [StructLayout(LayoutKind.Sequential)]
        public struct AudioSpec
        {
            public int freq; public ushort format; public byte channels; public byte silence;
            public ushort samples; public ushort padding; public uint size;
            public IntPtr callback; public IntPtr userdata;
        }
        public const ushort AUDIO_F32SYS = 0x8120;

        [DllImport(L)] public static extern int SDL_Init(uint flags);
        [DllImport(L)] public static extern void SDL_Quit();
        [DllImport(L)] public static extern int SDL_GetModState();
        [StructLayout(LayoutKind.Sequential)] public struct DisplayMode { public uint format; public int w, h, refresh_rate; public IntPtr driverdata; }
        [DllImport(L)] public static extern int SDL_GetDesktopDisplayMode(int displayIndex, out DisplayMode mode);
        [DllImport(L)] public static extern int SDL_GetWindowDisplayIndex(IntPtr window);
        [DllImport(L)] public static extern IntPtr SDL_GetError();
        public static string GetError() => Marshal.PtrToStringUTF8(SDL_GetError());
        [DllImport(L)] public static extern int SDL_SetHint([MarshalAs(UnmanagedType.LPUTF8Str)] string name, [MarshalAs(UnmanagedType.LPUTF8Str)] string value);
        [DllImport(L)] public static extern IntPtr SDL_CreateWindow([MarshalAs(UnmanagedType.LPUTF8Str)] string title, int x, int y, int w, int h, uint flags);
        [DllImport(L)] public static extern void SDL_DestroyWindow(IntPtr w);
        [DllImport(L)] public static extern void SDL_GetWindowSize(IntPtr w, out int x, out int y);
        [DllImport(L)] public static extern void SDL_SetWindowSize(IntPtr w, int x, int y);
        [DllImport(L)] public static extern int SDL_SetWindowFullscreen(IntPtr w, uint flags);
        [DllImport(L)] public static extern void SDL_SetWindowTitle(IntPtr w, [MarshalAs(UnmanagedType.LPUTF8Str)] string t);
        [DllImport(L)] public static extern int SDL_ShowCursor(int toggle);
        [DllImport(L)] public static extern int SDL_GL_SetAttribute(GLattr a, int v);
        [DllImport(L)] public static extern IntPtr SDL_GL_CreateContext(IntPtr w);
        [DllImport(L)] public static extern int SDL_GL_MakeCurrent(IntPtr w, IntPtr ctx);
        [DllImport(L)] public static extern void SDL_GL_SwapWindow(IntPtr w);
        [DllImport(L)] public static extern int SDL_GL_SetSwapInterval(int i);
        [DllImport(L)] public static extern void SDL_GL_GetDrawableSize(IntPtr w, out int x, out int y);
        [DllImport(L)] public static extern int SDL_PollEvent(out Event e);
        [DllImport(L)] public static extern IntPtr SDL_GetKeyboardState(out int n);
        [DllImport(L)] public static extern uint SDL_GetMouseState(out int x, out int y);
        [DllImport(L)] public static extern ulong SDL_GetPerformanceCounter();
        [DllImport(L)] public static extern ulong SDL_GetPerformanceFrequency();
        [DllImport(L)] public static extern void SDL_Delay(uint ms);
        [DllImport(L)] public static extern int SDL_NumJoysticks();
        [DllImport(L)] public static extern int SDL_IsGameController(int i);
        [DllImport(L)] public static extern IntPtr SDL_GameControllerOpen(int i);
        [DllImport(L)] public static extern void SDL_GameControllerClose(IntPtr c);
        [DllImport(L)] public static extern int SDL_GameControllerGetAttached(IntPtr c);
        [DllImport(L)] public static extern short SDL_GameControllerGetAxis(IntPtr c, Axis a);
        [DllImport(L)] public static extern byte SDL_GameControllerGetButton(IntPtr c, Button b);
        [DllImport(L)] public static extern int SDL_GameControllerRumble(IntPtr c, ushort lo, ushort hi, uint ms);
        [DllImport(L)] public static extern uint SDL_OpenAudioDevice(IntPtr device, int iscapture, ref AudioSpec desired, out AudioSpec obtained, int allowed);
        [DllImport(L)] public static extern void SDL_PauseAudioDevice(uint dev, int pause);
        [DllImport(L)] public static extern void SDL_CloseAudioDevice(uint dev);
        [DllImport(L)] public static extern int SDL_ShowSimpleMessageBox(uint flags, [MarshalAs(UnmanagedType.LPUTF8Str)] string title, [MarshalAs(UnmanagedType.LPUTF8Str)] string msg, IntPtr window);

        public static IntPtr Handle
        {
            get
            {
                foreach (var n in new[] { "SDL2", "SDL2.dll", "libSDL2-2.0.so.0" })
                    if (NativeLibrary.TryLoad(n, typeof(Sdl).Assembly, null, out var h)) return h;
                return IntPtr.Zero;
            }
        }

        // scancodes used by the keyboard mapping
        public static class Sc
        {
            public const int A = 4, Z = 29, N1 = 30, N0 = 39, RETURN = 40, ESCAPE = 41, BACKSPACE = 42, TAB = 43, SPACE = 44,
                F1 = 58, F12 = 69, RIGHT = 79, LEFT = 80, DOWN = 81, UP = 82, LCTRL = 224, LSHIFT = 225, LALT = 226, RCTRL = 228, RSHIFT = 229, RALT = 230;
        }
    }
}
