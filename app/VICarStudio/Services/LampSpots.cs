using System.Numerics;
using System.Runtime.CompilerServices;

namespace GTA6TechStudio.Services;

/// <summary>A part of the car with its meshes, and where it stands in the view.</summary>
public sealed record LampPart(PartState Part, ViewScene Scene, IReadOnlyList<ViewMesh> Meshes, Matrix4x4 Place);

/// <summary>What a piece was before a lamp took it as its own shape.</summary>
public sealed record StripHome(string Bone, string? Finish, string Label);

/// <summary>What the snapping needs of the page it is on.</summary>
public interface ILampCar
{
    PartProject Project { get; }
    Vector3 Pivot(PartState part);
    /// <summary>The parts of the car that aren't the game's own.</summary>
    List<LampPart> LampParts();
    /// <summary>The lamp across from one when both sides go together, or null.</summary>
    PartState? Partner(PartState lamp);
    PartPose MirroredPose(PartState lamp, PartState other);
    /// <summary>A part cut from <paramref name="of"/>, posed about its own middle.</summary>
    Task<PartState> PosedAsync(PartState of, PartState cut);
    /// <summary>The project was changed.</summary>
    void Edited();
}

/// <summary>
/// The spots of a converted car its lamps can shine from. A lamp that is dragged near one is drawn to it; one on a strip takes the strip out of the
/// headlight it is modelled in and makes it its own, so that all of it lights up with that lamp in the game and not with the headlight.
/// </summary>
public sealed class LampSpots
{
    private readonly ILampCar _car;
    private string _of = "";
    private bool _busy;
    private PartState? _start;

    public LampSpots(ILampCar car) => _car = car;

    /// <summary>Dragged lamps are drawn to the spots.</summary>
    public bool Snap { get; set; } = true;
    public IReadOnlyList<LampShape> All { get; private set; } = Array.Empty<LampShape>();
    /// <summary>The spot the dragged lamp is on.</summary>
    public LampShape? Held { get; private set; }

    // ---- finding them ----

    /// <summary>How near a lamp is to a shape it is on (m).</summary>
    private const float On = 0.04f;

    private static readonly ConditionalWeakTable<IReadOnlyList<ViewMesh>, LoosePieces> Known = new();
    private static LoosePieces LooseOf(IReadOnlyList<ViewMesh> meshes) { lock (Known) return Known.GetValue(meshes, m => new LoosePieces(m, finer: false)); }

    /// <summary>The lamp that a piece belongs to: <c>taillight_l</c> of <c>taillight_l_glass</c>, and of <c>taillight_glass_l</c> as some cars have it.</summary>
    public static string LampOf(string bone) => bone.EndsWith("_glass", StringComparison.OrdinalIgnoreCase) ? bone[..^6] : bone.Replace("_glass_", "_", StringComparison.OrdinalIgnoreCase);

    private static bool IsLamp(PartState p) => p.Finish?.StartsWith("lamp:") == true;
    private static bool Same(string a, string b) => a.Equals(b, StringComparison.OrdinalIgnoreCase);

    /// <summary>Looks for the spots when the car's parts changed. True when there are others than before.</summary>
    public async Task<bool> FindAsync()
    {
        if (_busy) return false;
        bool news = false;
        _busy = true;
        try
        {
            while (true)
            {
                var parts = _car.LampParts();
                var of = string.Join("|", parts.Select(p => $"{p.Part.Id} {p.Part.Source?.From} {p.Part.Bone} {p.Part.Finish} {p.Place}"));
                if (of == _of) return news;
                All = await Task.Run(() => Find(parts));
                (_of, news) = (of, true);
            }
        }
        finally { _busy = false; }
    }

    public static List<LampShape> Find(IReadOnlyList<LampPart> parts)
    {
        var pieces = new List<LampShapes.Loose>();
        var lamps = new List<(Vector3 Min, Vector3 Max)>();
        void Add(LampPart p, Func<Vector3, Vector3, bool> takes)
        {
            var loose = LooseOf(p.Meshes);
            var corners = new Dictionary<int, List<Vector3>>();
            for (int n = 0; n < loose.Count; n++)
            {
                var (min, max) = BoxAt(loose.Boxes[n], p.Place);
                if (takes(min, max)) corners[n] = new(3 * loose.Triangles[n]);
            }
            if (corners.Count == 0) return;
            for (int m = 0; m < p.Meshes.Count; m++)
            {
                var (at, idx) = (p.Meshes[m].Geometry.Positions!, p.Meshes[m].Geometry.TriangleIndices!);
                for (int i = 0; i + 2 < idx.Count; i += 3)
                    if (corners.TryGetValue(loose.Of(m, i / 3), out var to))
                        for (int k = 0; k < 3; k++) to.Add(Vector3.Transform(new Vector3(at[idx[i + k]].X, at[idx[i + k]].Y, at[idx[i + k]].Z), p.Place));
            }
            var lamp = IsLamp(p.Part) ? LampOf(p.Part.Bone) : null;
            pieces.AddRange(corners.Select(c => new LampShapes.Loose(p.Part.Id, c.Key, lamp, c.Value)));
        }
        foreach (var p in parts.Where(p => IsLamp(p.Part))) Add(p, (min, max) => { lamps.Add((min, max)); return true; });
        // what lies within a lamp may have come as chrome or plastic
        lamps.RemoveAll(b => (b.Max - b.Min).Length() is < 0.08f or > 1.2f);
        var room = new Vector3(0.005f);
        foreach (var p in parts.Where(p => !IsLamp(p.Part) && p.Part.Finish is not ("#00" or "livery" or "gauges" or PartPictures.Look or PartPictures.Shines)))
            Add(p, (min, max) => lamps.Any(b => Vector3.Min(b.Min - room, min) == b.Min - room && Vector3.Max(b.Max + room, max) == b.Max + room));
        return LampShapes.Find(pieces);
    }

    private static (Vector3 Min, Vector3 Max) BoxAt((Vector3 Min, Vector3 Max) box, Matrix4x4 place)
    {
        var c = Enumerable.Range(0, 8).Select(i => Vector3.Transform(new Vector3((i & 1) == 0 ? box.Min.X : box.Max.X, (i & 2) == 0 ? box.Min.Y : box.Max.Y, (i & 4) == 0 ? box.Min.Z : box.Max.Z), place)).ToList();
        return (c.Aggregate(Vector3.Min), c.Aggregate(Vector3.Max));
    }

    // ---- for a lamp ----

    /// <summary>The spots that a lamp can go to, the best first.</summary>
    public List<LampShape> For(PartState? lamp) => lamp is not { Light: true } || VehicleLamps.KindOf(lamp.Bone) is not { Outside: true, IsPlace: false, Id: not "platelight" } ? new()
        : LampShapes.For(lamp.Bone, _car.Pivot(lamp), All);

    private Vector3 At(PartState lamp) => _car.Pivot(lamp) + lamp.Pose.Move;

    /// <summary>The spot a lamp is on, or null.</summary>
    public LampShape? Under(PartState lamp) => For(lamp).Where(s => s.DistanceTo(At(lamp)) < On).OrderBy(s => s.DistanceTo(At(lamp))).FirstOrDefault();

    /// <summary>What a lamp took as its own shape.</summary>
    private List<PartState> Taken(PartState lamp) => _car.Project.Parts.Where(p => p.Strip != null && Same(LampOf(p.Bone), lamp.Bone)).ToList();

    public bool Shines(PartState lamp) => Taken(lamp).Count > 0;

    /// <summary>Whether "all of it shines" is to be offered: the lamp is on something that isn't its own already.</summary>
    public bool CanShine(PartState lamp) => LampShapes.TakesStrips(lamp.Bone) && !lamp.Hidden && (Shines(lamp) || Under(lamp) is { } s && (s.Lamp == null || !Same(s.Lamp, lamp.Bone)));

    // ---- dragging ----

    public void Begin(PartState lamp) => (_start, Held) = (lamp.Light ? lamp : null, null);

    /// <summary>The pose of a dragged lamp: on the spot it is near on the screen, or as it is.</summary>
    /// <param name="free">it isn't drawn to them (Ctrl)</param>
    public PartPose Drag(PartState lamp, PartPose pose, IViewCamera camera, bool free)
    {
        Held = null;
        if (free || !Snap || LampShapes.Draw(_car.Pivot(lamp) + pose.Move, For(lamp), camera) is not { } to) return pose;
        Held = to.Shape;
        return pose with { Move = to.Place - _car.Pivot(lamp) };
    }

    /// <summary>A lamp was let go: on a strip it takes it, and away from its own one it gives that back. It undoes with the dragging.</summary>
    public async Task DropAsync()
    {
        var (start, on) = (_start, Held);
        (_start, Held) = (null, null);
        if (start == null || _car.Project[start.Id] is not { } lamp || lamp.Pose.Move == start.Pose.Move) return;
        if (on is { IsLong: true } && LampShapes.TakesStrips(lamp.Bone)) await ChangeAsync(lamp, on, null, "drag");
        else if (Shines(lamp) && !Taken(lamp).Any(p => All.Any(s => s.Of.Any(o => o.Part == p.Id) && s.DistanceTo(At(lamp)) < On))) await ChangeAsync(lamp, null, null, "drag");
    }

    // ---- by the buttons ----

    /// <summary>Puts a lamp on a spot, and has it shine from all of a strip.</summary>
    public Task PutAsync(PartState lamp, LampShape on) => ChangeAsync(lamp, on.IsLong && LampShapes.TakesStrips(lamp.Bone) ? on : null, LampShapes.PlaceOn(on, on.Middle), "");

    /// <summary>All of what the lamp is on shines with it, or only the lamp again.</summary>
    public Task ShineAsync(PartState lamp, bool all) => !all ? ChangeAsync(lamp, null, null, "") : Under(lamp) is { } s ? ChangeAsync(lamp, s, null, "") : Task.CompletedTask;

    /// <summary>In one step: the lamp's place, the shape that is its own from now on, and what it had before given back; with the lamp across from it.</summary>
    private async Task ChangeAsync(PartState lamp, LampShape? shape, Vector3? place, string key)
    {
        var project = _car.Project;
        var before = project.Parts;
        var other = _car.Partner(lamp);
        var poses = new Dictionary<int, PartPose>();
        if (place is { } at)
        {
            poses[lamp.Id] = lamp.Pose with { Move = at - _car.Pivot(lamp) };
            if (other != null) poses[other.Id] = _car.MirroredPose(lamp with { Pose = poses[lamp.Id] }, other);
        }
        var to = new List<(PartState Lamp, LampShape Shape)>();
        if (shape != null)
        {
            to.Add((lamp, shape));
            if (other != null && LampShapes.Across(shape, All) is { } across) to.Add((other, across));
        }
        var cut = await TakeAsync(to);
        // something else was changed meanwhile: its parts are others now
        if (_car.Project != project || project.Parts != before) return;
        var lamps = other == null ? new[] { lamp } : new[] { lamp, other };
        var back = lamps.SelectMany(l => to.FirstOrDefault(t => t.Lamp.Id == l.Id).Shape is { } s ? Taken(l).Where(p => s.Of.All(o => o.Part != p.Id)) : shape == null ? Taken(l) : new()).Select(p => p.Id).ToHashSet();
        project.Into(cut, p => back.Contains(p.Id) && p.Strip is { } home ? p with { Bone = home.Bone, Finish = home.Finish, Label = home.Label, Strip = null }
            : lamps.Any(l => l.Id == p.Id) && (shape != null || place != null) ? p with { Pose = poses.GetValueOrDefault(p.Id) ?? p.Pose, Hidden = false } : p, key);
        _car.Edited();
    }

    /// <summary>What becomes of each part that shapes are taken from: the rest of it, and the shapes as parts of their own on the lamps' glass.</summary>
    private async Task<Dictionary<int, IReadOnlyList<PartState>>> TakeAsync(IReadOnlyList<(PartState Lamp, LampShape Shape)> to)
    {
        var made = new Dictionary<int, IReadOnlyList<PartState>>();
        var parts = _car.LampParts().ToDictionary(p => p.Part.Id);
        foreach (var id in to.SelectMany(t => t.Shape.Of.Select(o => o.Part)).Distinct())
        {
            if (!parts.TryGetValue(id, out var of)) continue;
            var loose = LooseOf(of.Meshes);
            var gone = new HashSet<int>();
            var jobs = to.Where(t => t.Shape.Lamp == null || !Same(t.Shape.Lamp, t.Lamp.Bone))
                .Select(t => (t.Lamp, Pieces: t.Shape.Of.Where(o => o.Part == id && o.Piece < loose.Count && gone.Add(o.Piece)).Select(o => o.Piece).ToHashSet())).Where(j => j.Pieces.Count > 0).ToList();
            if (jobs.Count == 0) continue;
            if (jobs.Count == 1 && gone.Count == loose.Count) { made[id] = new[] { On_(of.Part, jobs[0].Lamp) }; continue; }
            string Write(IReadOnlySet<int> some, bool others) => LoosePieces.Write(of.Scene, of.Meshes, of.Meshes.Select((_, m) => loose.Of(of.Meshes, m, some, others)).ToList());
            var files = await Task.Run(() => jobs.Select(j => Write(j.Pieces, false)).Prepend(gone.Count == loose.Count ? null : Write(gone, true)).ToList());
            var list = new List<PartState>();
            for (int i = 0; i < files.Count; i++)
            {
                if (files[i] is not { } file) continue;
                var p = of.Part with { Source = of.Part.Source! with { From = file, Pieces = Array.Empty<string>() } };
                list.Add(await _car.PosedAsync(of.Part, i == 0 ? p : On_(p, jobs[i - 1].Lamp) with { Replaces = Array.Empty<string>() }));
            }
            made[id] = list;
        }
        return made;
    }

    /// <summary>A piece as a lamp's own shape: it hangs on the lamp's glass, which is what the backend lights (parts/glow.rs).</summary>
    private PartState On_(PartState p, PartState lamp)
    {
        var bone = _car.Project.Parts.Where(x => x is { IsStock: true, OnCar: true } && Same(LampOf(x.Bone), lamp.Bone)).OrderBy(x => x.Bone.Contains("glass", StringComparison.OrdinalIgnoreCase) ? 0 : 1).FirstOrDefault()?.Bone ?? lamp.Bone;
        var finish = IsLamp(p) ? p.Finish : VehicleLamps.KindOf(lamp.Bone).Id is "taillight" or "brakelight" ? "lamp:red" : "lamp:clear";
        return p with { Bone = bone, Finish = finish, Label = $"{lamp.Label}: its shape", Was = null, Joined = null, JoinedFrom = null, Strip = p.Strip ?? new(p.Bone, p.Finish, p.Label) };
    }
}
