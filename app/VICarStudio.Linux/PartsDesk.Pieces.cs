using System.Numerics;
using GTA6TechStudio.Scene;
using GTA6TechStudio.Services;

namespace GTA6TechStudio;

// single pieces of a converted car's parts, and what opens
public sealed partial class PartsDesk
{
    private sealed record Picks(Shape Shape, HashSet<int> Pieces);

    private readonly Dictionary<int, Picks> _picks = new();
    private readonly Dictionary<(Shape, bool), LoosePieces> _loose = new();
    private (ViewRay Ray, int Depth)? _clicked;

    /// <summary>A click picks single things, not whole parts.</summary>
    public bool Pieces { get; private set; }
    /// <summary>Pieces end at sharp edges too.</summary>
    public bool Finer { get; private set; }
    public bool CanPick => Tab is PartTab.Parts or PartTab.Upgrades && Project.Parts.Any(HasPieces);
    /// <summary>The game's own parts are one piece.</summary>
    public static bool HasPieces(PartState p) => p is { Light: false, Source.FromGame: false };
    public int PickedCount => _picks.Sum(k => k.Value.Pieces.Count);
    public int PickedTriangles => _picks.Sum(k => k.Value.Pieces.Sum(n => Loose(k.Value.Shape).Triangles[n]));
    public IEnumerable<string> PickedOf => _picks.Keys.Select(id => Project[id]!.Label).Distinct();

    private LoosePieces Loose(Shape shape) => _loose.TryGetValue((shape, Finer), out var l) ? l : _loose[(shape, Finer)] = new LoosePieces(shape.Meshes, Finer);

    public void SetPieces(bool on)
    {
        if (on && !CanPick) return;
        Pieces = on;
        if (on) Selection.Clear();
        Tell();
    }

    public void SetFiner(bool finer)
    {
        Finer = finer;
        _picks.Clear();   // the pieces have other numbers
        Tell();
    }

    public void PickNone() { _picks.Clear(); _clicked = null; Select(0); }

    /// <summary>Picks the piece a ray meets, or, met again at the same spot, the one behind it. False: it is for the other ways to click.</summary>
    private bool ClickPiece(ViewRay ray, bool more)
    {
        var hits = new List<(PartState Part, int Mesh, int Triangle, float Far)>();
        var met = new List<(int Triangle, float Far)>();
        foreach (var p in Project.Parts.Where(p => !p.Light && InView(p)))
        {
            if (Bench.ShapeOf(p) is not { } s) continue;
            for (int m = 0; m < s.Meshes.Count; m++)
            {
                met.Clear();
                Picking.Hit(ray, s.Meshes[m].Geometry, Shown(p), out _, met);
                hits.AddRange(met.Select(t => (p, m, t.Triangle, t.Far)));
            }
        }
        hits.Sort((a, b) => a.Far.CompareTo(b.Far));
        if (Tab == PartTab.Upgrades ? hits.Count == 0 || KeyOf(hits[0].Part) != Upgrade : hits.Count > 0 && hits[0].Part.Option != null) return false;
        if (hits.Count == 0 || !HasPieces(hits[0].Part))
        {
            _clicked = null;
            if (more) return true;
            _picks.Clear();
            if (hits.Count > 0) Hint = $"{hits[0].Part.Label} is the game's own and one piece. Choose Select to pick it.";
            Tell();
            return true;
        }
        var deep = hits.Where(h => HasPieces(h.Part) && (Tab != PartTab.Upgrades || KeyOf(h.Part) == Upgrade)).Select(h => (h.Part, Piece: Loose(Bench.ShapeOf(h.Part)!).Of(h.Mesh, h.Triangle))).Distinct().ToList();
        int depth = !more && _picks.Count > 0 && _clicked is { } last && last.Ray.Origin == ray.Origin && Vector3.Dot(last.Ray.Direction, ray.Direction) > 1 - 1e-5f ? (last.Depth + 1) % deep.Count : 0;
        Pick(deep[depth].Part, new[] { deep[depth].Piece }, more);
        _clicked = more ? null : (ray, depth);
        return true;
    }

    private void Pick(PartState part, IReadOnlyCollection<int> pieces, bool more)
    {
        if (!more) _picks.Clear();
        if (!_picks.TryGetValue(part.Id, out var on)) on = _picks[part.Id] = new Picks(Bench.ShapeOf(part)!, new());
        // one that was picked is let go
        if (more && pieces.All(on.Pieces.Contains)) on.Pieces.ExceptWith(pieces); else on.Pieces.UnionWith(pieces);
        if (on.Pieces.Count == 0) _picks.Remove(part.Id);
        Tell();
    }

    public List<(Vector3 Min, Vector3 Max)> PickedBoxes() => _picks.SelectMany(k => k.Value.Pieces.Select(n => BoxAt(Loose(k.Value.Shape).Boxes[n], Shown(Project[k.Key]!)))).ToList();

    /// <summary>Picks the pieces within the picked ones too, of every material: a lamp's bulb, a bumper's bolts.</summary>
    public void PickInside()
    {
        if (_picks.Count == 0) return;
        var room = new Vector3(0.005f);
        // as all is when shut; what is on the hood is not what lies under it
        var boxes = _picks.SelectMany(k => k.Value.Pieces.Select(n => (Box: BoxAt(Loose(k.Value.Shape).Boxes[n], Bench.Place(Project[k.Key]!)), On: OpeningOf(Project[k.Key]!.Bone)))).ToList();
        foreach (var p in Project.Parts.Where(p => HasPieces(p) && InView(p) && (Tab != PartTab.Upgrades || KeyOf(p) == Upgrade)).ToList())
        {
            if (Bench.ShapeOf(p) is not { } shape) continue;
            var (loose, place, on) = (Loose(shape), Bench.Place(p), OpeningOf(p.Bone));
            for (int n = 0; n < loose.Count; n++)
            {
                var (min, max) = BoxAt(loose.Boxes[n], place);
                if (!boxes.Any(b => b.On == on && Vector3.Min(b.Box.Min - room, min) == b.Box.Min - room && Vector3.Max(b.Box.Max + room, max) == b.Box.Max + room)) continue;
                if (!_picks.TryGetValue(p.Id, out var pick)) pick = _picks[p.Id] = new Picks(shape, new());
                pick.Pieces.Add(n);
            }
        }
        Tell();
    }

    /// <summary>Cuts the picked pieces off their parts: gone, or (<paramref name="keep"/>) as parts of their own to go on with.</summary>
    public async Task CutAsync(bool keep)
    {
        if (_picks.Count == 0) return;
        var jobs = _picks.Select(k => (Part: Project[k.Key]!, k.Value.Shape, Loose: Loose(k.Value.Shape), k.Value.Pieces)).ToList();
        var files = await Task.Run(() => jobs.Select(j =>
        {
            if (j.Pieces.Count == j.Loose.Count) return (Left: null, Taken: null);   // all of it
            string Write(bool others) => LoosePieces.Write(j.Shape.Scene, j.Shape.Meshes, j.Shape.Meshes.Select((_, m) => j.Loose.Of(j.Shape.Meshes, m, j.Pieces, others)).ToList());
            return ((string? Left, string? Taken))(Write(true), keep ? Write(false) : null);
        }).ToList());
        static PartSource With(PartSource s, string file) => s with { From = file, Pieces = Array.Empty<string>() };
        var cuts = new Dictionary<int, (PartState? Left, PartState? Taken)>();
        foreach (var (j, f) in jobs.Zip(files))
        {
            if (f.Left == null) { cuts[j.Part.Id] = keep ? (j.Part with { Joined = null, JoinedFrom = null }, null) : (null, null); continue; }
            // each has a centre of its own: it is posed about that one from now on, and stays where it is
            async Task<PartState> Posed(PartState p)
            {
                var shape = await Bench.ShapeAsync(p.Source!);
                if (p.Pose.IsNone) return p;
                var centre = Vector3.Transform((shape.Min + shape.Max) / 2, p.Fit);
                return p with { Pose = p.Pose with { Move = Vector3.Transform(centre, p.Pose.Matrix(Bench.Pivot(j.Part))) - centre } };
            }
            var rest = await Posed(j.Part with { Source = With(j.Part.Source!, f.Left), Picture = PartPictures.Cut(j.Part.Picture, With(j.Part.Source!, f.Left)) });
            var taken = f.Taken == null ? null : await Posed(j.Part with { Source = With(j.Part.Source!, f.Taken), Picture = PartPictures.Cut(j.Part.Picture, With(j.Part.Source!, f.Taken)), Label = j.Part.Label.EndsWith(" (piece)") ? j.Part.Label : $"{j.Part.Label} (piece)", Replaces = Array.Empty<string>() });
            cuts[j.Part.Id] = (rest, taken);
        }
        var made = Project.Cut(cuts);
        _picks.Clear();
        if (keep)
        {
            Pieces = false;
            Gizmo.Mode = GizmoMode.Move;
            Selection.Clear();
            Selection.AddRange(made.Concat(cuts.Where(c => c.Value is { Left: not null, Taken: null }).Select(c => c.Key)));
        }
        Edited();
    }

    // ---- what opens: only shown, nothing of it is saved ----

    // how far the game opens them is not known: these are about what cars do
    private static readonly Opening[] Openings =
    {
        new("Driver's door", "door_dside_f", true, 65), new("Passenger's door", "door_pside_f", true, 65), new("Rear door, driver's side", "door_dside_r", true, 65),
        new("Rear door, passenger's side", "door_pside_r", true, 65), new("Hood", "bonnet_mesh", false, 50), new("Trunk", "boot_mesh", false, 55)
    };

    /// <summary>How far each opening is open now and is to be (0 to 1), by bone.</summary>
    private readonly Dictionary<string, (float Now, float To)> _open = new();
    private Dictionary<string, Opening?>? _openingOf;

    /// <summary>The openings this vehicle has: those with a piece of their own and its hinge.</summary>
    public IReadOnlyList<Opening> OpeningsHere => Openings.Where(o => Hinge(o) != null).ToList();
    public bool IsOpen(Opening o) => _open.TryGetValue(o.Bone, out var f) && f.To > 0;

    private Vector3? Hinge(Opening o) => Bench.Scene.Pieces.FirstOrDefault(p => string.Equals(p.Name, o.Bone, StringComparison.OrdinalIgnoreCase))?.Origin is { Length: 3 } at ? new Vector3(at[0], at[1], at[2]) : null;

    /// <summary>The opening a part on this bone moves with: the bone's own, or that of a piece it hangs on (a window on its door).</summary>
    private Opening? OpeningOf(string bone)
    {
        var here = OpeningsHere;
        if (_openingOf == null)
        {
            _openingOf = new(StringComparer.OrdinalIgnoreCase);
            var pieces = Bench.Scene.Pieces.GroupBy(p => p.Name, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
            foreach (var name in pieces.Keys)
            {
                Opening? found = null;
                var at = name;
                for (int i = 0; i < 32 && at != null && found == null; i++)
                {
                    var parent = pieces.GetValueOrDefault(at)?.Parent;
                    found = here.FirstOrDefault(o => Is(o, at) || parent != null && Is(o, parent));
                    at = pieces.GetValueOrDefault(at)?.On;
                }
                _openingOf[name] = found;
            }
            // a lamp without glass in the game's own model (one lent to a trunk lid) is no piece
            foreach (var l in Bench.Scene.Lights.Where(l => l.Opens != null && !_openingOf.ContainsKey(l.Bone))) _openingOf[l.Bone] = here.FirstOrDefault(o => Is(o, l.Opens!));
        }
        return _openingOf.TryGetValue(bone, out var of) ? of : here.FirstOrDefault(o => Is(o, bone));
    }

    /// <summary>Whether a bone is that of the opening: the hood's mesh hangs on the bone "bonnet", the trunk's on "boot".</summary>
    private static bool Is(Opening o, string bone) => string.Equals(o.Bone, bone, StringComparison.OrdinalIgnoreCase) || o.Bone.EndsWith("_mesh") && string.Equals(o.Bone[..^5], bone, StringComparison.OrdinalIgnoreCase);

    /// <summary>Where a part is seen: moved with its door or lid while that is open.</summary>
    public Matrix4x4 Shown(PartState p) => (Tab == PartTab.Animations || Pieces) && !p.Light && _open.Count > 0 && OpeningOf(p.Bone) is { } o && _open.TryGetValue(o.Bone, out var f) && f.Now > 0
        ? Bench.Place(p) * Swing(o, f.Now) : Bench.Place(p);

    /// <summary>The turn of an opening as far as <paramref name="share"/>, about its bone: a door about the upright, outwards; a lid across the car, upwards.</summary>
    private Matrix4x4 Swing(Opening o, float share)
    {
        var hinge = Hinge(o) ?? Vector3.Zero;
        var axis = o.Door ? Vector3.UnitY : Vector3.UnitX;
        // which way is told by where the parts on it go
        var on = Project.Parts.Where(p => !p.Light && InView(p) && Bench.ShapeOf(p) != null && OpeningOf(p.Bone) == o).ToList();
        var (min, max) = on.Count > 0 ? BoxOf(on) : (hinge, hinge);
        var middle = (min + max) / 2;
        float side = middle.X >= (Car.Min.X + Car.Max.X) / 2 ? 1 : -1;
        Matrix4x4 Turn(float degrees) => Matrix4x4.CreateTranslation(-hinge) * Matrix4x4.CreateFromAxisAngle(axis, degrees * MathF.PI / 180) * Matrix4x4.CreateTranslation(hinge);
        float Gain(float sign) => Vector3.Transform(middle, Turn(sign * o.Degrees)) - middle is var moved && o.Door ? moved.X * side : (Vector3.Transform(middle, Turn(sign * o.Degrees)) - middle).Y;
        return Turn((Gain(1) >= Gain(-1) ? 1 : -1) * o.Degrees * share * share * (3 - 2 * share));
    }

    public void OpenTo(Opening o, bool open)
    {
        _open[o.Bone] = (_open.TryGetValue(o.Bone, out var f) ? f.Now : 0, open ? 1 : 0);
        Tell();
    }

    /// <summary>Moves the openings a step on their way, which takes seven tenths of a second. False when they are all there.</summary>
    public bool SwingOn(double seconds)
    {
        bool moving = false;
        foreach (var (bone, f) in _open.ToList())
        {
            if (f.Now == f.To) continue;
            float step = (float)seconds / 0.7f, next = f.To > f.Now ? MathF.Min(f.To, f.Now + step) : MathF.Max(f.To, f.Now - step);
            _open[bone] = (next, f.To);
            moving |= next != f.To;
        }
        return moving;
    }

    // ---- the picture ----

    private readonly object _family = new();

    /// <summary>The car as it is to be seen now. It costs little: what the graphics card has of the parts stays there.</summary>
    public Scene3D Picture()
    {
        var made = new Assembled.Maker(new Scene3D { Family = _family, Night = !Night ? null : _nightView == null ? Array.Empty<Spot3D>()
            // what shines on the car, not away from it
            : _nightView.Lamps.Where(l => VehicleLamps.KindOf(l.Part.Bone).Id is not ("headlight" or "highbeam" or "foglight") && l.Lamp.Reach > 0.05f).OrderByDescending(l => l.Lamp.Power).Take(8)
                .Select(l => new Spot3D(l.Lamp.At, l.Lamp.Way, l.Lamp.Colour, l.Lamp.Power * NightLights.OnPaint, l.Lamp.Reach, l.Lamp.Outer)).ToList() });
        var looks = new Assembled.Looks(Bench);
        Assembled.AddWheels(made, Bench);
        foreach (var p in Project.Parts.Where(p => !p.Light && InView(p)))
        {
            if (Bench.ShapeOf(p) is not { } shape) continue;
            var place = Shown(p);
            var look = Night && LitFace(p) is { } face ? Assembled.Looks.Shining(face) : looks.Of(p);
            var mark = Selection.Contains(p.Id) ? new Vector4(1, 0.5f, 0.06f, 0.42f) : default;
            foreach (var m in shape.Meshes) made.Add(m, shape.Scene.Materials[m.MaterialIndex], place, look ?? looks.Of(p, shape.Scene.Materials[m.MaterialIndex]), mark);
            if (!_picks.TryGetValue(p.Id, out var on)) continue;
            var loose = Loose(on.Shape);
            for (int m = 0; m < shape.Meshes.Count; m++)
                if (Only(on.Shape, loose, m, on.Pieces) is { Length: > 0 } some) made.Add(shape.Meshes[m], shape.Scene.Materials[shape.Meshes[m].MaterialIndex], place, ("picked", x => x with { Alpha = "OPAQUE", Base = -1 }), new(1, 0.8f, 0.05f, 0.85f), some);
        }
        foreach (var (at, shape) in PlatesNow())
            foreach (var m in shape.Meshes) made.Add(m, shape.Scene.Materials[m.MaterialIndex], Bench.Place(at), Night ? PlateAtNight(at) : null);
        if (Night && _nightView is { } night) AddNight(made, night);
        return made.Scene;
    }

    /// <summary>The triangles of the picked pieces; the same array while the same are picked.</summary>
    private readonly Dictionary<(Shape, int), (string Key, int[] Some)> _only = new();
    private int[] Only(Shape shape, LoosePieces loose, int mesh, HashSet<int> pieces)
    {
        var key = $"{Finer} {string.Join(",", pieces.Order())}";
        if (_only.TryGetValue((shape, mesh), out var had) && had.Key == key) return had.Some;
        var some = loose.Of(shape.Meshes, mesh, pieces).ToArray();
        _only[(shape, mesh)] = (key, some);
        return some;
    }

    /// <summary>A plate in the light of its lamps, or hardly seen at all.</summary>
    private (string, Func<Material3D, Material3D>)? PlateAtNight(PartState plate)
    {
        var ids = PlateLights(plate).ToHashSet();
        var c = _nightView?.Lamps.Where(l => ids.Contains(l.Part.Id)).Select(l => (Vector3?)(new Vector3(0.35f) + 0.5f * l.Lamp.Colour)).FirstOrDefault() ?? new Vector3(0.07f, 0.075f, 0.085f);
        return ($"plate {c}", m => m with { Colour = m.Colour * new Vector4(Assembled.Looks.Linear(c), 1), Unlit = true });
    }

    private void AddNight(Assembled.Maker made, NightView night)
    {
        const float s = NightLights.Side, a = NightLights.Ahead, b = NightLights.Behind;
        made.Square(night.Ground, "ground", new Vector3[] { new(-s, night.Height, -a), new(s, night.Height, -a), new(s, night.Height, b), new(-s, night.Height, b) });
        foreach (var (part, lamp) in night.Lamps)
        {
            // a plate's lamps are hidden over it; from behind a lamp doesn't glow
            if (VehicleLamps.KindOf(part.Bone).Id == "platelight") continue;
            var (at, size) = (FaceOf(part, lamp), NightLights.Halo(lamp.Power) / 2);
            var up = MathF.Abs(lamp.Way.Y) > 0.95f ? Vector3.UnitZ : Vector3.UnitY;
            var right = Vector3.Normalize(Vector3.Cross(lamp.Way, up)) * size;
            up = Vector3.Normalize(Vector3.Cross(right, lamp.Way)) * size;
            made.Square(Halo(lamp.Colour), $"halo {lamp.Colour}", new[] { at - right + up, at + right + up, at + right - up, at - right - up });
        }
    }

    private static readonly Dictionary<(int, int, int), byte[]> Halos = new();

    /// <summary>A soft glow in a lamp's colour: bright in the middle, thin outside.</summary>
    private static byte[] Halo(Vector3 colour)
    {
        var key = ((int)(colour.X * 32), (int)(colour.Y * 32), (int)(colour.Z * 32));
        if (Halos.TryGetValue(key, out var made)) return made;
        const int n = 64;
        var px = new byte[n * n * 4];
        for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                float dx = (x + 0.5f) / n * 2 - 1, dy = (y + 0.5f) / n * 2 - 1, v = Math.Clamp(1 - MathF.Sqrt(dx * dx + dy * dy), 0, 1);
                var c = Vector3.Lerp(colour, Vector3.One, 0.12f + 0.8f * MathF.Pow(v, 3));
                int at = (y * n + x) * 4;
                (px[at], px[at + 1], px[at + 2], px[at + 3]) = ((byte)(c.Z * 255), (byte)(c.Y * 255), (byte)(c.X * 255), (byte)(255 * MathF.Min(1, 0.85f * v * v)));
            }
        return Halos[key] = Pictures.Png(n, n, px, SkiaSharp.SKAlphaType.Unpremul);
    }
}
