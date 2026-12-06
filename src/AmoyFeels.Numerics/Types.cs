// AmoyFeels.Numerics — the engine's OWN math vocabulary.
//
// THE BOUNDARY LAW (docs/customer/NO-BRUTAL.md): customer code speaks
// AmoyFeels.Numerics and never names Brutal. These types mirror the Brutal
// layouts exactly (float fields in the same order), so raw byte casts to GPU
// memory stay valid, and implicit conversions both ways let engine internals
// cross the seam at near-zero cost. The conversion operators are ENGINE
// PLUMBING: a consumer cannot invoke them because naming the Brutal side
// requires an assembly that never flows to them (PrivateAssets="compile").
//
// float4x4 math delegates to Brutal's implementations inside method bodies —
// identical conventions (row-vector, v * M) by construction; the bodies are
// invisible to consumers (only signatures bind at their compile time).
using System.Globalization;
using System.Runtime.InteropServices;

namespace AmoyFeels.Numerics;

/// <summary>A 2D point/vector: two floats. Mutable value type, layout-compatible with Brutal's.</summary>
[StructLayout(LayoutKind.Sequential)]
public struct float2 : IEquatable<float2>
{
    public float X;
    public float Y;

    public float2(float x, float y) { X = x; Y = y; }
    public float2(float v) { X = v; Y = v; }

    public static float2 Zero => new(0f, 0f);
    public static float2 One => new(1f, 1f);

    public static float2 operator +(float2 a, float2 b) => new(a.X + b.X, a.Y + b.Y);
    public static float2 operator -(float2 a, float2 b) => new(a.X - b.X, a.Y - b.Y);
    public static float2 operator *(float2 a, float2 b) => new(a.X * b.X, a.Y * b.Y);
    public static float2 operator /(float2 a, float2 b) => new(a.X / b.X, a.Y / b.Y);
    public static float2 operator *(float2 a, float s) => new(a.X * s, a.Y * s);
    public static float2 operator *(float s, float2 a) => new(a.X * s, a.Y * s);
    public static float2 operator /(float2 a, float s) => new(a.X / s, a.Y / s);
    public static float2 operator -(float2 a) => new(-a.X, -a.Y);
    public static bool operator ==(float2 a, float2 b) => a.X == b.X && a.Y == b.Y;
    public static bool operator !=(float2 a, float2 b) => !(a == b);

    /// <summary>Component-wise clamp.</summary>
    public static float2 Clamp(float2 v, float2 min, float2 max)
        => new(Math.Clamp(v.X, min.X, max.X), Math.Clamp(v.Y, min.Y, max.Y));

    public bool Equals(float2 other) => this == other;
    public override bool Equals(object? obj) => obj is float2 v && this == v;
    public override int GetHashCode() => HashCode.Combine(X, Y);
    public override string ToString() => FormattableString.Invariant($"({X}, {Y})");

    // ENGINE PLUMBING — see file header; invisible to consumers without the Brutal assembly.
    public static implicit operator float2(Brutal.Numerics.float2 v) => new(v.X, v.Y);
    public static implicit operator Brutal.Numerics.float2(float2 v) => new(v.X, v.Y);
}

/// <summary>A 3D point/vector: three floats. Mutable value type, layout-compatible with Brutal's.</summary>
[StructLayout(LayoutKind.Sequential)]
public struct float3 : IEquatable<float3>
{
    public float X;
    public float Y;
    public float Z;

    public float3(float x, float y, float z) { X = x; Y = y; Z = z; }
    public float3(float v) { X = v; Y = v; Z = v; }
    public float3(float2 xy, float z) { X = xy.X; Y = xy.Y; Z = z; }

    public static float3 Zero => new(0f, 0f, 0f);
    public static float3 One => new(1f, 1f, 1f);

    public static float3 operator +(float3 a, float3 b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
    public static float3 operator -(float3 a, float3 b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
    public static float3 operator *(float3 a, float3 b) => new(a.X * b.X, a.Y * b.Y, a.Z * b.Z);
    public static float3 operator /(float3 a, float3 b) => new(a.X / b.X, a.Y / b.Y, a.Z / b.Z);
    public static float3 operator *(float3 a, float s) => new(a.X * s, a.Y * s, a.Z * s);
    public static float3 operator *(float s, float3 a) => new(a.X * s, a.Y * s, a.Z * s);
    public static float3 operator /(float3 a, float s) => new(a.X / s, a.Y / s, a.Z / s);
    public static float3 operator -(float3 a) => new(-a.X, -a.Y, -a.Z);
    public static bool operator ==(float3 a, float3 b) => a.X == b.X && a.Y == b.Y && a.Z == b.Z;
    public static bool operator !=(float3 a, float3 b) => !(a == b);

    public static float Dot(float3 a, float3 b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;

    /// <summary>Right-handed cross product.</summary>
    public static float3 Cross(float3 a, float3 b)
        => new(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);

    /// <summary>Normalised, or zero when too short to normalise.</summary>
    public static float3 NormalizeOrZero(float3 v) => Brutal.Numerics.float3.NormalizeOrZero(v);

    /// <summary>Transforms a point by a matrix (row-vector convention: v' = v * M).</summary>
    public static float3 Transform(float3 position, float4x4 matrix) => Brutal.Numerics.float3.Transform(position, matrix);

    public float2 XY => new(X, Y);

    public bool Equals(float3 other) => this == other;
    public override bool Equals(object? obj) => obj is float3 v && this == v;
    public override int GetHashCode() => HashCode.Combine(X, Y, Z);
    public override string ToString() => FormattableString.Invariant($"({X}, {Y}, {Z})");

    public static implicit operator float3(Brutal.Numerics.float3 v) => new(v.X, v.Y, v.Z);
    public static implicit operator Brutal.Numerics.float3(float3 v) => new(v.X, v.Y, v.Z);
}

/// <summary>A 4D vector: four floats (also the engine's straight-alpha RGBA colour carrier).
/// Mutable value type, layout-compatible with Brutal's.</summary>
[StructLayout(LayoutKind.Sequential)]
public struct float4 : IEquatable<float4>
{
    public float X;
    public float Y;
    public float Z;
    public float W;

    public float4(float x, float y, float z, float w) { X = x; Y = y; Z = z; W = w; }
    public float4(float v) { X = v; Y = v; Z = v; W = v; }
    public float4(float3 xyz, float w) { X = xyz.X; Y = xyz.Y; Z = xyz.Z; W = w; }

    public static float4 Zero => new(0f, 0f, 0f, 0f);
    public static float4 One => new(1f, 1f, 1f, 1f);

    public static float4 operator +(float4 a, float4 b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z, a.W + b.W);
    public static float4 operator -(float4 a, float4 b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z, a.W - b.W);
    public static float4 operator *(float4 a, float4 b) => new(a.X * b.X, a.Y * b.Y, a.Z * b.Z, a.W * b.W);
    public static float4 operator /(float4 a, float4 b) => new(a.X / b.X, a.Y / b.Y, a.Z / b.Z, a.W / b.W);
    public static float4 operator *(float4 a, float s) => new(a.X * s, a.Y * s, a.Z * s, a.W * s);
    public static float4 operator *(float s, float4 a) => new(a.X * s, a.Y * s, a.Z * s, a.W * s);
    public static float4 operator /(float4 a, float s) => new(a.X / s, a.Y / s, a.Z / s, a.W / s);
    public static float4 operator -(float4 a) => new(-a.X, -a.Y, -a.Z, -a.W);
    public static bool operator ==(float4 a, float4 b) => a.X == b.X && a.Y == b.Y && a.Z == b.Z && a.W == b.W;
    public static bool operator !=(float4 a, float4 b) => !(a == b);

    public static float Dot(float4 a, float4 b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z + a.W * b.W;

    /// <summary>Transforms a vector by a matrix (row-vector convention: v' = v * M).</summary>
    public static float4 Transform(float4 vector, float4x4 matrix) => Brutal.Numerics.float4.Transform(vector, matrix);

    public float3 XYZ => new(X, Y, Z);

    public bool Equals(float4 other) => this == other;
    public override bool Equals(object? obj) => obj is float4 v && this == v;
    public override int GetHashCode() => HashCode.Combine(X, Y, Z, W);
    public override string ToString() => FormattableString.Invariant($"({X}, {Y}, {Z}, {W})");

    public static implicit operator float4(Brutal.Numerics.float4 v) => new(v.X, v.Y, v.Z, v.W);
    public static implicit operator Brutal.Numerics.float4(float4 v) => new(v.X, v.Y, v.Z, v.W);
}

/// <summary>An integer 2D point (grid cells, pixel sizes). Mutable value type, layout-compatible with Brutal's.</summary>
[StructLayout(LayoutKind.Sequential)]
public struct int2 : IEquatable<int2>
{
    public int X;
    public int Y;

    public int2(int x, int y) { X = x; Y = y; }
    public int2(int v) { X = v; Y = v; }

    public static int2 Zero => new(0, 0);

    public static int2 operator +(int2 a, int2 b) => new(a.X + b.X, a.Y + b.Y);
    public static int2 operator -(int2 a, int2 b) => new(a.X - b.X, a.Y - b.Y);
    public static bool operator ==(int2 a, int2 b) => a.X == b.X && a.Y == b.Y;
    public static bool operator !=(int2 a, int2 b) => !(a == b);

    public bool Equals(int2 other) => this == other;
    public override bool Equals(object? obj) => obj is int2 v && this == v;
    public override int GetHashCode() => HashCode.Combine(X, Y);
    public override string ToString() => FormattableString.Invariant($"({X}, {Y})");

    public static implicit operator int2(Brutal.Numerics.int2 v) => new(v.X, v.Y);
    public static implicit operator Brutal.Numerics.int2(int2 v) => new(v.X, v.Y);
}

/// <summary>
/// A 4x4 matrix in ROW-VECTOR convention (v' = v * M), 16 row-major floats —
/// byte-identical to the Brutal layout so raw uploads to the GPU stay valid.
/// The math delegates to Brutal's implementations inside the bodies (identical
/// conventions by construction); only clean AmoyFeels signatures bind for
/// consumers.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public struct float4x4 : IEquatable<float4x4>
{
    public float M11, M12, M13, M14;
    public float M21, M22, M23, M24;
    public float M31, M32, M33, M34;
    public float M41, M42, M43, M44;

    public float4x4(
        float m11, float m12, float m13, float m14,
        float m21, float m22, float m23, float m24,
        float m31, float m32, float m33, float m34,
        float m41, float m42, float m43, float m44)
    {
        M11 = m11; M12 = m12; M13 = m13; M14 = m14;
        M21 = m21; M22 = m22; M23 = m23; M24 = m24;
        M31 = m31; M32 = m32; M33 = m33; M34 = m34;
        M41 = m41; M42 = m42; M43 = m43; M44 = m44;
    }

    public static float4x4 Identity => FromBrutal(Brutal.Numerics.float4x4.Identity);

    /// <summary>Row 1 (M11..M14) — the matrix rows double as basis vectors (row-vector convention).</summary>
    public float4 X
    {
        get => new(M11, M12, M13, M14);
        set { M11 = value.X; M12 = value.Y; M13 = value.Z; M14 = value.W; }
    }

    /// <summary>Row 2 (M21..M24).</summary>
    public float4 Y
    {
        get => new(M21, M22, M23, M24);
        set { M21 = value.X; M22 = value.Y; M23 = value.Z; M24 = value.W; }
    }

    /// <summary>Row 3 (M31..M34).</summary>
    public float4 Z
    {
        get => new(M31, M32, M33, M34);
        set { M31 = value.X; M32 = value.Y; M33 = value.Z; M34 = value.W; }
    }

    /// <summary>The translation part (row 4's XYZ in the row-vector convention).</summary>
    public float3 Translation
    {
        get => new(M41, M42, M43);
        set { M41 = value.X; M42 = value.Y; M43 = value.Z; }
    }

    /// <summary>Row 4 (M41..M44).</summary>
    public float4 W
    {
        get => new(M41, M42, M43, M44);
        set { M41 = value.X; M42 = value.Y; M43 = value.Z; M44 = value.W; }
    }

    public static float4x4 operator *(float4x4 a, float4x4 b) => FromBrutal(ToBrutal(a) * ToBrutal(b));

    public static float4x4 CreateScale(float x, float y, float z) => FromBrutal(Brutal.Numerics.float4x4.CreateScale(x, y, z));
    public static float4x4 CreateScale(float scale) => FromBrutal(Brutal.Numerics.float4x4.CreateScale(scale));
    public static float4x4 CreateScale(float3 scale) => FromBrutal(Brutal.Numerics.float4x4.CreateScale(scale));
    public static float4x4 CreateTranslation(float x, float y, float z) => FromBrutal(Brutal.Numerics.float4x4.CreateTranslation(x, y, z));
    public static float4x4 CreateTranslation(float3 position) => FromBrutal(Brutal.Numerics.float4x4.CreateTranslation(position));
    public static float4x4 CreateLookAt(float3 camera, float3 target, float3 up)
        => FromBrutal(Brutal.Numerics.float4x4.CreateLookAt(camera, target, up));
    public static float4x4 CreatePerspectiveFieldOfView(float fieldOfView, float aspectRatio, float nearPlane, float farPlane)
        => FromBrutal(Brutal.Numerics.float4x4.CreatePerspectiveFieldOfView(fieldOfView, aspectRatio, nearPlane, farPlane));
    public static float4x4 CreateOrthographicOffCenter(float left, float right, float bottom, float top, float zNearPlane, float zFarPlane)
        => FromBrutal(Brutal.Numerics.float4x4.CreateOrthographicOffCenter(left, right, bottom, top, zNearPlane, zFarPlane));

    public static bool operator ==(float4x4 a, float4x4 b) => ToBrutal(a).Equals(ToBrutal(b));
    public static bool operator !=(float4x4 a, float4x4 b) => !(a == b);

    public bool Equals(float4x4 other) => this == other;
    public override bool Equals(object? obj) => obj is float4x4 m && this == m;
    public override int GetHashCode() => HashCode.Combine(M11, M22, M33, M44);

    // Row-X/Y/Z/W copy keeps the byte layout identical to Brutal's (rows as float4).
    private static float4x4 FromBrutal(Brutal.Numerics.float4x4 m)
        => new(
            m.X.X, m.X.Y, m.X.Z, m.X.W,
            m.Y.X, m.Y.Y, m.Y.Z, m.Y.W,
            m.Z.X, m.Z.Y, m.Z.Z, m.Z.W,
            m.W.X, m.W.Y, m.W.Z, m.W.W);

    private static Brutal.Numerics.float4x4 ToBrutal(float4x4 m)
        => new(m.M11, m.M12, m.M13, m.M14,
               m.M21, m.M22, m.M23, m.M24,
               m.M31, m.M32, m.M33, m.M34,
               m.M41, m.M42, m.M43, m.M44);

    public static implicit operator float4x4(Brutal.Numerics.float4x4 m) => FromBrutal(m);
    public static implicit operator Brutal.Numerics.float4x4(float4x4 m) => ToBrutal(m);
}
