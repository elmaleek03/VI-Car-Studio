using System.Numerics;
using GTA6TechStudio.Models;
using GTA6TechStudio.Scene;
using GTA6TechStudio.Services;

namespace GTA6TechStudio;

public enum PartTab { Parts, Upgrades, Wheels, Lights, Plates, Animations }

/// <summary>A part of a vehicle to take: one of its pieces, or an add-on model (<paramref name="Entry"/>).</summary>
public sealed record PickedPart(VehicleInfo Vehicle, string Name, string? Entry, string Title, string Group, string Detail)
{
    public static async Task<List<PickedPart>> OfAsync(VehicleInfo vehicle)
    {
        var scene = await Vehicles.SceneAsync(vehicle);
        return scene.Pieces.Where(p => !p.Wheel).Select(p => new PickedPart(vehicle, p.Name, null, PartNames.Friendly(p.Name), PartNames.Group(p.Name), $"{PartNames.Group(p.Name)}  ·  {p.Name}  ·  {p.Triangles:N0} triangles"))
            .OrderBy(p => p.Title, StringComparer.CurrentCultureIgnoreCase)
            .Concat(vehicle.Parts.Select(e => new PickedPart(vehicle, VehiclePart.Stem(e), e, PartNames.Friendly(VehiclePart.LabelOf(vehicle, e).Replace(' ', '_')), PartNames.AddOns, "Add-on part"))).ToList();
    }
}

/// <summary>A line of the upgrades: an option of the tuning shops, or (no <paramref name="Key"/>) what the car has without.</summary>
public sealed record UpgradeRow(uint Slot, string? Key, string Name, string Detail, bool Worn, bool Changed);

/// <summary>What opens: its name, the piece that turns, whether it is a door (about the upright) or a lid (across the car), and how far in degrees.</summary>
public sealed record Opening(string Name, string Bone, bool Door, float Degrees);

/// <summary>
/// The Part Editor without its controls: what is selected, which tab is open, what is fitted, opened and picked on the car of a <see cref="CarBench"/>,
/// and every change that can be made to it. It does what the Windows app's PartsPage does (Views/PartsPage*.cs).
/// </summary>
public sealed partial class PartsDesk
{
    public CarBench Bench { get; }
    public PartProject Project => Bench.Project;
    public PartTab Tab { get; private set; }
    /// <summary>The last one picked is the one the handles are on.</summary>
    public List<int> Selection { get; } = new();
    public bool TakeAlong { get; set; } = true;
    public bool BothSides { get; set; } = true;
    public bool AllBeams { get; set; }
    /// <summary>Nothing of it is lost when the page goes: it is as it was saved, or opened.</summary>
    public bool Saved { get; set; } = true;
    public TransformGizmo Gizmo { get; }
    private readonly Services.World.GizmoPaint _paint = new();

    /// <summary>Something is to be shown anew.</summary>
    public event Action? Changed;

    public PartsDesk(CarBench bench)
    {
        Bench = bench;
        Gizmo = new TransformGizmo { Paint = _paint };
    }

    private void Tell()
    {
        Tidy();
        Changed?.Invoke();
    }

    private void Edited()
    {
        Saved = false;
        Hitbox = null;
        Tell();
    }

    public PartState? Primary => Selection.Count > 0 ? Project[Selection[^1]] : null;
    public IEnumerable<PartState> Selected => Selection.Select(id => Project[id]).OfType<PartState>();

    public void Go(PartTab tab)
    {
        if (tab == Tab) return;
        Tab = tab;
        Selection.Clear();
        _picks.Clear();
        if (tab != PartTab.Lights) Night = false;
        if (tab == PartTab.Lights && Gizmo.Mode == GizmoMode.Size) Gizmo.Mode = GizmoMode.Move;
        Project.Seal();
        Tell();
    }

    /// <summary>What the changes before may have left behind.</summary>
    private void Tidy()
    {
        Dress();
        Selection.RemoveAll(id => Project[id] is not { } p || p.Option != null && !_fitted.Contains(p.Option) || Tab is PartTab.Animations or PartTab.Plates or PartTab.Wheels);
        Project.Complete(Selection);
        if (Pieces && (!CanPick || Selection.Count > 0)) Pieces = false;
        if (!Pieces) { _clicked = null; _picks.Clear(); if (Tab != PartTab.Animations) _open.Clear(); }
        foreach (var id in _picks.Where(k => Project[k.Key] is not { } p || !InView(p) || Bench.ShapeOf(p) != k.Value.Shape || Tab == PartTab.Upgrades && KeyOf(p) != Upgrade).Select(k => k.Key).ToList()) _picks.Remove(id);
    }

    // ---- where things are ----

    /// <summary>The lamps are in the view on their own tab; of the tuning options those that are fitted, in place of what they hide.</summary>
    public bool InView(PartState p) => !p.Hidden && (p.Light ? Tab == PartTab.Lights && (!Night || Selection.Contains(p.Id) || CarBench.IsPlate(p))
        : p.Option != null ? _fitted.Contains(p.Option) : !_covered.Contains(p.Bone) && !(p.Unit != null && _replaced.Contains(p.Unit)));

    private static readonly (Vector3 Min, Vector3 Max) Bulb = (new(-0.028f, -0.028f, -0.16f), new(0.028f)), PlateBox = (new(-Plates.Width / 2, -Plates.Height / 2, -0.09f), new(Plates.Width / 2, Plates.Height / 2, 0.003f));

    /// <summary>A part's box where its file has it.</summary>
    private (Vector3 Min, Vector3 Max)? OwnBox(PartState p) => p.Light ? CarBench.IsPlate(p) ? PlateBox : Bulb : Bench.ShapeOf(p) is { } s ? (s.Min, s.Max) : null;

    private static (Vector3 Min, Vector3 Max) BoxAt((Vector3 Min, Vector3 Max) box, Matrix4x4 place)
    {
        var (min, max) = (new Vector3(float.MaxValue), new Vector3(float.MinValue));
        for (int i = 0; i < 8; i++)
        {
            var c = Vector3.Transform(new Vector3((i & 1) == 0 ? box.Min.X : box.Max.X, (i & 2) == 0 ? box.Min.Y : box.Max.Y, (i & 4) == 0 ? box.Min.Z : box.Max.Z), place);
            (min, max) = (Vector3.Min(min, c), Vector3.Max(max, c));
        }
        return (min, max);
    }

    /// <summary>The box of parts as they stand now.</summary>
    public (Vector3 Min, Vector3 Max) BoxOf(IEnumerable<PartState> parts)
    {
        var (min, max) = (new Vector3(float.MaxValue), new Vector3(float.MinValue));
        foreach (var p in parts)
        {
            if (OwnBox(p) is not { } own) continue;
            var b = BoxAt(own, Bench.Place(p));
            (min, max) = (Vector3.Min(min, b.Min), Vector3.Max(max, b.Max));
        }
        return (min, max);
    }

    /// <summary>What the view should show from near: the pieces picked, the parts selected, or null for all of it.</summary>
    public (Vector3 Min, Vector3 Max)? Focus()
    {
        if (_picks.Count > 0) { var b = PickedBoxes(); return (b.Select(x => x.Min).Aggregate(Vector3.Min), b.Select(x => x.Max).Aggregate(Vector3.Max)); }
        if (Selection.Count == 0) return null;
        var (min, max) = BoxOf(Selected);
        // a light's place is a small thing: the lamp around it is what to see
        return Selected.Any(p => p.Light) ? (min - new Vector3(0.35f), max + new Vector3(0.35f)) : (min, max);
    }

    // ---- the list ----

    public const string AllLamps = "All lights and places", AllUpgrades = "All upgrades", AllPlates = "All plates";
    private const string Spares = "More of this car's upgrades";

    public IReadOnlyList<string> GroupsNow() => Tab switch
    {
        PartTab.Lights => Project.Parts.Where(p => p.Light).Select(p => VehicleLamps.KindOf(p.Bone)).Distinct().OrderBy(OrderOf).Select(k => k.Name).Prepend(AllLamps).ToList(),
        PartTab.Upgrades => Bench.Options.GroupBy(o => o.Slot).Select(g => CarOptions.SlotOf(g.Key).Name).Concat(Project.Parts.Any(p => p.IsSpare) ? new[] { Spares } : Array.Empty<string>()).Distinct().Prepend(AllUpgrades).ToList(),
        PartTab.Wheels => HasWheels ? WheelStyles() : new[] { AllStyles },
        PartTab.Plates => Plates.Designs.Select(d => d.Group).Distinct().Prepend(AllPlates).ToList(),
        _ => PartNames.Groups
    };

    private static int OrderOf(VehicleLamps.Kind k) => Array.IndexOf(VehicleLamps.Kinds, k) is var i and >= 0 ? i : 99;

    public List<PartState> Listed(string text, string? group)
    {
        text = text.Trim();
        bool Has(PartState p) => p.Label.Contains(text, StringComparison.OrdinalIgnoreCase) || p.Bone.Contains(text, StringComparison.OrdinalIgnoreCase);
        if (Tab == PartTab.Lights)
            return Project.Parts.Where(p => p.Light && (text.Length > 0 ? Has(p) : group is null or AllLamps || VehicleLamps.KindOf(p.Bone).Name == group))
                .OrderBy(p => OrderOf(VehicleLamps.KindOf(p.Bone))).ThenBy(p => p.Label, StringComparer.CurrentCultureIgnoreCase).ToList();
        if (Tab != PartTab.Parts) return new();
        group ??= PartNames.Main;
        return Project.Leads(Project.Parts.Where(p => p.OnCar).Where(p =>
        {
            if (text.Length > 0) return Has(p);
            if (group == PartNames.Changed) return p.IsChanged;
            if (!p.IsStock || group == PartNames.Everything) return true;
            var own = PartNames.Group(p.Bone);
            return group == PartNames.Main ? own != PartNames.Mechanical : group == own;
        })).OrderBy(p => p.IsStock).ThenBy(p => p.Label, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    // ---- selecting ----

    /// <summary>The parts that are one with this one, itself too.</summary>
    private IEnumerable<int> Whole(int id) => Project[id] is { } p ? Project.Together(p).Select(x => x.Id) : new[] { id };

    /// <summary>How many parts are selected, a combined one counted once.</summary>
    public int Units => Project.Units(Selected);

    public void Select(int id, bool more = false)
    {
        if (more && Selection.Contains(id))
        {
            var all = Whole(id).ToHashSet();
            Selection.RemoveAll(all.Contains);
        }
        else
        {
            if (!more) Selection.Clear();
            if (id != 0) Selection.Add(id);
        }
        Project.Seal();
        Tell();
    }

    public void Select(IEnumerable<int> ids)
    {
        Selection.Clear();
        Selection.AddRange(ids);
        Project.Seal();
        Tell();
    }

    /// <summary>What a click that selected nothing to change has to say.</summary>
    public string? Hint { get; private set; }

    /// <summary>The first part a ray meets.</summary>
    private PartState? FirstOn(ViewRay ray) => Project.Parts.Where(p => !p.Light && InView(p)).Select(p => (Part: p, Far: Bench.ShapeOf(p)?.Meshes.Min(m => Picking.Hit(ray, m.Geometry, Shown(p)))))
        .Where(h => h.Far != null).OrderBy(h => h.Far).Select(h => h.Part).FirstOrDefault();

    public void Click(Vector2 at, bool more, ViewCamera eyes)
    {
        Hint = null;
        if (Placing != null && Tab == PartTab.Parts)
        {
            if (Under(eyes.Ray(at)) is { } spot) Placed?.Invoke(spot, more);
            return;
        }
        if (Tab is PartTab.Plates or PartTab.Animations or PartTab.Wheels) return;
        var ray = eyes.Ray(at);
        if (Pieces && ClickPiece(ray, more)) return;
        if (Tab == PartTab.Lights)
        {
            if (LampAt(at, eyes) is var lamp && (lamp != 0 || !more)) Select(lamp, more);
            return;
        }
        var hit = FirstOn(ray);
        if (Tab == PartTab.Upgrades)
        {
            if (hit?.Option == null) { if (!more) Select(0); return; }
            var key = KeyOf(hit)!;
            if (key == Upgrade) Select(hit.Id, more); else Wear(_worn.First(w => w.Value == key).Key, key);
            return;
        }
        if (hit?.Option != null)
        {
            if (more) return;
            Hint = $"{NameOfWorn(KeyOf(hit)!)} is fitted to the car. Change it on the Upgrades tab.";
            Select(0);
            return;
        }
        if (hit != null || !more) Select(hit?.Id ?? 0, more);
    }

    private int LampAt(Vector2 at, ViewCamera eyes)
    {
        var ray = eyes.Ray(at);
        var (best, near) = (0, 14f);
        foreach (var p in Project.Parts.Where(p => p.Light && InView(p)))
        {
            var place = Bench.Place(p);
            if (eyes.Project(place.Translation) is { } spot && Vector2.Distance(spot, at) is var off && off < near) (best, near) = (p.Id, off);
            // a plate is as large as it is
            if (best != 0 || !CarBench.IsPlate(p) || !Matrix4x4.Invert(place, out var back)) continue;
            var (o, d) = (Vector3.Transform(ray.Origin, back), Vector3.TransformNormal(ray.Direction, back));
            if (MathF.Abs(d.Z) > 1e-5f && -o.Z / d.Z is > 0 and var t && o + d * t is var q && MathF.Abs(q.X) < Plates.Width / 2 && MathF.Abs(q.Y) < Plates.Height / 2) best = p.Id;
        }
        return best;
    }

    /// <summary>What hangs on <paramref name="p"/> (its window, mirror, glass...), all the way down, and the new parts put on any of it; a plate's lights.</summary>
    public List<int> Attached(PartState p)
    {
        if (CarBench.IsPlate(p)) return PlateLights(p).ToList();
        if (!p.IsStock || !p.OnCar) return new();
        var on = Bench.Scene.Pieces.ToLookup(x => x.On, x => x.Name);
        var names = new HashSet<string>();
        var todo = new Stack<string>(new[] { p.Bone });
        while (todo.Count > 0)
            foreach (var child in on[todo.Pop()])
                if (names.Add(child)) todo.Push(child);
        return Project.Parts.Where(x => x.Id != p.Id && (x.Light || !x.IsStock ? names.Contains(x.Bone) || x.Bone == p.Bone : names.Contains(x.Bone) && !x.Hidden)).Select(x => x.Id).ToList();
    }

    /// <summary>The parts an edit moves: the selected ones, and what hangs on them.</summary>
    private List<int> Moved() => (TakeAlong ? Selection.Concat(Selected.SelectMany(Attached)) : Selection).Distinct().ToList();

    // ---- moving ----

    private Dictionary<int, PartState> _from = new();

    /// <summary>Takes the handle under a point of the view.</summary>
    public bool Grab(Vector2 at, ViewCamera eyes)
    {
        if (Primary is not { Hidden: false } p || !Gizmo.Begin(at, eyes, p.Pose)) return false;
        _from = Moved().Select(id => Project[id]!).ToDictionary(x => x.Id);
        Project.Seal();
        (_grabbed, _dragged) = (at, false);
        Spots.Begin(p);
        return true;
    }

    public void Drag(Vector2 at, bool steps, ViewCamera eyes)
    {
        if (!Gizmo.Dragging || Primary is not { } p || !_from.TryGetValue(p.Id, out var start)) return;
        _dragged = true;
        var pose = Gizmo.Drag(at, eyes, steps);
        if (p.Light && Gizmo.Mode == GizmoMode.Move) pose = Spots.Drag(p, pose, eyes, free: steps);
        SetPose(start, pose, _from, "drag");
    }

    public void Drop(ViewCamera? eyes = null)
    {
        Gizmo.End();
        if (_dragged && Tab == PartTab.Lights && Gizmo.Mode == GizmoMode.Move && Primary is { Light: true })
        {
            Dropping = DropLampAsync();
            return;
        }
        Project.Seal();
        Tell();
        // a click on the bulb that is selected goes on to the next one there
        if (!_dragged && Tab == PartTab.Lights && eyes != null) Click(_grabbed, false, eyes);
    }

    /// <summary>The handles where they are now, for the view to draw.</summary>
    private Services.World.GizmoPaint Handles(ViewCamera eyes)
    {
        var p = Primary;
        Gizmo.Free = p is { Light: true };
        Gizmo.Update(p == null || p.Hidden || Tab == PartTab.Animations || p.Light && Gizmo.Mode == GizmoMode.Size ? null : Bench.Pivot(p) + p.Pose.Move, eyes);
        return _paint;
    }

    /// <summary>Gives <paramref name="lead"/> a pose and takes the others of <paramref name="from"/> along.</summary>
    private void SetPose(PartState lead, PartPose pose, IReadOnlyDictionary<int, PartState> from, string key)
    {
        var pivot = Bench.Pivot(lead);
        PartState Moved(PartState p)
        {
            var to = p.Id == lead.Id ? pose : from[p.Id].Pose.Follow(lead.Pose, pose, pivot, Bench.Pivot(p));
            return p with { Pose = p.Light ? to with { Size = Vector3.One } : to };
        }
        var across = OtherSides(from.Values).ToDictionary(o => o.Other.Id, o => MirroredPose(Moved(o.Of), o.Other));
        Change(from.Keys.Concat(across.Keys).ToList(), p => across.TryGetValue(p.Id, out var other) ? p with { Pose = other } : Moved(p), key);
    }

    /// <summary>Changes the selected part's pose, and the others' with it.</summary>
    public void EditPose(Func<PartPose, PartPose> edit, string key = "")
    {
        if (Primary is { } p) SetPose(p, edit(p.Pose), Moved().Select(id => Project[id]!).ToDictionary(x => x.Id), key);
    }

    /// <summary>The nine numbers of a pose: where (cm), how it is turned (degrees), how large (%).</summary>
    public static double[] Numbers(PartPose p)
    {
        var turn = p.Degrees;
        return new double[] { p.Move.X * 100, p.Move.Y * 100, p.Move.Z * 100, turn.X, turn.Y, turn.Z, p.Size.X * 100, p.Size.Y * 100, p.Size.Z * 100 };
    }

    public void SetNumber(int field, double value, bool keepShape)
    {
        if (Primary is not { } p) return;
        int axis = field % 3;
        float v = (float)value;
        static Vector3 With(Vector3 a, int i, float x) => new(i == 0 ? x : a.X, i == 1 ? x : a.Y, i == 2 ? x : a.Z);
        EditPose(o =>
        {
            if (field < 3) return o with { Move = With(o.Move, axis, v / 100) };
            if (field < 6) return o with { Turn = PartPose.FromDegrees(With(o.Degrees, axis, v)) };
            v = Math.Clamp(v / 100, -100, 100);
            if (MathF.Abs(v) < 0.01f) return o;
            float old = axis == 0 ? o.Size.X : axis == 1 ? o.Size.Y : o.Size.Z;
            return o with { Size = keepShape ? o.Size * MathF.Abs(v / old) : With(o.Size, axis, v) };
        }, $"field {p.Id} {field}");
    }

    public void Quarter(int axis) => EditPose(o => o with { Turn = Quaternion.Normalize(Quaternion.Concatenate(o.Turn, Quaternion.CreateFromAxisAngle(axis == 0 ? Vector3.UnitX : axis == 1 ? Vector3.UnitY : Vector3.UnitZ, MathF.PI / 2))) });

    /// <summary>Mirrors the selected parts where they are: across the vehicle's length.</summary>
    public void Flip() => Change(Selection.ToList(), p =>
    {
        if (p.Light) return p;
        var pose = p.Pose with { Size = p.Pose.Size * new Vector3(-1, 1, 1), Turn = MirrorTurn(p.Pose.Turn) };
        if (!Project.IsJoined(p)) return p with { Pose = pose };
        // a combined part as one thing, about its middle
        var (min, max) = BoxOf(Project.Together(p));
        return p with { Pose = pose with { Move = pose.Move with { X = min.X + max.X - 2 * Bench.Pivot(p).X - pose.Move.X } } };
    });

    /// <summary>The turn a mirror across x = 0 makes of <paramref name="q"/>.</summary>
    private static Quaternion MirrorTurn(Quaternion q) => new(q.X, -q.Y, -q.Z, q.W);

    // ---- changing ----

    private void Change(IEnumerable<int> ids, Func<PartState, PartState> change, string key = "")
    {
        Project.Change(ids, change, key);
        Edited();
    }

    // the wheels have steps of their own
    public bool CanUndo => Tab == PartTab.Wheels ? Wheels?.CanUndo == true : Project.CanUndo;
    public bool CanRedo => Tab == PartTab.Wheels ? Wheels?.CanRedo == true : Project.CanRedo;
    public void Undo() { if (!Gizmo.Dragging && CanUndo) { if (Tab == PartTab.Wheels) Wheels!.Undo(); else Project.Undo(); Edited(); } }
    public void Redo() { if (!Gizmo.Dragging && CanRedo) { if (Tab == PartTab.Wheels) Wheels!.Redo(); else Project.Redo(); Edited(); } }

    /// <summary>Gives a part another name in the editor; an empty one gives it its first name back.</summary>
    public void Rename(int id, string name) => Change(new[] { id }, p => p.Called(name));

    public void Toggle(PartState p) => Change(OtherSides(new[] { p }).Select(o => o.Other.Id).Concat(Whole(p.Id)).ToList(), x => x with { Hidden = !p.Hidden });

    public void Reset()
    {
        if (Tab == PartTab.Lights) ChangeLamps(p => p.AsItWas());
        else if (Tab == PartTab.Upgrades) ResetUpgrade();
        else if (Tab == PartTab.Plates) ChangePlate(_ => PlateLook.Stock);
        else Change(Moved(), p => p.AsItWas());
    }

    public bool CanResetAll => Tab switch
    {
        PartTab.Plates => !Look.IsStock,
        PartTab.Wheels => !WheelsNow.IsStock,
        PartTab.Lights => Project.Parts.Any(p => p.Light && p.IsEdited),
        PartTab.Upgrades => !Project.IsConverted && Project.Parts.Any(p => p.Option != null && p.IsChanged),
        _ => Project.IsChanged
    };

    /// <summary>All of the tab's as the game has it.</summary>
    public void ResetAll()
    {
        if (Tab == PartTab.Plates) { ChangePlate(_ => PlateLook.Stock); return; }
        if (Tab == PartTab.Wheels) { ChangeWheels(_ => WheelLook.Stock); return; }
        if (Tab == PartTab.Lights) Project.ResetLights(); else if (Tab == PartTab.Upgrades) Project.ResetOptions(); else Project.ResetAll();
        Edited();
    }

    public void Remove()
    {
        if (Selection.Count == 0) return;
        if (Tab == PartTab.Lights)
        {
            bool off = Selected.Any(p => !p.Hidden);
            ChangeLamps(p => p with { Hidden = off });
        }
        else if (Selected.All(p => p.Hidden)) Change(Selection.ToList(), p => p with { Hidden = false });
        else { Project.Remove(Moved()); Edited(); }
    }

    /// <summary>A part as an added one, so that it can be there twice.</summary>
    private PartState AsAdded(PartState p)
    {
        if (!p.IsStock) return p with { Replaces = Array.Empty<string>() };
        return p.Option != null
            ? new PartState
            {
                Bone = p.Bone, Option = p.Option, Label = p.Label, Pose = p.Pose, Fit = p.Fit,
                Source = new PartSource { From = Bench.Options.SelectMany(o => o.Models).First(m => m.Name == p.Option).Entry, Label = p.Label, FromGame = true }
            }
            : new PartState { Bone = p.Bone, Label = p.Label, Pose = p.Pose, Source = new PartSource { From = Bench.Vehicle.Models[0], Pieces = new[] { p.Bone }, Label = p.Label, FromGame = true } };
    }

    private void Copy(Func<PartState, PartState> change)
    {
        if (Selection.Count == 0 || Selected.Any(p => p.Light)) return;
        // known before it is moved: its centre is that of its shape
        var ids = Project.AddCopies(Selected.Select(p => change(Known(p)) with { Hidden = false, Joined = p.Joined, JoinedFrom = p.JoinedFrom }).ToList());
        Selection.Clear();
        Selection.AddRange(ids);
        Edited();
    }

    private PartState Known(PartState p)
    {
        var added = AsAdded(p);
        if (p.IsStock && Bench.ShapeOf(p) is { } shape) Bench.Know(added.Source!, shape);
        return added;
    }

    public bool CanJoin => Tab == PartTab.Parts && Project.Units(Selected.Where(p => p is { OnCar: true, Hidden: false })) > 1;
    /// <summary>One combined part is selected.</summary>
    public bool CanTakeApart => Tab == PartTab.Parts && Selection.Count > 1 && Units == 1;

    /// <summary>Makes one part of those that are selected.</summary>
    public void Join()
    {
        if (!CanJoin || Project.Join(Selection.ToList(), p => TakeAlong ? Attached(p) : new(), Known) is not (var lead and not 0)) return;
        Selection.Clear();
        Selection.Add(lead);
        Edited();
    }

    public void TakeApart()
    {
        if (!CanTakeApart || Project.TakeApart(Primary!.Id) is not { Count: > 0 } parts) return;
        Selection.Clear();
        Selection.AddRange(parts);
        Edited();
    }

    public void Duplicate() => Copy(p => p with { Label = p.Label + " copy", Pose = p.Pose with { Move = p.Pose.Move + new Vector3(0, 0.1f, 0) } });

    /// <summary>The same thing seen in a mirror at the vehicle's middle; of lamps, the ones over there get their places and looks.</summary>
    public void OtherSide()
    {
        if (Selected.Any(p => p.Light))
        {
            var to = new Dictionary<int, PartState>();
            foreach (var p in Selected.Where(p => p.Light).ToList())
                if (OtherLamp(p) is { } other) to[other.Id] = other with { Pose = MirroredPose(p, other), Hidden = p.Hidden, Tune = p.Tune };
            Change(to.Keys.ToList(), p => to[p.Id]);
            return;
        }
        // its centre goes over, then it is flipped there
        Copy(p => p with
        {
            Label = p.Label + " (other side)",
            Pose = new PartPose { Move = new Vector3(-2 * Bench.Pivot(p).X - p.Pose.Move.X, p.Pose.Move.Y, p.Pose.Move.Z), Turn = MirrorTurn(p.Pose.Turn), Size = p.Pose.Size * new Vector3(-1, 1, 1) }
        });
    }

    public void SetFinish(string? finish) { Change(Selected.Where(p => !p.IsStock).Select(p => p.Id).ToList(), x => x with { Finish = finish }); }

    /// <summary>The selected parts that can hang on another part of the car: those that were put on it. The game's own are the bones themselves.</summary>
    public List<PartState> Attachable => Selected.Where(p => p is { IsStock: false, OnCar: true }).ToList();

    /// <summary>Hangs the selected new parts on a bone of the car: they open, fall off and move with what is there. They stay where they are.</summary>
    public void SetBone(string bone) { if (Attachable is { Count: > 0 } those) Change(those.Select(p => p.Id).ToList(), x => x with { Bone = bone, Seat = x.Seat == null ? null : bone, JoinedFrom = x.JoinedFrom == null ? null : bone }); }

    /// <summary>What parts can hang on, those that open first, with what that means.</summary>
    public List<(string Name, string Bone, string Detail)> Places()
    {
        var body = Bench.BodyBone();
        return Project.Parts.Where(p => p.IsStock && p.OnCar).Select(p =>
        {
            var opens = OpeningOf(p.Bone);
            return (p.Label, p.Bone, Detail: opens != null ? $"Opens with the {opens.Name.ToLowerInvariant()}" : p.Bone == body ? "Stays where it is" : PartNames.Group(p.Bone), Order: p.Bone == body ? 0 : opens?.Bone == p.Bone ? 1 : opens != null ? 2 : 3);
        }).OrderBy(p => p.Order).ThenBy(p => p.Label, StringComparer.CurrentCultureIgnoreCase).Select(p => (p.Label, p.Bone, p.Detail)).ToList();
    }

    /// <summary>What a new part can be made of, by name; null is what fits its place.</summary>
    public List<(string Name, string? Value)> Finishes()
    {
        var all = new List<(string Name, string? Value)> { ("Automatic", null) };
        all.AddRange(PartFinishes.All.Where(f => PartFinishes.Has(f, Bench.Scene.Surfaces)).Select(f => (f.Name, (string?)f.Value)));
        // what a part has though the vehicle has nothing like it (it is plastic then)
        all.AddRange(Project.Parts.Select(p => PartFinishes.Of(p.Finish)).OfType<PartFinish>().Distinct().Where(f => all.All(c => c.Value != f.Value)).Select(f => (f.Name, (string?)f.Value)).ToList());
        if (Bench.Scene.Lights.Count > 0) all.AddRange(new[] { "clear", "amber", "red" }.Select(t => ($"Lamp glass, {t}", (string?)(CarBench.LampFinish + t))));
        all.AddRange(Project.Parts.Where(p => p.IsStock && p.OnCar && PartNames.Group(p.Bone) is "Bodywork" or "Exhaust and engine" or "Interior" && !p.Bone.Contains("glass"))
            .OrderBy(p => p.Label).Select(p => ($"Like {char.ToLowerInvariant(p.Label[0])}{p.Label[1..]}", (string?)p.Bone)));
        // a converted car's own: only for cars that have one
        if (Project.Parts.Any(p => p.Finish == CarBench.LiveryFinish)) all.Insert(1, ("The car's livery picture", CarBench.LiveryFinish));
        all.Insert(1, ("A picture of your own…", PartPictures.Look));
        if (Project.Parts.Any(p => p.Finish == CarBench.GaugesFinish)) all.Add(("Working gauges", CarBench.GaugesFinish));
        return all;
    }

    public List<(string Name, string Bone)> Bones() => Project.Parts.Where(p => p.IsStock && p.OnCar).OrderBy(p => p.Label).Select(p => (p.Label, p.Bone)).ToList();

    // ---- new parts ----

    /// <summary>A model of the user's: where the old part was, where it was made to be, or over the roof.</summary>
    public async Task AddFileAsync(string path, bool replace)
    {
        path = await Task.Run(() => ModelFile.Open(path));
        var source = new PartSource { From = path, Label = Path.GetFileNameWithoutExtension(path) };
        await PutAsync(source, replace, (shape, old) => old is { } box && !(Tab == PartTab.Upgrades && Fits(shape, box)) ? PartFit.File(shape.Min, shape.Max, box.Min, box.Max)
            : old != null || IsInPlace(shape) ? Matrix4x4.Identity
            : PartFit.File(shape.Min, shape.Max, AboveRoof(0.5f).Min, AboveRoof(0.5f).Max));
    }

    private (Vector3 Min, Vector3 Max) Car => (new(Bench.View.Bounds.Minimum.X, Bench.View.Bounds.Minimum.Y, Bench.View.Bounds.Minimum.Z), new(Bench.View.Bounds.Maximum.X, Bench.View.Bounds.Maximum.Y, Bench.View.Bounds.Maximum.Z));

    /// <summary>Whether a model was made where it goes on the car: somewhere on it, and not around its own middle as most are.</summary>
    private bool IsInPlace(Shape shape)
    {
        var room = new Vector3(0.25f);
        var (min, max) = (Car.Min - room, Car.Max + room);
        return Vector3.Max(shape.Min, min) == shape.Min && Vector3.Min(shape.Max, max) == shape.Max && ((shape.Min + shape.Max) / 2).Length() > 0.4f;
    }

    /// <summary>A box over the roof, where a part that replaces nothing shows up.</summary>
    private (Vector3 Min, Vector3 Max) AboveRoof(float size)
    {
        var at = new Vector3((Car.Min.X + Car.Max.X) / 2, Car.Max.Y + size * 0.7f, (Car.Min.Z + Car.Max.Z) / 2);
        return (at - new Vector3(size / 2), at + new Vector3(size / 2));
    }

    public async Task AddPickedAsync(PickedPart part, bool replace)
    {
        bool own = part.Vehicle.Name == Bench.Vehicle.Name;
        var source = new PartSource
        {
            From = part.Entry ?? part.Vehicle.Models[0], Pieces = part.Entry == null ? new[] { part.Name } : Array.Empty<string>(),
            Label = own ? part.Title : $"{part.Title} ({part.Vehicle.Title})", FromGame = true
        };
        SceneAttach? at = null;
        if (part.Entry != null)
            try
            {
                var scene = own ? Bench.Scene : await Vehicles.SceneAsync(part.Vehicle);
                var hash = (await Vehicles.HashesAsync(new[] { part.Name })).GetValueOrDefault(part.Name);
                at = scene.Attach.FirstOrDefault(a => a.Model == hash);
            }
            // it then goes to the old part's centre
            catch (Exception ex) { App.Log($"parts: place of {part.Name}: {ex.Message}"); }
        var place = at is { Place.Length: 16 } ? PartProject.Matrix(at.Place) : Matrix4x4.Identity;
        await PutAsync(source, replace, (shape, old) =>
        {
            if (own || old == null) return place;   // where its vehicle has it
            var box = BoxAt((shape.Min, shape.Max), place);
            return place * PartFit.Piece(box.Min, box.Max, old.Value.Min, old.Value.Max);
        }, own ? at?.Bone : null);
    }

    /// <summary>Reads a new part and puts it on the vehicle, in place of the selected ones when <paramref name="replace"/>.</summary>
    private async Task PutAsync(PartSource source, bool replace, Func<Shape, (Vector3 Min, Vector3 Max)?, Matrix4x4> fit, string? bone = null)
    {
        var old = replace ? Selected.ToList() : new();
        var option = Tab == PartTab.Upgrades ? OptionOf(Upgrade) : null;
        if (Tab == PartTab.Upgrades && option == null) return;
        var shape = await Bench.ShapeAsync(source);
        if (option != null)
        {
            var box = await PlaceInAsync(option);
            Project.Fill(option, new[] { new PartState { Label = source.Label, Source = source, Fit = fit(shape, box) } }, beside: !replace);
            Saved = false;
            Wear(option.Slot, option.Key);
            return;
        }
        int id = Project.Add(new PartState
        {
            Bone = (bone != null && Project.Parts.Any(p => p.IsStock && p.Bone == bone) ? bone : null) ?? old.FirstOrDefault()?.Bone ?? Bench.BodyBone(),
            Label = source.Label, Source = source, Fit = fit(shape, old.Count > 0 ? BoxOf(old) : null)
        }, old.Select(p => p.Id).ToList());
        Selection.Clear();
        Selection.Add(id);
        if (Gizmo.Mode == GizmoMode.None) Gizmo.Mode = GizmoMode.Move;
        Edited();
    }

    // ---- the paint of all of these cars in the game ----

    /// <summary>RRGGBB as on the screen, or null for the game's.</summary>
    public void SetPaint(string? colour)
    {
        Bench.Paint = colour == null ? null : VehiclePaint.Linear(colour);
        Project.Colour = colour;
        if (colour == null) Project.Shine = null;
        Edited();
    }

    public void SetShine(string? colour) { if (Project.Colour == null) return; Project.Shine = colour; Edited(); }
    public void SetCoat(string? coat) { Project.Coat = coat; Edited(); }

    public bool CanSave => Project.IsChanged || Bench.AddOn != null || Bench.WheelsChanged || Project.Colour != null || Project.Coat != null;
}
