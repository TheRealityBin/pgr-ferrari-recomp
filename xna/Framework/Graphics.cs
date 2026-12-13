// XNA 3.1 Graphics types the Zune game touches. Rendering itself goes through Microsoft.Xna.Zune -> ZDK shim.
using System;
using System.Runtime.InteropServices;

namespace Microsoft.Xna.Framework.Graphics
{
    public enum SpriteBlendMode { None, AlphaBlend, Additive }
    [Flags] public enum SpriteEffects { None = 0, FlipHorizontally = 1, FlipVertically = 2 }
    public enum SpriteSortMode { Deferred, Immediate, Texture, BackToFront, FrontToBack }
    public enum SaveStateMode { None, SaveState }
    public enum SetDataOptions { None, Discard, NoOverwrite }

    public class OutOfVideoMemoryException : Exception { public OutOfVideoMemoryException() : base("out of video memory") { } }

    /// XNA 3.1 Color: packed ARGB (A in the high byte).
    [Serializable, StructLayout(LayoutKind.Sequential)]
    public struct Color : IEquatable<Color>
    {
        uint _packed;
        public Color(byte r, byte g, byte b) : this(r, g, b, 255) { }
        public Color(byte r, byte g, byte b, byte a) { _packed = (uint)(a << 24 | r << 16 | g << 8 | b); }
        public Color(float r, float g, float b) : this(F(r), F(g), F(b), 255) { }
        public Color(float r, float g, float b, float a) : this(F(r), F(g), F(b), F(a)) { }
        public Color(Vector3 v) : this(v.X, v.Y, v.Z) { }
        public Color(Vector4 v) : this(v.X, v.Y, v.Z, v.W) { }
        public Color(Color c, byte a) { _packed = (c._packed & 0x00FFFFFF) | (uint)a << 24; }
        static byte F(float f) => (byte)Math.Clamp((int)Math.Round(f * 255f), 0, 255);

        public byte R { get => (byte)(_packed >> 16); set => _packed = (_packed & 0xFF00FFFF) | (uint)value << 16; }
        public byte G { get => (byte)(_packed >> 8); set => _packed = (_packed & 0xFFFF00FF) | (uint)value << 8; }
        public byte B { get => (byte)_packed; set => _packed = (_packed & 0xFFFFFF00) | value; }
        public byte A { get => (byte)(_packed >> 24); set => _packed = (_packed & 0x00FFFFFF) | (uint)value << 24; }
        public uint PackedValue { get => _packed; set => _packed = value; }
        public Vector3 ToVector3() => new Vector3(R / 255f, G / 255f, B / 255f);
        public Vector4 ToVector4() => new Vector4(R / 255f, G / 255f, B / 255f, A / 255f);
        public static Color Lerp(Color a, Color b, float t) => new Color(
            (byte)MathHelper.Lerp(a.R, b.R, t), (byte)MathHelper.Lerp(a.G, b.G, t), (byte)MathHelper.Lerp(a.B, b.B, t), (byte)MathHelper.Lerp(a.A, b.A, t));
        public static bool operator ==(Color a, Color b) => a._packed == b._packed;
        public static bool operator !=(Color a, Color b) => a._packed != b._packed;
        public bool Equals(Color o) => _packed == o._packed;
        public override bool Equals(object o) => o is Color c && c._packed == _packed;
        public override int GetHashCode() => (int)_packed;
        public override string ToString() => $"{{R:{R} G:{G} B:{B} A:{A}}}";

        static Color P(uint argb) => new Color { _packed = argb };
        public static Color TransparentBlack => P(0x00000000);
        public static Color TransparentWhite => P(0x00FFFFFF);
        public static Color Black => P(0xFF000000);
        public static Color White => P(0xFFFFFFFF);
        public static Color Red => P(0xFFFF0000);
        public static Color Green => P(0xFF008000);
        public static Color Blue => P(0xFF0000FF);
        public static Color Yellow => P(0xFFFFFF00);
        public static Color Gray => P(0xFF808080);
        public static Color DarkGray => P(0xFFA9A9A9);
        public static Color LightGray => P(0xFFD3D3D3);
        public static Color Orange => P(0xFFFFA500);
        public static Color OrangeRed => P(0xFFFF4500);
        public static Color SteelBlue => P(0xFF4682B4);
        public static Color Wheat => P(0xFFF5DEB3);
        public static Color CornflowerBlue => P(0xFF6495ED);
    }

    public class GraphicsDevice : IDisposable { public void Dispose() { } }

    public abstract class GraphicsResource : IDisposable
    {
        public GraphicsDevice GraphicsDevice { get; protected set; }
        public bool IsDisposed { get; private set; }
        public string Name { get; set; }
        public object Tag { get; set; }
        public virtual void Dispose() { IsDisposed = true; }
    }

    public abstract class Texture : GraphicsResource { }

    public class Texture2D : Texture
    {
        public int Width { get; }
        public int Height { get; }
        public Texture2D(GraphicsDevice device, int width, int height) { GraphicsDevice = device; Width = width; Height = height; }
        public void SetData<T>(T[] data) where T : struct { }
        public void SetData<T>(int level, Rectangle? rect, T[] data, int start, int count, SetDataOptions options) where T : struct { }
    }

    /// Present only for type-compatibility with Microsoft.Xna.Zune (its XNA SpriteFont bridge); PGR draws with GlSpriteBatch.
    public class SpriteBatch : GraphicsResource
    {
        public SpriteBatch(GraphicsDevice device) { GraphicsDevice = device; }
        public void Begin() { }
        public void End() { }
        public void Draw(Texture2D texture, Vector2 position, Rectangle? source, Color color, float rotation, Vector2 origin, Vector2 scale, SpriteEffects effects, float layerDepth)
        { }
    }
}
