using System.Numerics;
using GTA6TechStudio.Models;
using GTA6TechStudio.Services;

namespace GTA6TechStudio;

/// <summary>A part's triangles where its file has them.</summary>
public sealed record Shape(ViewScene Scene, List<ViewMesh> Meshes, Vector3 Min, Vector3 Max, int Triangles);

/// <summary>Something to tell about a car, and what puts it right.</summary>
public sealed record Finding(string Title, string Text, string? Fix = null, Action? Do = null);

/// <summary>How saving went: the mod's folder, or null and why not.</summary>
public sealed record SavedCar(string? Folder, IReadOnlyList<string> Notes, string? Wrong = null);

/// <summary>
/// A vehicle whose parts are changed, or that a converted car is put on: opened, filled and saved as a mod. It is what the Windows app's
/// PartsPage does behind its controls (Views/PartsPage*.cs), step for step, without any control: the Car Converter and the Part Editor share it.
/// </summary>
public sealed partial class CarBench
{
    public const string PaintFinish = "#00", LiveryFinish = "livery", GaugesFinish = "gauges", LampFinish = "lamp:";
    private const string OwnSet = "car.";

    public VehicleInfo Vehicle { get; }
    public VehicleScene Scene { get; }
    public ViewScene View { get; }
    public IReadOnlyList<CarOption> Options { get; }
    public PartProject Project { get; }
    /// <summary>The paint it is seen in (linear RRGGBB), or null for the game's first.</summary>
    public string? Paint { get; set; }
    /// <summary>The mod it was opened from or saved to last.</summary>
    public string? Folder { get; private set; }
    /// <summary>The model name of the new car it becomes, or null when it changes the vehicle itself.</summary>
    public string? AddOn { get; set; }
    /// <summary>What became of the upgrades and of the lamps when a converted car was put on.</summary>
    public string? UpgradeNote { get; private set; }
    public string? LampNote { get; private set; }

    private readonly Dictionary<string, Shape> _shapes = new();
    private readonly Dictionary<string, Matrix4x4> _ways = new();
    private VehicleLamps? _lamps;
    /// <summary>What the game hangs on the lamps, once <see cref="LampsAsync"/> read it.</summary>
    internal VehicleLamps? Lamps => _lamps;

    private CarBench(VehicleInfo vehicle, VehicleScene scene, ViewScene view, IReadOnlyList<CarOption> options, string? paint)
    {
        (Vehicle, Scene, View, Options, Paint) = (vehicle, scene, view, options, paint);
        foreach (var p in scene.Pieces)
            if (MakeShape(view, view.Meshes.Where(m => m.Piece == p.Name)) is { } shape) _shapes[StockKey(p.Name)] = shape;
        Project = new PartProject(vehicle.Name, vehicle.Models, scene.Pieces.Where(p => !p.Wheel).Select(p => p.Name), scene.Lights, options);
    }

    public static async Task<CarBench> OpenAsync(VehicleInfo vehicle, string? paint = null)
    {
        var scene = await Vehicles.SceneAsync(vehicle, paint);
        var view = await Task.Run(() => CarSurface.InColours(SceneBuilder.Build(GltfDocument.Load(scene.Glb))));
        var options = new List<CarOption>();
        try { options = await CarOptions.OfAsync(vehicle, scene); }
        catch (Exception ex) { App.Log($"upgrades: {vehicle.Name}: {ex}"); }
        return new(vehicle, scene, view, options, paint);
    }

    /// <summary>A mod saved before, and what of it was not found.</summary>
    public static async Task<(CarBench Bench, IReadOnlyList<string> Lost)> OpenSavedAsync(string folder)
    {
        var file = Path.Combine(folder, PartProject.FileName);
        var (name, paint, parts, forza) = PartProject.Read(file);
        var vehicle = (await Vehicles.AllAsync()).FirstOrDefault(v => v.Name == name) ?? throw new ToolException($"{name} is not in the game.");
        var b = await OpenAsync(vehicle, paint);
        var lost = new List<string>();
        // what isn't on the car is read when it is fitted
        foreach (var p in parts.Where(p => p.Option != null && p.Source is { FromGame: false } s && !File.Exists(s.From))) lost.Add($"{p.Label}: {p.Source!.From} is gone.");
        foreach (var (p, ex) in await b.ReadAsync(parts.Where(p => !p.IsStock && p.Option == null))) lost.Add($"{p.Label}: {ex.Message}");
        if (BlenderTrip.IsEdited(folder)) lost.Add("Its model was edited in Blender. That isn't seen here, and saving here takes it out: do the parts first, then export for Blender.");
        b.Project.Forza = forza;
        int missing = b.Project.Restore(parts.Where(p => p.IsStock || (p.Option == null ? b._shapes.ContainsKey(KeyOf(p.Source!)) : p.Source!.FromGame || File.Exists(p.Source.From))).ToArray());
        if (missing > 0) lost.Add($"{missing} of the vehicle's parts were not found.");
        (b.AddOn, b.Project.Title, b.Project.Clean, (b.Project.SeatsDown, b.Project.DriverAhead)) = (PartProject.AddOnOf(file), PartProject.TitleOf(file), PartProject.CleanOf(file), PartProject.SeatsOf(file));
        (b.Project.Colour, b.Project.Shine, b.Project.Coat) = PartProject.ColourOf(file);
        b.Project.Cabin = PartProject.CabinOf(file);
        (b.Folder, b.Recipe) = (folder, Conversion.Read(folder));
        return (b, lost);
    }

    // ---- shapes ----

    private static string StockKey(string piece) => "\n" + piece;
    /// <summary>What the shape of a part goes by: parts of one model have the same.</summary>
    internal static string ShapeKey(PartState p) => p.IsStock ? StockKey(p.Bone) : KeyOf(p.Source!);
    /// <summary>The shape of one of the vehicle's own pieces.</summary>
    internal Shape? StockShape(string piece) => _shapes.GetValueOrDefault(StockKey(piece));
    /// <summary>A copy of a part of the vehicle is made of the same model.</summary>
    internal void Know(PartSource source, Shape shape) => _shapes[KeyOf(source)] = shape;
    private static string KeyOf(PartSource s) => s.From + "\n" + string.Join("\n", s.Pieces);

    internal static Shape? MakeShape(ViewScene scene, IEnumerable<ViewMesh> meshes)
    {
        var list = meshes.Where(m => m.Triangles > 0).ToList();
        if (list.Count == 0) return null;
        var (min, max) = (new Vector3(float.MaxValue), new Vector3(float.MinValue));
        foreach (var m in list)
        {
            var b = SceneBuilder.BoxOf(m.Geometry);
            (min, max) = (Vector3.Min(min, At(b.Minimum)), Vector3.Max(max, At(b.Maximum)));
        }
        return new Shape(scene, list, min, max, list.Sum(m => m.Triangles));
    }

    private static Vector3 At(SharpDX.Vector3 v) => new(v.X, v.Y, v.Z);

    public Shape? ShapeOf(PartState p) => p.Light ? null : _shapes.GetValueOrDefault(p.IsStock ? StockKey(p.Bone) : KeyOf(p.Source!));
    /// <summary>A part's centre before its pose.</summary>
    public Vector3 Pivot(PartState p) => p.Light ? p.Fit.Translation : ShapeOf(p) is { } s ? Vector3.Transform((s.Min + s.Max) / 2, p.Fit) : Vector3.Zero;
    public Matrix4x4 Place(PartState p) => (p.Light ? WayOf(p) * p.Fit : p.Fit) * p.Pose.Matrix(Pivot(p));

    /// <summary>Reads the models of parts, a few at once. Tells which could not be read.</summary>
    public async Task<List<(PartState Part, Exception Wrong)>> ReadAsync(IEnumerable<PartState> parts)
    {
        var all = parts.ToList();
        var wrong = new List<(PartState Part, Exception Wrong)>();
        using var gate = new SemaphoreSlim(4);
        async Task Read(IEnumerable<PartState> some)
        {
            await gate.WaitAsync();
            try
            {
                foreach (var p in some)
                    try { await ReadAsync(p); }
                    catch (Exception ex) { wrong.Add((p, ex)); }
            }
            finally { gate.Release(); }
        }
        // those of one file one after the other: they come out of the same
        await Task.WhenAll(all.GroupBy(p => p.IsStock ? "\n" + p.Bone : p.Source!.From).ToList().Select(Read));
        return wrong.OrderBy(w => all.IndexOf(w.Part)).ToList();
    }

    private async Task ReadAsync(PartState p)
    {
        if (p.Light || ShapeOf(p) != null) return;
        if (!p.IsStock) { await ShapeAsync(p.Source!); return; }
        var model = Options.SelectMany(o => o.Models).First(m => m.Name == p.Option);
        var glb = await InCarsPaintAsync(model.Entry);
        var scene = await Task.Run(() => SceneBuilder.Build(GltfDocument.Load(glb)));
        _shapes[StockKey(p.Bone)] = MakeShape(scene, scene.Meshes) ?? throw new ToolException("It has no geometry.");
    }

    /// <summary>The shape of a new part's source, read the first time.</summary>
    public async Task<Shape> ShapeAsync(PartSource s)
    {
        if (_shapes.TryGetValue(KeyOf(s), out var known)) return known;
        string glb;
        if (!s.FromGame) glb = await Vehicles.FilePartAsync(s.From);
        else if (s.Pieces.Count == 0) glb = await InCarsPaintAsync(s.From);
        else if (Vehicle.Models[0] == s.From) glb = Scene.Glb;
        else
        {
            var vehicle = (await Vehicles.AllAsync()).FirstOrDefault(v => v.Models.Contains(s.From)) ?? throw new ToolException($"{s.From} is not in the game.");
            glb = (await Vehicles.SceneAsync(vehicle)).Glb;
        }
        // a piece of another vehicle has its trim apart from its paint, as this one has
        var scene = glb == Scene.Glb ? View : await Task.Run(() => SceneBuilder.Build(GltfDocument.Load(glb)) is var made && s.FromGame ? CarSurface.InColours(made) : made);
        return _shapes[KeyOf(s)] = MakeShape(scene, s.Pieces.Count == 0 ? scene.Meshes : scene.Meshes.Where(m => s.Pieces.Contains(m.Piece))) ?? throw new ToolException($"{s.Label} has no geometry.");
    }

    /// <summary>A vehicle's part of its own file as a glTF, in the colour of the car it is seen on.</summary>
    private Task<string> InCarsPaintAsync(string entry)
    {
        static int B(float v) => (int)MathF.Round(Math.Clamp(v, 0, 1) * 255);
        var painted = new[] { "bonnet_mesh", "bonnet", "bodyshell", "boot" }.Select(n => _shapes.GetValueOrDefault(StockKey(n))).OfType<Shape>()
            .SelectMany(s => s.Meshes.Select(m => s.Scene.Materials[m.MaterialIndex])).FirstOrDefault(m => m.BaseColorImage == null && !m.Name.StartsWith("finish"));
        return painted?.Factor is { } c ? Vehicles.PaintedAsync(entry, Paint ?? $"{B(c.Red):X2}{B(c.Green):X2}{B(c.Blue):X2}") : Vehicles.ConvertAsync(entry);
    }

    /// <summary>The piece that stands for the whole body.</summary>
    public string BodyBone() => new[] { "bodyshell", "chassis", "body" }.FirstOrDefault(n => Project.Parts.Any(p => p.IsStock && p.Bone == n))
        ?? Scene.Pieces.Where(p => !p.Wheel).MaxBy(p => p.Triangles)!.Name;

    // ---- a converted car ----

    /// <summary>A strut of the bodywork: a half of one that holds a hood or trunk lid up (<c>strut_female_*</c> on the lid, <c>strut_male_*</c> on the body)
    /// or a wing (<c>strut_01_male</c>: comet7, emerus, furia, thrax), and the brace over the engine (<c>strut_brace</c>: dominator9, vigero3).
    /// The suspension's are named otherwise.</summary>
    private static bool IsBodyStrut(string bone) => System.Text.RegularExpressions.Regex.IsMatch(bone, @"^strut_((\d+_)?(fe)?male|brace)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    /// <summary>Puts a converted car on: the vehicle keeps its wheels and what holds them.</summary>
    /// <param name="mods">the parts a mod changed are on the car, not among the upgrades; null: if they can't all be upgrades</param>
    public async Task PutCarAsync(SplitCar converted, bool? mods = null)
    {
        var car = converted.Parts;
        string? Like(params string[] pieces) => pieces.Select(n => Project.Parts.Where(p => p.IsStock && p.OnCar && p.Bone.StartsWith(n)).MinBy(p => p.Bone.Length)?.Bone).FirstOrDefault(n => n != null);
        // a door's glass is its own window's: that is the one that breaks with it
        string Window(string? on) => on?.Split('_') switch
        {
            ["door", "dside", "f", ..] => "window_lf",
            ["door", "dside", "r", ..] => "window_lr",
            ["door", "pside", "f", ..] => "window_rf",
            ["door", "pside", "r", ..] => "window_rr",
            _ => "windscreen"
        };
        string? Look(string finish, string? on) => finish switch
        {
            "paint" => PaintFinish,
            LiveryFinish => LiveryFinish,
            GaugesFinish => GaugesFinish,
            "glass" => Like(Window(on), "windscreen", "window"),
            _ when finish.StartsWith(LampFinish) => finish,
            _ => PartFinishes.Named(finish).Value
        } ?? PartFinishes.Named("plastic").Value;
        var added = Assign(converted, mods ?? (bool?)converted.Told?["shell"] == true, (part, seat) =>
        {
            // a lamp's glass is called after the lamp it lights up with
            bool lamp = part.Finish.StartsWith(LampFinish) && part.On != null;
            var tint = car.Count(p => p.On == part.On && p.Upgrade == part.Upgrade && p.Finish.StartsWith(LampFinish)) > 1 ? $" ({part.Finish[LampFinish.Length..]})" : "";
            var source = new PartSource { From = part.File, Label = lamp ? PartNames.Friendly(part.On!) + tint : CarOptions.NameOf(part) };
            return new PartState { Bone = seat, Label = source.Label, Source = source, Finish = Look(part.Finish, part.On), Whole = true };
        });
        // what isn't on the car is read when it is fitted
        if ((await ReadAsync(added.Where(p => p.OnCar))).FirstOrDefault().Wrong is { } bad) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(bad);
        Project.Forza = converted.Told?.DeepClone();
        // the suspension stays; the struts of what goes, the game car's hood, trunk and wing, go too
        Project.PutCar(added, p => PartNames.Group(p.Bone) == PartNames.Mechanical && !p.Bone.StartsWith("deform") && !p.Bone.Contains("liner") && !IsBodyStrut(p.Bone),
            await LightsForAsync(added.Where(p => p.OnCar).ToList(), converted.Lights));
        (Project.SeatsDown, Project.DriverAhead) = (converted.SeatsDown, converted.DriverAhead);
        Project.Cabin = converted.Cabin;
        // the game car's rust and odd panels are its own, not the new body's
        Project.Clean = true;
        ConvertedCars.Unsaved = Vehicle.Name;
    }

    /// <summary>Sets the vehicle's wheels to stand where a converted car's stood, and puts its own rims on where a rim of the game is free.</summary>
    /// <returns>whether the wheels were moved, and whether it has its own rims</returns>
    public async Task<(bool Moved, bool Rims)> PutWheelsAsync(SplitCar car, Action<string> say)
    {
        bool moved = false;
        try
        {
            // also when nothing is to be done: a car saved over an older one has its own wheels, not that one's
            var wheels = await WheelsAsync(say);
            if (car.Stance != null)
            {
                wheels.Set(Vehicle.Name, wheels.Fitted(Vehicle.Name, car.Stance));
                moved = wheels.IsChanged(Vehicle.Name);
            }
            if (car.OwnWheel is not { } wheel) return (moved, false);
            var catalog = wheels.Catalog;
            var like = catalog.ModelParts.GetValueOrDefault(wheels.RimOf(Vehicle.Name) ?? 0) ?? catalog.Models.First(m => !m.Tyre && m.Family == "car");
            // the same car converted again: its rim goes into its own place
            var before = wheels.Imported.FirstOrDefault(i => !i.Tyre && i.From == Path.GetFileName(wheel))?.Model;
            var now = before == null ? null : catalog.Fitting(like).FirstOrDefault(m => m.Model == before);
            var slot = now ?? wheels.FreeSlot(like);
            if (slot == null || now == null && wheels.VehiclesWith(slot.Model).Any(v => v != Vehicles.Joaat(Vehicle.Name)))
            {
                App.Log("parts: the converted car's own rims: no rim of the game is free");
                return (moved, false);
            }
            var (_, _, colours) = await ImportWheelAsync(wheel, slot, false, say);
            // in the colours the car's own maker gave them
            wheels.Set(Vehicle.Name, wheels.InColours(Vehicle.Name, wheels.LookOf(Vehicle.Name) with { Rim = slot.Part }, colours, keep: false));
            return (moved, true);
        }
        catch (Exception ex)
        {
            // the car is right without
            App.Log($"parts: the wheels of the converted car: {ex}");
            return (moved, false);
        }
    }

    /// <summary>The bones the parts of a kind can be on so that they go on their own: what a tuning option hides is a bone.</summary>
    private static readonly Dictionary<string, string[]> Seats = new()
    {
        ["bumper_f"] = new[] { "bumper_f" }, ["bumper_r"] = new[] { "bumper_r" }, ["bonnet"] = new[] { "bonnet_mesh", "bonnet" },
        ["spoiler"] = new[] { "spoiler", "spolier", "boot_spoiler", "mod_spoiler_attach" }, ["skirts"] = new[] { "sill_l", "archliner_lf", "fuel_tank", "wing_lf" },
        ["rollcage"] = new[] { "interior", "interior_rollcage" }
    };

    /// <summary>Bones that neither move nor come off, for what goes with a part and isn't of it: fenders don't fall off with the bumper.</summary>
    private static readonly string[] FixedSeats = { "archliner_rf", "archliner_lr", "archliner_rr", "sill_r", "fuel_tank", "overheat", "overheat_2" };

    /// <summary>
    /// Says where each part of a converted car goes: on the car, into one of the vehicle's tuning options, or beside the car. Where a mod changed a
    /// part that can be swapped, Forza's own is on the car and the mod's is an upgrade, as both games have it, unless <paramref name="mods"/>.
    /// </summary>
    private List<PartState> Assign(SplitCar converted, bool mods, Func<SplitPart, string, PartState> make)
    {
        var car = converted.Parts.Where(p => p.Upgrade == null).ToList();
        // the report has more than one part of the bodywork's own files as it was: that is no part to swap
        var upgrades = converted.Upgrades.Where(u => u.Kind != "body" && converted.Parts.Any(p => p.Upgrade == u.N)).ToList();
        bool Lamp(SplitPart p) => p.Finish.StartsWith(LampFinish) && p.On != null;
        var bones = Project.Parts.Where(p => p.IsStock && p.OnCar).Select(p => p.Bone).Concat(Scene.Bones).ToHashSet();
        var body = BodyBone();
        var seats = car.Concat(converted.Parts).Select(p => p.Unit).OfType<string>().Distinct().ToDictionary(k => k, k => Seats.GetValueOrDefault(k)?
            .FirstOrDefault(b => b != body && bones.Contains(b) && car.All(p => p.On != b || p.Unit == k)));
        var loose = new Dictionary<string, string?>();
        foreach (var kind in car.Where(p => p.Loose).Select(p => p.Unit!).Distinct())
            loose[kind] = FixedSeats.FirstOrDefault(b => bones.Contains(b) && !seats.ContainsValue(b) && !loose.ContainsValue(b) && car.All(p => p.On != b));
        string Seat(SplitPart p) => p.On is { } on && (Lamp(p) || p.Unit == null || car.All(x => x.On != on || x.Unit == p.Unit)) ? on
            : (p.Unit == null ? null : p.Loose ? loose.GetValueOrDefault(p.Unit) : seats[p.Unit]) ?? p.On ?? body;

        var taken = new HashSet<string>();
        var homes = new Dictionary<int, (string? Key, IReadOnlyList<string>? Takes)>();
        var off = new Dictionary<string, (string Key, IReadOnlyList<string> Takes)>();   // the car's own kinds that go into an option
        var own = new HashSet<string>();   // the kinds the car had none of, that Forza's own are on the car for
        var (inGame, swapped, beside, put) = (0, new List<string>(), 0, new List<string>());
        foreach (var u in upgrades.OrderBy(u => u.Original ? 0 : u.Modified ? 1 : 2))
        {
            // what is only put on top takes nothing off: a wing that hid its kind took the whole lid of the trunk with it
            var takes = u.Kind == "kit" || !u.Original ? u.Takes : u.Takes.Append(u.Kind).Distinct().ToList();
            // Forza's own hood or bumper of a car that has none goes on the car: in an option the car would drive without it
            if (u.Original && u.Kind != "kit" && takes.All(k => !own.Contains(k) && !off.ContainsKey(k)) && !car.Any(p => p.Unit != null && takes.Contains(p.Unit)))
            {
                homes[u.N] = (null, null);
                own.UnionWith(takes);
                put.Add(CarOptions.KindName(u.Kind).ToLowerInvariant());
                continue;
            }
            var free = u.Slot == null ? null : Options.FirstOrDefault(o => o.Slot == CarOptions.SlotNamed(u.Slot) && !taken.Contains(o.Key));
            if (free != null) taken.Add(free.Key);
            if (u.Original && !mods && free != null && takes.All(k => !off.ContainsKey(k)) && car.Any(p => p.Unit != null && takes.Contains(p.Unit)))
            {
                homes[u.N] = (null, null);
                foreach (var k in takes) off[k] = (free.Key, takes);
                swapped.Add(CarOptions.KindName(u.Kind).ToLowerInvariant());
            }
            else homes[u.N] = (free?.Key ?? PartState.Spare + u.N, takes);
            if (free != null) inGame++; else beside++;
        }
        var list = new List<PartState>();
        foreach (var p in converted.Parts)
        {
            (string? Key, IReadOnlyList<string>? Takes) to = (null, null);
            if (p.Upgrade is { } n) { if (!homes.TryGetValue(n, out to)) continue; }
            else if (p.Unit != null && off.TryGetValue(p.Unit, out var moved)) to = moved;
            var seat = Seat(p);
            list.Add(make(p, seat) with
            {
                Bone = to.Key ?? seat, Seat = seat, Option = to.Key, Takes = to.Takes, Unit = p.Unit, Set = p.Upgrade?.ToString() ?? (p.Unit == null ? null : OwnSet + p.Unit)
            });
        }
        var said = new List<string>();
        if (inGame > 0) said.Add($"{inGame} of the car's upgrades {(inGame == 1 ? "is" : "are")} in {Vehicle.Title}'s tuning options.");
        if (put.Count > 0) said.Add($"The car had no {PartNames.List(put)} of its own: Forza's {(put.Count == 1 ? "is" : "are")} on it.");
        if (swapped.Count > 0) said.Add(swapped.Count == 1 ? $"Forza's own {swapped[0]} is on the car and the mod's is an upgrade." : $"Forza's own {PartNames.List(swapped)} are on the car and the mod's are upgrades.");
        if (beside > 0) said.Add($"{beside} more had no free option.");
        UpgradeNote = said.Count > 0 ? string.Join(" ", said) : null;
        return list;
    }

    // ---- its lamps ----

    internal static bool IsPlace(PartState p) => p.Light && VehicleLamps.KindOf(p.Bone).IsPlace;
    internal static bool IsPlate(PartState p) => p.Light && VehicleLamps.KindOf(p.Bone).Id == "plate";

    /// <summary>What the game hangs on the vehicle's lamps, or null when that can't be read.</summary>
    public async Task<VehicleLamps?> LampsAsync()
    {
        if (_lamps != null) return _lamps;
        try
        {
            _lamps = await VehicleLamps.GetAsync(Vehicle.Name);
            _ways.Clear();
        }
        catch (Exception ex) { App.Log($"lamps: {Vehicle.Name}: {ex}"); }
        return _lamps;
    }

    /// <summary>The turn that takes -z to the way a lamp shines before it is turned by hand.</summary>
    public Matrix4x4 WayOf(PartState p)
    {
        if (_ways.TryGetValue(p.Bone, out var known)) return known;
        if (IsPlace(p)) return _ways[p.Bone] = PlaceWay(p.Bone);
        var way = p.Fit.M43 < 0 ? -Vector3.UnitZ : Vector3.UnitZ;
        if (_lamps?.Of(p.Bone) is { } lamp && Scene.Lights.FirstOrDefault(l => l.Bone == p.Bone) is { Place: { Length: 16 } f })
        {
            // along the lamp's own -z; its turn is in the game's axes, the bone's place in the view's
            var v = Vector3.Transform(-Vector3.UnitZ, lamp.Turn);
            var to = Vector3.TransformNormal(new Vector3(v.X, v.Z, -v.Y), PartProject.Matrix(f));
            if (to.Length() > 1e-4f) way = Vector3.Normalize(to);
        }
        var axis = Vector3.Cross(-Vector3.UnitZ, way);
        float along = Vector3.Dot(-Vector3.UnitZ, way);
        return _ways[p.Bone] = axis.Length() < 1e-4f ? along > 0 ? Matrix4x4.Identity : Matrix4x4.CreateRotationY(MathF.PI)
            : Matrix4x4.CreateFromAxisAngle(Vector3.Normalize(axis), MathF.Acos(Math.Clamp(along, -1, 1)));
    }

    /// <summary>The turn that takes -z to the way the game blows or looks from a bone: a plate looks along the bone's y, an exhaust blows against it, smoke goes up.</summary>
    private Matrix4x4 PlaceWay(string bone)
    {
        var turn = Matrix4x4.Identity;
        if (Scene.Lights.FirstOrDefault(l => l.Bone == bone) is { Place: { Length: 16 } f } && Matrix4x4.Decompose(PartProject.Matrix(f), out _, out var q, out _)) turn = Matrix4x4.CreateFromQuaternion(q);
        return VehicleLamps.KindOf(bone).Id switch
        {
            "plate" => turn,
            "exhaust" => Matrix4x4.CreateRotationY(MathF.PI) * turn,
            _ => Matrix4x4.CreateRotationX(MathF.PI / 2)
        };
    }

    /// <summary>
    /// What becomes of the vehicle's lamps under a converted car: each goes where the model's own light of its kind is, in its colour; one the model
    /// has nothing for is switched off. A model without lights of its own has the middle of its lamps' glass.
    /// </summary>
    private async Task<Dictionary<string, LampHome>> LightsForAsync(IReadOnlyList<PartState> car, IReadOnlyList<SplitLight> own)
    {
        var lamps = Project.Parts.Where(p => p.Light && !IsPlace(p)).Select(p => new LampFitting.Lamp(p.Bone, p.Fit.Translation)).ToList();
        var isPlace = VehicleLamps.Kinds.Where(k => k.IsPlace).Select(k => k.Id).ToHashSet();
        var (places, note) = PlacesFor(car, own.Where(l => isPlace.Contains(l.Kind)).ToList());
        own = own.Where(l => !isPlace.Contains(l.Kind)).ToList();
        var fit = LampFitting.Fit(lamps, own.Select(l => Raised(car, l)).ToList(), GlassOf(car, lamps));
        LampNote = note;
        if (fit.Count == 0) return places;
        var game = await LampsAsync();
        LampTune? Colour(string bone, float[]? c)
        {
            if (c is not { Length: 3 } || game?.Of(bone)?.Light.Colour is not { Length: 3 } its || its.Max() is var most && most <= 0) return null;
            // the game's own where it is about the same
            return Enumerable.Range(0, 3).Max(i => Math.Abs(c[i] - its[i] / most)) > 0.25 ? new LampTune(LampTune.Hex(c[0], c[1], c[2])) : null;
        }
        var at = lamps.ToDictionary(l => l.Bone, l => l.At);
        var homes = fit.ToDictionary(f => f.Key, f => f.Value.Off ? new LampHome(PartPose.None, true, null)
            : new LampHome(new PartPose { Move = f.Value.At - at[f.Key] }, false, Colour(f.Key, f.Value.Colour)));
        foreach (var (bone, home) in places) homes[bone] = home;

        int from = fit.Count(f => f.Value is { Off: false, Own: true }), off = fit.Count(f => f.Value.Off);
        var said = new List<string> { from > 0 ? $"{from} lamps shine from the model's own lights." : "The model has no lights of its own: the lamps shine from its lamp glass." };
        if (off > 0) said.Add($"{off} of {Vehicle.Title}'s lamps that the model hasn't got are off.");
        if (note != null) said.Add(note);
        LampNote = string.Join(" ", said);
        App.Log($"parts: lights: {LampNote}");
        return homes;
    }

    /// <summary>The vehicle's exhausts, number plates and engine smoke where the converted car has its own.</summary>
    private (Dictionary<string, LampHome> Homes, string? Note) PlacesFor(IReadOnlyList<PartState> car, List<SplitLight> own)
    {
        var spots = Project.Parts.Where(IsPlace).Select(p => new LampFitting.Spot(p.Bone, p.Fit.Translation, Vector3.TransformNormal(-Vector3.UnitZ, WayOf(p)))).ToList();
        if (own.All(l => l.Kind != "plate"))
            // the model doesn't tell: it goes on the body, at the height the vehicle has it
            foreach (var plate in spots.Where(s => VehicleLamps.KindOf(s.Bone).Id == "plate"))
                if (SkinAt(car, plate.At) is { } z) own.Add(new("plate", new[] { plate.At.X, plate.At.Y, z }, Array.Empty<float>(), null, 1));
        var fit = LampFitting.Places(spots, own);
        var at = spots.ToDictionary(s => s.Bone, s => s.At);
        var homes = fit.ToDictionary(f => f.Key, f => f.Value.Off ? new LampHome(PartPose.None, true, null) : new LampHome(new PartPose { Move = f.Value.At - at[f.Key], Turn = f.Value.Turn }, false, null));
        // a plate's light stays over the plate
        foreach (var plate in Project.Parts.Where(p => IsPlate(p) && homes.TryGetValue(p.Bone, out var h) && !h.Hidden))
            foreach (var light in Project.Parts.Where(x => x.Light && VehicleLamps.KindOf(x.Bone).Id == "platelight" && (x.Fit.M43 < 0) == (plate.Fit.M43 < 0)))
                homes[light.Bone] = new LampHome(PartPose.None.Follow(PartPose.None, homes[plate.Bone].Pose, Pivot(plate), Pivot(light)), false, null);

        int Count(string kind, bool off) => fit.Count(f => VehicleLamps.KindOf(f.Key).Id == kind && f.Value.Off == off);
        var said = new List<string>();
        if (Count("exhaust", false) is > 0 and var pipes) said.Add(pipes == 1 ? "The fumes come out of the model's own exhaust." : $"The fumes come out of {pipes} of the model's own exhausts.");
        if (Count("plate", false) > 0) said.Add(Count("plate", true) > 0 ? "It has a license plate at the back only, as the model does." : "The license plate sits where the model has one.");
        return (homes, said.Count > 0 ? string.Join(" ", said) : null);
    }

    /// <summary>The parts' triangles as they stand, three corners each.</summary>
    private List<Vector3[]> Corners(IEnumerable<PartState> parts) => parts.Where(p => ShapeOf(p) != null).SelectMany(p =>
    {
        var place = Place(p);
        return ShapeOf(p)!.Meshes.Select(m =>
        {
            var v = m.Geometry.Positions.Select(q => Vector3.Transform(At(q), place)).ToArray();
            return m.Geometry.Indices.Select(i => v[i]).ToArray();
        });
    }).ToList();

    /// <summary>How far out the body is at a height, in the middle of the car, at the end of it <paramref name="at"/> is near.</summary>
    private float? SkinAt(IEnumerable<PartState> car, Vector3 at)
    {
        float end = at.Z < 0 ? -1 : 1, most = float.MinValue;
        foreach (var v in Corners(car))
            for (int i = 0; i + 2 < v.Length; i += 3)
            {
                Vector3 a = v[i], b = v[i + 1], c = v[i + 2];
                if (MathF.Max(a.Z * end, MathF.Max(b.Z * end, c.Z * end)) <= MathF.Max(most, 0.5f) || MathF.Min(a.X, MathF.Min(b.X, c.X)) > at.X + 0.15f || MathF.Max(a.X, MathF.Max(b.X, c.X)) < at.X - 0.15f
                    || MathF.Min(a.Y, MathF.Min(b.Y, c.Y)) > at.Y + 0.07f || MathF.Max(a.Y, MathF.Max(b.Y, c.Y)) < at.Y - 0.07f) continue;
                // the points of it that are behind the plate
                for (int s = 0; s <= 8; s++)
                    for (int t = 0; t <= 8 - s; t++)
                    {
                        var q = a + (b - a) * (s / 8f) + (c - a) * (t / 8f);
                        if (MathF.Abs(q.X - at.X) <= 0.15f && MathF.Abs(q.Y - at.Y) <= 0.07f) most = MathF.Max(most, q.Z * end);
                    }
            }
        return most > 0.5f ? (most + 0.006f) * end : null;
    }

    /// <summary>Every point of the parts that is within <paramref name="reach"/> of a place, looked at from above.</summary>
    private IEnumerable<Vector3> PointsOver(IEnumerable<PartState> parts, Vector3 at, float reach) => parts.Where(p => ShapeOf(p) != null).SelectMany(p =>
    {
        var place = Place(p);
        return ShapeOf(p)!.Meshes.SelectMany(m => m.Geometry.Positions).Select(v => Vector3.Transform(At(v), place));
    }).Where(v => MathF.Abs(v.X - at.X) < reach && MathF.Abs(v.Z - at.Z) < reach);

    /// <summary>A headlight that is folded away looks down; it shines from over its cover then, or the body would stand in its way.</summary>
    private SplitLight Raised(IReadOnlyList<PartState> car, SplitLight l)
    {
        if (l.Kind is not ("headlight" or "highbeam") || l.To.Length != 3 || l.To[2] < -0.8f || l.To[1] > -0.4f) return l;
        var top = PointsOver(car, l.Place, 0.1f).Select(v => v.Y).DefaultIfEmpty(l.At[1]).Max();
        return top - l.At[1] is > 0 and < 0.35f ? l with { At = new[] { l.At[0], top + 0.03f, l.At[2] } } : l;
    }

    /// <summary>The middle of the glass that lights up with each lamp, just behind it.</summary>
    private Dictionary<string, Vector3> GlassOf(IReadOnlyList<PartState> car, IReadOnlyList<LampFitting.Lamp> lamps)
    {
        var glass = new Dictionary<string, Vector3>();
        foreach (var lamp in car.Where(p => p.Finish?.StartsWith(LampFinish) == true).GroupBy(p => p.Bone.EndsWith("_glass") ? p.Bone[..^6] : p.Bone))
        {
            if (lamps.FirstOrDefault(l => l.Bone == lamp.Key) is not { } light) continue;
            var points = PointsOver(lamp, Vector3.Zero, float.MaxValue).ToList();
            if (points.Count == 0) continue;
            // the middle of most of it: a high brake light on the same bone doesn't pull it away from the lamp
            static float Middle(IEnumerable<float> v) { var s = v.Order().ToList(); return s[s.Count / 2]; }
            var at = new Vector3(Middle(points.Select(p => p.X)), Middle(points.Select(p => p.Y)), 0);
            // just behind the glass there, so that the body doesn't stand in the light's way (the car's front is at -z)
            var deep = points.Where(p => MathF.Abs(p.X - at.X) < 0.15f && MathF.Abs(p.Y - at.Y) < 0.15f).Select(p => p.Z).DefaultIfEmpty(Middle(points.Select(p => p.Z))).ToList();
            at.Z = light.At.Z < 0 ? deep.Min() + (deep.Max() - deep.Min()) / 4 : deep.Max() - (deep.Max() - deep.Min()) / 4;
            glass[light.Bone] = at;
        }
        return glass;
    }

    // ---- what its maker may not expect ----

    /// <summary>What an upgrade that is in an option, or beside the car, is called.</summary>
    public string NameOf(string key)
    {
        if (Options.FirstOrDefault(o => o.Has(key)) is { } option) return option.Label;
        var set = key.StartsWith(PartState.Spare) ? key[PartState.Spare.Length..] : key;
        if (set.StartsWith(OwnSet)) return $"The car's own {CarOptions.KindName(set[OwnSet.Length..]).ToLowerInvariant()}";
        return Project.Upgrades.FirstOrDefault(u => u.N.ToString() == set) is { } upgrade ? CarOptions.NameOf(upgrade) : set;
    }

    /// <summary>The first thing to say about a converted car as it is, or null when nothing is the matter.</summary>
    public async Task<Finding?> CheckAsync()
    {
        if (!Project.IsConverted) return null;
        var lacks = await LacksAsync();
        if (lacks.Count > 0)
        {
            var kinds = PartNames.List(lacks.Select(l => CarOptions.KindName(l.Kind).ToLowerInvariant()).ToList());
            var them = lacks.Count == 1 ? "it" : "them";
            var put = PartNames.List(lacks.Select(l => NameOf(l.Option)).ToList());
            return new($"The car has no {kinds} of its own",
                $"The {kinds} {(lacks.Count == 1 ? "is" : "are")} only among its upgrades, so the car drives around without {them} until a tuning shop fits {(lacks.Count == 1 ? "one" : "them")}. This puts on: {put}.",
                $"Put {them} on the car", () => { foreach (var (_, option) in lacks) Project.Swap(option, BodyBone()); });
        }
        var off = Project.SwitchedOff();
        if (off.Count > 0)
            return new("Some lights are switched off", $"These stay dark in the game: {PartNames.List(off.Select(p => p.Label.ToLowerInvariant()).ToList())}.",
                off.Count == 1 ? "Switch it on" : "Switch them on", () => Project.Change(off.Select(p => p.Id).ToList(), p => p with { Hidden = false }));
        if (Project.Shut() is { Count: > 0 } shut)
            return new("Not everything opens", $"The model has no parts of its own for these, so they stay shut in the game: {PartNames.List(shut.Select(l => PartNames.Friendly(l).ToLowerInvariant()).ToList())}.");
        return null;
    }

    /// <summary>The hood and bumpers that are only upgrades and whose place on the car is empty.</summary>
    private async Task<IReadOnlyList<(string Kind, string Option)>> LacksAsync()
    {
        var lacks = Project.Lacks();
        if (lacks.Count == 0) return lacks;
        try
        {
            var mine = lacks.Select(l => (l, Parts: Project.Parts.Where(p => !p.IsStock && !p.Hidden && p.Option == l.Option && p.Unit == l.Kind).ToList())).ToList();
            foreach (var p in mine.SelectMany(m => m.Parts)) await ReadAsync(p);
            return await Task.Run(() =>
            {
                var car = Corners(Project.Parts.Where(p => p.OnCar && !p.Hidden));
                return mine.Where(m => !Silhouette.Covered(m.l.Kind, Corners(m.Parts), car)).Select(m => m.l).ToList();
            });
        }
        catch (Exception ex)
        {
            App.Log($"parts: check: {ex}");   // a check is no reason to stop what was asked for
            return Array.Empty<(string, string)>();
        }
    }

    // ---- saving ----

    /// <summary>Makes the mod's folder anew. An old one is kept when that fails.</summary>
    /// <param name="engine">the engine's sound to put in, or null for what the mod has</param>
    public async Task<SavedCar> SaveAsync(string name, Action<string> say, EngineSound? engine = null)
    {
        SavedCar No(string why) => new(null, Array.Empty<string>(), why);
        if (!Project.IsChanged && AddOn == null && !WheelsChanged && Project.Colour == null && Project.Coat == null) return No("Nothing is changed yet.");
        if (AddOn != null && Vehicles.AddOnProblem(AddOn, Project.Vehicle) is { } badName) return No(badName);
        if (!ModInstaller.IsValidName(name)) return No("Use a mod name made of letters, numbers, - or _.");
        var missing = Project.Parts.Where(p => p.Source is { FromGame: false } && (!p.Hidden || p.Whole) && !File.Exists(p.Source.From)).Select(p => $"{p.Label}: {p.Source!.From}").ToList();
        if (missing.Count > 0) return No("A converted source file is missing:\n" + string.Join("\n", missing));
        var folder = ModInstaller.FolderOf(name);
        var own = Path.Combine(folder, PartProject.FileName);
        // what other editors put into this mod stays: not what was another mod's, which is replaced
        bool again = false;
        if (Directory.Exists(folder) && Directory.EnumerateFileSystemEntries(folder).Any())
        {
            try { again = File.Exists(own) && PartProject.Read(own).Vehicle == Project.Vehicle; }
            catch (Exception ex) { App.Log($"parts: {own}: {ex.Message}"); }
            if (!again && !await App.ConfirmAsync("Replace the mod?", $"{folder}\n\nIt holds another mod.", "Replace", careful: true)) return No("The other mod was kept. Choose another name.");
        }
        IDisposable hold;
        try { hold = EditMod.Hold(); }
        catch (ToolException ex) { return No(ex.Message); }
        say("Building…");
        var build = Path.Combine(App.Settings.WorkFolder, "parts", "build", name);
        try
        {
            if (Directory.Exists(build)) Directory.Delete(build, true);
            Directory.CreateDirectory(build);
            // what the other editors have open of this mod stays as well
            bool open = CarWheels.SameFolder(folder, EditMod.Folder);
            if (again && open) await EditMod.SaveEditorsAsync();
            // a part that was moved turns about its middle
            if ((await ReadAsync(Project.Parts.Where(p => p.Option != null && !p.Hidden && !p.IsSpare && !p.Pose.IsNone))).FirstOrDefault().Wrong is { } bad)
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(bad);
            if (AddOn == null) Project.Title = null;
            var plan = Project.Plan(Pivot, Vehicle.Parts.Concat(Vehicle.Loose), Options);
            // a converted car's livery (its own pictures, from Forza) goes into a texture of its own
            if (Project.Parts.Any(p => !p.IsStock && p.OnCar && !p.Hidden && p.Finish == LiveryFinish)) plan["livery"] = await Liveries.ConvertedPlanAsync(folder, build);
            // what is only in the game's data, or a new car that is as the one it is made of, changes no model
            if (AddOn != null || !Project.IsChanged || Project.Parts.Any(p => p.Tune != null || p.Plate != null || p.Hides != null)) plan["data"] = true;
            var said = EditMod.Said;
            EditMod.Said = line => say($"Building… {line}");
            Vehicles.PartsBuilt built;
            try { built = await Vehicles.BuildPartsAsync(plan, build); }
            finally { EditMod.Said = said; }
            var notes = built.Notes;
            if (AddOn != null)
            {
                say($"Making it a new car, {AddOn}…");
                await Vehicles.MakeAddOnAsync(build, Project.Vehicle, AddOn, title: Project.Title);
            }
            if (Project.IsConverted) await Task.Run(() => VehicleLamps.PutOutOldPoints(build, AddOn ?? Project.Vehicle, Project.Vehicle, built.Points));
            if (Project.Plate?.Picture is { } platePicture) await Plates.PutPictureAsync(build, platePicture, again ? folder : null);
            await Task.Run(() => PartProject.OwnFiles(build));
            if (again && await Task.Run(() => PartProject.KeepOthers(folder, build)) > 0) await KeepLiveryAsync(build, notes, say);
            BlenderTrip.Forget(build);
            if (again && AddOn != null) await Handling.KeepOwnAsync(folder, build, Project.Vehicle, AddOn);
            ModActions.WriteCar(build, AddOn, Project.Vehicle);
            // the wheels it is shown with are its own from now on, and rims it no longer has go
            if (Wheels != null) await Task.Run(() => WheelMod.TakeOutImports(build));
            var wheels = Wheels ?? await CarWheels.ModOfAsync(Project.Vehicle, again ? SavedPartsMods.Read(folder) : Folder is { } opened ? SavedPartsMods.Read(opened) : null);
            var changes = new VehicleChanges(build, Project.Vehicle, AddOn);
            if (wheels != null) await wheels.CopyToAsync(build, changes, Project.Vehicle);
            await VehicleLamps.WriteAsync(build, changes, Project.Vehicle, AddOn ?? Project.Vehicle, Project.Tunes());
            await CarOptions.WriteAsync(changes, Project.Vehicle, Options.ToList(), Project.HidesOf,
                Project.Parts.Where(p => Project.IsConverted && !p.IsStock && p.OnCar && !p.Hidden).Select(p => p.Bone).ToHashSet());
            await CarOptions.WriteFittedAsync(changes, Project.Vehicle, Project.AlwaysOn());
            var plates = Project.Parts.Where(IsPlate).Select(p => p.Bone).ToHashSet();
            await Plates.WriteAsync(build, changes, Project.Vehicle, Project.Plate, plates.Contains("plate_r"), plates.Contains("plate_f"));
            await VehiclePaint.WriteAsync(build, changes, Project.Vehicle, Project.Colour, Project.Shine, Project.Coat, Project.Cabin);
            await changes.SaveAsync();
            if (engine != null || again)
            {
                if (engine != null) say("Making the engine's sound…");
                try { await EngineSounds.PutAsync(again ? folder : null, folder, build, Project.Vehicle, AddOn, engine); }
                catch (Exception ex)
                {
                    App.Log($"parts: engine sound: {ex}");
                    notes.Add($"The engine sound was left out: {ex.Message}");
                }
            }
            say("Checking…");
            if (await ModInstaller.PackageAsync(build, name, say) is { } wrong)
            {
                App.Log($"parts: check: {wrong}");
                return No($"The game would not take this: {wrong}");
            }
            await Task.Run(() => Project.Save(Path.Combine(build, PartProject.FileName), Paint, AddOn, again ? folder : null));
            Recipe?.Write(build);
            await ProjectFolder.ReplaceAsync(folder, false, stage => Task.Run(() => MoveFolder(build, stage)));
            App.Log($"parts: saved {Project.Vehicle} to {folder}");
            if (wheels != null && wheels != Wheels && !open) wheels.Forget(Project.Vehicle);
            if (open && !again) await EditMod.ReloadEditorsAsync();
            ConvertedCars.Unsaved = null;
            ConvertedCars.Pick(Project.Vehicle, folder);
            foreach (var n in notes) App.Log($"parts: {n}");
            Folder = folder;
            // read again from there when they are wanted next
            _reading = null;
            return new(folder, notes);
        }
        catch (Exception ex)
        {
            App.Log($"parts: save: {ex}");
            return No(ex.Message);
        }
        finally { hold.Dispose(); }
    }

    /// <summary>Prints the car's livery from the Livery Editor on the models just built: the old ones it was on are gone.</summary>
    private async Task KeepLiveryAsync(string build, List<string> notes, Action<string> say)
    {
        if (!File.Exists(LiveryProject.FileOf(build, Project.Vehicle))) return;
        var livery = await LiveryProject.LoadAsync(build, Project.Vehicle);
        if (livery.Built.Count == 0 || !livery.Layers.Any(l => l.Enabled)) return;
        say("Printing the livery…");
        try
        {
            livery.Built = new();   // of the old models
            await Liveries.BuildAsync(Vehicle, livery, build, new SavedPartsMod(build, Project.Vehicle, true, DateTime.UtcNow, Paint, AddOn));
        }
        catch (Exception ex)
        {
            App.Log($"parts: livery again: {ex}");
            notes.Add($"The livery could not be put on again: {ex.Message}");
        }
    }

    /// <summary>Directory.Move doesn't go from drive to drive.</summary>
    private static void MoveFolder(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var f in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(to, Path.GetRelativePath(from, f));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Move(f, target, overwrite: true);
        }
        Directory.Delete(from, true);
    }
}
