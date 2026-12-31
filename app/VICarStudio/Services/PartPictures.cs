using System.Numerics;
using System.Security.Cryptography;
using HelixToolkit.SharpDX.Core;

namespace GTA6TechStudio.Services;

/// <summary>A picture of the user's on a part, and how it lies there.</summary>
public sealed record PartPicture
{
    /// <summary>The picture's file: the app's own copy of it.</summary>
    public string File { get; init; } = "";
    /// <summary>What the user's file is called.</summary>
    public string Name { get; init; } = "";
    /// <summary>What the part was made of before it had the picture; null: a flat panel, made for the picture.</summary>
    public PartSource? Of { get; init; }
    /// <summary>The finish it had before.</summary>
    public string? Finish { get; init; }
    /// <summary>It shines, as a screen does.</summary>
    public bool Lit { get; init; }
    /// <summary>All of it across the part, from the side that faces the seats; else as the part's own UVs have it.</summary>
    public bool Flat { get; init; } = true;
    /// <summary>Whether the part has UVs of its own.</summary>
    public bool HasUvs { get; init; }
    /// <summary>Quarter turns to the right.</summary>
    public int Turn { get; init; }
    public bool Mirror { get; init; }
}

/// <summary>
/// Pictures of the user's on parts: a head unit's screen, a badge, a dashboard's print. The backend lays the picture on the part's model and
/// writes both to one file (<c>part-picture</c>), which is what the part is made of from then on: the editor shows what the game will get.
/// </summary>
public static class PartPictures
{
    /// <summary>The finishes of a part with a picture (backend/src/parts/pictures.rs).</summary>
    public const string Look = "picture", Shines = "screen";

    public static readonly string[] Types = { ".png", ".jpg", ".jpeg", ".tga", ".bmp", ".dds" };

    public static bool Is(string? finish) => finish is Look or Shines;

    /// <summary>The app's own copy of a picture: the user's can be moved or changed.</summary>
    private static string Copy(string file)
    {
        var type = Path.GetExtension(file).ToLowerInvariant();
        if (!Types.Contains(type)) throw new ToolException($"{Path.GetFileName(file)} is not a picture that can be used. Use a PNG, JPEG, TGA, BMP or DDS file.");
        var bytes = File.ReadAllBytes(file);
        var to = Path.Combine(LoosePieces.Folder, $"{Convert.ToHexString(SHA256.HashData(bytes))[..20].ToLowerInvariant()}{type}");
        if (File.Exists(to) && new FileInfo(to).Length == bytes.Length) return to;
        Directory.CreateDirectory(LoosePieces.Folder);
        File.WriteAllBytes(to, bytes);
        return to;
    }

    /// <summary>A picture out of the user's file, laid like <paramref name="like"/> if that is given.</summary>
    public static async Task<PartPicture> OpenAsync(string file, PartPicture? like = null)
    {
        var own = await Task.Run(() => Copy(file));
        return (like ?? new PartPicture()) with { File = own, Name = Path.GetFileName(file) };
    }

    /// <summary>The part with the picture on it. One that has a picture gets this in its place.</summary>
    /// <param name="place">where the part is on the car</param>
    public static async Task<PartState> OnAsync(PartState part, PartPicture picture, Matrix4x4 place)
    {
        if (part.Source == null) throw new ToolException($"{part.Label} is the game's own. Duplicate it, or add the picture as a part of its own.");
        picture = part.Picture is { } had ? picture with { Of = had.Of, Finish = had.Finish } : picture with { Of = part.Source, Finish = part.Finish };
        var (source, laid) = await LayAsync(picture, place);
        return part with { Source = source with { Label = part.Source.Label }, Finish = picture.Lit ? Shines : Look, Picture = laid };
    }

    /// <summary>A new part with the picture where it was clicked: in the shape of the screen or the print that is there, else (or if
    /// <paramref name="plain"/>) a flat panel, 18 cm along its longer side. On what belongs to the cabin it shines.</summary>
    /// <param name="shut">from where the part is seen to where it is on the car when all is shut</param>
    public static async Task<PartState> PutAsync(PartPicture picture, Spot spot, Matrix4x4 shut, bool plain)
    {
        picture = picture with { Lit = PartNames.Group(spot.Part.Bone) == "Interior", Of = null, Flat = false };
        var fit = On(spot.At, spot.Normal) * shut;
        if (!plain && await Task.Run(() => ScreenAt(spot)) is { } screen)
        {
            picture = picture with { Of = new PartSource { From = screen, Label = picture.Name }, Flat = true };
            fit = spot.Place * Matrix4x4.CreateTranslation(spot.Normal * Off) * shut;
        }
        var (source, laid) = await LayAsync(picture, fit);
        return new PartState { Bone = spot.Part.Bone, Label = source.Label, Source = source, Fit = fit, Finish = picture.Lit ? Shines : Look, Picture = laid };
    }

    /// <summary>How far a picture is off the surface it is put on, metres.</summary>
    private const float Off = 0.002f;

    /// <summary>The screen or print of a model that a triangle belongs to, as a file of its own: a small flat piece that has a texture. Null: it is none.</summary>
    private static string? ScreenAt(Spot spot)
    {
        if (spot.Scene.Materials[spot.Mesh.MaterialIndex].BaseColorImage == null) return null;
        var meshes = new[] { spot.Mesh };
        var loose = new LoosePieces(meshes, finer: false);
        var its = loose.Of(meshes, 0, new HashSet<int> { loose.Of(0, spot.Triangle) });
        var at = its.Select(i => Vector3.Transform(new Vector3(spot.Mesh.Geometry.Positions![i].X, spot.Mesh.Geometry.Positions[i].Y, spot.Mesh.Geometry.Positions[i].Z), spot.Place)).ToList();
        var (right, up) = Across(spot.Normal);
        float Along(Vector3 way) => at.Max(p => Vector3.Dot(p, way)) - at.Min(p => Vector3.Dot(p, way));
        float wide = Along(right), high = Along(up), deep = Along(spot.Normal);
        return MathF.Min(wide, high) < 0.02f || MathF.Max(wide, high) > 0.6f || deep > 0.15f * MathF.Min(wide, high) ? null : LoosePieces.Write(spot.Scene, meshes, new[] { its }, bare: true);
    }

    private static async Task<(PartSource Source, PartPicture Picture)> LayAsync(PartPicture picture, Matrix4x4 place)
    {
        Directory.CreateDirectory(LoosePieces.Folder);
        var made = Path.Combine(LoosePieces.Folder, $"{Guid.NewGuid():N}.part");
        try
        {
            picture = picture with { HasUvs = await Vehicles.LayPictureAsync(picture.Of, picture, place, made) };
            var file = Path.Combine(LoosePieces.Folder, await Task.Run(() => $"{Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(made)))[..20].ToLowerInvariant()}.glb"));
            File.Move(made, file, overwrite: true);
            return (new PartSource { From = file, Label = Path.GetFileNameWithoutExtension(picture.Name) }, picture);
        }
        finally { File.Delete(made); }
    }

    /// <summary>The part with another finish: what it was made of before it had a picture. A panel has nothing else.</summary>
    public static PartState With(PartState part, string? finish) => part.Picture switch
    {
        null => part with { Finish = finish },
        { Of: { } of } => part with { Source = of, Finish = finish, Picture = null },
        _ => part with { Finish = finish, Picture = null }
    };

    /// <summary>A part cut out of one with a picture: what the picture is on now is <paramref name="source"/>, where it is as before.</summary>
    public static PartPicture? Cut(PartPicture? picture, PartSource source) => picture == null ? null : picture with { Of = source, Flat = false, HasUvs = true, Turn = 0, Mirror = false };

    /// <summary>A place on a part, seen where <paramref name="Place"/> has it, and the triangle that is there.</summary>
    public sealed record Spot(PartState Part, Vector3 At, Vector3 Normal, ViewScene Scene, ViewMesh Mesh, int Triangle, Matrix4x4 Place);

    /// <summary>What a ray meets first of the parts, but for glass, which one looks through: where it is, and which way the surface looks.</summary>
    public static Spot? Under(ViewRay ray, IEnumerable<(PartState Part, ViewScene Scene, List<ViewMesh> Meshes, Matrix4x4 Place)> parts)
    {
        Spot? best = null;
        float nearest = float.MaxValue;
        foreach (var p in parts)
        {
            if (PartNames.Group(p.Part.Finish ?? p.Part.Bone) == "Glass" || p.Part.Finish == "#55") continue;
            foreach (var m in p.Meshes)
            {
                if (p.Scene.Materials[m.MaterialIndex].AlphaMode == "BLEND" || Picking.Hit(ray, m.Geometry, p.Place, out int t) is not { } far || far >= nearest) continue;
                var c = Enumerable.Range(0, 3).Select(k => m.Geometry.Positions![m.Geometry.TriangleIndices![3 * t + k]]).Select(v => Vector3.Transform(new Vector3(v.X, v.Y, v.Z), p.Place)).ToArray();
                var n = Vector3.Cross(c[1] - c[0], c[2] - c[0]);
                if (n.Length() < 1e-12f) continue;
                n = Vector3.Normalize(n);
                // the side that is seen
                (nearest, best) = (far, new Spot(p.Part, ray.Origin + ray.Direction * far, Vector3.Dot(n, ray.Direction) > 0 ? -n : n, p.Scene, m, t, p.Place));
            }
        }
        return best;
    }

    /// <summary>Puts a panel on a surface: upright, looking away from it, and just off it.</summary>
    public static Matrix4x4 On(Vector3 at, Vector3 normal)
    {
        var (right, up) = Across(normal);
        at += normal * Off;
        return new Matrix4x4(right.X, right.Y, right.Z, 0, up.X, up.Y, up.Z, 0, normal.X, normal.Y, normal.Z, 0, at.X, at.Y, at.Z, 1);
    }

    /// <summary>To the right and up on a surface; on one that lies flat, up is toward the front of the car.</summary>
    private static (Vector3 Right, Vector3 Up) Across(Vector3 normal)
    {
        var right = Vector3.Normalize(Vector3.Cross(MathF.Abs(normal.Y) > 0.95f ? -Vector3.UnitZ : Vector3.UnitY, normal));
        return (right, Vector3.Cross(normal, right));
    }
}
