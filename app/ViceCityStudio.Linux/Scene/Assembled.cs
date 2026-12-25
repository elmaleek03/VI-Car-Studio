using System.Numerics;
using System.Runtime.CompilerServices;
using GTA6TechStudio.Models;
using GTA6TechStudio.Services;

namespace GTA6TechStudio.Scene;

/// <summary>Scenes made of what the shared services read, each mesh where it is put and as it is to look.</summary>
public static class Assembled
{
    private sealed class Maker
    {
        public readonly Scene3D Scene = new();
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
        public void Add(ViewMesh mesh, ViewMaterial m, Matrix4x4 place, (string Name, Func<Material3D, Material3D> Of)? look = null)
        {
            if (!_materials.TryGetValue((m, look?.Name ?? ""), out int material))
            {
                var f = m.Factor;
                var colour = m.BaseColorImage == null && f is { Red: 1, Green: 1, Blue: 1, Alpha: 1 } ? new Vector4(0.6f, 0.6f, 0.6f, 1) : new Vector4(f.Red, f.Green, f.Blue, f.Alpha);
                var made = new Material3D(m.Name, colour, m.Roughness, m.Metal, m.AlphaMode, 0.5f, Image(m.BaseColorImage, true), Image(m.NormalImage, false), Image(m.RoughImage, false));
                _materials[(m, look?.Name ?? "")] = material = Scene.Materials.Count;
                Scene.Materials.Add(look is { } l ? l.Of(made) : made);
            }
            Scene.Add(mesh, material, place);
        }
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
        var painted = bench.View.Materials.FirstOrDefault(m => m.BaseColorImage == null && !m.Name.StartsWith("finish") && m.AlphaMode == "OPAQUE" && bench.View.Meshes.Any(x => x.Piece == bench.BodyBone() && bench.View.Materials[x.MaterialIndex] == m));
        var paint = painted?.Factor is { } f ? new Vector4(f.Red, f.Green, f.Blue, 1) : new Vector4(0.4f, 0.02f, 0.02f, 1);
        var wheels = bench.Scene.Pieces.Where(p => p.Wheel).Select(p => p.Name).ToHashSet();
        foreach (var mesh in bench.View.Meshes.Where(m => wheels.Contains(m.Piece))) made.Add(mesh, bench.View.Materials[mesh.MaterialIndex], Matrix4x4.Identity);
        foreach (var part in bench.Project.Parts.Where(p => !p.Light && p.OnCar && !p.Hidden))
        {
            if (bench.ShapeOf(part) is not { } shape) continue;
            var look = marked?.Contains(part.Id) == true ? ("marked", m => m with { Colour = new(0.91f, 0.22f, 0.14f, 1), Base = -1, Alpha = "OPAQUE" }) : LookOf(part.Finish, paint);
            foreach (var mesh in shape.Meshes) made.Add(mesh, shape.Scene.Materials[mesh.MaterialIndex], bench.Place(part), look);
        }
        return made.Scene;
    }

    /// <summary>What a part is made of in the game by its finish; null: as its own model has it.</summary>
    private static (string, Func<Material3D, Material3D>)? LookOf(string? finish, Vector4 paint)
    {
        if (finish is null or CarBench.LiveryFinish or CarBench.GaugesFinish) return null;
        if (finish == CarBench.PaintFinish) return ("paint", m => m with { Name = "paint", Colour = paint, Base = -1, Rough = -1, Roughness = 0.3f, Metal = 0.2f, Alpha = "OPAQUE" });
        if (finish.StartsWith(CarBench.LampFinish))
        {
            var tint = finish[CarBench.LampFinish.Length..];
            return (finish, m => Scene3D.Lens(tint switch { "red" => 0x0e, "amber" => 0x0a, _ => 0x02 }, m with { Alpha = "OPAQUE" }));
        }
        if (PartFinishes.All.FirstOrDefault(f => f.Value == finish) is { } of)
        {
            static float Linear(int v) => MathF.Pow((v & 255) / 255f, 2.2f);
            var metal = of.Key.Contains("metal") || of.Key == "chrome" ? 0.9f : 0f;
            return (of.Key, m => m with { Name = $"finish {of.Key}", Colour = new(Linear(of.Colour >> 16), Linear(of.Colour >> 8), Linear(of.Colour), 1), Base = -1, Rough = -1, Roughness = of.Key == "chrome" ? 0.1f : metal > 0 ? 0.4f : 0.7f, Metal = metal, Alpha = "OPAQUE" });
        }
        // a piece of the vehicle whose material it has: a window, as converted cars use it
        return finish.Contains("window") || finish.Contains("windscreen") ? ("glass", m => m with { Name = "glass", Colour = new(0.03f, 0.04f, 0.04f, 0.45f), Base = -1, Rough = -1, Roughness = 0.05f, Metal = 0, Alpha = "BLEND" }) : null;
    }
}
