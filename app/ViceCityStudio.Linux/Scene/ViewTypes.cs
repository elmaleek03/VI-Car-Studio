// The few 3D types of the Windows app's libraries that its shared services name (SceneBuilder and what reads its scenes): the same
// names and members, so that those files are compiled as they are. Nothing here draws; Renderer does.
using System.Runtime.InteropServices;

namespace SharpDX
{
    [StructLayout(LayoutKind.Sequential)]
    public record struct Vector2(float X, float Y)
    {
        public static Vector2 operator -(Vector2 a, Vector2 b) => new(a.X - b.X, a.Y - b.Y);
        public static Vector2 operator +(Vector2 a, Vector2 b) => new(a.X + b.X, a.Y + b.Y);
    }

    [StructLayout(LayoutKind.Sequential)]
    public record struct Vector3(float X, float Y, float Z)
    {
        public static readonly Vector3 UnitX = new(1, 0, 0), UnitY = new(0, 1, 0), UnitZ = new(0, 0, 1);
        public readonly float this[int i] => i == 0 ? X : i == 1 ? Y : Z;
        public static Vector3 operator +(Vector3 a, Vector3 b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
        public static Vector3 operator -(Vector3 a, Vector3 b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
        public static Vector3 operator -(Vector3 a) => new(-a.X, -a.Y, -a.Z);
        public static Vector3 operator *(Vector3 a, float k) => new(a.X * k, a.Y * k, a.Z * k);
        public static Vector3 operator /(Vector3 a, float k) => new(a.X / k, a.Y / k, a.Z / k);
        public static Vector3 Lerp(Vector3 a, Vector3 b, float t) => a + (b - a) * t;
        public static Vector3 Normalize(Vector3 a) { a.Normalize(); return a; }
        public readonly float Length() => MathF.Sqrt(LengthSquared());
        public static float Dot(Vector3 a, Vector3 b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;
        public static Vector3 Cross(Vector3 a, Vector3 b) => new(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);
        public readonly float LengthSquared() => Dot(this, this);
        public void Normalize()
        {
            float l = MathF.Sqrt(LengthSquared());
            if (l > 1e-12f) this *= 1 / l;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    public record struct Color4(float Red, float Green, float Blue, float Alpha);

    public record struct BoundingBox(Vector3 Minimum, Vector3 Maximum);
}

namespace HelixToolkit.SharpDX.Core
{
    using global::SharpDX;

    public sealed class Vector3Collection : List<Vector3> { public Vector3Collection() { } public Vector3Collection(int room) : base(room) { } }
    public sealed class Vector2Collection : List<Vector2> { public Vector2Collection() { } public Vector2Collection(int room) : base(room) { } }
    public sealed class Color4Collection : List<Color4> { public Color4Collection() { } public Color4Collection(int room) : base(room) { } }
    public sealed class IntCollection : List<int> { public IntCollection() { } public IntCollection(int room) : base(room) { } }

    public abstract class Geometry3D { }

    public sealed class MeshGeometry3D : Geometry3D
    {
        public Vector3Collection Positions { get; set; } = null!;
        public IntCollection TriangleIndices { get; set; } = null!;
        public IntCollection Indices => TriangleIndices;
        public Vector3Collection Normals { get; set; } = null!;
        public Vector2Collection? TextureCoordinates { get; set; }
        public Vector3Collection? Tangents { get; set; }
        public Vector3Collection? BiTangents { get; set; }
        public Color4Collection? Colors { get; set; }
        public BoundingBox Bound { get; private set; }

        public void UpdateBounds()
        {
            if (Positions.Count == 0) { Bound = default; return; }
            var (a, b) = (Positions[0], Positions[0]);
            foreach (var p in Positions)
            {
                a = new(MathF.Min(a.X, p.X), MathF.Min(a.Y, p.Y), MathF.Min(a.Z, p.Z));
                b = new(MathF.Max(b.X, p.X), MathF.Max(b.Y, p.Y), MathF.Max(b.Z, p.Z));
            }
            Bound = new(a, b);
        }

        public Vector3Collection CalculateNormals()
        {
            var n = new Vector3[Positions.Count];
            for (int i = 0; i + 2 < TriangleIndices.Count; i += 3)
            {
                var (a, b, c) = (TriangleIndices[i], TriangleIndices[i + 1], TriangleIndices[i + 2]);
                var way = Vector3.Cross(Positions[b] - Positions[a], Positions[c] - Positions[a]);
                (n[a], n[b], n[c]) = (n[a] + way, n[b] + way, n[c] + way);
            }
            var all = new Vector3Collection(n.Length);
            foreach (var v in n) { var u = v; u.Normalize(); all.Add(u); }
            return all;
        }
    }

}

namespace HelixToolkit.WinUI
{
    using global::SharpDX;
    using HelixToolkit.SharpDX.Core;

    /// <summary>What SceneBuilder makes for the Windows viewport; unused here.</summary>
    public sealed class PhongMaterial : Material
    {
        public Color4 DiffuseColor { get; set; }
        public Color4 AmbientColor { get; set; }
        public Color4 SpecularColor { get; set; }
        public Color4 EmissiveColor { get; set; }
        public float SpecularShininess { get; set; }
        public double VertexColorBlendingFactor { get; set; }
        public TextureModel? DiffuseMap { get; set; }
        public TextureModel? NormalMap { get; set; }
    }


    // what TransformGizmo draws with where it isn't given a GizmoPaint: never used here
    public class Element3D { public Matrix HxTransform3D { get; set; } = Matrix.Identity; public Microsoft.UI.Xaml.Visibility Visibility { get; set; } }
    public sealed class GroupModel3D : Element3D { public List<Element3D> Children { get; } = new(); }
    public class GeometryModel3D : Element3D
    {
        public Geometry3D? Geometry { get; set; }
        public Material? Material { get; set; }
        public global::Windows.UI.Color Color { get; set; }
        public double Thickness { get; set; }
        public int DepthBias { get; set; }
        public int RenderOrder { get; set; }
        public bool IsThrowingShadow { get; set; }
        public bool EnableViewFrustumCheck { get; set; }
        public bool IsHitTestVisible { get; set; }
        public bool IsTransparent { get; set; }
        public global::SharpDX.Direct3D11.CullMode CullMode { get; set; }
    }
    public sealed class LineGeometryModel3D : GeometryModel3D { }
    public sealed class MeshGeometryModel3D : GeometryModel3D { }
}

namespace HelixToolkit.SharpDX.Core
{
    public sealed class LineBuilder { public void AddLine(global::SharpDX.Vector3 a, global::SharpDX.Vector3 b) { } public Geometry3D? ToLineGeometry3D() => null; }
}

namespace SharpDX.Direct3D11 { public enum CullMode { None, Back } }

namespace Microsoft.UI.Xaml { public enum Visibility { Visible, Collapsed } }

namespace Windows.UI
{
    public readonly record struct Color(byte A, byte R, byte G, byte B) { public static Color FromArgb(byte a, byte r, byte g, byte b) => new(a, r, g, b); }
}

namespace GTA6TechStudio.Services.World
{
    using System.Numerics;
    using Color = global::Windows.UI.Color;

    /// <summary>What the handles are drawn of, for the renderer here (<see cref="Scene.Overlay"/>).</summary>
    public sealed class GizmoPaint
    {
        public List<(Vector3 A, Vector3 B, Color Colour, float Width)> Lines { get; } = new();
        public List<(Vector3 A, Vector3 B, Vector3 C, Color Colour)> Triangles { get; } = new();
        public void Clear() { Lines.Clear(); Triangles.Clear(); }
        public void Line(Vector3 a, Vector3 b, Color colour, double width) => Lines.Add((a, b, colour, (float)width));
        public void Triangle(Vector3 a, Vector3 b, Vector3 c, Color colour) => Triangles.Add((a, b, c, colour));
    }
}

