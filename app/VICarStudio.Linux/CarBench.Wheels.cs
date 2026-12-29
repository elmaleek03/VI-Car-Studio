using GTA6TechStudio.Models;
using GTA6TechStudio.Services;

namespace GTA6TechStudio;

/// <summary>
/// The car's wheels. In the Windows app every vehicle's wheels are in the one mod that is being edited; here each car that is open has its
/// own, so that another mod that is opened meanwhile takes none of it.
/// </summary>
public sealed partial class CarBench
{
    private static int _count;
    private readonly int _number = Interlocked.Increment(ref _count);
    private Task<WheelMod>? _reading;

    /// <summary>The car's wheels once <see cref="WheelsAsync"/> read them.</summary>
    public WheelMod? Wheels => _reading is { IsCompletedSuccessfully: true } r ? r.Result : null;
    public bool WheelsChanged => Wheels?.IsChanged(Vehicle.Name) == true;
    /// <summary>The changed wheels as they are to be seen, or null for the game's.</summary>
    public ViewScene? WheelView { get; private set; }
    private string? _wheelKey;

    /// <summary>What the car was converted from; null when that isn't known.</summary>
    public Conversion? Recipe { get; set; }

    // models wait there until the car is saved
    private string RimsFolder => Path.Combine(App.Settings.WorkFolder, "parts", "rims", $"{Vehicle.Name}-{_number}");

    public Task<WheelMod> WheelsAsync(Action<string>? say = null)
    {
        if (_reading is null or { IsFaulted: true } or { IsCanceled: true }) _reading = WheelMod.OpenAsync(say, Folder ?? Path.Combine(RimsFolder, "none"));
        return _reading;
    }

    /// <summary>Builds a rim or tyre from outside the game in the place of <paramref name="slot"/>. The mod has it once the car is saved with it.</summary>
    public async Task<(ImportedWheel Wheel, List<string> Notes, string?[] Colours)> ImportWheelAsync(string file, WheelModel slot, bool flip, Action<string> say)
    {
        var wheels = await WheelsAsync(say);
        // the picture is made of one folder: no copy of an earlier one may be left in another's
        if (Directory.Exists(RimsFolder))
            foreach (var old in Directory.EnumerateFiles(RimsFolder, slot.Model + "*.zdr", SearchOption.AllDirectories).ToList()) File.Delete(old);
        return await wheels.ImportAsync(file, slot, flip, say, Path.Combine(RimsFolder, slot.Model));
    }

    /// <summary>Brings <see cref="WheelView"/> to the wheels as they are now. Whether anything else is to be seen.</summary>
    public async Task<bool> ShowWheelsAsync()
    {
        bool any = false;
        while (true)
        {
            var wheels = Wheels ?? (Folder is { } f && WheelMod.MayHave(f) ? await WheelsAsync() : null);
            var shown = wheels?.Shown(Vehicle.Name);
            if (shown?.Key == _wheelKey) return any;
            var view = shown == null ? null : await CarWheels.SceneAsync(Vehicle, shown);
            (_wheelKey, WheelView, any) = (shown?.Key, view, true);
        }
    }

    /// <summary>The meshes of the wheels it is seen with.</summary>
    internal IEnumerable<(ViewMesh Mesh, ViewMaterial Material)> WheelMeshes()
    {
        if (WheelView is { } own) return own.Meshes.Select(m => (m, own.Materials[m.MaterialIndex]));
        var wheels = Scene.Pieces.Where(p => p.Wheel).Select(p => p.Name).ToHashSet();
        return View.Meshes.Where(m => wheels.Contains(m.Piece)).Select(m => (m, View.Materials[m.MaterialIndex]));
    }
}
