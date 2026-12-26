// More of the Windows app's 3D types (see ViewTypes.cs): what its dyno room (Services/DynoRoom*.cs) is built of, so that it is compiled
// as it is. DynoStage reads what it made and hands it to Renderer.
using System.Numerics;
using GTA6TechStudio.Services;
using V = SharpDX.Vector3;

namespace SharpDX
{
    /// <summary>Row vectors, as System.Numerics has them.</summary>
    public readonly struct Matrix
    {
        public readonly Matrix4x4 M;
        public Matrix(Matrix4x4 m) => M = m;
        public Matrix(float a, float b, float c, float d, float e, float f, float g, float h, float i, float j, float k, float l, float m, float n, float o, float p) => M = new(a, b, c, d, e, f, g, h, i, j, k, l, m, n, o, p);

        public static Matrix Identity => new(Matrix4x4.Identity);
        public static Matrix Translation(Vector3 v) => new(Matrix4x4.CreateTranslation(v.X, v.Y, v.Z));
        public static Matrix Translation(float x, float y, float z) => new(Matrix4x4.CreateTranslation(x, y, z));
        public static Matrix Scaling(float by) => new(Matrix4x4.CreateScale(by));
        public static Matrix RotationX(float a) => new(Matrix4x4.CreateRotationX(a));
        public static Matrix RotationZ(float a) => new(Matrix4x4.CreateRotationZ(a));
        public static Matrix RotationAxis(Vector3 axis, float a) => new(Matrix4x4.CreateFromAxisAngle(System.Numerics.Vector3.Normalize(new(axis.X, axis.Y, axis.Z)), a));
        public static Matrix operator *(Matrix a, Matrix b) => new(a.M * b.M);
    }
}

namespace HelixToolkit.SharpDX.Core
{
    using global::SharpDX;

    public sealed class LineGeometry3D : Geometry3D
    {
        public Vector3Collection Positions { get; set; } = null!;
        public Color4Collection Colors { get; set; } = null!;
        public IntCollection Indices { get; set; } = null!;
    }

    /// <summary>A picture: a file, or colours.</summary>
    public sealed class TextureModel
    {
        public byte[]? File { get; private init; }
        public Color4[]? Pixels { get; }
        public int Width { get; }
        public int Height { get; }

        private TextureModel() { }
        public TextureModel(MemoryStream file, bool autoCloseStream) => File = file.ToArray();
        public TextureModel(Color4[] pixels, int width, int height) => (Pixels, Width, Height) = (pixels, width, height);
        public static TextureModel Create(MemoryStream file) => new() { File = file.ToArray() };
        internal static TextureModel Of(byte[] file) => new() { File = file };
    }

    /// <summary>Boxes, rollers and the like, their fronts outside.</summary>
    public sealed class MeshBuilder
    {
        private readonly Vector3Collection _points = new(), _normals = new();
        private readonly Vector2Collection _uv = new();
        private readonly IntCollection _triangles = new();

        public MeshBuilder(bool normals = true, bool uv = true) { }

        private int Point(V p, V n, Vector2 uv = default) { _points.Add(p); _normals.Add(n); _uv.Add(uv); return _points.Count - 1; }
        private void Triangle(int a, int b, int c) { _triangles.Add(a); _triangles.Add(b); _triangles.Add(c); }

        public void AddQuad(V a, V b, V c, V d) => AddQuad(a, b, c, d, new(0, 1), new(1, 1), new(1, 0), new(0, 0));

        public void AddQuad(V a, V b, V c, V d, Vector2 ua, Vector2 ub, Vector2 uc, Vector2 ud)
        {
            var n = V.Normalize(V.Cross(b - a, d - a));
            int first = Point(a, n, ua);
            Point(b, n, ub); Point(c, n, uc); Point(d, n, ud);
            Triangle(first, first + 1, first + 2);
            Triangle(first + 2, first + 3, first);
        }

        public void AddBox(V centre, double x, double y, double z)
        {
            foreach (var (n, u) in new[] { (V.UnitX, V.UnitY), (V.UnitY, V.UnitZ), (V.UnitZ, V.UnitX) })
                foreach (int side in new[] { -1, 1 })
                {
                    var (way, right) = (n * side, u * side);
                    var up = V.Cross(way, right);
                    V At(float r, float t) { var p = way + right * r + up * t; return centre + new V(p.X * (float)x / 2, p.Y * (float)y / 2, p.Z * (float)z / 2); }
                    AddQuad(At(-1, -1), At(1, -1), At(1, 1), At(-1, 1));
                }
        }

        private static (V Right, V Up) Across(V way)
        {
            var right = V.Normalize(V.Cross(MathF.Abs(way.Y) > 0.9f ? V.UnitX : V.UnitY, way));
            return (right, V.Cross(way, right));
        }

        public void AddCylinder(V from, V to, double radius, int sides = 32, bool first = true, bool last = true)
        {
            var way = to - from;
            float high = way.Length();
            if (high > 1e-6f) AddCone(from, way / high, radius, radius, high, first, last, sides);
        }

        public void AddCone(V from, V way, double foot, double top, double high, bool footCap, bool topCap, int sides)
        {
            var (right, up) = Across(way);
            V Out(int i) => right * MathF.Cos(i * 2 * MathF.PI / sides) + up * MathF.Sin(i * 2 * MathF.PI / sides);
            var to = from + way * (float)high;
            float lean = (float)((foot - top) / high);
            for (int i = 0; i < sides; i++)
            {
                V a = Out(i), b = Out(i + 1), na = V.Normalize(a + way * lean), nb = V.Normalize(b + way * lean);
                int p = Point(from + a * (float)foot, na);
                Point(from + b * (float)foot, nb); Point(to + b * (float)top, nb); Point(to + a * (float)top, na);
                Triangle(p, p + 1, p + 2); Triangle(p + 2, p + 3, p);
                if (topCap && top > 0) { int c = Point(to, way); Point(to + a * (float)top, way); Point(to + b * (float)top, way); Triangle(c, c + 1, c + 2); }
                if (footCap && foot > 0) { int c = Point(from, -way); Point(from + b * (float)foot, -way); Point(from + a * (float)foot, -way); Triangle(c, c + 1, c + 2); }
            }
        }

        public void AddSphere(V centre, double radius, int around = 32, int down = 32)
        {
            int first = _points.Count;
            for (int j = 0; j <= down; j++)
                for (int i = 0; i <= around; i++)
                {
                    float a = i * 2 * MathF.PI / around, d = j * MathF.PI / down;
                    var n = new V(MathF.Cos(a) * MathF.Sin(d), MathF.Cos(d), -MathF.Sin(a) * MathF.Sin(d));
                    Point(centre + n * (float)radius, n);
                }
            for (int j = 0; j < down; j++)
                for (int i = 0; i < around; i++)
                {
                    int p = first + j * (around + 1) + i, q = p + around + 1;
                    Triangle(p, q, q + 1); Triangle(p, q + 1, p + 1);
                }
        }

        public MeshGeometry3D ToMesh()
        {
            var made = new MeshGeometry3D { Positions = _points, Normals = _normals, TextureCoordinates = _uv, TriangleIndices = _triangles };
            made.UpdateBounds();
            return made;
        }
    }
}

namespace HelixToolkit.WinUI
{
    using global::SharpDX;
    using HelixToolkit.SharpDX.Core;

    public abstract class Material { }

    public sealed class PBRMaterial : Material
    {
        public Color4 AlbedoColor { get; set; } = new(1, 1, 1, 1);
        public Color4 EmissiveColor { get; set; }
        public double RoughnessFactor { get; set; }
        public double MetallicFactor { get; set; }
        public double ReflectanceFactor { get; set; }
        public double ClearCoatStrength { get; set; }
        public TextureModel? AlbedoMap { get; set; }
        public TextureModel? NormalMap { get; set; }
        public bool RenderAlbedoMap { get; set; }
        public bool RenderNormalMap { get; set; }
    }

    public sealed class DiffuseMaterial : Material
    {
        public bool EnableUnLit { get; set; }
        public TextureModel? DiffuseMap { get; set; }
    }

    public sealed class PointLight3D : Element3D
    {
        public Vector3 Position { get; set; }
        public Vector3 Attenuation { get; set; }
        public double Range { get; set; }
        public global::Windows.UI.Color Color { get; set; }
    }

    public sealed class PerspectiveCamera { public Vector3 Position { get; set; } }

    /// <summary>What there is to see, and from where; it draws nothing.</summary>
    public sealed class Viewport3DX
    {
        public List<Element3D> Items { get; } = new();
        public object Camera { get; } = new PerspectiveCamera();
        public double ActualHeight { get; set; } = 600;
    }
}

namespace Microsoft.UI { public static class Colors { public static readonly global::Windows.UI.Color White = new(255, 255, 255, 255); } }

namespace GTA6TechStudio.Services
{
    using HelixToolkit.SharpDX.Core;
    using HelixToolkit.WinUI;
    using SDX = SharpDX;

    internal static class Studio
    {
        /// <summary>The renderer has a light of its own.</summary>
        public sealed record Rig;
        public static Rig Light(Viewport3DX viewport, float reach) => new();
        public static void Aim(Rig rig, V centre, float reach) { }

        public static PBRMaterial Material(SDX.Color4 colour, float roughness, float metal = 0, float coat = 0) =>
            new() { AlbedoColor = colour, RoughnessFactor = roughness, MetallicFactor = metal, ReflectanceFactor = 0.5, ClearCoatStrength = coat };

        public static PBRMaterial Glow(SDX.Color4 colour)
        {
            var m = Material(new SDX.Color4(0, 0, 0, 1), 1);
            m.EmissiveColor = colour;
            return m;
        }

        public static PBRMaterial Material(ViewMaterial m, float roughness, float metal = 0, float coat = 0)
        {
            var made = Material(m.BaseColorImage == null && m.Factor == new SDX.Color4(1, 1, 1, 1) ? new SDX.Color4(0.6f, 0.6f, 0.6f, 1) : m.Factor, roughness, metal, coat);
            if (m.BaseColorImage != null) (made.AlbedoMap, made.RenderAlbedoMap) = (TextureModel.Of(m.BaseColorImage), true);
            if (m.NormalImage != null) (made.NormalMap, made.RenderNormalMap) = (TextureModel.Of(m.NormalImage), true);
            return made;
        }
    }
}
