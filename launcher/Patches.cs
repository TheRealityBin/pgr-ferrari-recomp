// Load-time patches applied in memory to the user's PGRZune.exe (the file on disk is never modified).
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Loader;
using Mono.Cecil;
using Mono.Cecil.Cil;
using Microsoft.Xna.Framework.PcPort;

static class Patches
{
    public static Assembly LoadPatched(string path, string gameDir)
    {
        var resolver = new DefaultAssemblyResolver();
        resolver.AddSearchDirectory(gameDir);
        resolver.AddSearchDirectory(AppContext.BaseDirectory);
        var rp = new ReaderParameters { AssemblyResolver = resolver, InMemory = true, ReadingMode = ReadingMode.Immediate };
        using var asm = AssemblyDefinition.ReadAssembly(path, rp);
        var mod = asm.MainModule;
        int n = 0;

        var toUpper = mod.ImportReference(typeof(Compat).GetMethod(nameof(Compat.ToUpper)));
        var toLower = mod.ImportReference(typeof(Compat).GetMethod(nameof(Compat.ToLower)));
        var blockCopy = mod.ImportReference(typeof(Compat).GetMethod(nameof(Compat.BlockCopyForward)));
        bool cfCopy = Environment.GetEnvironmentVariable("PGR_CFCOPY") == "1";
        int nc = 0;

        foreach (var t in mod.GetTypes())
            foreach (var m in t.Methods.Where(m => m.HasBody))
                foreach (var ins in m.Body.Instructions)
                {
                    if (ins.OpCode != OpCodes.Call || ins.Operand is not MethodReference mr) continue;
                    if (cfCopy && mr.DeclaringType.FullName == "System.Buffer" && mr.Name == "BlockCopy") { ins.Operand = blockCopy; nc++; continue; }
                    if (mr.DeclaringType.FullName == "System.Char" && mr.Parameters.Count == 1 && mr.Parameters[0].ParameterType.FullName == "System.Char")
                    {
                        if (mr.Name == "ToUpper") { ins.Operand = toUpper; n++; }
                        else if (mr.Name == "ToLower") { ins.Operand = toLower; n++; }
                    }
                }

        // 32-bit pointer arithmetic: (int)ptr + offset -> (IntPtr). Keep it native-width on 64-bit.
        int np = 0;
        foreach (var t in mod.GetTypes())
            foreach (var m in t.Methods.Where(m => m.HasBody))
            {
                var il = m.Body.GetILProcessor();
                foreach (var ins in m.Body.Instructions.ToList())
                {
                    if (ins.OpCode != OpCodes.Call || ins.Operand is not MethodReference mr) continue;
                    if (mr.DeclaringType.FullName != "System.IntPtr" || mr.Name != "op_Explicit" || mr.Parameters.Count != 1) continue;
                    string from = mr.Parameters[0].ParameterType.FullName, to = mr.ReturnType.FullName;
                    if (from == "System.IntPtr" && to == "System.Int32") { ins.OpCode = OpCodes.Nop; ins.Operand = null; np++; }
                    else if (from == "System.Int32" && to == "System.IntPtr") { ins.OpCode = OpCodes.Conv_I; ins.Operand = null; np++; }
                }
            }

        // Camera roll from tilt steering: route CameraActor.set_TiltValue(value) through Compat.CameraTilt(value).
        int nt = 0;
        var camT = mod.GetType("PGR.CameraActor");
        var setTilt = camT?.Methods.FirstOrDefault(m => m.Name == "set_TiltValue" && m.HasBody);
        if (setTilt != null)
        {
            var filt = mod.ImportReference(typeof(Compat).GetMethod(nameof(Compat.CameraTilt)));
            var il = setTilt.Body.GetILProcessor(); var first = setTilt.Body.Instructions[0];
            il.InsertBefore(first, il.Create(OpCodes.Ldarg_1));
            il.InsertBefore(first, il.Create(OpCodes.Call, filt));
            il.InsertBefore(first, il.Create(OpCodes.Starg_S, setTilt.Parameters[0]));
            nt++;
        }

        // Game threads: wrap each new ThreadStart so the thread releases its GL context when it ends.
        int nth = 0;
        var wrap = mod.ImportReference(typeof(Compat).GetMethod(nameof(Compat.WrapThreadStart)));
        foreach (var t in mod.GetTypes())
            foreach (var m in t.Methods)
            {
                if (!m.HasBody) continue;
                var il = m.Body.GetILProcessor();
                foreach (var ins in m.Body.Instructions.ToList())
                    if (ins.OpCode == OpCodes.Newobj && ins.Operand is MethodReference mr && mr.Name == ".ctor" && mr.DeclaringType.FullName == "System.Threading.ThreadStart")
                    { il.InsertAfter(ins, il.Create(OpCodes.Call, wrap)); nth++; }
            }

        Pc.Log($"patches[{mod.Name}]: {n} char-casing call sites, {np} pointer casts, {nc} block copies, {nt} camera-tilt, {nth} thread starts");
        var ms = new MemoryStream();
        asm.Write(ms);
        ms.Position = 0;
        return AssemblyLoadContext.Default.LoadFromStream(ms);
    }
}
