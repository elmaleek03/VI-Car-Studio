using GTA6TechStudio.Models;
using GTA6TechStudio.Services;

namespace GTA6TechStudio;

/// <summary>The wheels: rims, tyres, the rims' colours and the sizes. It does what the Windows app's WheelEditorPage does.</summary>
public sealed partial class PartsDesk
{
    /// <summary>The tyres are shown to pick from, not the rims.</summary>
    public bool Tyres { get; set; }
    /// <summary>What a size is set for: both axles (0), the front (1) or the rear (2).</summary>
    public int Axle { get; set; }

    private string OnVehicle => Bench.Vehicle.Name;
    public WheelMod? Wheels => Bench.Wheels;
    public bool HasWheels => Wheels?.RimOf(OnVehicle) != null;
    public WheelLook WheelsNow => Wheels?.LookOf(OnVehicle) ?? WheelLook.Stock;

    public void ChangeWheels(Func<WheelLook, WheelLook> change, string? merge = null)
    {
        if (Wheels is not { } w) return;
        int was = w.Version;
        w.Set(OnVehicle, change(w.LookOf(OnVehicle)), merge);
        if (w.Version != was) Edited();
    }

    /// <summary>The game's own rim or tyre of the vehicle; null for one that only this vehicle has.</summary>
    public WheelModel? StockWheel => Wheels?.Catalog.ModelParts.GetValueOrDefault((Tyres ? Wheels.TyreOf(OnVehicle) : Wheels.RimOf(OnVehicle)) ?? 0);
    public WheelModel? WheelNow => (Tyres ? WheelsNow.Tyre : WheelsNow.Rim) is { } part ? Wheels!.Catalog.ModelParts.GetValueOrDefault(part) : StockWheel;

    // in place of a rim that only this vehicle has: what cars take
    private WheelModel Like => StockWheel ?? Wheels!.Catalog.Models.First(m => m.Tyre == Tyres && m.Family == "car");

    public const string AllStyles = "All styles", YourWheels = "Yours";

    public List<string> WheelStyles()
    {
        if (Wheels is not { } w) return new() { AllStyles };
        var fit = w.Catalog.Fitting(Like);
        return fit.Select(m => m.Style).Distinct().Order().Prepend(YourWheels).Where(s => s != YourWheels || fit.Any(m => w.ImportOf(m.Model) != null)).Prepend(AllStyles).ToList();
    }

    /// <summary>The rims or tyres that fit, those from outside the game first.</summary>
    public List<(WheelModel Model, ImportedWheel? Own)> WheelChoices(string text, string? style)
    {
        if (Wheels is not { } w) return new();
        text = text.Trim();
        return w.Catalog.Fitting(Like).Select(m => (Model: m, Own: w.ImportOf(m.Model)))
            .Where(m => style is null or AllStyles || (style == YourWheels ? m.Own != null : m.Model.Style == style))
            .Where(m => text.Length == 0 || m.Model.Name.Contains(text, StringComparison.OrdinalIgnoreCase) || m.Model.Model.Contains(text, StringComparison.OrdinalIgnoreCase) || m.Own?.From.Contains(text, StringComparison.OrdinalIgnoreCase) == true)
            .OrderBy(m => m.Own == null).ToList();
    }

    public void PutWheel(WheelModel model)
    {
        uint? part = model.Model == StockWheel?.Model ? null : model.Part;
        ChangeWheels(l => Tyres ? l with { Tyre = part } : l with { Rim = part });
    }

    // the finish is said with a paint, so that all versions of the vehicle get the same
    public void PaintWheel(int layer, uint paint) => ChangeWheels(l => l.WithPaint(layer, paint, Wheels!.FinishToPaint(OnVehicle, layer)));
    public void FinishWheel(int layer, WheelFinish finish) => ChangeWheels(l => l.WithPaint(layer, l.Paints[layer], finish.Parts[layer]));
    public void UnpaintWheel(int layer) => ChangeWheels(l => l.WithPaint(layer, 0, 0));

    private int[] Axles => Axle switch { 1 => new[] { WheelCatalog.Front }, 2 => new[] { WheelCatalog.Rear }, _ => new[] { WheelCatalog.Front, WheelCatalog.Rear } };

    /// <summary>Takes the game's option nearest to a number as it is shown; null for the vehicle's own.</summary>
    public void SizeWheel(WheelSize s, double? shown, bool moving = false) => ChangeWheels(l =>
    {
        foreach (int axle in Axles) l = l.With(s.Id, axle, shown is { } v ? s.Nearest(axle, v / s.Scale)?.Value ?? 0 : null);
        return l;
    }, moving ? $"{s.Id} {Axle}" : null);

    /// <summary>A size as it is shown; null where the axles differ or nothing says it. And whether it is changed.</summary>
    public (double? Value, bool Differs, bool Changed) WheelSizeNow(WheelSize s)
    {
        var values = Axles.Select(a => Wheels!.SizeOf(OnVehicle, s, a)).Distinct().ToList();
        bool changed = Axles.Any(a => WheelsNow.Of(s.Id, a) != null);
        return (values.Count == 1 && values[0] is { } one && (one != 0 || changed) ? Math.Round(one * s.Scale, s.Decimals) + 0.0 : null, values.Count > 1, changed);
    }

    /// <summary>Where a rim or tyre from outside the game would go, and the other vehicles of the game that have that model too; null when there is no room.</summary>
    public async Task<(WheelModel Slot, List<string> Others)?> WheelSlotAsync()
    {
        var w = Wheels!;
        // one imported for this car before goes again into its own place
        var now = (Tyres ? WheelsNow.Tyre : WheelsNow.Rim) is { } p ? w.Catalog.ModelParts.GetValueOrDefault(p) : null;
        if ((now != null && w.ImportOf(now.Model) != null ? now : w.FreeSlot(Like)) is not { } slot) return null;
        var all = (await Vehicles.AllAsync()).ToLookup(v => Vehicles.Joaat(v.Name), v => v.Title);
        return (slot, w.VehiclesWith(slot.Model).Where(v => v != Vehicles.Joaat(OnVehicle)).Select(v => all[v].FirstOrDefault() ?? $"0x{v:X8}").Order().ToList());
    }

    public async Task<ImportedWheel> ImportWheelAsync(string file, WheelModel slot, bool flip, Action<string> say)
    {
        var (wheel, _, colours) = await Bench.ImportWheelAsync(file, slot, flip, say);
        int was = Wheels!.Version;
        if (slot.Tyre) PutWheel(slot);
        else ChangeWheels(l => Wheels.InColours(OnVehicle, l with { Rim = slot.Part == StockWheel?.Part ? null : slot.Part }, colours, keep: true));
        if (Wheels.Version == was) Edited();
        return wheel;
    }
}
