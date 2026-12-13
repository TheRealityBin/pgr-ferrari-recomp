// XNA 3.1-compatible math types. Field names/layout match XNA because Microsoft.Xna.Zune reads fields directly.
using System;
using System.Runtime.InteropServices;

namespace Microsoft.Xna.Framework
{
    public enum PlayerIndex { One, Two, Three, Four }
    public enum PlaneIntersectionType { Front, Back, Intersecting }
    public enum ContainmentType { Disjoint, Contains, Intersects }

    public static class MathHelper
    {
        public const float E = (float)Math.E;
        public const float Pi = (float)Math.PI;
        public const float TwoPi = (float)(Math.PI * 2);
        public const float PiOver2 = (float)(Math.PI / 2);
        public const float PiOver4 = (float)(Math.PI / 4);
        public static float Clamp(float v, float min, float max) => v > max ? max : (v < min ? min : v);
        public static float Lerp(float a, float b, float t) => a + (b - a) * t;
        public static float Max(float a, float b) => a > b ? a : b;
        public static float Min(float a, float b) => a < b ? a : b;
        public static float ToRadians(float d) => d * (Pi / 180f);
        public static float ToDegrees(float r) => r * (180f / Pi);
        public static float Distance(float a, float b) => Math.Abs(a - b);
        public static float WrapAngle(float a)
        {
            a = (float)Math.IEEERemainder(a, Math.PI * 2);
            if (a <= -Pi) a += TwoPi; else if (a > Pi) a -= TwoPi;
            return a;
        }
        public static float SmoothStep(float a, float b, float t) { t = Clamp(t, 0, 1); return Lerp(a, b, t * t * (3 - 2 * t)); }
    }

    [Serializable, StructLayout(LayoutKind.Sequential)]
    public struct Point : IEquatable<Point>
    {
        public int X, Y;
        public Point(int x, int y) { X = x; Y = y; }
        public static Point Zero => new Point();
        public bool Equals(Point o) => X == o.X && Y == o.Y;
        public override bool Equals(object o) => o is Point p && Equals(p);
        public override int GetHashCode() => X ^ (Y << 16);
        public static bool operator ==(Point a, Point b) => a.Equals(b);
        public static bool operator !=(Point a, Point b) => !a.Equals(b);
        public override string ToString() => $"{{X:{X} Y:{Y}}}";
    }

    [Serializable, StructLayout(LayoutKind.Sequential)]
    public struct Rectangle : IEquatable<Rectangle>
    {
        public int X, Y, Width, Height;
        public Rectangle(int x, int y, int w, int h) { X = x; Y = y; Width = w; Height = h; }
        public static Rectangle Empty => new Rectangle();
        public int Left => X;
        public int Right => X + Width;
        public int Top => Y;
        public int Bottom => Y + Height;
        public Point Location { get => new Point(X, Y); set { X = value.X; Y = value.Y; } }
        public Point Center => new Point(X + Width / 2, Y + Height / 2);
        public bool IsEmpty => Width == 0 && Height == 0 && X == 0 && Y == 0;
        public bool Contains(int x, int y) => X <= x && x < X + Width && Y <= y && y < Y + Height;
        public bool Contains(Point p) => Contains(p.X, p.Y);
        public bool Contains(Rectangle r) => X <= r.X && r.X + r.Width <= X + Width && Y <= r.Y && r.Y + r.Height <= Y + Height;
        public bool Intersects(Rectangle r) => r.X < X + Width && X < r.X + r.Width && r.Y < Y + Height && Y < r.Y + r.Height;
        public void Offset(int dx, int dy) { X += dx; Y += dy; }
        public void Offset(Point p) { X += p.X; Y += p.Y; }
        public void Inflate(int h, int v) { X -= h; Y -= v; Width += h * 2; Height += v * 2; }
        public bool Equals(Rectangle o) => X == o.X && Y == o.Y && Width == o.Width && Height == o.Height;
        public override bool Equals(object o) => o is Rectangle r && Equals(r);
        public override int GetHashCode() => X ^ Y ^ Width ^ Height;
        public static bool operator ==(Rectangle a, Rectangle b) => a.Equals(b);
        public static bool operator !=(Rectangle a, Rectangle b) => !a.Equals(b);
        public override string ToString() => $"{{X:{X} Y:{Y} Width:{Width} Height:{Height}}}";
    }

    [Serializable, StructLayout(LayoutKind.Sequential)]
    public struct Vector2 : IEquatable<Vector2>
    {
        public float X, Y;
        public Vector2(float x, float y) { X = x; Y = y; }
        public Vector2(float v) { X = Y = v; }
        public static Vector2 Zero => new Vector2();
        public static Vector2 One => new Vector2(1, 1);
        public static Vector2 UnitX => new Vector2(1, 0);
        public static Vector2 UnitY => new Vector2(0, 1);
        public float Length() => (float)Math.Sqrt(X * X + Y * Y);
        public float LengthSquared() => X * X + Y * Y;
        public void Normalize() { float l = Length(); if (l > 0) { float i = 1f / l; X *= i; Y *= i; } }
        public static Vector2 Normalize(Vector2 v) { v.Normalize(); return v; }
        public static float Dot(Vector2 a, Vector2 b) => a.X * b.X + a.Y * b.Y;
        public static void Dot(ref Vector2 a, ref Vector2 b, out float r) { r = a.X * b.X + a.Y * b.Y; }
        public static float Distance(Vector2 a, Vector2 b) => (a - b).Length();
        public static float DistanceSquared(Vector2 a, Vector2 b) => (a - b).LengthSquared();
        public static Vector2 Lerp(Vector2 a, Vector2 b, float t) => new Vector2(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t);
        public static Vector2 Min(Vector2 a, Vector2 b) => new Vector2(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y));
        public static Vector2 Max(Vector2 a, Vector2 b) => new Vector2(Math.Max(a.X, b.X), Math.Max(a.Y, b.Y));
        public static Vector2 Transform(Vector2 p, Matrix m) { Transform(ref p, ref m, out var r); return r; }
        public static void Transform(ref Vector2 p, ref Matrix m, out Vector2 r)
        {
            float x = p.X * m.M11 + p.Y * m.M21 + m.M41;
            float y = p.X * m.M12 + p.Y * m.M22 + m.M42;
            r = new Vector2(x, y);
        }
        public static Vector2 operator +(Vector2 a, Vector2 b) => new Vector2(a.X + b.X, a.Y + b.Y);
        public static Vector2 operator -(Vector2 a, Vector2 b) => new Vector2(a.X - b.X, a.Y - b.Y);
        public static Vector2 operator -(Vector2 a) => new Vector2(-a.X, -a.Y);
        public static Vector2 operator *(Vector2 a, float s) => new Vector2(a.X * s, a.Y * s);
        public static Vector2 operator *(float s, Vector2 a) => new Vector2(a.X * s, a.Y * s);
        public static Vector2 operator *(Vector2 a, Vector2 b) => new Vector2(a.X * b.X, a.Y * b.Y);
        public static Vector2 operator /(Vector2 a, float s) => new Vector2(a.X / s, a.Y / s);
        public static Vector2 operator /(Vector2 a, Vector2 b) => new Vector2(a.X / b.X, a.Y / b.Y);
        public static bool operator ==(Vector2 a, Vector2 b) => a.X == b.X && a.Y == b.Y;
        public static bool operator !=(Vector2 a, Vector2 b) => !(a == b);
        public bool Equals(Vector2 o) => this == o;
        public override bool Equals(object o) => o is Vector2 v && this == v;
        public override int GetHashCode() => X.GetHashCode() ^ Y.GetHashCode();
        public override string ToString() => $"{{X:{X} Y:{Y}}}";
    }

    [Serializable, StructLayout(LayoutKind.Sequential)]
    public struct Vector3 : IEquatable<Vector3>
    {
        public float X, Y, Z;
        public Vector3(float x, float y, float z) { X = x; Y = y; Z = z; }
        public Vector3(float v) { X = Y = Z = v; }
        public Vector3(Vector2 v, float z) { X = v.X; Y = v.Y; Z = z; }
        public static Vector3 Zero => new Vector3();
        public static Vector3 One => new Vector3(1, 1, 1);
        public static Vector3 UnitX => new Vector3(1, 0, 0);
        public static Vector3 UnitY => new Vector3(0, 1, 0);
        public static Vector3 UnitZ => new Vector3(0, 0, 1);
        public static Vector3 Up => new Vector3(0, 1, 0);
        public static Vector3 Down => new Vector3(0, -1, 0);
        public static Vector3 Right => new Vector3(1, 0, 0);
        public static Vector3 Left => new Vector3(-1, 0, 0);
        public static Vector3 Forward => new Vector3(0, 0, -1);
        public static Vector3 Backward => new Vector3(0, 0, 1);
        public float Length() => (float)Math.Sqrt(X * X + Y * Y + Z * Z);
        public float LengthSquared() => X * X + Y * Y + Z * Z;
        public void Normalize() { float l = Length(); if (l > 0) { float i = 1f / l; X *= i; Y *= i; Z *= i; } }
        public static Vector3 Normalize(Vector3 v) { v.Normalize(); return v; }
        public static float Dot(Vector3 a, Vector3 b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;
        public static Vector3 Cross(Vector3 a, Vector3 b) => new Vector3(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);
        public static float Distance(Vector3 a, Vector3 b) => (a - b).Length();
        public static float DistanceSquared(Vector3 a, Vector3 b) => (a - b).LengthSquared();
        public static Vector3 Lerp(Vector3 a, Vector3 b, float t) => a + (b - a) * t;
        public static Vector3 Min(Vector3 a, Vector3 b) => new Vector3(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Min(a.Z, b.Z));
        public static Vector3 Max(Vector3 a, Vector3 b) => new Vector3(Math.Max(a.X, b.X), Math.Max(a.Y, b.Y), Math.Max(a.Z, b.Z));
        public static Vector3 Transform(Vector3 p, Matrix m) => new Vector3(
            p.X * m.M11 + p.Y * m.M21 + p.Z * m.M31 + m.M41,
            p.X * m.M12 + p.Y * m.M22 + p.Z * m.M32 + m.M42,
            p.X * m.M13 + p.Y * m.M23 + p.Z * m.M33 + m.M43);
        public static Vector3 TransformNormal(Vector3 n, Matrix m) => new Vector3(
            n.X * m.M11 + n.Y * m.M21 + n.Z * m.M31,
            n.X * m.M12 + n.Y * m.M22 + n.Z * m.M32,
            n.X * m.M13 + n.Y * m.M23 + n.Z * m.M33);
        public static Vector3 operator +(Vector3 a, Vector3 b) => new Vector3(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
        public static Vector3 operator -(Vector3 a, Vector3 b) => new Vector3(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
        public static Vector3 operator -(Vector3 a) => new Vector3(-a.X, -a.Y, -a.Z);
        public static Vector3 operator *(Vector3 a, float s) => new Vector3(a.X * s, a.Y * s, a.Z * s);
        public static Vector3 operator *(float s, Vector3 a) => new Vector3(a.X * s, a.Y * s, a.Z * s);
        public static Vector3 operator *(Vector3 a, Vector3 b) => new Vector3(a.X * b.X, a.Y * b.Y, a.Z * b.Z);
        public static Vector3 operator /(Vector3 a, float s) { float i = 1f / s; return new Vector3(a.X * i, a.Y * i, a.Z * i); }
        public static Vector3 operator /(Vector3 a, Vector3 b) => new Vector3(a.X / b.X, a.Y / b.Y, a.Z / b.Z);
        public static bool operator ==(Vector3 a, Vector3 b) => a.X == b.X && a.Y == b.Y && a.Z == b.Z;
        public static bool operator !=(Vector3 a, Vector3 b) => !(a == b);
        public bool Equals(Vector3 o) => this == o;
        public override bool Equals(object o) => o is Vector3 v && this == v;
        public override int GetHashCode() => X.GetHashCode() ^ Y.GetHashCode() ^ Z.GetHashCode();
        public override string ToString() => $"{{X:{X} Y:{Y} Z:{Z}}}";
    }

    [Serializable, StructLayout(LayoutKind.Sequential)]
    public struct Vector4 : IEquatable<Vector4>
    {
        public float X, Y, Z, W;
        public Vector4(float x, float y, float z, float w) { X = x; Y = y; Z = z; W = w; }
        public Vector4(Vector3 v, float w) { X = v.X; Y = v.Y; Z = v.Z; W = w; }
        public Vector4(float v) { X = Y = Z = W = v; }
        public static Vector4 Zero => new Vector4();
        public static Vector4 One => new Vector4(1, 1, 1, 1);
        public float Length() => (float)Math.Sqrt(X * X + Y * Y + Z * Z + W * W);
        public float LengthSquared() => X * X + Y * Y + Z * Z + W * W;
        public static Vector4 operator +(Vector4 a, Vector4 b) => new Vector4(a.X + b.X, a.Y + b.Y, a.Z + b.Z, a.W + b.W);
        public static Vector4 operator -(Vector4 a, Vector4 b) => new Vector4(a.X - b.X, a.Y - b.Y, a.Z - b.Z, a.W - b.W);
        public static Vector4 operator *(Vector4 a, float s) => new Vector4(a.X * s, a.Y * s, a.Z * s, a.W * s);
        public static Vector4 operator *(float s, Vector4 a) => a * s;
        public static bool operator ==(Vector4 a, Vector4 b) => a.X == b.X && a.Y == b.Y && a.Z == b.Z && a.W == b.W;
        public static bool operator !=(Vector4 a, Vector4 b) => !(a == b);
        public static Vector4 Lerp(Vector4 a, Vector4 b, float t) => a + (b - a) * t;
        public bool Equals(Vector4 o) => this == o;
        public override bool Equals(object o) => o is Vector4 v && this == v;
        public override int GetHashCode() => X.GetHashCode() ^ Y.GetHashCode() ^ Z.GetHashCode() ^ W.GetHashCode();
        public override string ToString() => $"{{X:{X} Y:{Y} Z:{Z} W:{W}}}";
    }

    [Serializable, StructLayout(LayoutKind.Sequential)]
    public struct Quaternion : IEquatable<Quaternion>
    {
        public float X, Y, Z, W;
        public Quaternion(float x, float y, float z, float w) { X = x; Y = y; Z = z; W = w; }
        public Quaternion(Vector3 v, float w) { X = v.X; Y = v.Y; Z = v.Z; W = w; }
        public static Quaternion Identity => new Quaternion(0, 0, 0, 1);
        public float Length() => (float)Math.Sqrt(X * X + Y * Y + Z * Z + W * W);
        public float LengthSquared() => X * X + Y * Y + Z * Z + W * W;
        public void Normalize() { float l = Length(); if (l > 0) { float i = 1f / l; X *= i; Y *= i; Z *= i; W *= i; } }
        public static Quaternion Normalize(Quaternion q) { q.Normalize(); return q; }
        public static Quaternion CreateFromAxisAngle(Vector3 a, float ang)
        {
            float h = ang * 0.5f, s = (float)Math.Sin(h);
            return new Quaternion(a.X * s, a.Y * s, a.Z * s, (float)Math.Cos(h));
        }
        public static Quaternion operator *(Quaternion a, Quaternion b) => new Quaternion(
            a.X * b.W + b.X * a.W + (a.Y * b.Z - a.Z * b.Y),
            a.Y * b.W + b.Y * a.W + (a.Z * b.X - a.X * b.Z),
            a.Z * b.W + b.Z * a.W + (a.X * b.Y - a.Y * b.X),
            a.W * b.W - (a.X * b.X + a.Y * b.Y + a.Z * b.Z));
        public static bool operator ==(Quaternion a, Quaternion b) => a.X == b.X && a.Y == b.Y && a.Z == b.Z && a.W == b.W;
        public static bool operator !=(Quaternion a, Quaternion b) => !(a == b);
        public bool Equals(Quaternion o) => this == o;
        public override bool Equals(object o) => o is Quaternion q && this == q;
        public override int GetHashCode() => X.GetHashCode() ^ Y.GetHashCode() ^ Z.GetHashCode() ^ W.GetHashCode();
        public override string ToString() => $"{{X:{X} Y:{Y} Z:{Z} W:{W}}}";
    }

    [Serializable, StructLayout(LayoutKind.Sequential)]
    public struct Matrix : IEquatable<Matrix>
    {
        public float M11, M12, M13, M14, M21, M22, M23, M24, M31, M32, M33, M34, M41, M42, M43, M44;
        public Matrix(float m11, float m12, float m13, float m14, float m21, float m22, float m23, float m24,
                      float m31, float m32, float m33, float m34, float m41, float m42, float m43, float m44)
        {
            M11 = m11; M12 = m12; M13 = m13; M14 = m14; M21 = m21; M22 = m22; M23 = m23; M24 = m24;
            M31 = m31; M32 = m32; M33 = m33; M34 = m34; M41 = m41; M42 = m42; M43 = m43; M44 = m44;
        }
        public static Matrix Identity => new Matrix(1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1);
        public Vector3 Translation { get => new Vector3(M41, M42, M43); set { M41 = value.X; M42 = value.Y; M43 = value.Z; } }
        public Vector3 Up { get => new Vector3(M21, M22, M23); set { M21 = value.X; M22 = value.Y; M23 = value.Z; } }
        public Vector3 Right { get => new Vector3(M11, M12, M13); set { M11 = value.X; M12 = value.Y; M13 = value.Z; } }
        public Vector3 Backward { get => new Vector3(M31, M32, M33); set { M31 = value.X; M32 = value.Y; M33 = value.Z; } }
        public Vector3 Forward { get => new Vector3(-M31, -M32, -M33); set { M31 = -value.X; M32 = -value.Y; M33 = -value.Z; } }
        public Vector3 Left { get => new Vector3(-M11, -M12, -M13); set { M11 = -value.X; M12 = -value.Y; M13 = -value.Z; } }
        public Vector3 Down { get => new Vector3(-M21, -M22, -M23); set { M21 = -value.X; M22 = -value.Y; M23 = -value.Z; } }

        public static Matrix CreateTranslation(float x, float y, float z) { var m = Identity; m.M41 = x; m.M42 = y; m.M43 = z; return m; }
        public static void CreateTranslation(float x, float y, float z, out Matrix r) { r = CreateTranslation(x, y, z); }
        public static Matrix CreateTranslation(Vector3 p) => CreateTranslation(p.X, p.Y, p.Z);
        public static Matrix CreateScale(float x, float y, float z) { var m = Identity; m.M11 = x; m.M22 = y; m.M33 = z; return m; }
        public static Matrix CreateScale(float s) => CreateScale(s, s, s);
        public static void CreateScale(float x, float y, float z, out Matrix r) { r = CreateScale(x, y, z); }
        public static Matrix CreateRotationX(float a) { float c = (float)Math.Cos(a), s = (float)Math.Sin(a); var m = Identity; m.M22 = c; m.M23 = s; m.M32 = -s; m.M33 = c; return m; }
        public static Matrix CreateRotationY(float a) { float c = (float)Math.Cos(a), s = (float)Math.Sin(a); var m = Identity; m.M11 = c; m.M13 = -s; m.M31 = s; m.M33 = c; return m; }
        public static Matrix CreateRotationZ(float a) { float c = (float)Math.Cos(a), s = (float)Math.Sin(a); var m = Identity; m.M11 = c; m.M12 = s; m.M21 = -s; m.M22 = c; return m; }
        public static void CreateRotationZ(float a, out Matrix r) { r = CreateRotationZ(a); }
        public static Matrix CreateOrthographicOffCenter(float l, float r, float b, float t, float n, float f)
        {
            var m = Identity;
            m.M11 = 2 / (r - l); m.M22 = 2 / (t - b); m.M33 = 1 / (n - f);
            m.M41 = (l + r) / (l - r); m.M42 = (t + b) / (b - t); m.M43 = n / (n - f);
            return m;
        }
        public static Matrix CreateFromQuaternion(Quaternion q)
        {
            float xx = q.X * q.X, yy = q.Y * q.Y, zz = q.Z * q.Z, xy = q.X * q.Y, zw = q.Z * q.W, zx = q.Z * q.X, yw = q.Y * q.W, yz = q.Y * q.Z, xw = q.X * q.W;
            return new Matrix(1 - 2 * (yy + zz), 2 * (xy + zw), 2 * (zx - yw), 0,
                              2 * (xy - zw), 1 - 2 * (zz + xx), 2 * (yz + xw), 0,
                              2 * (zx + yw), 2 * (yz - xw), 1 - 2 * (yy + xx), 0,
                              0, 0, 0, 1);
        }
        public static Matrix Multiply(Matrix a, Matrix b) { Multiply(ref a, ref b, out var r); return r; }
        public static void Multiply(ref Matrix a, ref Matrix b, out Matrix r)
        {
            r = new Matrix(
                a.M11 * b.M11 + a.M12 * b.M21 + a.M13 * b.M31 + a.M14 * b.M41,
                a.M11 * b.M12 + a.M12 * b.M22 + a.M13 * b.M32 + a.M14 * b.M42,
                a.M11 * b.M13 + a.M12 * b.M23 + a.M13 * b.M33 + a.M14 * b.M43,
                a.M11 * b.M14 + a.M12 * b.M24 + a.M13 * b.M34 + a.M14 * b.M44,
                a.M21 * b.M11 + a.M22 * b.M21 + a.M23 * b.M31 + a.M24 * b.M41,
                a.M21 * b.M12 + a.M22 * b.M22 + a.M23 * b.M32 + a.M24 * b.M42,
                a.M21 * b.M13 + a.M22 * b.M23 + a.M23 * b.M33 + a.M24 * b.M43,
                a.M21 * b.M14 + a.M22 * b.M24 + a.M23 * b.M34 + a.M24 * b.M44,
                a.M31 * b.M11 + a.M32 * b.M21 + a.M33 * b.M31 + a.M34 * b.M41,
                a.M31 * b.M12 + a.M32 * b.M22 + a.M33 * b.M32 + a.M34 * b.M42,
                a.M31 * b.M13 + a.M32 * b.M23 + a.M33 * b.M33 + a.M34 * b.M43,
                a.M31 * b.M14 + a.M32 * b.M24 + a.M33 * b.M34 + a.M34 * b.M44,
                a.M41 * b.M11 + a.M42 * b.M21 + a.M43 * b.M31 + a.M44 * b.M41,
                a.M41 * b.M12 + a.M42 * b.M22 + a.M43 * b.M32 + a.M44 * b.M42,
                a.M41 * b.M13 + a.M42 * b.M23 + a.M43 * b.M33 + a.M44 * b.M43,
                a.M41 * b.M14 + a.M42 * b.M24 + a.M43 * b.M34 + a.M44 * b.M44);
        }
        public static Matrix operator *(Matrix a, Matrix b) { Multiply(ref a, ref b, out var r); return r; }
        public static bool operator ==(Matrix a, Matrix b) => a.Equals(b);
        public static bool operator !=(Matrix a, Matrix b) => !a.Equals(b);
        public bool Equals(Matrix o) =>
            M11 == o.M11 && M12 == o.M12 && M13 == o.M13 && M14 == o.M14 && M21 == o.M21 && M22 == o.M22 && M23 == o.M23 && M24 == o.M24 &&
            M31 == o.M31 && M32 == o.M32 && M33 == o.M33 && M34 == o.M34 && M41 == o.M41 && M42 == o.M42 && M43 == o.M43 && M44 == o.M44;
        public override bool Equals(object o) => o is Matrix m && Equals(m);
        public override int GetHashCode() => M11.GetHashCode() ^ M22.GetHashCode() ^ M33.GetHashCode() ^ M41.GetHashCode() ^ M42.GetHashCode() ^ M43.GetHashCode();
    }

    [Serializable, StructLayout(LayoutKind.Sequential)]
    public struct Plane : IEquatable<Plane>
    {
        public Vector3 Normal; public float D;
        public Plane(Vector3 n, float d) { Normal = n; D = d; }
        public Plane(float a, float b, float c, float d) { Normal = new Vector3(a, b, c); D = d; }
        public float DotCoordinate(Vector3 v) => Vector3.Dot(Normal, v) + D;
        public bool Equals(Plane o) => Normal == o.Normal && D == o.D;
        public override bool Equals(object o) => o is Plane p && Equals(p);
        public override int GetHashCode() => Normal.GetHashCode() ^ D.GetHashCode();
        public static bool operator ==(Plane a, Plane b) => a.Equals(b);
        public static bool operator !=(Plane a, Plane b) => !a.Equals(b);
    }

    [Serializable, StructLayout(LayoutKind.Sequential)]
    public struct BoundingSphere : IEquatable<BoundingSphere>
    {
        public Vector3 Center; public float Radius;
        public BoundingSphere(Vector3 c, float r) { Center = c; Radius = r; }
        public PlaneIntersectionType Intersects(Plane p)
        {
            float d = Vector3.Dot(p.Normal, Center) + p.D;
            if (d > Radius) return PlaneIntersectionType.Front;
            if (d < -Radius) return PlaneIntersectionType.Back;
            return PlaneIntersectionType.Intersecting;
        }
        public bool Equals(BoundingSphere o) => Center == o.Center && Radius == o.Radius;
        public override bool Equals(object o) => o is BoundingSphere b && Equals(b);
        public override int GetHashCode() => Center.GetHashCode() ^ Radius.GetHashCode();
    }

    [Serializable, StructLayout(LayoutKind.Sequential)]
    public struct BoundingBox : IEquatable<BoundingBox>
    {
        public Vector3 Min, Max;
        public BoundingBox(Vector3 min, Vector3 max) { Min = min; Max = max; }
        public bool Equals(BoundingBox o) => Min == o.Min && Max == o.Max;
        public override bool Equals(object o) => o is BoundingBox b && Equals(b);
        public override int GetHashCode() => Min.GetHashCode() ^ Max.GetHashCode();
    }

    public class BoundingFrustum : IEquatable<BoundingFrustum>
    {
        Matrix _m; readonly Plane[] _p = new Plane[6];
        public BoundingFrustum(Matrix value) { Matrix = value; }
        public Matrix Matrix
        {
            get => _m;
            set
            {
                _m = value; var m = value;
                _p[0] = Norm(new Plane(-m.M13, -m.M23, -m.M33, -m.M43));                                       // near
                _p[1] = Norm(new Plane(m.M13 - m.M14, m.M23 - m.M24, m.M33 - m.M34, m.M43 - m.M44));          // far
                _p[2] = Norm(new Plane(-m.M14 - m.M11, -m.M24 - m.M21, -m.M34 - m.M31, -m.M44 - m.M41));      // left
                _p[3] = Norm(new Plane(m.M11 - m.M14, m.M21 - m.M24, m.M31 - m.M34, m.M41 - m.M44));          // right
                _p[4] = Norm(new Plane(m.M12 - m.M14, m.M22 - m.M24, m.M32 - m.M34, m.M42 - m.M44));          // top
                _p[5] = Norm(new Plane(-m.M14 - m.M12, -m.M24 - m.M22, -m.M34 - m.M32, -m.M44 - m.M42));      // bottom
            }
        }
        static Plane Norm(Plane p) { float l = p.Normal.Length(); return l > 0 ? new Plane(p.Normal / l, p.D / l) : p; }
        public PlaneIntersectionType Intersects(Plane plane)
        {
            // classify frustum corners against plane
            var c = GetCorners(); int front = 0, back = 0;
            foreach (var v in c) { float d = Vector3.Dot(plane.Normal, v) + plane.D; if (d > 0) front++; else back++; }
            return front == 8 ? PlaneIntersectionType.Front : back == 8 ? PlaneIntersectionType.Back : PlaneIntersectionType.Intersecting;
        }
        public ContainmentType Contains(BoundingSphere s)
        {
            bool inter = false;
            foreach (var p in _p) { float d = Vector3.Dot(p.Normal, s.Center) + p.D; if (d > s.Radius) return ContainmentType.Disjoint; if (d > -s.Radius) inter = true; }
            return inter ? ContainmentType.Intersects : ContainmentType.Contains;
        }
        public bool Intersects(BoundingSphere s) => Contains(s) != ContainmentType.Disjoint;
        public Vector3[] GetCorners()
        {
            var r = new Vector3[8]; int i = 0;
            int[][] tri = { new[] { 0, 2, 4 }, new[] { 0, 3, 4 }, new[] { 0, 3, 5 }, new[] { 0, 2, 5 }, new[] { 1, 2, 4 }, new[] { 1, 3, 4 }, new[] { 1, 3, 5 }, new[] { 1, 2, 5 } };
            foreach (var t in tri) r[i++] = Intersect3(_p[t[0]], _p[t[1]], _p[t[2]]);
            return r;
        }
        static Vector3 Intersect3(Plane a, Plane b, Plane c)
        {
            var n1 = a.Normal; var n2 = b.Normal; var n3 = c.Normal;
            float det = Vector3.Dot(n1, Vector3.Cross(n2, n3));
            if (Math.Abs(det) < 1e-12f) return Vector3.Zero;
            return (Vector3.Cross(n2, n3) * -a.D + Vector3.Cross(n3, n1) * -b.D + Vector3.Cross(n1, n2) * -c.D) / det;
        }
        public bool Equals(BoundingFrustum o) => !(o is null) && _m == o._m;
        public override bool Equals(object o) => o is BoundingFrustum f && Equals(f);
        public override int GetHashCode() => _m.GetHashCode();
        public static bool operator ==(BoundingFrustum a, BoundingFrustum b) => a is null ? b is null : a.Equals(b);
        public static bool operator !=(BoundingFrustum a, BoundingFrustum b) => !(a == b);
    }
}
