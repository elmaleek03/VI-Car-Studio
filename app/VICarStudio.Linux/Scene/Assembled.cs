using System.Numerics;
using System.Runtime.CompilerServices;
using GTA6TechStudio.Models;
using GTA6TechStudio.Services;

namespace GTA6TechStudio.Scene;

/// <summary>Scenes made of what the shared services read, each mesh where it is put and as it is to look.</summary>
public static class Assembled
{
    internal sealed class Maker
    {
        public readonly Scene3D Scene;
        public Maker(Scene3D? scene = null) => Scene = scene ?? new();
        private readonly Dictionary<byte[], int> _images = new(ReferenceEqualityComparer.Instance as IEqualityComparer<byte[]>);
        private readonly Dictionary<(ViewMaterial, string), int> _materials = new();

        private int Image(byte[]? file, bool colour)
        {
            if (file == null) return -1;
            if (!_images.TryGetValue(file, out int at)) Scene.Images[_images[file] = at = _images.Count] = file;
            if (colour) Scene.Colours.Add(at);
            return at;
        }

        /// <param name="look">what it is made of instead, by a name that tells it from others</param>
        public void Add(ViewMesh mesh, ViewMaterial m, Matrix4x4 place, (string Name, Func<Material3D, Material3D> Of)? look = null, Vector4 mark = default, int[]? only = null)
        {
            // the glass of lamps has a colour a point
            if (look == null && only == null && mesh.Lens is { } tints && tints.Length == mesh.Vertices)
            {
                foreach (var (tint, some) in Tinted.GetValue(mesh, x => x.Geometry.TriangleIndices.Chunk(3).GroupBy(t => tints[t[0]]).Select(g => (g.Key, g.SelectMany(t => t).ToArray())).ToArray()))
                    Add(mesh, m, place, ($"lens {tint}", x => Scene3D.Lens(tint, x)), mark, some);
                return;
            }
            if (!_materials.TryGetValue((m, look?.Name ?? ""), out int material))
            {
                var f = m.Factor;
                var colour = m.BaseColorImage == null && f is { Red: 1, Green: 1, Blue: 1, Alpha: 1 } ? new Vector4(0.6f, 0.6f, 0.6f, 1) : new Vector4(f.Red, f.Green, f.Blue, f.Alpha);
                var made = new Material3D(m.Name, colour, m.Roughness, m.Metal, m.AlphaMode, 0.5f, Image(m.BaseColorImage, true), Image(m.NormalImage, false), Image(m.RoughImage, false));
                _materials[(m, look?.Name ?? "")] = material = Scene.Materials.Count;
                Scene.Materials.Add(look is { } l ? l.Of(made) : made);
            }
            Scene.Add(mesh, material, place, mark, only);
        }

        private static readonly ConditionalWeakTable<ViewMesh, (int Tint, int[] Some)[]> Tinted = new();

        /// <summary>A picture that shines by itself on four corners, from its upper left on.</summary>
        public void Square(byte[] picture, string name, Vector3[] corners)
        {
            var points = new float[4 * Mesh3D.Stride];
            for (int i = 0; i < 4; i++)
            {
                corners[i].CopyTo(points.AsSpan(i * Mesh3D.Stride));
                (points[i * Mesh3D.Stride + 4], points[i * Mesh3D.Stride + 10], points[i * Mesh3D.Stride + 11]) = (1, i is 1 or 2 ? 1 : 0, i > 1 ? 1 : 0);
                for (int k = 12; k < 16; k++) points[i * Mesh3D.Stride + k] = 1;
            }
            Scene.Materials.Add(new(name, Vector4.One, 1, 0, "BLEND", 0.5f, Image(picture, true), -1, -1, Unlit: true));
            Scene.Add(new Mesh3D(name, Scene.Materials.Count - 1, points, Corners, (corners[0] + corners[2]) / 2));
        }

        private static readonly int[] Corners = { 0, 1, 2, 0, 2, 3 };
    }

    /// <summary>A model as it is, or (with <paramref name="colour"/>) each material in a colour of its own (linear).</summary>
    public static Scene3D Of(ViewScene scene, Func<ViewMaterial, Vector4?>? colour = null)
    {
        var made = new Maker();
        foreach (var mesh in scene.Meshes)
        {
            var m = scene.Materials[mesh.MaterialIndex];
            made.Add(mesh, m, Matrix4x4.Identity, colour?.Invoke(m) is { } c ? ("class", x => x with { Colour = c, Base = -1, Rough = -1, Roughness = 0.6f, Metal = 0, Alpha = "OPAQUE" }) : null);
        }
        return made.Scene;
    }

    /// <summary>A car as its parts are now: those on it that aren't hidden, with the vehicle's wheels.</summary>
    /// <param name="marked">the parts to show in the app's colour</param>
    public static Scene3D Of(CarBench bench, IReadOnlySet<int>? marked = null)
    {
        var made = new Maker();
        var looks = new Looks(bench);
        AddWheels(made, bench);
        foreach (var part in bench.Project.Parts.Where(p => !p.Light && p.OnCar && !p.Hidden))
        {
            if (bench.ShapeOf(part) is not { } shape) continue;
            var look = marked?.Contains(part.Id) == true ? ("marked", m => m with { Colour = new(0.91f, 0.22f, 0.14f, 1), Base = -1, Alpha = "OPAQUE" }) : looks.Of(part);
            foreach (var mesh in shape.Meshes) made.Add(mesh, shape.Scene.Materials[mesh.MaterialIndex], bench.Place(part), look ?? looks.Of(part, shape.Scene.Materials[mesh.MaterialIndex]));
        }
        return made.Scene;
    }

    internal static void AddWheels(Maker made, CarBench bench)
    {
        // changed ones have a colour of the screen and nothing else
        bool own = bench.WheelView != null;
        foreach (var (mesh, m) in bench.WheelMeshes())
            made.Add(mesh, m, Matrix4x4.Identity, !own ? null : ("wheel", x => x with
            {
                Colour = new(Looks.Linear(new Vector3(m.BaseColor.Red, m.BaseColor.Green, m.BaseColor.Blue)), 1), Metal = m.Name == "tyre" ? 0 : 0.6f, Roughness = m.Name == "tyre" ? 0.9f : 0.35f
            }));
    }

    /// <summary>How the parts of a car look in the game.</summary>
    internal sealed class Looks
    {
        private readonly CarBench _bench;
        private readonly Vector4 _paint, _was;

        public Looks(CarBench bench)
        {
            _bench = bench;
            var body = bench.BodyBone();
            var painted = bench.View.Meshes.Where(m => m.Piece == body).Select(m => bench.View.Materials[m.MaterialIndex]).FirstOrDefault(m => m.BaseColorImage == null && !m.Name.StartsWith("finish") && m.AlphaMode == "OPAQUE");
            _was = painted?.Factor is { } f ? new Vector4(f.Red, f.Green, f.Blue, 1) : new Vector4(0.4f, 0.02f, 0.02f, 1);
            _paint = bench.Project.Colour is { } c && VehiclePaint.Bytes(c) is var (r, g, b) ? new(Linear(new Vector3(r, g, b) / 255), 1) : _was;
        }

        public static Vector3 Linear(Vector3 c) => new(MathF.Pow(c.X, 2.2f), MathF.Pow(c.Y, 2.2f), MathF.Pow(c.Z, 2.2f));

        /// <summary>A lamp that is on, in a colour of the screen.</summary>
        public static (string, Func<Material3D, Material3D>)? Shining(Vector3 colour) => ($"lit {colour}", m => m with { Colour = new(Linear(colour), 1), Base = -1, Alpha = "OPAQUE", Unlit = true });

        /// <summary>The vehicle's own paint in the colour the mod gives it; null for anything else.</summary>
        public (string, Func<Material3D, Material3D>)? Of(ViewMaterial m) => _paint != _was && m.BaseColorImage == null && !m.Name.StartsWith("finish")
            && Vector3.Distance(new(m.Factor.Red, m.Factor.Green, m.Factor.Blue), new(_was.X, _was.Y, _was.Z)) < 0.012f ? ("repainted", x => x with { Colour = _paint with { W = x.Colour.W } }) : null;

        /// <summary>The paint of another vehicle's piece is this one's on it.</summary>
        public (string, Func<Material3D, Material3D>)? Of(PartState p, ViewMaterial m) => Of(p) ?? (p.Source is { FromGame: true, Pieces.Count: > 0 } s && s.From != _bench.Vehicle.Models[0]
            ? m.BaseColorImage == null && m.AlphaMode == "OPAQUE" && !m.Name.StartsWith("finish") && !(m.Factor is { Red: 1, Green: 1, Blue: 1 }) ? ("this paint", x => x with { Colour = _paint, Roughness = 0.3f }) : null : Of(m));

        /// <summary>What a part is made of; null: as its own model has it.</summary>
        public (string, Func<Material3D, Material3D>)? Of(PartState p)
        {
            if (p.IsStock || p.Finish == null && p.Source!.FromGame || p.Finish == CarBench.LiveryFinish || PartPictures.Is(p.Finish)) return null;
            if (p.Finish == CarBench.GaugesFinish) return null;
            // without a finish it is what the game makes of it: the paint in an upgrade, else like what it stands for
            var finish = p.Option != null && p.Finish is null ? CarBench.PaintFinish : p.Finish ?? p.Replaces.FirstOrDefault() ?? p.Bone;
            if (finish == CarBench.PaintFinish) return ("paint", m => m with { Name = "paint", Colour = _paint, Base = -1, Rough = -1, Roughness = 0.3f, Metal = 0.2f, Alpha = "OPAQUE" });
            if (finish.StartsWith(CarBench.LampFinish))
            {
                var tint = finish[CarBench.LampFinish.Length..];
                return (finish, m => Scene3D.Lens(tint switch { "red" => 0x0e, "amber" => 0x0a, _ => 0x02 }, m with { Alpha = "OPAQUE" }));
            }
            if (finish.StartsWith('#'))
            {
                var of = PartFinishes.Of(finish) ?? PartFinishes.Named("plastic");
                var metal = of.Key.Contains("metal") || of.Key is "chrome" or "copper" ? 0.9f : 0f;
                return (of.Key, m => m with { Name = $"finish {of.Key}", Colour = new(Linear(new Vector3(of.Colour >> 16 & 255, of.Colour >> 8 & 255, of.Colour & 255) / 255), 1), Base = -1, Rough = -1, Roughness = of.Key == "chrome" ? 0.1f : metal > 0 ? 0.4f : 0.7f, Metal = metal, Alpha = "OPAQUE" });
            }
            if (PartNames.Group(finish) == "Glass" || finish.Contains("window") || finish.Contains("windscreen"))
                return ("glass", m => m with { Name = "glass", Colour = new(0.03f, 0.04f, 0.04f, 0.45f), Base = -1, Rough = -1, Roughness = 0.05f, Metal = 0, Alpha = "BLEND" });
            if (PartNames.Group(finish) == "Lights") return ("lamp", m => Scene3D.Lens(finish.StartsWith("tail") || finish.StartsWith("brake") ? 0x0e : 0x02, m with { Alpha = "OPAQUE" }));
            // the most common material of the piece it is like
            if (_bench.StockShape(finish) is not { } shape) return null;
            var best = shape.Scene.Materials[shape.Meshes.GroupBy(m => m.MaterialIndex).MaxBy(g => g.Sum(m => m.Triangles))!.Key];
            var c = best.BaseColorImage != null ? new Vector4(0.1f, 0.1f, 0.105f, 1) : Of(best) != null ? _paint : new(best.Factor.Red, best.Factor.Green, best.Factor.Blue, 1);
            return ($"like {finish}", m => m with { Colour = c, Base = -1, Rough = -1, Roughness = best.Roughness, Metal = best.Metal, Alpha = "OPAQUE" });
        }
    }
}
