// XNA 3.1 content pipeline runtime: XNB v4 (uncompressed) loading with reflection-resolved type readers.
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using Microsoft.Xna.Framework.Audio;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.PcPort;

namespace Microsoft.Xna.Framework.Content
{
    public class ContentLoadException : Exception
    {
        public ContentLoadException() { }
        public ContentLoadException(string m) : base(m) { }
        public ContentLoadException(string m, Exception inner) : base(m, inner) { }
    }

    public abstract class ContentTypeReader
    {
        protected ContentTypeReader(Type targetType) { TargetType = targetType; }
        public Type TargetType { get; }
        public virtual int TypeVersion => 0;
        protected internal virtual void Initialize(ContentTypeReaderManager manager) { }
        protected internal abstract object Read(ContentReader input, object existingInstance);
    }

    public abstract class ContentTypeReader<T> : ContentTypeReader
    {
        protected ContentTypeReader() : base(typeof(T)) { }
        protected internal override object Read(ContentReader input, object existingInstance) =>
            Read(input, existingInstance == null ? default : (T)existingInstance);
        protected internal abstract T Read(ContentReader input, T existingInstance);
    }

    public sealed class ContentTypeReaderManager
    {
        internal ContentTypeReaderManager() { }
        public ContentTypeReader GetTypeReader(Type t) => null;
    }

    public sealed class ContentReader : BinaryReader
    {
        readonly ContentManager _cm;
        readonly string _asset;
        ContentTypeReader[] _readers;
        List<Action<object>>[] _sharedFixups;

        internal ContentReader(ContentManager cm, Stream s, string asset) : base(s, Encoding.UTF8)
        { _cm = cm; _asset = asset; }

        public ContentManager ContentManager => _cm;
        public string AssetName => _asset;

        internal object ReadAsset<T>()
        {
            int n = Read7BitEncodedInt();
            _readers = new ContentTypeReader[n];
            for (int i = 0; i < n; i++)
            {
                string name = ReadString(); ReadInt32();
                _readers[i] = ContentManager.CreateReader(name);
            }
            int shared = Read7BitEncodedInt();
            _sharedFixups = new List<Action<object>>[shared];
            object result = ReadObject<T>();
            for (int i = 0; i < shared; i++)
            {
                object o = ReadObject<object>();
                if (_sharedFixups[i] != null) foreach (var f in _sharedFixups[i]) f(o);
            }
            return result;
        }

        public T ReadObject<T>() => ReadObject<T>(default(T));
        public T ReadObject<T>(T existing)
        {
            int id = Read7BitEncodedInt();
            if (id == 0) return default;
            var reader = _readers[id - 1];
            ShaderSourceHook(reader);
            return (T)reader.Read(this, existing);
        }
        public T ReadObject<T>(ContentTypeReader typeReader) => (T)typeReader.Read(this, null);
        public T ReadRawObject<T>() => ReadObject<T>();

        public void ReadSharedResource<T>(Action<T> fixup)
        {
            int id = Read7BitEncodedInt();
            if (id == 0) return;
            (_sharedFixups[id - 1] ??= new List<Action<object>>()).Add(o => fixup((T)o));
        }

        public T ReadExternalReference<T>()
        {
            string name = ReadString();
            if (string.IsNullOrEmpty(name)) return default;
            string baseDir = Path.GetDirectoryName(_asset.Replace('\\', '/')) ?? "";
            return _cm.Load<T>(Path.Combine(baseDir, name).Replace('\\', '/'));
        }

        public Vector2 ReadVector2() => new Vector2(ReadSingle(), ReadSingle());
        public Vector3 ReadVector3() => new Vector3(ReadSingle(), ReadSingle(), ReadSingle());
        public Vector4 ReadVector4() => new Vector4(ReadSingle(), ReadSingle(), ReadSingle(), ReadSingle());
        public Quaternion ReadQuaternion() => new Quaternion(ReadSingle(), ReadSingle(), ReadSingle(), ReadSingle());
        public Matrix ReadMatrix() => new Matrix(ReadSingle(), ReadSingle(), ReadSingle(), ReadSingle(), ReadSingle(), ReadSingle(), ReadSingle(), ReadSingle(),
                                                 ReadSingle(), ReadSingle(), ReadSingle(), ReadSingle(), ReadSingle(), ReadSingle(), ReadSingle(), ReadSingle());
        public Color ReadColor() { byte r = ReadByte(), g = ReadByte(), b = ReadByte(), a = ReadByte(); return new Color(r, g, b, a); }
        public new int Read7BitEncodedInt() => base.Read7BitEncodedInt();

        /// GlEffect payload = vertBin, fragBin, vertSrc, fragSrc, 6 blend enums. Hand the GLSL to the ZDK shim before the reader
        /// passes the Tegra binaries to glShaderBinary.
        [ThreadStatic] public static string CurrentAsset;
        void ShaderSourceHook(ContentTypeReader reader)
        {
            if (reader.GetType().FullName != "Microsoft.Xna.Zune.Content.GlEffectReader") return;
            long p = BaseStream.Position;
            try
            {
                byte[] vb = ReadBytes(ReadInt32());
                byte[] fb = ReadBytes(ReadInt32());
                string vs = ReadString(), fs = ReadString();
                Pc.RegisterShaderSource(vb, vs, false);
                Pc.RegisterShaderSource(fb, fs, true);
                uint eqRGB = ReadUInt32(), srcRGB = ReadUInt32(), dstRGB = ReadUInt32(), eqA = ReadUInt32(), srcA = ReadUInt32(), dstA = ReadUInt32();
                Pc.RegisterShaderBlend(fb, eqRGB, srcRGB, dstRGB, eqA, srcA, dstA);
                string nm = Path.GetFileName(CurrentAsset ?? "?");
                Pc.NameShader(vb, nm); Pc.NameShader(fb, nm);
            }
            catch (Exception e) { Pc.Log("shader hook: " + e.Message); }
            BaseStream.Position = p;
        }
    }

    public class ContentManager : IDisposable
    {
        readonly Dictionary<string, object> _loaded = new(StringComparer.OrdinalIgnoreCase);
        static readonly Dictionary<string, Type> _readerTypes = new();

        public ContentManager(IServiceProvider serviceProvider) : this(serviceProvider, "") { }
        public ContentManager(IServiceProvider serviceProvider, string rootDirectory)
        {
            ServiceProvider = serviceProvider ?? throw new ArgumentNullException(nameof(serviceProvider));
            RootDirectory = rootDirectory;
        }

        public IServiceProvider ServiceProvider { get; }
        public string RootDirectory { get; set; }

        public virtual T Load<T>(string assetName)
        {
            string key = assetName.Replace('\\', '/');
            if (_loaded.TryGetValue(key, out var o)) return (T)o;
            string prev = ContentReader.CurrentAsset; ContentReader.CurrentAsset = key;
            T r; try { r = ReadAsset<T>(key); } finally { ContentReader.CurrentAsset = prev; }
            _loaded[key] = r;
            return r;
        }

        protected T ReadAsset<T>(string assetName)
        {
            string path = PathUtil.Resolve(Path.Combine(Pc.GameDirectory, (RootDirectory ?? "").Replace('\\', '/'), assetName + ".xnb"));
            if (!File.Exists(path)) throw new ContentLoadException($"content file not found: {assetName} ({path})");
            using var fs = File.OpenRead(path);
            var hdr = new byte[10];
            fs.Read(hdr, 0, 10);
            if (hdr[0] != 'X' || hdr[1] != 'N' || hdr[2] != 'B') throw new ContentLoadException("bad XNB header: " + assetName);
            if ((hdr[5] & 0x80) != 0) throw new ContentLoadException("compressed XNB not supported: " + assetName);
            using var cr = new ContentReader(this, fs, assetName);
            return (T)cr.ReadAsset<T>();
        }

        internal static ContentTypeReader CreateReader(string name)
        {
            lock (_readerTypes)
            {
                if (!_readerTypes.TryGetValue(name, out var t))
                {
                    t = Type.GetType(name, false);
                    if (t == null)
                    {
                        string bare = name.Split(',')[0].Trim();
                        t = typeof(ContentManager).Assembly.GetType(bare, false);
                        if (t == null)
                            foreach (var a in AppDomain.CurrentDomain.GetAssemblies())
                                if ((t = a.GetType(bare, false)) != null) break;
                    }
                    if (t == null) throw new ContentLoadException("unknown content type reader: " + name);
                    _readerTypes[name] = t;
                }
                return (ContentTypeReader)Activator.CreateInstance(t, true);
            }
        }

        public virtual void Unload() { foreach (var v in _loaded.Values) (v as IDisposable)?.Dispose(); _loaded.Clear(); }
        public void Dispose() { Unload(); }
    }

    internal sealed class SoundEffectReader : ContentTypeReader<SoundEffect>
    {
        protected internal override SoundEffect Read(ContentReader input, SoundEffect existing)
        {
            var fx = SoundEffect.FromXnb(input);
            fx.Name = input.AssetName;
            return fx;
        }
    }
}

namespace Microsoft.Xna.Framework.PcPort
{
    /// Case-insensitive path resolution for case-sensitive filesystems (the Zune content was authored on Windows).
    public static class PathUtil
    {
        public static string Resolve(string path)
        {
            path = path.Replace('\\', '/');
            if (File.Exists(path) || Directory.Exists(path) || OperatingSystem.IsWindows()) return path;
            string root = Path.IsPathRooted(path) ? "/" : ".";
            string cur = root;
            foreach (var part in path.Split('/', StringSplitOptions.RemoveEmptyEntries))
            {
                string next = Path.Combine(cur, part);
                if (!File.Exists(next) && !Directory.Exists(next) && Directory.Exists(cur))
                {
                    foreach (var e in Directory.EnumerateFileSystemEntries(cur))
                        if (string.Equals(Path.GetFileName(e), part, StringComparison.OrdinalIgnoreCase)) { next = e; break; }
                }
                cur = next;
            }
            return cur;
        }
    }
}
