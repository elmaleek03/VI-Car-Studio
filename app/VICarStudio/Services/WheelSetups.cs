using System.Text;
using GTA6TechStudio.Models;

namespace GTA6TechStudio.Services;

/// <summary>The wheels of a vehicle under a name, for the spawner's menu in the game.</summary>
/// <param name="Recipe">the recipe they are, in the game's data</param>
public sealed record WheelSetup(string Vehicle, uint Recipe, string Name);

/// <summary>
/// Setups: a recipe of their own each, a copy of the vehicle's first one with the wheels put in. The vehicle's own recipes stay, so one car
/// can have as many setups as wanted beside the game's wheels. A car the game makes from such a recipe has its whole fitment from the
/// start. The recipes are in the mod's changes of the vehicles' data; their names are in <c>vcs/setups.txt</c>, which goes to
/// the mod loader (gamelink/src/spawner.rs shows them).
/// </summary>
public sealed partial class WheelMod
{
    public const string SetupsFile = "setups.txt";
    private const string Recipes = "B411FA7E", Parts = "E89B8540";

    public static List<WheelSetup> ReadSetups(string mod)
    {
        var file = Path.Combine(ModActions.In(mod), SetupsFile);
        if (!File.Exists(file)) return new();
        return File.ReadAllLines(file).Select(l => l.Split('\t')).Where(p => p.Length == 3 && uint.TryParse(p[1], System.Globalization.NumberStyles.HexNumber, null, out _))
            .Select(p => new WheelSetup(p[0], Convert.ToUInt32(p[1], 16), p[2])).ToList();
    }

    private static void WriteSetups(string mod, IReadOnlyCollection<WheelSetup> setups)
    {
        var (folder, file) = (ModActions.In(mod), Path.Combine(ModActions.In(mod), SetupsFile));
        if (setups.Count > 0)
        {
            Directory.CreateDirectory(folder);
            File.WriteAllLines(file, setups.Select(s => $"{s.Vehicle}\t{s.Recipe:X8}\t{s.Name}"), new UTF8Encoding(false));
            return;
        }
        if (File.Exists(file)) File.Delete(file);
        if (Directory.Exists(folder) && !Directory.EnumerateFileSystemEntries(folder).Any()) Directory.Delete(folder);
    }

    /// <summary>The setups of the mod being edited, of one vehicle.</summary>
    public List<WheelSetup> SetupsOf(string vehicle) => ReadSetups(Folder).Where(s => s.Vehicle == vehicle).ToList();

    /// <summary>A name as the menu can show it: one line, not too long.</summary>
    public static string SetupName(string text)
    {
        var name = string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return name.Length > 40 ? name[..40].TrimEnd() : name;
    }

    /// <summary>
    /// Saves the wheels <paramref name="vehicle"/> has here as a setup; one of the same name is replaced. With them go the paint and options
    /// the mod gives the vehicle's first version, as they are saved now.
    /// </summary>
    public async Task<WheelSetup> SaveSetupAsync(string vehicle, string text)
    {
        var name = SetupName(text);
        if (name.Length == 0) throw new ToolException("Give the setup a name.");
        if (FirstOf(vehicle) is not { } recipe) throw new ToolException("The game has no recipe of this vehicle.");
        if (File.Exists(XmlIn(Folder))) await DropXmlAsync();
        var changes = VehicleChanges.Open(Folder);
        if (changes.Of(recipe.Vehicle) != changes.Shared)
            throw new ToolException("This mod makes a new car of this vehicle. Save its wheels with it: the spawner lists it under New cars.");
        var setups = ReadSetups(Folder);
        var setup = setups.FirstOrDefault(s => s.Vehicle == vehicle && s.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) is { } before
            ? before with { Name = name } : new WheelSetup(vehicle, Vehicles.Joaat($"vics_{vehicle}_{Guid.NewGuid():N}"), name);
        await Task.Run(() =>
        {
            Settle(LookOf(vehicle));
            var now = NowIn(Folder, changes, out _);
            var parts = Put(recipe.Parts, now.GetValueOrDefault(_of[recipe.Vehicle][0]), LookOf(vehicle));
            changes.Shared.Copies.RemoveAll(c => c.In == Recipes && c.As == $"{setup.Recipe:X8}");
            changes.Shared.Copies.Add(new(Recipes, $"{recipe.Name:X8}", $"{setup.Recipe:X8}", new(StringComparer.Ordinal),
                new(StringComparer.Ordinal) { [Parts] = DataChanges.Hashes(parts) }));
        });
        await changes.SaveAsync();
        int at = setups.FindIndex(s => s.Recipe == setup.Recipe);
        if (at >= 0) setups[at] = setup; else setups.Add(setup);
        WriteSetups(Folder, setups);
        return setup;
    }

    public async Task DeleteSetupAsync(WheelSetup setup)
    {
        var changes = VehicleChanges.Open(Folder);
        changes.Shared.Copies.RemoveAll(c => c.In == Recipes && c.As == $"{setup.Recipe:X8}");
        await changes.SaveAsync();
        WriteSetups(Folder, ReadSetups(Folder).Where(s => s.Recipe != setup.Recipe).ToList());
    }

    /// <summary>The wheels of a setup, to put them on the vehicle here again; null when the mod's data doesn't have it any more.</summary>
    public WheelLook? LookOf(WheelSetup setup) =>
        FirstOf(setup.Vehicle) is { } recipe && PartsOf(setup, VehicleChanges.Open(Folder)) is { } parts ? LookFrom(new() { (recipe.Parts, parts) }) : null;

    private static uint[]? PartsOf(WheelSetup setup, VehicleChanges changes) =>
        changes.Shared.Copies.FirstOrDefault(c => c.In == Recipes && c.As == $"{setup.Recipe:X8}")?.Lists.GetValueOrDefault(Parts)?.Select(WheelCatalog.Hash).ToArray();

    /// <summary>The models of rims and tyres the setups have: an import mustn't go in their place.</summary>
    private IEnumerable<string> ModelsOfSetups()
    {
        var setups = ReadSetups(Folder);
        if (setups.Count == 0) return Array.Empty<string>();
        var changes = VehicleChanges.Open(Folder);
        return setups.SelectMany(s => PartsOf(s, changes) ?? Array.Empty<uint>()).Select(p => Catalog.ModelParts.GetValueOrDefault(p)?.Model).OfType<string>().Distinct();
    }

    /// <summary>The setups with a rim or tyre from outside the game.</summary>
    public List<WheelSetup> SetupsWith(ImportedWheel w)
    {
        var changes = VehicleChanges.Open(Folder);
        return ReadSetups(Folder).Where(s => (PartsOf(s, changes) ?? Array.Empty<uint>()).Any(p => Catalog.ModelParts.GetValueOrDefault(p)?.Model == w.Model)).ToList();
    }
}
