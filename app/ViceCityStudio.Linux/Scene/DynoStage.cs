using System.Numerics;
using GTA6TechStudio.Models;
using GTA6TechStudio.Services;
using HelixToolkit.SharpDX.Core;
using HelixToolkit.WinUI;

namespace GTA6TechStudio.Scene;

/// <summary>The dyno's room (<see cref="DynoRoom"/>, the Windows app's own) for the renderer here: read once, and then only what moves in it.</summary>
public sealed class DynoStage
{
    private readonly Viewport3DX _viewport = new();
    private readonly List<(int Mesh, Element3D Of, Element3D? Within, Matrix4x4 Had)> _moving = new();
    private readonly List<(Sprite3D Sprite, MeshGeometryModel3D Of, Element3D? Within, TextureModel? Has)> _flames = new();
    private MeshGeometryModel3D? _cloth;
    private float[] _waves = Array.Empty<float>();
    private Geometry3D? _shape;
    private LineGeometryModel3D? _sparks;
    private PointLight3D? _flash;

    public DynoRoom Room { get; }
    public Scene3D? Scene { get; private set; }

    public DynoStage() => Room = new DynoRoom(_viewport);

    /// <summary>Puts a car on the rollers.</summary>
    public Scene3D Show(ViewScene car, bool converted, IReadOnlyList<SceneLight>? places)
    {
        Room.Show(car, converted, places);
        _moving.Clear();
        _flames.Clear();
        (_cloth, _shape, _sparks, _flash) = (null, null, null, null);
        static Vector3 Of(SharpDX.Vector3 v) => new(v.X, v.Y, v.Z);
        var scene = new Scene3D { Room = true, Focus = (Of(Room.Bounds.Minimum), Of(Room.Bounds.Maximum)) };
        var meshes = car.Meshes.GroupBy(m => m.Geometry!).ToDictionary(g => g.Key, g => g.First());
        Dictionary<byte[], int> images = new(ReferenceEqualityComparer.Instance as IEqualityComparer<byte[]>);
        var materials = new Dictionary<(Material, string), int>();

        int Image(TextureModel? of, bool colour)
        {
            if (of?.File is not { } file) return -1;
            if (!images.TryGetValue(file, out int at)) scene.Images[images[file] = at = images.Count] = file;
            if (colour) scene.Colours.Add(at);
            return at;
        }
        int Made(PBRMaterial m, string look, Func<Material3D, Material3D> of)
        {
            if (materials.TryGetValue((m, look), out int at)) return at;
            var c = m.AlbedoColor;
            bool glows = c is { Red: 0, Green: 0, Blue: 0 } && m.EmissiveColor.Red + m.EmissiveColor.Green + m.EmissiveColor.Blue > 0;
            var made = glows ? new Material3D("glow", new(m.EmissiveColor.Red, m.EmissiveColor.Green, m.EmissiveColor.Blue, 1), 1, 0, "OPAQUE", 0.5f, -1, -1, -1, Unlit: true)
                : new Material3D("dyno", new(c.Red, c.Green, c.Blue, c.Alpha), (float)m.RoughnessFactor, (float)m.MetallicFactor, "OPAQUE", 0.5f, Image(m.RenderAlbedoMap ? m.AlbedoMap : null, true), Image(m.RenderNormalMap ? m.NormalMap : null, false), -1);
            scene.Materials.Add(of(made));
            return materials[(m, look)] = scene.Materials.Count - 1;
        }
        void Add(Element3D item, Element3D? within)
        {
            switch (item)
            {
                case GroupModel3D group: foreach (var child in group.Children) Add(child, group); return;
                case PointLight3D light: _flash = light; return;
                case LineGeometryModel3D lines: _sparks = lines; return;
                case MeshGeometryModel3D { Material: DiffuseMaterial } flame:
                    var sprite = new Sprite3D();
                    scene.Sprites.Add(sprite);
                    _flames.Add((sprite, flame, within, null));
                    return;
                case MeshGeometryModel3D { Geometry: MeshGeometry3D shape, Material: PBRMaterial material } model:
                    int first = scene.Meshes.Count;
                    var place = Place(model, within);
                    var its = meshes.GetValueOrDefault(shape);
                    bool behind = its == null && model.CullMode == SharpDX.Direct3D11.CullMode.Back;
                    Material3D Look(Material3D m) => m with { OneSided = behind, Alpha = model.IsTransparent ? "BLEND" : its == null ? "OPAQUE" : car.Materials[its.MaterialIndex].AlphaMode };
                    // the glass of lamps has a colour a point
                    if (its?.Lens is { } tints && tints.Length == its.Vertices)
                        foreach (var part in shape.TriangleIndices.Chunk(3).GroupBy(t => tints[t[0]]))
                            scene.Add(its.Name, shape, Made(material, $"lens {part.Key} {model.IsTransparent}", m => Scene3D.Lens(part.Key, Look(m))), place, only: part.SelectMany(t => t).ToArray());
                    else scene.Add(its?.Piece ?? "room", shape, Made(material, $"{behind} {model.IsTransparent} {(its == null ? "" : car.Materials[its.MaterialIndex].AlphaMode)}", Look), place);
                    // the flag is the only thing whose shape changes
                    if (its == null && shape.Normals.Count == 29 * 17 && scene.Meshes.Count > first)
                    {
                        _waves = (float[])scene.Meshes[first].Vertices.Clone();
                        scene.Meshes[first] = scene.Meshes[first] with { Vertices = _waves, Waves = true };
                        (_cloth, _shape) = (model, shape);
                    }
                    if (within != null) for (int i = first; i < scene.Meshes.Count; i++) _moving.Add((i, model, within, place));
                    return;
            }
        }
        foreach (var item in _viewport.Items) Add(item, null);
        Scene = scene;
        Moved();
        return scene;
    }

    private static Matrix4x4 Place(Element3D of, Element3D? within) => within == null ? of.HxTransform3D.M : of.HxTransform3D.M * within.HxTransform3D.M;

    /// <summary>Where the room is seen from, for the flames, which face whoever looks.</summary>
    public void SeenFrom(Vector3 eye, double height)
    {
        ((PerspectiveCamera)_viewport.Camera).Position = new(eye.X, eye.Y, eye.Z);
        _viewport.ActualHeight = height;
    }

    /// <summary>Takes over what the room moved.</summary>
    public void Moved()
    {
        if (Scene is not { } scene) return;
        for (int i = 0; i < _moving.Count; i++)
        {
            var (mesh, of, within, had) = _moving[i];
            var place = Place(of, within);
            if (place == had) continue;
            scene.Meshes[mesh] = scene.Meshes[mesh] with { Place = place };
            _moving[i] = (mesh, of, within, place);
        }
        if (_cloth?.Geometry is MeshGeometry3D cloth && cloth != _shape)
        {
            _shape = cloth;
            for (int v = 0; v < cloth.Positions.Count; v++)
            {
                var (p, n, at) = (cloth.Positions[v], cloth.Normals[v], v * Mesh3D.Stride);
                (_waves[at], _waves[at + 1], _waves[at + 2], _waves[at + 3], _waves[at + 4], _waves[at + 5]) = (p.X, p.Y, p.Z, n.X, n.Y, n.Z);
            }
        }
        for (int i = 0; i < _flames.Count; i++)
        {
            var (sprite, of, within, has) = _flames[i];
            sprite.Place = Place(of, within);
            var map = ((DiffuseMaterial)of.Material!).DiffuseMap;
            if (map == has) continue;
            // the small clear picture stands for no flame
            sprite.Pixels = map?.Pixels is { } px && map.Width > 4 ? Bytes(px) : null;
            (sprite.Width, sprite.Height) = (map?.Width ?? 0, map?.Height ?? 0);
            _flames[i] = (sprite, of, within, map);
        }
        if (_flash is { } f)
        {
            static float Linear(byte v) => MathF.Pow(v / 255f, 2.2f);
            scene.Flash = (new(f.Position.X, f.Position.Y, f.Position.Z), new(Linear(f.Color.R), Linear(f.Color.G), Linear(f.Color.B)), f.Color is { R: 0, G: 0, B: 0 } ? 0 : (float)f.Range);
        }
    }

    private static byte[] Bytes(SharpDX.Color4[] px)
    {
        var to = new byte[px.Length * 4];
        for (int i = 0; i < px.Length; i++)
        {
            var c = px[i];
            (to[i * 4], to[i * 4 + 1], to[i * 4 + 2], to[i * 4 + 3]) = ((byte)(c.Red * 255), (byte)(c.Green * 255), (byte)(c.Blue * 255), (byte)(c.Alpha * 255));
        }
        return to;
    }

    /// <summary>The backfire's sparks.</summary>
    public void Paint(Overlay over)
    {
        if (_sparks is not { Visibility: Microsoft.UI.Xaml.Visibility.Visible, Geometry: LineGeometry3D g }) return;
        for (int i = 0; i + 1 < g.Indices.Count; i += 2)
        {
            var (a, b, c) = (g.Positions[g.Indices[i]], g.Positions[g.Indices[i + 1]], g.Colors[g.Indices[i]]);
            over.Line(over.Within, new(a.X, a.Y, a.Z), new(b.X, b.Y, b.Z), new(c.Red, c.Green, c.Blue, c.Alpha), 1.8f);
        }
    }
}
