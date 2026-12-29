using System.Numerics;
using GTA6TechStudio.Services;
using HelixToolkit.SharpDX.Core;

namespace GTA6TechStudio.Scene;

/// <summary>A car with a livery's picture on its paint and a sticker on its glass: made anew for each change, with the same shapes.</summary>
internal sealed class LiveryScene
{
    /// <param name="Own">a converted car's own livery: shown until there is a picture, as the build puts the new livery in its place</param>
    internal sealed record Parts(ViewScene Car, ViewScene Skin, HashSet<string> Own, Dictionary<int, Pane> Panes);

    /// <summary>A window of the car, and where its picture's coordinates reach.</summary>
    internal sealed record Pane(MeshGeometry3D Glass, Vector2 Low, Vector2 High);

    private Parts? _parts;
    private object _family = new();
    private readonly Dictionary<(MeshGeometry3D, StickerSpot), ViewMesh> _laid = new();

    public bool Loaded => _parts != null;
    public IReadOnlyDictionary<int, Pane> Panes => _parts?.Panes ?? new();
    public (Vector3 Min, Vector3 Max) Bounds { get; private set; }
    /// <summary>How many triangles take the livery.</summary>
    public int SkinTriangles => _parts?.Skin.TotalTriangles ?? 0;

    public static Parts Read(string glb, Liveries.Guide guide)
    {
        var panes = new Dictionary<int, Pane>();
        if (File.Exists(guide.Glass))
            foreach (var mesh in SceneBuilder.Build(GltfDocument.Load(guide.Glass)).Meshes)
                // 63: glass that is no window
                if (mesh.Piece.StartsWith("pane ") && int.TryParse(mesh.Piece.AsSpan(5), out int pane) && pane != 63 && mesh.Geometry.TextureCoordinates is { Count: > 0 } on)
                    panes[pane] = new(mesh.Geometry, new(on.Min(u => u.X), on.Min(u => u.Y)), new(on.Max(u => u.X), on.Max(u => u.Y)));
        return new(CarSurface.InColours(SceneBuilder.Build(GltfDocument.Load(glb))), SceneBuilder.Build(GltfDocument.Load(guide.Skin)), guide.Own.ToHashSet(), panes);
    }

    public void Take(Parts parts)
    {
        (_parts, _family) = (parts, new());
        _laid.Clear();
        var b = parts.Car.Bounds;
        Bounds = (new(b.Minimum.X, b.Minimum.Y, b.Minimum.Z), new(b.Maximum.X, b.Maximum.Y, b.Maximum.Z));
    }

    /// <summary>The windows of the car that a place is on: those that reach over a good part of it. Half the cars with side stickers have
    /// their only side window behind the door where others have the quarter window, under the rear door's number: the number doesn't tell.</summary>
    public List<MeshGeometry3D> Under(StickerSpot spot)
    {
        static float Across(float low, float high, float at, float size) => Math.Max(0, Math.Min(high, at + size / 2) - Math.Max(low, at - size / 2)) / size;
        return Panes.Values.Where(p => Across(p.Low.X, p.High.X, spot.At[0], spot.Size[0]) * Across(p.Low.Y, p.High.Y, spot.At[1], spot.Size[1]) >= 0.2f).Select(p => p.Glass).ToList();
    }

    private ViewMesh Laid(MeshGeometry3D from, StickerSpot spot)
    {
        if (_laid.TryGetValue((from, spot), out var had)) return had;
        var uv = new Vector2Collection(from.Positions.Count);
        foreach (var u in from.TextureCoordinates!) uv.Add(new((u.X - spot.At[0]) / spot.Size[0] + 0.5f, (u.Y - spot.At[1]) / spot.Size[1] + 0.5f));
        return _laid[(from, spot)] = new ViewMesh { Name = "sticker", Transparent = true, Geometry = new MeshGeometry3D { Positions = from.Positions, Normals = from.Normals, TriangleIndices = from.TriangleIndices, TextureCoordinates = uv } };
    }

    public Scene3D Make(byte[]? livery, (StickerSpot Spot, byte[] Picture)? sticker)
    {
        var parts = _parts!;
        var made = new Assembled.Maker(new Scene3D { Family = _family });
        foreach (var mesh in parts.Car.Meshes)
            if (livery == null || !parts.Own.Contains(parts.Car.Materials[mesh.MaterialIndex].Name)) made.Add(mesh, parts.Car.Materials[mesh.MaterialIndex], Matrix4x4.Identity);
        if (livery != null)
        {
            var print = new ViewMaterial { Name = "livery", BaseColorImage = livery, AlphaMode = "BLEND", Roughness = 0.35f, Metal = 0, DoubleSided = true };
            made.Add(parts.Skin.Meshes[0], print, Matrix4x4.Identity, ("livery", m => m with { Above = 1 }));
        }
        if (sticker is { } s)
        {
            var print = new ViewMaterial { Name = "sticker", BaseColorImage = s.Picture, AlphaMode = "BLEND", Roughness = 0.9f, Metal = 0, DoubleSided = true };
            foreach (var glass in Under(s.Spot)) made.Add(Laid(glass, s.Spot), print, Matrix4x4.Identity, ("sticker", m => m with { Above = 2, Once = true }));
        }
        return made.Scene;
    }
}
