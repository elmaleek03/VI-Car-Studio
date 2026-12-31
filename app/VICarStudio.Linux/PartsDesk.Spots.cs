using System.Numerics;
using GTA6TechStudio.Scene;
using GTA6TechStudio.Services;

namespace GTA6TechStudio;

// the spots a converted car's lamps can shine from, and what a dragged lamp is drawn to
public sealed partial class PartsDesk : ILampCar
{
    private LampSpots? _spots;
    public LampSpots Spots => _spots ??= new LampSpots(this);
    /// <summary>The spot that is pointed at in the list.</summary>
    public LampShape? Pointed { get; set; }
    /// <summary>A lamp could not take a shape: why.</summary>
    public event Action<Exception>? SpotFailed;
    private Vector2 _grabbed;
    private bool _dragged;

    PartProject ILampCar.Project => Project;
    Vector3 ILampCar.Pivot(PartState part) => Bench.Pivot(part);
    List<LampPart> ILampCar.LampParts() => Project.Parts.Where(p => HasPieces(p) && p.OnCar && !p.Hidden && Bench.ShapeOf(p) != null)
        .Select(p => Bench.ShapeOf(p)! is var s ? new LampPart(p, s.Scene, s.Meshes, Bench.Place(p)) : null!).ToList();
    PartState? ILampCar.Partner(PartState lamp) => OtherSides(new[] { lamp }).Select(o => o.Other).FirstOrDefault();
    PartPose ILampCar.MirroredPose(PartState lamp, PartState other) => MirroredPose(lamp, other);
    async Task<PartState> ILampCar.PosedAsync(PartState of, PartState cut)
    {
        var shape = await Bench.ShapeAsync(cut.Source!);
        if (cut.Pose.IsNone) return cut;
        var centre = Vector3.Transform((shape.Min + shape.Max) / 2, cut.Fit);
        return cut with { Pose = cut.Pose with { Move = Vector3.Transform(centre, cut.Pose.Matrix(Bench.Pivot(of))) - centre } };
    }
    void ILampCar.Edited() => Edited();

    /// <summary>What the lamp that was let go does with the spot it is on. It is done once this is.</summary>
    public Task Dropping { get; private set; } = Task.CompletedTask;

    private async Task DropLampAsync()
    {
        await SpotAsync(() => Spots.DropAsync());
        Project.Seal();
        Tell();
    }

    public async Task SpotAsync(Func<Task> change)
    {
        try { await change(); }
        catch (Exception ex) { SpotFailed?.Invoke(ex); }
    }

    /// <summary>The selected lamp, when there can be spots for it.</summary>
    public PartState? SpotLamp => Tab == PartTab.Lights && !Night && Primary is { Light: true } l ? l : null;

    /// <summary>Looks for the spots when the car changed.</summary>
    public async Task FindSpotsAsync()
    {
        if (Tab != PartTab.Lights) return;
        await SpotAsync(async () => { if (await Spots.FindAsync()) Tell(); });
    }

    private void PaintSpots(Overlay over)
    {
        if (SpotLamp is not { } lamp) return;
        var on = Pointed ?? Spots.Held ?? Spots.Under(lamp);
        foreach (var s in Spots.For(lamp))
            foreach (var (a, b) in s.Lines()) over.Line(over.Above, a, b, s == on ? new(1, 0.84f, 0.25f, 1) : new(0.25f, 0.88f, 1, 0.9f), s == on ? 5 : 2.5f);
    }
}
