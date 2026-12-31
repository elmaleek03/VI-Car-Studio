using System.Numerics;
using GTA6TechStudio.Scene;
using GTA6TechStudio.Services;

namespace GTA6TechStudio;

// the lamps and the car's other places, its light at night, and its license plates
public sealed partial class PartsDesk
{
    private List<(PartState Of, PartState Other)> OtherSides(IEnumerable<PartState> lamps)
    {
        if (Tab != PartTab.Lights || !BothSides) return new();
        var list = lamps.Where(p => p.Light).ToList();
        return list.Select(p => (Of: p, Other: OtherLamp(p))).Where(x => x.Other != null && list.All(p => p.Id != x.Other.Id)).Select(x => (x.Of, x.Other!)).ToList();
    }

    /// <summary>The lamp across from one, or null.</summary>
    public PartState? OtherLamp(PartState p)
    {
        if (!CarBench.IsPlace(p)) return PartNames.OtherSide(p.Bone) is { } name ? Project.Parts.FirstOrDefault(x => x.Light && x.Bone == name) : null;
        // an exhaust's name doesn't tell its side: the one across from it is the one that is there
        var at = Bench.Pivot(p) + p.Pose.Move;
        if (MathF.Abs(at.X) < 0.04f) return null;
        return Project.Parts.Where(x => x.Light && x.Id != p.Id && x.Hidden == p.Hidden && VehicleLamps.KindOf(x.Bone) == VehicleLamps.KindOf(p.Bone))
            .Select(x => (Of: x, Off: Vector3.Distance(Bench.Pivot(x) + x.Pose.Move, at * new Vector3(-1, 1, 1)))).Where(x => x.Off < 0.04f).OrderBy(x => x.Off).Select(x => x.Of).FirstOrDefault();
    }

    /// <summary>The lights that go with a number plate: those at its end of the car.</summary>
    private IEnumerable<int> PlateLights(PartState plate) => Project.Parts.Where(x => x.Light && VehicleLamps.KindOf(x.Bone).Id == "platelight" && (x.Fit.M43 < 0) == (plate.Fit.M43 < 0)).Select(x => x.Id);

    /// <summary>How <paramref name="other"/> shines as <paramref name="p"/> does, seen in a mirror.</summary>
    private PartPose MirroredPose(PartState p, PartState other)
    {
        var at = Bench.Pivot(p) + p.Pose.Move;
        return new PartPose { Move = new Vector3(-at.X, at.Y, at.Z) - Bench.Pivot(other), Turn = MirrorTurn(p.Pose.Turn) };
    }

    private void ChangeLamps(Func<PartState, PartState> change, string key = "")
    {
        var lamps = Selected.Where(p => p.Light).ToList();
        Change(lamps.Concat(OtherSides(lamps).Select(o => o.Other)).Select(p => p.Id).ToList(), change, key);
    }

    /// <param name="key">changes in a row of one name undo as one</param>
    public void Tune(Func<LampTune, LampTune> change, string key = "") => ChangeLamps(p =>
    {
        var tune = change(p.Tune ?? LampTune.Stock);
        return p with { Tune = tune.IsStock ? null : tune };
    }, key.Length == 0 ? "" : $"lamps {string.Join(",", Selection)} {key}");

    /// <summary>All lamps of the kind of the one picked.</summary>
    public List<PartState> SameKind() => Primary is not { Light: true } p ? new() : Project.Parts.Where(x => x.Light && x.Id != p.Id && VehicleLamps.KindOf(x.Bone) == VehicleLamps.KindOf(p.Bone)).Append(p).ToList();

    /// <summary>A lamp's colour as on the screen.</summary>
    public Vector4 ColourOf(PartState p)
    {
        if (CarBench.IsPlace(p)) return VehicleLamps.KindOf(p.Bone).Id switch { "plate" => new(0.85f, 0.87f, 0.9f, 1), "exhaust" => new(1f, 0.45f, 0.1f, 1), _ => new(0.55f, 0.6f, 0.65f, 1) };
        var c = p.Tune?.Colour is { } hex ? LampTune.Parts(hex) : Bench.Lamps?.Of(p.Bone)?.Light.Colour.Select(v => (float)v / 255).ToArray() ?? new[] { 1f, 0.8f, 0.4f };
        return new(c[0], c[1], c[2], 1);
    }

    /// <summary>What there is to say of a lamp or place.</summary>
    public string About(PartState p)
    {
        var kind = VehicleLamps.KindOf(p.Bone);
        if (kind.IsPlace) return (kind.Id, p.Hidden) switch
        {
            ("exhaust", false) => "Fumes and backfire come out here, the way the arrow points.",
            ("exhaust", true) => "Off: nothing comes out here.",
            ("plate", false) => "The license plate sits here and looks the way the arrow points.",
            ("plate", true) => "Off: the car has no license plate here.",
            (_, false) => "The engine smokes from here when it is broken.",
            _ => "Off: no smoke comes from here."
        };
        return p.Hidden ? "Off: the game finds no lamp here." : Bench.Lamps == null ? "Reading the game's lights…"
            : Bench.Lamps.Of(p.Bone) == null ? "The game hangs no light on this one, unless a tuning part does."
            : Bench.Lamps.Also is { Count: > 0 } also ? also.Count <= 6 ? $"Colour and beam also change on: {string.Join(", ", also)}"
            : $"Colour and beam also change on {also.Count} other vehicles that have the same light: {string.Join(", ", also.Take(4))}…" : "";
    }

    // ---- over the car in the view ----

    private static readonly Vector4 SelectedLamp = new(0.25f, 0.75f, 1, 1);

    private static readonly Vector4 HitboxInk = new(0.25f, 0.88f, 1, 0.8f);
    /// <summary>What the car is hit by, two places a line; null when it isn't shown. Gone at the next change: it is as the car was.</summary>
    public IReadOnlyList<Vector3>? Hitbox { get; set; }

    /// <summary>Draws the lamps with their beams, the hitbox and the handles.</summary>
    public void Paint(Overlay over)
    {
        if (Tab == PartTab.Lights)
            foreach (var p in Project.Parts.Where(p => p.Light && InView(p)))
            {
                bool selected = Selection.Contains(p.Id);
                var (place, colour) = (Bench.Place(p), ColourOf(p));
                if (!Night && (AllBeams || selected) && Bench.Lamps?.Of(p.Bone)?.Light is { } light)
                {
                    // as wide as the light ends, and longer the further it reaches (not to scale: a headlight's is 40 m)
                    var tune = p.Tune ?? LampTune.Stock;
                    float length = light.Power * tune.Power <= 0 ? 0.001f : 0.5f * MathF.Sqrt((float)(light.Reach * tune.Reach)), angle = (float)Math.Min(light.Outer * tune.Width, 80) * MathF.PI / 180;
                    over.Cone(over.Within, place, Vector3.Zero, new(0, 0, -length * MathF.Cos(angle)), length * MathF.Sin(angle), colour with { W = selected ? 0.24f : 0.12f }, 32, shaded: false);
                }
                if (Night && !selected) continue;
                var ink = selected ? SelectedLamp : colour;
                if (CarBench.IsPlate(p))
                {
                    var c = new[] { (-1, -1), (1, -1), (1, 1), (-1, 1) }.Select(s => Vector3.Transform(new Vector3(s.Item1 * Plates.Width / 2, s.Item2 * Plates.Height / 2, 0), place)).ToArray();
                    if (!selected || !HasPlate(p)) { over.Triangle(over.Above, c[0], c[1], c[2], ink with { W = 0.45f }); over.Triangle(over.Above, c[0], c[2], c[3], ink with { W = 0.45f }); }
                    for (int i = 0; i < 4; i++) over.Line(over.Above, c[i], c[(i + 1) % 4], ink, 2);
                    over.Cone(over.Above, place, new(0, 0, -0.09f), new(0, 0, -0.01f), 0.015f, ink);
                    continue;
                }
                over.Cone(over.Above, place, new(0, 0, -0.16f), new(0, 0, -0.04f), 0.02f, ink);
                over.Dot(over.Above, place.Translation, 0.033f, new(0, 0, 0, 0.8f));
                over.Dot(over.Above, place.Translation, 0.028f, ink);
            }
        PaintSpots(over);
        if (Hitbox is { } box)
            for (int i = 0; i + 1 < box.Count; i += 2) over.Line(over.Above, box[i], box[i + 1], HitboxInk, 1.2f);
        over.Add(Handles(over.Camera));
    }

    // ---- at night ----

    /// <summary>The car is seen at night with its lamps on.</summary>
    public bool Night { get; set; }
    /// <summary>What the driver has switched on: high beams, fog lights, brakes, indicators, reversing.</summary>
    public HashSet<string> Switched { get; } = new();
    public static readonly (string Kind, string Name)[] Switches = { ("highbeam", "High beams"), ("foglight", "Fog lights"), ("brakelight", "Brakes"), ("indicator", "Indicators"), ("reversinglight", "Reversing") };
    /// <summary>Lit whenever the headlights are.</summary>
    private static readonly string[] AlwaysLit = { "headlight", "drlight", "taillight", "marker", "platelight", "neon" };

    /// <summary>The light on the ground, as a picture, and the lamps it is of.</summary>
    public sealed record NightView(byte[] Ground, float Height, IReadOnlyList<(PartState Part, NightLamp Lamp)> Lamps);
    private NightView? _nightView;
    private string _nightOf = "";

    public bool Has(string kind) => Project.Parts.Any(p => p.Light && VehicleLamps.KindOf(p.Bone).Id == (kind == "highbeam" ? "headlight" : kind));

    /// <summary>The light a lamp shines now: the headlights' low or high beam where one bone has both.</summary>
    private LampLight? LitAs(PartState p)
    {
        if (p.Hidden || Bench.Lamps?.All(p.Bone) is not { Count: > 0 } all) return null;
        var kind = VehicleLamps.KindOf(p.Bone).Id;
        if (!AlwaysLit.Contains(kind) && !Switched.Contains(kind)) return null;
        return kind == "headlight" && !Switched.Contains("highbeam") ? all.FirstOrDefault(l => l.Low) ?? all[^1] : all[0];
    }

    /// <summary>Reckons the light of the lamps as they stand and are tuned now. True when there is something new to show.</summary>
    public async Task<bool> LightUpAsync()
    {
        if (!Night) { (_nightView, _nightOf) = (null, ""); return false; }
        await Bench.LampsAsync();
        var lit = Project.Parts.Where(p => p.Light && !CarBench.IsPlace(p)).Select(p => (Part: p, Lit: LitAs(p))).Where(x => x.Lit is { } l && l.Light.Power * (x.Part.Tune?.Power ?? 1) > 0).ToList();
        var pictures = await NightLights.PicturesAsync(lit.Select(l => l.Lit!.Light.Picture).OfType<string>());
        var lamps = lit.Select(l =>
        {
            var (tune, place, c, of) = (l.Part.Tune ?? LampTune.Stock, Bench.Place(l.Part), ColourOf(l.Part), l.Lit!.Light);
            Vector3 Turned(Vector3 v) => Vector3.Normalize(Vector3.TransformNormal(v, place));
            return (l.Part, Lamp: new NightLamp(place.Translation, Turned(-Vector3.UnitZ), Turned(Vector3.UnitX), Turned(Vector3.UnitY), new Vector3(c.X, c.Y, c.Z), (float)(of.Power * tune.Power), (float)(of.Reach * tune.Reach),
                (float)Math.Min(of.Outer * tune.Width, 88), of.Picture is { } name ? pictures.GetValueOrDefault(name) : null));
        }).ToList();
        var now = string.Join("|", lamps.Select(l => $"{l.Lamp.At:0.000}{l.Lamp.Way:0.000}{l.Lamp.Up:0.000}{l.Lamp.Colour}{l.Lamp.Power}{l.Lamp.Reach}{l.Lamp.Outer}"));
        if (_nightView != null && now == _nightOf) return false;
        float ground = Bench.Scene.Pieces.Where(p => p.Wheel).Select(p => Bench.StockShape(p.Name)?.Min.Y).OfType<float>().DefaultIfEmpty(Car.Min.Y).Min();
        var png = await Task.Run(() => Pictures.Png(NightLights.Width, NightLights.Height, NightLights.Ground(lamps.Select(l => l.Lamp).ToList(), ground), SkiaSharp.SKAlphaType.Unpremul));
        if (!Night) return false;
        (_nightView, _nightOf) = (new(png, ground, lamps), now);
        return true;
    }

    /// <summary>The bone of the lamp that a piece belongs to: its glass and what shines behind it.</summary>
    private static string LampBoneOf(PartState p) => p.Bone.EndsWith("_glass", StringComparison.OrdinalIgnoreCase) ? p.Bone[..^6] : p.Bone;

    /// <summary>How a piece of a lamp that is on looks (as on the screen), or null.</summary>
    private Vector3? LitFace(PartState p) => _nightView?.Lamps.Where(l => l.Part.Bone.Equals(LampBoneOf(p), StringComparison.OrdinalIgnoreCase)).Select(l => (Vector3?)NightLights.Face(l.Lamp.Colour, l.Lamp.Power)).FirstOrDefault();

    /// <summary>Where a lamp is seen from outside: before its glass, or a little before the lamp of a car whose glass is of one piece.</summary>
    private Vector3 FaceOf(PartState part, NightLamp lamp)
    {
        var glass = Project.Parts.Where(p => !p.Light && InView(p) && Bench.ShapeOf(p) != null && LampBoneOf(p).Equals(part.Bone, StringComparison.OrdinalIgnoreCase)).ToList();
        if (glass.Count == 0) return lamp.At + lamp.Way * 0.12f;
        var (min, max) = BoxOf(glass);
        var half = (max - min) / 2;
        // a strip across the whole car glows where its lamp is
        var middle = half.Length() > 0.35f ? Vector3.Clamp(lamp.At, min, max) : (min + max) / 2;
        return middle + lamp.Way * (Vector3.Dot(Vector3.Abs(lamp.Way), half) + 0.02f);
    }

    // ---- license plates ----

    private bool _platesRead;
    public (uint? Style, string? Text, bool Front, int Versions) PlateStock { get; private set; }

    public List<PartState> PlatePlaces() => Project.Parts.Where(CarBench.IsPlate).OrderBy(p => p.Bone == "plate_r" ? 0 : 1).ToList();
    /// <summary>The place that keeps how the vehicle's plates look.</summary>
    private PartState? PlateKeeper => PlatePlaces().FirstOrDefault();
    public bool HasPlaces => PlateKeeper != null;
    public PlateLook Look => PlateKeeper?.Plate ?? PlateLook.Stock;

    /// <summary>Reads what the game has for the vehicle. What it returns is something to tell.</summary>
    public async Task<string?> ReadPlatesAsync()
    {
        if (!_platesRead) PlateStock = Plates.StockOf(await VehicleData.GetAsync(), Bench.Vehicle.Name);
        bool first = !_platesRead;
        _platesRead = true;
        if (Look.Picture is { } picture && !await Plates.ReadyAsync(picture, Bench.Folder)) return $"{picture.Title}: the plate's picture is gone. Pick it again.";
        if (first) Tell();
        return null;
    }

    public List<(PlateDesign? Design, uint? Part, string Name, string Detail)> PlateRows(string text, string? group)
    {
        text = text.Trim();
        bool small = Plates.IsSmall(PlateStock.Style);
        var rows = Plates.Designs.Where(d => !small || d.Small != 0).Where(d => text.Length > 0 ? $"{d.Name} {d.Line} {d.Group}".Contains(text, StringComparison.OrdinalIgnoreCase) : group is null or AllPlates || d.Group == group)
            .Select(d => ((PlateDesign?)d, (uint?)(small ? d.Small : d.Part), d.Name, d.Group)).ToList();
        if (text.Length == 0) rows.Insert(0, (null, null, "As in the game", Plates.DesignOf(PlateStock.Style)?.Name ?? ""));
        return rows;
    }

    public void ChangePlate(Func<PlateLook, PlateLook> change, string key = "")
    {
        if (PlateKeeper is not { } keeper || change(Look) is var look && look == Look) return;
        Change(new[] { keeper.Id }, p => p with { Plate = look.IsStock ? null : look }, key);
    }

    public async Task UsePlatePictureAsync(string file)
    {
        var picture = await Plates.PickedAsync(file, Look.Picture, Bench.Folder == null ? null : Path.GetFileName(Bench.Folder));
        await Plates.ReadyAsync(picture, Bench.Folder);
        ChangePlate(l => l with { Picture = picture });
    }

    public async Task StretchPlateAsync(bool full)
    {
        if (Look.Picture is not { } picture || picture.Stretch == full) return;
        var to = picture with { Stretch = full };
        await Plates.ReadyAsync(to, Bench.Folder);
        ChangePlate(l => l.Picture == picture ? l with { Picture = to } : l);
    }

    public bool IsBare => Look.Bare && Look.Picture != null || Plates.IsBare(Look.Part ?? PlateStock.Style);
    private string? PlateText => IsBare ? "" : Look.Text is { } own ? Plates.Placed(own) : PlateStock.Text;
    /// <summary>The plate as it will look: BGRA, half as high as it is wide.</summary>
    public byte[] PlatePicture(int width) => Plates.Picture(Look.Part ?? PlateStock.Style, PlateText, width, Look.Picture);

    /// <summary>Whether a plate is at this place, as far as it is known here.</summary>
    private bool HasPlate(PartState place) => !place.Hidden && (place.Bone != "plate_f" || (Look.Front ?? PlateStock.Front));

    private readonly Dictionary<string, Shape> _plateShapes = new();

    /// <summary>The plates on the car: on their own tab, and on every other once they are changed.</summary>
    private List<(PartState Place, Shape Shape)> PlatesNow()
    {
        if (!_platesRead || Tab != PartTab.Plates && !Night && Look.IsStock) return new();
        var places = PlatePlaces().Where(HasPlate).ToList();
        if (places.Count == 0) return new();
        var file = Plates.Model(Look.Part ?? PlateStock.Style, PlateText, Look.Picture);
        if (!_plateShapes.TryGetValue(file, out var shape))
        {
            var scene = SceneBuilder.Build(GltfDocument.Load(file));
            _plateShapes[file] = shape = CarBench.MakeShape(scene, scene.Meshes)!;
        }
        return places.Select(p => (p, shape)).ToList();
    }
}
