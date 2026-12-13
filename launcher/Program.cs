// PGR: Ferrari Edition PC launcher.
// Runs the user's own Zune game files (PGRZune.exe + Microsoft.Xna.Zune.dll + Content) unmodified on .NET 8,
// with the XNA 3.1 compatibility layer and the ZDK OpenGL shim standing in for the Zune HD runtime.
using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Loader;
using System.Threading;
using Microsoft.Xna.Framework.PcPort;

static class Program
{
    const string GameExe = "PGRZune.exe";

    [STAThread]
    static int Main(string[] args)
    {
        string baseDir = AppContext.BaseDirectory;
        try { File.Delete(Path.Combine(baseDir, "pgr.log")); } catch { }
        Pc.Config = Config.Load(Path.Combine(baseDir, "pgr.ini"));
        AppDomain.CurrentDomain.UnhandledException += (s, e) => Pc.Log("UNHANDLED: " + e.ExceptionObject);

        string gameDir = FindGame(args, baseDir);
        if (gameDir == null)
        {
            Fail("Game files not found",
                "Copy your Project Gotham Racing: Ferrari Edition Zune files into the 'game' folder next to PGRFerrari.\n\n" +
                "The folder must contain PGRZune.exe, Microsoft.Xna.Zune.dll and the Content folder\n" +
                "(the gametitle\\584E07D1 folder from your Zune HD).");
            return 1;
        }
        Pc.GameDirectory = gameDir;
        Pc.SaveDirectory = Path.Combine(baseDir, "saves");
        Directory.CreateDirectory(Pc.SaveDirectory);
        Pc.Log("game folder: " + gameDir);
        Pc.Log("runtime: " + System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription + " " + System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture);

        if (!string.IsNullOrEmpty(Pc.Config.Language))
        {
            var ci = new CultureInfo(Pc.Config.Language);
            CultureInfo.DefaultThreadCurrentUICulture = ci; Thread.CurrentThread.CurrentUICulture = ci;
        }

        AssemblyLoadContext.Default.Resolving += (ctx, name) => Resolve(ctx, name, gameDir);

        try
        {
            Pc.LoadZdk();
            var zune = Patches.LoadPatched(Path.Combine(gameDir, "Microsoft.Xna.Zune.dll"), gameDir);
            RegisterBuiltInShaders(zune, Path.Combine(gameDir, "Microsoft.Xna.Zune.dll"));
            var game = Patches.LoadPatched(Path.Combine(gameDir, GameExe), gameDir);
            var entry = game.EntryPoint ?? throw new Exception("PGRZune.exe has no entry point");
            InstallStateProbe(game);
            Pc.Log("starting " + game.FullName);
            object ret = entry.Invoke(null, entry.GetParameters().Length == 1 ? new object[] { args.Where(a => !a.StartsWith("--")).ToArray() } : null);
            Pc.Log("game exited");
            return ret is int i ? i : 0;
        }
        catch (TargetInvocationException tie) when (tie.InnerException != null)
        {
            Fail("PGR crashed", tie.InnerException.ToString());
            return 2;
        }
        catch (Exception e)
        {
            Fail("PGR failed to start", e.ToString());
            return 2;
        }
    }

    static string FindGame(string[] args, string baseDir)
    {
        foreach (var a in args)
            if (a.StartsWith("--game=")) { var d = a.Substring(7); if (File.Exists(Path.Combine(d, GameExe))) return Path.GetFullPath(d); }
        string cfg = Pc.Config.Get("game_dir");
        if (!string.IsNullOrEmpty(cfg) && File.Exists(Path.Combine(cfg, GameExe))) return Path.GetFullPath(cfg);
        string root = Path.Combine(baseDir, "game");
        if (!Directory.Exists(root)) { Directory.CreateDirectory(root); return null; }
        if (File.Exists(Path.Combine(root, GameExe))) return root;
        var hit = Directory.EnumerateFiles(root, GameExe, new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 4, MatchCasing = MatchCasing.CaseInsensitive })
                           .FirstOrDefault();
        return hit == null ? null : Path.GetDirectoryName(hit);
    }

    static Assembly Resolve(AssemblyLoadContext ctx, AssemblyName name, string gameDir)
    {
        // Compact Framework 3.5 references (mscorlib/System/System.Xml/System.Core 3.5.0.0) -> this runtime's assemblies
        if (name.Name is "mscorlib" or "System" or "System.Xml" or "System.Core" or "System.Data" or "System.Drawing")
        {
            try { return ctx.LoadFromAssemblyName(new AssemblyName(name.Name)); } catch { }
        }
        // XNA 3.1 -> compatibility layer shipped with the launcher
        if (name.Name is "Microsoft.Xna.Framework" or "Microsoft.Xna.Framework.Game")
            return ctx.LoadFromAssemblyPath(Path.Combine(AppContext.BaseDirectory, name.Name + ".dll"));
        // the user's game assemblies + satellites
        string culture = string.IsNullOrEmpty(name.CultureName) || name.CultureName == "neutral" ? "" : name.CultureName;
        foreach (var ext in new[] { ".dll", ".exe" })
        {
            string p = Path.Combine(gameDir, culture, name.Name + ext);
            if (File.Exists(p)) return ctx.LoadFromAssemblyPath(p);
        }
        return null;
    }

    /// GlSpriteBatch's shaders ship only as Tegra binaries; the matching GLSL is embedded in the same DLL as string
    /// literals. Read them from the player's own Microsoft.Xna.Zune.dll (nothing from the game is kept in this source).
    static void RegisterBuiltInShaders(Assembly zune, string zunePath)
    {
        string vs = null, fsAlpha = null;
        try
        {
            using var mod = Mono.Cecil.ModuleDefinition.ReadModule(PathUtilFind(zunePath));
            foreach (var t in mod.GetTypes())
                foreach (var m in t.Methods)
                {
                    if (!m.HasBody) continue;
                    foreach (var ins in m.Body.Instructions)
                    {
                        if (ins.OpCode != Mono.Cecil.Cil.OpCodes.Ldstr || ins.Operand is not string lit) continue;
                        if (vs == null && lit.Contains("a_Position") && lit.Contains("u_Transform") && lit.Contains("gl_Position")) vs = lit;
                        if (fsAlpha == null && lit.Contains("u_SampTex0") && lit.Contains("gl_FragColor")) fsAlpha = lit;
                    }
                }
        }
        catch (Exception e) { Pc.Log("built-in shader scan failed: " + e.Message); }
        if (vs == null || fsAlpha == null) { Pc.Log("warning: sprite shader source not found in Microsoft.Xna.Zune.dll"); return; }
        // additive variant: same math, blending is set by the sprite batch
        string fsAdd = fsAlpha;
        void Reg(string type, string src, bool frag, params uint[] blend)
        {
            var t = zune.GetType("Microsoft.Xna.Zune." + type);
            var f = t?.GetField("bits", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
            if (f?.GetValue(null) is byte[] b)
            {
                Pc.RegisterShaderSource(b, src, frag);
                if (blend.Length == 6) Pc.RegisterShaderBlend(b, blend[0], blend[1], blend[2], blend[3], blend[4], blend[5]);
            }
            else Pc.Log("warning: built-in shader " + type + " not found");
        }
        const uint ADD = 0x8006, ZERO = 0, ONE = 1, SRC_ALPHA = 0x302, INV_SRC_ALPHA = 0x303;
        Reg("SpriteBatch_VertShader", vs, false);
        Reg("SpriteBatch_FragShader_Alpha", fsAlpha, true, ADD, SRC_ALPHA, INV_SRC_ALPHA, ADD, ONE, INV_SRC_ALPHA);
        Reg("SpriteBatch_FragShader_Add", fsAdd, true, ADD, SRC_ALPHA, ONE, ADD, ONE, INV_SRC_ALPHA);
        Reg("SpriteBatch_FragShader_None", fsAlpha, true, ADD, ONE, ZERO, ADD, ONE, ZERO);   // opaque
    }

    /// Reads PGR's app-state stack (PGRApp.m_aStateStack) so the pad can drive a pointer in menus and the car in races.
    static string PathUtilFind(string p)
    {
        if (File.Exists(p)) return p;
        var dir = Path.GetDirectoryName(p); var name = Path.GetFileName(p);
        foreach (var f in Directory.EnumerateFiles(dir)) if (string.Equals(Path.GetFileName(f), name, StringComparison.OrdinalIgnoreCase)) return f;
        return p;
    }

    static void InstallStateProbe(Assembly game)
    {
        try
        {
            var appT = game.GetType("PGR.PGRApp"); var baseT = game.GetType("PGR.BaseApp");
            var getApp = appT.GetMethod("GetApp", BindingFlags.Public | BindingFlags.Static);
            var stackF = baseT.GetField("m_aStateStack", BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Public);
            var raceT = game.GetType("PGR.StateGame");
            System.Reflection.PropertyInfo countP = null; MethodInfo peekM = null;
            string last = null;
            Pc.InRace = () =>
            {
                var app = getApp.Invoke(null, null); if (app == null) return false;
                var st = stackF.GetValue(app); if (st == null) return false;
                countP ??= st.GetType().GetProperty("Count"); peekM ??= st.GetType().GetMethod("Peek");
                if ((int)countP.GetValue(st) == 0) return false;
                var top = peekM.Invoke(st, null);
                string n = top?.GetType().Name;
                if (n != last) { last = n; Pc.CurrentState = n ?? ""; Pc.Log("app state: " + n); }
                return top != null && raceT.IsInstanceOfType(top);
            };
        }
        catch (Exception e) { Pc.Log("state probe unavailable: " + e.Message); }
    }

    static void Fail(string title, string msg)
    {
        Pc.Log(title + ": " + msg);
        if (Environment.GetEnvironmentVariable("PGR_HEADLESS") == null) try { Sdl.SDL_ShowSimpleMessageBox(0x10, title, msg.Length > 1500 ? msg.Substring(0, 1500) + "\n...\n(see pgr.log)" : msg, Pc.Window); } catch { }
    }
}
