using System.Numerics;
using GTA6TechStudio.Scene;
using GTA6TechStudio.Services;

namespace GTA6TechStudio;

// pictures of the user's on parts: a head unit's screen, a badge (PartPictures.cs)
public sealed partial class PartsDesk
{
    /// <summary>A picture that goes where the next click is, or null.</summary>
    public PartPicture? Placing { get; private set; }
    /// <summary>A click said where the picture goes, and whether as a plain panel.</summary>
    public Action<PartPictures.Spot, bool>? Placed { get; set; }

    public async Task PlaceAsync(string file)
    {
        var picture = await PartPictures.OpenAsync(file);
        Go(PartTab.Parts);
        Pieces = false;
        Selection.Clear();
        Placing = picture;
        Tell();
    }

    public void StopPlacing()
    {
        if (Placing == null) return;
        Placing = null;
        Tell();
    }

    private PartPictures.Spot? Under(ViewRay ray) => PartPictures.Under(ray,
        Project.Parts.Where(p => p.OnCar && InView(p) && Bench.ShapeOf(p) != null).Select(p => (p, Bench.ShapeOf(p)!.Scene, Bench.ShapeOf(p)!.Meshes, Shown(p))));

    /// <summary>Puts the picture on the car as a flat part of its own.</summary>
    public async Task PlaceOnAsync(PartPictures.Spot spot, bool plain)
    {
        if (Placing is not { } picture) return;
        Placing = null;
        // on a door that stands open it is where that is when shut
        Matrix4x4.Invert(Shown(spot.Part), out var back);
        var made = await PartPictures.PutAsync(picture, spot, back * Bench.Place(spot.Part), plain);
        await Bench.ShapeAsync(made.Source!);
        int id = Project.Add(made, Array.Empty<int>());
        Selection.Clear();
        Selection.Add(id);
        if (Gizmo.Mode == GizmoMode.None) Gizmo.Mode = GizmoMode.Move;
        Edited();
    }

    /// <summary>Changes the selected new parts, each with its model read before it is shown.</summary>
    private async Task RemakeAsync(Func<PartState, Task<PartState>> change)
    {
        var now = new Dictionary<int, PartState>();
        foreach (var p in Selected.Where(p => !p.IsStock).ToList())
        {
            var n = await change(p);
            await Bench.ShapeAsync(n.Source!);
            now[p.Id] = n;
        }
        Change(now.Keys.ToList(), p => now[p.Id]);
    }

    public Task PutPictureAsync(string file) => RemakeAsync(async p => await PartPictures.OnAsync(p, await PartPictures.OpenAsync(file, p.Picture), Bench.Place(p)));

    /// <summary>Lays the pictures of the selected parts another way.</summary>
    public Task LayAsync(Func<PartPicture, PartPicture> how) => RemakeAsync(async p => p.Picture is { } picture ? await PartPictures.OnAsync(p, how(picture), Bench.Place(p)) : p);

    /// <summary>Another finish for parts of which some have a picture: they are what they were made of before.</summary>
    public Task TakePictureOffAsync(string? finish) => RemakeAsync(p => Task.FromResult(PartPictures.With(p, finish)));
}
