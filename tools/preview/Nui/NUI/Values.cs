using System;

// NUI's value types. On the TV each is a native DALi value behind a handle (with a finalizer); here they are plain
// mutable objects with the same members and NUI's Dispose pattern (nothing native to free). Views copy what they are
// given and hand out new objects, as NUI does.
namespace Tizen.NUI
{
    public enum DisposeTypes { Explicit = 0, Implicit = 1 }

    public class Vector2 : IDisposable
    {
        public Vector2() { }
        public Vector2(float x, float y) { X = x; Y = y; }
        public Vector2(Vector3 v) { X = v.X; Y = v.Y; }
        public Vector2(Vector4 v) { X = v.X; Y = v.Y; }
        public float X { get; set; }
        public float Y { get; set; }
        public float Width { get => X; set => X = value; }
        public float Height { get => Y; set => Y = value; }
        public static Vector2 Zero => new Vector2(0, 0);
        public static Vector2 One => new Vector2(1, 1);
        public float Length() => (float)Math.Sqrt(X * X + Y * Y);
        public float LengthSquared() => X * X + Y * Y;
        public void Dispose() { Dispose(DisposeTypes.Explicit); }
        protected virtual void Dispose(DisposeTypes type) { }
        public override bool Equals(object o) => o is Vector2 v && v.X == X && v.Y == Y;
        public override int GetHashCode() => HashCode.Combine(X, Y);
    }

    public class Vector3 : IDisposable
    {
        public Vector3() { }
        public Vector3(float x, float y, float z) { X = x; Y = y; Z = z; }
        public Vector3(Vector2 v) { X = v.X; Y = v.Y; }
        public Vector3(Vector4 v) { X = v.X; Y = v.Y; Z = v.Z; }
        public float X { get; set; }
        public float Y { get; set; }
        public float Z { get; set; }
        public float Width { get => X; set => X = value; }
        public float Height { get => Y; set => Y = value; }
        public float Depth { get => Z; set => Z = value; }
        public float R { get => X; set => X = value; }
        public float G { get => Y; set => Y = value; }
        public float B { get => Z; set => Z = value; }
        public static Vector3 Zero => new Vector3(0, 0, 0);
        public static Vector3 One => new Vector3(1, 1, 1);
        public static Vector3 XAxis => new Vector3(1, 0, 0);
        public static Vector3 YAxis => new Vector3(0, 1, 0);
        public static Vector3 ZAxis => new Vector3(0, 0, 1);
        public float Length() => (float)Math.Sqrt(X * X + Y * Y + Z * Z);
        public float LengthSquared() => X * X + Y * Y + Z * Z;
        public void Normalize()
        {
            float l = Length();
            if (l > 0) { X /= l; Y /= l; Z /= l; }
        }
        public void Dispose() { Dispose(DisposeTypes.Explicit); }
        protected virtual void Dispose(DisposeTypes type) { }
        public override bool Equals(object o) => o is Vector3 v && v.X == X && v.Y == Y && v.Z == Z;
        public override int GetHashCode() => HashCode.Combine(X, Y, Z);
    }

    public class Vector4 : IDisposable
    {
        public Vector4() { }
        public Vector4(float x, float y, float z, float w) { X = x; Y = y; Z = z; W = w; }
        public float X { get; set; }
        public float Y { get; set; }
        public float Z { get; set; }
        public float W { get; set; }
        public float R { get => X; set => X = value; }
        public float G { get => Y; set => Y = value; }
        public float B { get => Z; set => Z = value; }
        public float A { get => W; set => W = value; }
        public void Dispose() { Dispose(DisposeTypes.Explicit); }
        protected virtual void Dispose(DisposeTypes type) { }
        public override bool Equals(object o) => o is Vector4 v && v.X == X && v.Y == Y && v.Z == Z && v.W == W;
        public override int GetHashCode() => HashCode.Combine(X, Y, Z, W);
    }

    /// <summary>A position in the parent; also the type of ParentOrigin and PivotPoint (fractions of the size).</summary>
    public class Position : IDisposable
    {
        public Position() { }
        public Position(float x, float y, float z) { X = x; Y = y; Z = z; }
        public Position(Position2D p) { X = p.X; Y = p.Y; }
        public float X { get; set; }
        public float Y { get; set; }
        public float Z { get; set; }
        public static Position Zero => new Position(0, 0, 0);
        public static Position One => new Position(1, 1, 1);
        public static Position ParentOriginTopLeft => ParentOrigin.TopLeft;
        public static Position ParentOriginCenter => ParentOrigin.Center;
        public static Position PivotPointTopLeft => PivotPoint.TopLeft;
        public static Position PivotPointCenter => PivotPoint.Center;
        public void Dispose() { Dispose(DisposeTypes.Explicit); }
        protected virtual void Dispose(DisposeTypes type) { }
        public override bool Equals(object o) => o is Position v && v.X == X && v.Y == Y && v.Z == Z;
        public override int GetHashCode() => HashCode.Combine(X, Y, Z);
    }

    public class Position2D : IDisposable
    {
        public Position2D() { }
        public Position2D(int x, int y) { X = x; Y = y; }
        public Position2D(Position p) { X = (int)p.X; Y = (int)p.Y; }
        public int X { get; set; }
        public int Y { get; set; }
        public void Dispose() { Dispose(DisposeTypes.Explicit); }
        protected virtual void Dispose(DisposeTypes type) { }
        public override bool Equals(object o) => o is Position2D v && v.X == X && v.Y == Y;
        public override int GetHashCode() => HashCode.Combine(X, Y);
    }

    public class Size : IDisposable
    {
        public Size() { }
        public Size(float width, float height, float depth) { Width = width; Height = height; Depth = depth; }
        public Size(Size2D s) { Width = s.Width; Height = s.Height; }
        public float Width { get; set; }
        public float Height { get; set; }
        public float Depth { get; set; }
        public static Size Zero => new Size(0, 0, 0);
        public void Dispose() { Dispose(DisposeTypes.Explicit); }
        protected virtual void Dispose(DisposeTypes type) { }
        public override bool Equals(object o) => o is Size v && v.Width == Width && v.Height == Height && v.Depth == Depth;
        public override int GetHashCode() => HashCode.Combine(Width, Height, Depth);
    }

    public class Size2D : IDisposable
    {
        public Size2D() { }
        public Size2D(int width, int height) { Width = width; Height = height; }
        public int Width { get; set; }
        public int Height { get; set; }
        public void Dispose() { Dispose(DisposeTypes.Explicit); }
        protected virtual void Dispose(DisposeTypes type) { }
        public override bool Equals(object o) => o is Size2D v && v.Width == Width && v.Height == Height;
        public override int GetHashCode() => HashCode.Combine(Width, Height);
    }

    public class Color : IDisposable
    {
        public static readonly Color Black = new Color(0, 0, 0, 1);
        public static readonly Color White = new Color(1, 1, 1, 1);
        public static readonly Color Red = new Color(1, 0, 0, 1);
        public static readonly Color Green = new Color(0, 1, 0, 1);
        public static readonly Color Blue = new Color(0, 0, 1, 1);
        public static readonly Color Yellow = new Color(1, 1, 0, 1);
        public static readonly Color Magenta = new Color(1, 0, 1, 1);
        public static readonly Color Cyan = new Color(0, 1, 1, 1);
        public static readonly Color Transparent = new Color(0, 0, 0, 0);

        public Color() { }
        public Color(float r, float g, float b, float a) { R = r; G = g; B = b; A = a; }
        public Color(float[] array) { R = array[0]; G = array[1]; B = array[2]; A = array[3]; }
        public float R { get; set; }
        public float G { get; set; }
        public float B { get; set; }
        public float A { get; set; }
        public void Dispose() { Dispose(DisposeTypes.Explicit); }
        protected virtual void Dispose(DisposeTypes type) { }
        public override bool Equals(object o) => o is Color c && c.R == R && c.G == G && c.B == B && c.A == A;
        public override int GetHashCode() => HashCode.Combine(R, G, B, A);
    }

    public class Radian : IDisposable
    {
        public Radian() { }
        public Radian(float value) { Value = value; }
        public Radian(Degree degree) { Value = degree.Value * (float)Math.PI / 180f; }
        public float Value { get; set; }
        public float ConvertToFloat() => Value;
        public void Dispose() { Dispose(DisposeTypes.Explicit); }
        protected virtual void Dispose(DisposeTypes type) { }
    }

    public class Degree : IDisposable
    {
        public Degree() { }
        public Degree(float value) { Value = value; }
        public Degree(Radian radian) { Value = radian.Value * 180f / (float)Math.PI; }
        public float Value { get; set; }
        public void Dispose() { Dispose(DisposeTypes.Explicit); }
        protected virtual void Dispose(DisposeTypes type) { }
    }

    /// <summary>A rotation, stored like DALi's Quaternion (x, y, z, w); GetAxisAngle follows Quaternion::ToAxisAngle.</summary>
    public class Rotation : IDisposable
    {
        internal float x, y, z, w = 1f;

        public Rotation() { }

        public Rotation(Radian radian, Vector3 axis)
        {
            float len = axis.Length();
            float ax = len > 0 ? axis.X / len : 0, ay = len > 0 ? axis.Y / len : 0, az = len > 0 ? axis.Z / len : 0;
            float half = radian.Value * 0.5f, s = (float)Math.Sin(half);
            x = ax * s; y = ay * s; z = az * s; w = (float)Math.Cos(half);
        }

        internal Rotation(float x, float y, float z, float w) { this.x = x; this.y = y; this.z = z; this.w = w; }

        public static Rotation IDENTITY => new Rotation();

        /// <summary>The axis and angle; false (and both untouched) when the angle is about zero, like DALi.</summary>
        public bool GetAxisAngle(Vector3 axis, Radian angle)
        {
            float a = (float)Math.Acos(Math.Max(-1f, Math.Min(1f, w)));
            float sine = (float)Math.Sin(a);
            if (Math.Abs(sine) < 1.0e-4f) return false; // Math::MACHINE_EPSILON_1
            angle.Value = a * 2f;
            axis.X = x / sine; axis.Y = y / sine; axis.Z = z / sine;
            return true;
        }

        public bool IsIdentity() => x == 0 && y == 0 && z == 0 && (w == 1 || w == -1);
        public float Length() => (float)Math.Sqrt(x * x + y * y + z * z + w * w);
        public float LengthSquared() => x * x + y * y + z * z + w * w;

        public void Normalize()
        {
            float l = Length();
            if (l > 0) { x /= l; y /= l; z /= l; w /= l; }
        }

        public Rotation Normalized() { var r = new Rotation(x, y, z, w); r.Normalize(); return r; }
        public void Conjugate() { x = -x; y = -y; z = -z; }
        public void Invert() { Conjugate(); float l = LengthSquared(); if (l > 0) { x /= l; y /= l; z /= l; w /= l; } }
        public static float Dot(Rotation a, Rotation b) => a.x * b.x + a.y * b.y + a.z * b.z + a.w * b.w;

        public static Rotation Slerp(Rotation a, Rotation b, float t)
        {
            float cos = Dot(a, b);
            float bx = b.x, by = b.y, bz = b.z, bw = b.w;
            if (cos < 0) { cos = -cos; bx = -bx; by = -by; bz = -bz; bw = -bw; }
            float k0, k1;
            if (cos > 0.9995f) { k0 = 1 - t; k1 = t; }
            else
            {
                float th = (float)Math.Acos(cos), s = (float)Math.Sin(th);
                k0 = (float)Math.Sin((1 - t) * th) / s; k1 = (float)Math.Sin(t * th) / s;
            }
            var r = new Rotation(a.x * k0 + bx * k1, a.y * k0 + by * k1, a.z * k0 + bz * k1, a.w * k0 + bw * k1);
            r.Normalize();
            return r;
        }

        public void Dispose() { Dispose(DisposeTypes.Explicit); }
        protected virtual void Dispose(DisposeTypes type) { }
    }

    /// <summary>Named parent origins (fractions of the parent's size; z 0.5 like DALi).</summary>
    public struct ParentOrigin
    {
        public static float Top => 0f;
        public static float Bottom => 1f;
        public static float Left => 0f;
        public static float Right => 1f;
        public static float Middle => 0.5f;
        public static Position TopLeft => new Position(0f, 0f, 0.5f);
        public static Position TopCenter => new Position(0.5f, 0f, 0.5f);
        public static Position TopRight => new Position(1f, 0f, 0.5f);
        public static Position CenterLeft => new Position(0f, 0.5f, 0.5f);
        public static Position Center => new Position(0.5f, 0.5f, 0.5f);
        public static Position CenterRight => new Position(1f, 0.5f, 0.5f);
        public static Position BottomLeft => new Position(0f, 1f, 0.5f);
        public static Position BottomCenter => new Position(0.5f, 1f, 0.5f);
        public static Position BottomRight => new Position(1f, 1f, 0.5f);
    }

    /// <summary>Named pivot points (fractions of the view's own size; z 0.5 like DALi).</summary>
    public struct PivotPoint
    {
        public static float Top => 0f;
        public static float Bottom => 1f;
        public static float Left => 0f;
        public static float Right => 1f;
        public static float Middle => 0.5f;
        public static Position TopLeft => new Position(0f, 0f, 0.5f);
        public static Position TopCenter => new Position(0.5f, 0f, 0.5f);
        public static Position TopRight => new Position(1f, 0f, 0.5f);
        public static Position CenterLeft => new Position(0f, 0.5f, 0.5f);
        public static Position Center => new Position(0.5f, 0.5f, 0.5f);
        public static Position CenterRight => new Position(1f, 0.5f, 0.5f);
        public static Position BottomLeft => new Position(0f, 1f, 0.5f);
        public static Position BottomCenter => new Position(0.5f, 1f, 0.5f);
        public static Position BottomRight => new Position(1f, 1f, 0.5f);
    }

    public enum HorizontalAlignment { Begin = 0, Center = 1, End = 2 }
    public enum VerticalAlignment { Top = 0, Center = 1, Bottom = 2 }
    public enum ClippingModeType { Disabled = 0, ClipChildren = 1, ClipToBoundingBox = 2 }
    public enum FittingModeType { ShrinkToFit = 0, ScaleToFill = 1, FitWidth = 2, FitHeight = 3 }

    public enum PropertyType
    {
        None = 0, Boolean = 1, Float = 2, Integer = 3, Vector2 = 4, Vector3 = 5, Vector4 = 6, Matrix3 = 7, Matrix = 8,
        Rectangle = 9, Rotation = 10, String = 11, Array = 12, Map = 13, Extents = 14,
    }

    /// <summary>Keys of visual property maps. The numbers follow DALi's index scheme; the app only uses them as keys.</summary>
    public struct Visual
    {
        public enum Type { Border = 0, Color = 1, Gradient = 2, Image = 3, Mesh = 4, Primitive = 5, Wireframe = 6, Text = 7, NPatch = 8, SVG = 9, AnimatedImage = 10 }

        public struct Property
        {
            public static readonly int Type = 10000000;
            public static readonly int Shader = 10000001;
            public static readonly int Transform = 10000002;
            public static readonly int PremultipliedAlpha = 10000003;
            public static readonly int MixColor = 10000004;
            public static readonly int Opacity = 10000005;
            public static readonly int VisualFittingMode = 10000006;
        }

        /// <summary>Keys of a visual's custom shader map (Visual.Property.Shader).</summary>
        public struct ShaderProperty
        {
            public static readonly int VertexShader = 0;
            public static readonly int FragmentShader = 1;
            public static readonly int ShaderSubdivideGridX = 2;
            public static readonly int ShaderSubdivideGridY = 3;
            public static readonly int ShaderHints = 4;
        }
    }

    public enum GradientVisualUnitsType { ObjectBoundingBox = 0, UserSpace = 1 }
    public enum GradientVisualSpreadMethodType { Pad = 0, Reflect = 1, Repeat = 2 }

    /// <summary>
    /// A vector of four values relative to a size (ImageView.PixelArea: x, y, width, height as fractions of the picture).
    /// </summary>
    public class RelativeVector4 : IDisposable
    {
        public RelativeVector4() { }
        public RelativeVector4(float x, float y, float z, float w) { X = x; Y = y; Z = z; W = w; }
        public float X { get; set; }
        public float Y { get; set; }
        public float Z { get; set; }
        public float W { get; set; }
        public static implicit operator Vector4(RelativeVector4 r) => new Vector4(r.X, r.Y, r.Z, r.W);
        public static implicit operator RelativeVector4(Vector4 v) => new RelativeVector4(v.X, v.Y, v.Z, v.W);
        public void Dispose() { Dispose(DisposeTypes.Explicit); }
        protected virtual void Dispose(DisposeTypes type) { }
    }

    /// <summary>Keys of a gradient visual's map (DALi's GradientVisual::Property, from the visual property start index).</summary>
    public struct GradientVisualProperty
    {
        public static readonly int StartPosition = 10000100;
        public static readonly int EndPosition = 10000101;
        public static readonly int Center = 10000102;
        public static readonly int Radius = 10000103;
        public static readonly int StopOffset = 10000104;
        public static readonly int StopColor = 10000105;
        public static readonly int Units = 10000106;
        public static readonly int SpreadMethod = 10000107;
    }

    public struct ImageVisualProperty
    {
        public static readonly int URL = 10000100;
        public static readonly int FittingMode = 10000101;
        public static readonly int SamplingMode = 10000102;
        public static readonly int DesiredWidth = 10000103;
        public static readonly int DesiredHeight = 10000104;
        public static readonly int SynchronousLoading = 10000105;
        public static readonly int BorderOnly = 10000106;
        public static readonly int PixelArea = 10000107;
        public static readonly int WrapModeU = 10000108;
        public static readonly int WrapModeV = 10000109;
        public static readonly int Border = 10000110;
        public static readonly int Atlasing = 10000111;
        public static readonly int AlphaMaskURL = 10000112;
        public static readonly int BatchSize = 10000113;
        public static readonly int CacheSize = 10000114;
        public static readonly int FrameDelay = 10000115;
        public static readonly int MaskContentScale = 10000116;
        public static readonly int CropToMask = 10000117;
        public static readonly int LoadPolicy = 10000118;
        public static readonly int ReleasePolicy = 10000119;
        public static readonly int OrientationCorrection = 10000120;
        public static readonly int AuxiliaryImageURL = 10000121;
        public static readonly int AuxiliaryImageAlpha = 10000122;
        public static readonly int LoopCount = 10000123;
    }
}
