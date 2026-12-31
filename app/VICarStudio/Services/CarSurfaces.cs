using HelixToolkit.SharpDX.Core;
using HelixToolkit.WinUI;
using SDX = SharpDX;

namespace GTA6TechStudio.Services;

// what each number is: CarSurfaceTable.cs
public sealed partial record CarSurface
{
    /// <summary>The finish's colour, linear.</summary>
    public SDX.Color4 Colour
    {
        get
        {
            int c = PartFinishes.Named(Key).Colour;
            static float Linear(int v) => MathF.Pow((v & 255) / 255f, 2.2f);
            return new(Linear(c >> 16), Linear(c >> 8), Linear(c), 1);
        }
    }

    public PBRMaterial Material() => Studio.Material(Colour, Rough, Metal, Coat);

    /// <summary>
    /// The vehicle for the views without the studio's light: its black trim, metals and cloth in their own colours, where the whole body
    /// would be in the paint's. The meshes that have several get split.
    /// </summary>
    public static ViewScene InColours(ViewScene scene)
    {
        var made = new Dictionary<string, int>();
        foreach (var mesh in scene.Meshes.ToList())
        {
            if (mesh.Surfaces == null) continue;
            var parts = Split(mesh).ToList();
            if (parts.All(p => p.Surface == null)) continue;
            int at = scene.Meshes.IndexOf(mesh);
            scene.Meshes.RemoveAt(at);
            scene.Meshes.InsertRange(at, parts.Select(p =>
            {
                int material = mesh.MaterialIndex;
                if (p.Surface is { } s && !made.TryGetValue($"{s.Key} {mesh.MaterialIndex}", out material))
                {
                    int c = PartFinishes.Named(s.Key).Colour;
                    made[$"{s.Key} {mesh.MaterialIndex}"] = material = scene.Materials.Count;
                    scene.Materials.Add(new() { Name = $"finish {s.Key}", BaseColor = new((c >> 16 & 255) / 255f, (c >> 8 & 255) / 255f, (c & 255) / 255f, 1), Factor = s.Colour, DoubleSided = scene.Materials[mesh.MaterialIndex].DoubleSided });
                }
                return new ViewMesh { Name = mesh.Name, Piece = mesh.Piece, Mesh = mesh.Mesh, Primitive = mesh.Primitive, MaterialName = scene.Materials[material].Name, Geometry = p.Geometry, MaterialIndex = material, Transparent = mesh.Transparent };
            }));
        }
#if !LINUX
        Render.Known.Keep(scene);
#endif
        return scene;
    }

    /// <summary>
    /// Whether a mesh has its triangles twice in the same place, facing either way, as the dominator9's panels: with both sides drawn the inner ones
    /// come through the outer.
    /// </summary>
    public static bool IsShell(MeshGeometry3D g)
    {
        var (p, t) = (g.Positions, g.TriangleIndices);
        if (g.Normals?.Count != p.Count || t.Count < 6) return false;
        var seen = new Dictionary<SDX.Vector3, SDX.Vector3>();
        int pairs = 0;
        for (int i = 0; i + 2 < t.Count; i += 3)
        {
            // the sum of its corners is the same whichever way round they are taken, but for the rounding
            var middle = p[t[i]] + p[t[i + 1]] + p[t[i + 2]];
            var at = new SDX.Vector3(MathF.Round(middle.X, 3), MathF.Round(middle.Y, 3), MathF.Round(middle.Z, 3));
            var facing = g.Normals[t[i]];
            if (!seen.TryAdd(at, facing) && SDX.Vector3.Dot(seen[at], facing) < -0.5f) pairs++;
        }
        return pairs * 3 > t.Count / 4;
    }

    /// <summary>
    /// A mesh's triangles by what they are made of (null: the paint), each with a geometry of its own; the mesh as it is when its surfaces aren't known.
    /// </summary>
    public static IEnumerable<(CarSurface? Surface, MeshGeometry3D Geometry)> Split(ViewMesh mesh)
    {
        var g = mesh.Geometry;
        if (mesh.Surfaces is not { } ids || ids.Length != g.Positions.Count) { yield return (null, g); yield break; }
        var by = new Dictionary<CarSurface, IntCollection>(ReferenceEqualityComparer.Instance);
        var paint = new IntCollection();
        for (int i = 0; i + 2 < g.TriangleIndices.Count; i += 3)
        {
            var to = paint;
            if (Of(ids[g.TriangleIndices[i]]) is { } s && !by.TryGetValue(s, out to)) by[s] = to = new IntCollection();
            for (int k = 0; k < 3; k++) to!.Add(g.TriangleIndices[i + k]);
        }
        foreach (var (surface, idx) in by.Select(b => ((CarSurface?)b.Key, b.Value)).Append((null, paint)))
        {
            if (idx.Count == 0) continue;
            if (idx.Count == g.TriangleIndices.Count) { yield return (surface, g); continue; }
            // its own points only: every geometry has a buffer of its own
            var map = new Dictionary<int, int>();
            var own = new MeshGeometry3D { Positions = new(), Normals = new(), TriangleIndices = new(idx.Count) };
            bool uv = g.TextureCoordinates?.Count == g.Positions.Count, tangents = g.Tangents?.Count == g.Positions.Count && g.BiTangents?.Count == g.Positions.Count;
            if (uv) own.TextureCoordinates = new();
            if (tangents) (own.Tangents, own.BiTangents) = (new(), new());
            foreach (int v in idx)
            {
                if (!map.TryGetValue(v, out int at))
                {
                    map[v] = at = own.Positions.Count;
                    own.Positions.Add(g.Positions[v]);
                    own.Normals.Add(g.Normals[v]);
                    if (uv) own.TextureCoordinates!.Add(g.TextureCoordinates![v]);
                    if (tangents) { own.Tangents!.Add(g.Tangents![v]); own.BiTangents!.Add(g.BiTangents![v]); }
                }
                own.TriangleIndices.Add(at);
            }
            own.UpdateBounds();
            yield return (surface, own);
        }
    }
}
