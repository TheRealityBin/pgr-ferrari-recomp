// Translates extracted shader sources (dir/*.vert|*.frag) into outdir for offline compile testing.
using Microsoft.Xna.Framework.PcPort;
var (src, dst) = (args[0], args[1]);
Directory.CreateDirectory(dst);
foreach (var f in Directory.GetFiles(src))
{
    bool frag = f.EndsWith(".frag");
    try { File.WriteAllText(Path.Combine(dst, Path.GetFileName(f)), Glsl.Translate(File.ReadAllText(f), frag)); }
    catch (Exception e) { Console.WriteLine($"{Path.GetFileName(f)}: {e.Message}"); }
}
