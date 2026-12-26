using System.Numerics;
using System.Text.Json.Nodes;
using GTA6TechStudio.Services;

namespace GTA6TechStudio.Scene;

/// <summary>A material as glTF has it: linear colours, multiplied with the pictures (numbers into <see cref="Scene3D.Images"/>, -1: none).</summary>
public sealed record Material3D(string Name, Vector4 Colour, float Roughness, float Metal, string Alpha, float Cutoff, int Base, int Normal, int Rough, bool Unlit = false)
{
    /// <summary>Not seen from behind: the walls of a room.</summary>
    public bool OneSided { get; init; }
    /// <summary>It lies on another surface, so many layers over it: seen where both are at the same place.</summary>
    public int Above { get; init; }
    /// <summary>Its picture is there once, not over and over: nothing past its edges.</summary>
    public bool Once { get; init; }
}

/// <summary>Triangles of one material. <see cref="Vertices"/>: <see cref="Stride"/> floats each: place, normal, tangent (4), UV, colour (4).</summary>
public sealed record Mesh3D(string Name, int Material, float[] Vertices, int[] Indices, Vector3 Centre)
{
    public const int Stride = 16;
    /// <summary>Where it stands: the points are as its file has them. Meshes can share their points, and move without being given to the card again.</summary>
    public Matrix4x4 Place { get; init; } = Matrix4x4.Identity;
    /// <summary>A colour laid over it, and how much of it: what is selected.</summary>
    public Vector4 Mark { get; init; }
    /// <summary>Its points are changed in place, and given to the card each time it is drawn: cloth.</summary>
    public bool Waves { get; init; }
}

/// <summary>A picture that shines by itself on a square from -1 to 1, put where <see cref="Place"/> says; new pixels are given to the card as they come (RGBA, colours of the screen).</summary>
public sealed class Sprite3D
{
    public byte[]? Pixels;
    public int Width, Height;
    public Matrix4x4 Place = Matrix4x4.Identity;
}

/// <summary>A lamp that shines on the car at night.</summary>
public sealed record Spot3D(Vector3 At, Vector3 Way, Vector3 Colour, float Power, float Reach, float Outer);

/// <summary>A glTF ready to draw. The Windows app's SceneBuilder does the same for its own viewport.</summary>
public sealed class Scene3D
{
    public List<Material3D> Materials { get; } = new();
    public List<Mesh3D> Meshes { get; } = new();
    /// <summary>The pictures the materials use, as their files are.</summary>
    public Dictionary<int, byte[]> Images { get; } = new();
    /// <summary>Those that are colours (sRGB); the others are numbers.</summary>
    public HashSet<int> Colours { get; } = new();
    /// <summary>Scenes of one family are the same things a moment later: what the card has of them stays there.</summary>
    public object? Family { get; init; }
    /// <summary>At night: dark, but for these lamps. Null: by day.</summary>
    public IReadOnlyList<Spot3D>? Night { get; set; }
    /// <summary>It is in a room, which has a floor of its own.</summary>
    public bool Room { get; init; }
    /// <summary>What the view shows of it at first; null: all.</summary>
    public (Vector3 Min, Vector3 Max)? Focus { get; set; }
    public List<Sprite3D> Sprites { get; } = new();
    /// <summary>A light at a point that comes and goes, and how far it reaches.</summary>
    public (Vector3 At, Vector3 Colour, float Reach) Flash { get; set; }
    public Vector3 Min { get; private set; } = new(float.MaxValue);
    public Vector3 Max { get; private set; } = new(float.MinValue);
    public int Triangles => Meshes.Sum(m => m.Indices.Length / 3);

    public static Scene3D Load(string path)
    {
        var doc = GltfDocument.Load(path);
        var scene = new Scene3D();
        foreach (var m in doc.Array("materials")) scene.Materials.Add(scene.Read(doc, m!.AsObject()));
        if (scene.Materials.Count == 0) scene.Materials.Add(new("default", new(0.6f, 0.6f, 0.6f, 1), 0.6f, 0, "OPAQUE", 0.5f, -1, -1, -1));

        var world = doc.WorldMatrices();
        foreach (int n in NodesOf(doc))
        {
            var node = doc.Array("nodes")[n]!.AsObject();
            if (node["mesh"] is not JsonNode meshRef) continue;
            var mesh = doc.Array("meshes")[meshRef.GetValue<int>()]!.AsObject();
            // a skinned mesh is where its skeleton at rest has it
            var skin = node["skin"] is JsonNode s ? SkinOf(doc, s.GetValue<int>(), world) : null;
            var name = mesh["name"]?.GetValue<string>() ?? node["name"]?.GetValue<string>() ?? $"mesh {meshRef}";
            foreach (var p in mesh["primitives"] as JsonArray ?? new())
                if ((p!["mode"]?.GetValue<int>() ?? 4) == 4) scene.Add(doc, name, p.AsObject(), skin != null ? Matrix4x4.Identity : world[n], skin);
        }
        if (scene.Meshes.Count == 0) (scene.Min, scene.Max) = (-Vector3.One, Vector3.One);
        return scene;
    }

    private static List<int> NodesOf(GltfDocument doc)
    {
        var (nodes, scenes) = (doc.Array("nodes"), doc.Array("scenes"));
        int at = doc.Json["scene"]?.GetValue<int>() ?? 0;
        if (scenes.Count <= at || scenes[at]?["nodes"] is not JsonArray roots) return Enumerable.Range(0, nodes.Count).ToList();
        var found = new List<int>();
        var stack = new Stack<int>(roots.Select(r => r!.GetValue<int>()));
        while (stack.TryPop(out int n))
        {
            found.Add(n);
            foreach (var c in nodes[n]?["children"] as JsonArray ?? new()) stack.Push(c!.GetValue<int>());
        }
        return found;
    }

    private Material3D Read(GltfDocument doc, JsonObject m)
    {
        var pbr = m["pbrMetallicRoughness"] as JsonObject;
        int Image(JsonNode? texture, bool colour)
        {
            if (texture?["index"] is not JsonNode t || doc.TextureImage(t.GetValue<int>()) is not { } i) return -1;
            if (!Images.ContainsKey(i))
            {
                if (doc.ImageBytes(i) is not { } bytes) return -1;
                Images[i] = bytes;
            }
            if (colour) Colours.Add(i);
            return i;
        }
        int of = Image(pbr?["baseColorTexture"], true);
        var c = (pbr?["baseColorFactor"] as JsonArray)?.Select(x => x!.GetValue<float>()).ToArray();
        // plain white is what a material without anything has: grey shows its shape
        var colour = c is { Length: 4 } && !(of < 0 && c.All(x => x == 1)) ? new Vector4(c[0], c[1], c[2], c[3]) : of < 0 ? new Vector4(0.6f, 0.6f, 0.6f, 1) : Vector4.One;
        return new(m["name"]?.GetValue<string>() ?? "material", colour, pbr?["roughnessFactor"]?.GetValue<float>() ?? 1, pbr?["metallicFactor"]?.GetValue<float>() ?? 1,
            m["alphaMode"]?.GetValue<string>() ?? "OPAQUE", m["alphaCutoff"]?.GetValue<float>() ?? 0.5f, of, Image(m["normalTexture"], false), Image(pbr?["metallicRoughnessTexture"], false));
    }

    private void Add(GltfDocument doc, string name, JsonObject prim, Matrix4x4 place, Matrix4x4[]? skin)
    {
        var a = prim["attributes"]!.AsObject();
        int colourWidth = 4;
        float[]? Floats(string key, out int width) { width = 0; return a[key] is JsonNode r ? doc.ReadFloats(r.GetValue<int>(), out width) : null; }
        if (Floats("POSITION", out _) is not { } pos) return;
        int count = pos.Length / 3;
        var (nor, uv, colour) = (Floats("NORMAL", out _), Floats("TEXCOORD_0", out _), Floats("COLOR_0", out colourWidth));
        var (joints, weights) = skin != null && a["JOINTS_0"] is JsonNode j ? (doc.ReadInts(j.GetValue<int>()), Floats("WEIGHTS_0", out _)) : (null, null);
        var indices = prim["indices"] is JsonNode ir ? doc.ReadIndices(ir.GetValue<int>()) : Enumerable.Range(0, count).ToArray();
        indices = indices.Chunk(3).Where(t => t.Length == 3 && t[0] < count && t[1] < count && t[2] < count).SelectMany(t => t).ToArray();
        if (indices.Length == 0) return;

        Matrix4x4.Invert(place, out var back);
        var turn = Matrix4x4.Transpose(back);
        var (P, N, T, B) = (new Vector3[count], new Vector3[count], new Vector3[count], new Vector3[count]);
        for (int v = 0; v < count; v++)
        {
            var p = new Vector3(pos[v * 3], pos[v * 3 + 1], pos[v * 3 + 2]);
            var n = nor != null ? new Vector3(nor[v * 3], nor[v * 3 + 1], nor[v * 3 + 2]) : Vector3.Zero;
            if (joints != null && weights != null && v * 4 + 3 < weights.Length)
            {
                Vector3 sp = default, sn = default;
                float all = 0;
                for (int k = v * 4; k < v * 4 + 4; k++)
                {
                    if (weights[k] <= 0 || joints[k] >= skin!.Length) continue;
                    sp += Vector3.Transform(p, skin[joints[k]]) * weights[k];
                    sn += Vector3.TransformNormal(n, skin[joints[k]]) * weights[k];
                    all += weights[k];
                }
                if (all > 0) (p, n) = (sp / all, sn);
            }
            p = Vector3.Transform(p, place);
            P[v] = float.IsFinite(p.X + p.Y + p.Z) ? p : Vector3.Zero;
            N[v] = Vector3.TransformNormal(n, turn);
        }
        for (int i = 0; i < indices.Length; i += 3)
        {
            var (x, y, z) = (indices[i], indices[i + 1], indices[i + 2]);
            var (e1, e2) = (P[y] - P[x], P[z] - P[x]);
            if (nor == null) { var n = Vector3.Cross(e1, e2); N[x] += n; N[y] += n; N[z] += n; }
            if (uv == null) continue;
            float u1 = uv[y * 2] - uv[x * 2], v1 = uv[y * 2 + 1] - uv[x * 2 + 1], u2 = uv[z * 2] - uv[x * 2], v2 = uv[z * 2 + 1] - uv[x * 2 + 1], det = u1 * v2 - u2 * v1;
            if (MathF.Abs(det) < 1e-12f) continue;
            var (t, b) = ((e1 * v2 - e2 * v1) / det, (e2 * u1 - e1 * u2) / det);
            T[x] += t; T[y] += t; T[z] += t; B[x] += b; B[y] += b; B[z] += b;
        }
        var made = new float[count * Mesh3D.Stride];
        bool coloured = colour != null && colour.Length >= count * colourWidth;
        var (low, high) = (new Vector3(float.MaxValue), new Vector3(float.MinValue));
        for (int v = 0; v < count; v++)
        {
            var n = Unit(N[v], Vector3.UnitY);
            var t = Unit(T[v] - n * Vector3.Dot(n, T[v]), Unit(Vector3.Cross(n, MathF.Abs(n.Y) < 0.9f ? Vector3.UnitY : Vector3.UnitX), Vector3.UnitX));
            var o = made.AsSpan(v * Mesh3D.Stride, Mesh3D.Stride);
            P[v].CopyTo(o); n.CopyTo(o[3..]); t.CopyTo(o[6..]);
            o[9] = Vector3.Dot(Vector3.Cross(n, t), B[v]) < 0 ? -1 : 1;
            if (uv != null) (o[10], o[11]) = (uv[v * 2], uv[v * 2 + 1]);
            for (int k = 0; k < 4; k++) o[12 + k] = coloured && k < colourWidth ? colour![v * colourWidth + k] : 1;
            (low, high) = (Vector3.Min(low, P[v]), Vector3.Max(high, P[v]));
        }
        (Min, Max) = (Vector3.Min(Min, low), Vector3.Max(Max, high));
        int material = prim["material"]?.GetValue<int>() ?? 0;
        if (material >= Materials.Count) material = 0;
        if ((prim["extras"] as JsonObject)?["surfaces"] is JsonValue told && doc.ReadInts(told.GetValue<int>()) is var ids && ids.Length == count) Split(name, material, made, indices, ids, Surface);
        else if ((prim["extras"] as JsonObject)?["lens"] is JsonValue glass && doc.ReadInts(glass.GetValue<int>()) is var tints && tints.Length == count) Split(name, material, made, indices, tints, Lens);
        else Meshes.Add(new(name, material, made, indices, (low + high) / 2));
    }

    private sealed record Points(float[] Vertices, int[] Indices, Vector3 Min, Vector3 Max);
    /// <summary>The points of meshes as they are drawn, made once.</summary>
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<HelixToolkit.SharpDX.Core.MeshGeometry3D, Points> Made = new();

    /// <summary>A mesh the shared services read, put where <paramref name="place"/> says.</summary>
    /// <param name="only">these of its triangles, three points each</param>
    internal void Add(ViewMesh mesh, int material, Matrix4x4 place, Vector4 mark = default, int[]? only = null) => Add(mesh.Name, mesh.Geometry, material, place, mark, only);

    internal void Add(string name, HelixToolkit.SharpDX.Core.MeshGeometry3D geometry, int material, Matrix4x4 place, Vector4 mark = default, int[]? only = null)
    {
        if (geometry.Positions.Count == 0 || geometry.TriangleIndices.Count == 0) return;
        var g = Made.GetValue(geometry, PointsOf);
        for (int i = 0; i < 8; i++)
        {
            var c = Vector3.Transform(new Vector3((i & 1) == 0 ? g.Min.X : g.Max.X, (i & 2) == 0 ? g.Min.Y : g.Max.Y, (i & 4) == 0 ? g.Min.Z : g.Max.Z), place);
            (Min, Max) = (Vector3.Min(Min, c), Vector3.Max(Max, c));
        }
        Meshes.Add(new(name, material, g.Vertices, only ?? g.Indices, Vector3.Transform((g.Min + g.Max) / 2, place)) { Place = place, Mark = mark });
    }

    private static Points PointsOf(HelixToolkit.SharpDX.Core.MeshGeometry3D g)
    {
        int count = g.Positions.Count;
        var made = new float[count * Mesh3D.Stride];
        var (low, high) = (new Vector3(float.MaxValue), new Vector3(float.MinValue));
        for (int v = 0; v < count; v++)
        {
            var o = made.AsSpan(v * Mesh3D.Stride, Mesh3D.Stride);
            var (q, w) = (g.Positions[v], g.Normals[v]);
            var p = new Vector3(q.X, q.Y, q.Z);
            var n = Unit(new Vector3(w.X, w.Y, w.Z), Vector3.UnitY);
            var t = g.Tangents?.Count == count ? new Vector3(g.Tangents[v].X, g.Tangents[v].Y, g.Tangents[v].Z) : Vector3.Zero;
            t = Unit(t - n * Vector3.Dot(n, t), Unit(Vector3.Cross(n, MathF.Abs(n.Y) < 0.9f ? Vector3.UnitY : Vector3.UnitX), Vector3.UnitX));
            p.CopyTo(o); n.CopyTo(o[3..]); t.CopyTo(o[6..]);
            o[9] = g.BiTangents?.Count == count && Vector3.Dot(Vector3.Cross(n, t), new Vector3(g.BiTangents[v].X, g.BiTangents[v].Y, g.BiTangents[v].Z)) < 0 ? -1 : 1;
            if (g.TextureCoordinates?.Count == count) (o[10], o[11]) = (g.TextureCoordinates[v].X, g.TextureCoordinates[v].Y);
            o[12] = o[13] = o[14] = o[15] = 1;
            (low, high) = (Vector3.Min(low, p), Vector3.Max(high, p));
        }
        return new(made, g.TriangleIndices.ToArray(), low, high);
    }

    /// <summary>Points of its own: a square of light on the ground.</summary>
    internal void Add(Mesh3D mesh) => Meshes.Add(mesh);

    /// <summary>What a body's surface <paramref name="id"/> is made of, on a mesh of <paramref name="paint"/>.</summary>
    private static Material3D Surface(int id, Material3D paint) => CarSurface.Of((byte)id) is { } s
        ? new($"finish {s.Key}", Linear(PartFinishes.Named(s.Key).Colour), s.Rough, s.Metal, "OPAQUE", 0.5f, -1, paint.Normal, -1)
        : paint with { Name = "paint", Roughness = paint.Base < 0 ? 0.3f : paint.Roughness };

    /// <summary>The glass of a lamp by the game's number for its colour, as the game's vehicles use them: 02 on headlights, 0e on tail lights, 0a and 12 on
    /// indicators and markers, 70 on sirens, 16 on the right side of aircraft and boats.</summary>
    internal static Material3D Lens(int tint, Material3D glass)
    {
        (string Name, Vector4 Colour)? of = tint switch
        {
            0x0e => ("lamp red", new(0.42f, 0.004f, 0.004f, 0.82f)),
            0x0a or 0x12 => ("lamp amber", new(0.8f, 0.2f, 0.008f, 0.75f)),
            0x70 => ("lamp blue", new(0.01f, 0.06f, 0.6f, 0.75f)),
            0x16 => ("lamp green", new(0.01f, 0.35f, 0.06f, 0.75f)),
            // a window: it has its own look
            _ => glass.Alpha == "BLEND" ? null : ("lamp clear", new(0.8f, 0.85f, 0.9f, 0.12f))
        };
        return of is { } o ? new(o.Name, o.Colour, 0.08f, 0, "BLEND", 0.5f, -1, -1, -1) : glass with { Name = "glass" };
    }

    private readonly Dictionary<(string, int), int> _finishes = new();

    /// <summary>A vehicle's body has a number a point that says what it is made of there: its trim, metals and cloth get their own colours, where all of it would be in the paint's.</summary>
    private void Split(string name, int material, float[] vertices, int[] indices, int[] ids, Func<int, Material3D, Material3D> look)
    {
        var paint = Materials[material];
        var looks = new Dictionary<int, Material3D>();
        Material3D Of(int id) => looks.TryGetValue(id, out var had) ? had : looks[id] = look(id, paint);
        foreach (var part in indices.Chunk(3).GroupBy(t => Of(ids[t[0]]).Name))
        {
            if (!_finishes.TryGetValue((part.Key, material), out int of))
            {
                of = _finishes[(part.Key, material)] = Materials.Count;
                Materials.Add(Of(ids[part.First()[0]]));
            }
            var (map, own, points) = (new Dictionary<int, int>(), new List<int>(), new List<float>());
            var (low, high) = (new Vector3(float.MaxValue), new Vector3(float.MinValue));
            foreach (int v in part.SelectMany(t => t))
            {
                if (!map.TryGetValue(v, out int at))
                {
                    map[v] = at = map.Count;
                    var p = vertices.AsSpan(v * Mesh3D.Stride, Mesh3D.Stride);
                    points.AddRange(p);
                    (low, high) = (Vector3.Min(low, new(p)), Vector3.Max(high, new(p)));
                }
                own.Add(at);
            }
            Meshes.Add(new(name, of, points.ToArray(), own.ToArray(), (low + high) / 2));
        }
    }

    private static Vector4 Linear(int rgb)
    {
        static float Of(int v) => MathF.Pow((v & 255) / 255f, 2.2f);
        return new(Of(rgb >> 16), Of(rgb >> 8), Of(rgb), 1);
    }

    private static Vector3 Unit(Vector3 v, Vector3 otherwise) => v.LengthSquared() is var l && l > 1e-16f && float.IsFinite(l) ? v / MathF.Sqrt(l) : otherwise;

    private static Matrix4x4[]? SkinOf(GltfDocument doc, int index, Matrix4x4[] world)
    {
        if (doc.Array("skins")[index] is not JsonObject skin || skin["joints"] is not JsonArray joints) return null;
        var back = skin["inverseBindMatrices"] is JsonNode r ? doc.ReadFloats(r.GetValue<int>(), out _) : null;
        return joints.Select((j, k) =>
        {
            if (back == null || back.Length < (k + 1) * 16) return world[j!.GetValue<int>()];
            var f = back.AsSpan(k * 16, 16);
            return new Matrix4x4(f[0], f[1], f[2], f[3], f[4], f[5], f[6], f[7], f[8], f[9], f[10], f[11], f[12], f[13], f[14], f[15]) * world[j!.GetValue<int>()];
        }).ToArray();
    }
}
