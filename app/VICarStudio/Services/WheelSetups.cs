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
    /// Saves the wheels <paramref name="vehicle"/> has here as a setup; one of the same name is replaced. Where a mod changes what else is on the
    /// vehicle, this one or another, the setup has that at install (vicerpf's pso/items.rs). In a mod that makes a new car it is a setup of that.
    /// </summary>
    public async Task<WheelSetup> SaveSetupAsync(string vehicle, string text)
    {
        var name = SetupName(text);
        if (name.Length == 0) throw new ToolException("Give the setup a name.");
        if (FirstOf(vehicle) is not { } recipe) throw new ToolException("The game has no recipe of this vehicle.");
        if (File.Exists(XmlIn(Folder))) await DropXmlAsync();
        var changes = VehicleChanges.Open(Folder);
        var setups = ReadSetups(Folder);
        var setup = setups.FirstOrDefault(s => s.Vehicle == vehicle && s.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) is { } before
            ? before with { Name = name } : new WheelSetup(vehicle, Vehicles.Joaat($"vics_{vehicle}_{Guid.NewGuid():N}"), name);
        await Task.Run(() =>
        {
            Settle(LookOf(vehicle));
            var now = NowIn(Folder, changes, out _);
            var parts = Put(recipe.Parts, now.GetValueOrDefault(_of[recipe.Vehicle][0]), LookOf(vehicle));
            Drop(changes, setup);
            changes.Of(recipe.Vehicle).Copies.Add(new(Recipes, $"{recipe.Name:X8}", $"{setup.Recipe:X8}", new(StringComparer.Ordinal),
                new(StringComparer.Ordinal) { [Parts] = DataChanges.Hashes(parts) }));
        });
        await changes.SaveAsync();
        int at = setups.FindIndex(s => s.Recipe == setup.Recipe);
        if (at >= 0) setups[at] = setup; else setups.Add(setup);
        WriteSetups(Folder, setups);
        return setup;
    }

    private static bool Is(DataChanges.Copy c, WheelSetup setup) => c.In == Recipes && c.As == $"{setup.Recipe:X8}";

    private static void Drop(VehicleChanges changes, WheelSetup setup)
    {
        foreach (var c in new[] { changes.Shared, changes.Own }) c.Copies.RemoveAll(x => Is(x, setup));
    }

    /// <summary>Brings the setups the mod <paramref name="from"/> had into its new build, whose <paramref name="changes"/> are saved after that: to the new
    /// car it makes, or the vehicle it changes, also when it was the other before.</summary>
    public static void KeepSetups(string from, VehicleChanges changes)
    {
        var setups = ReadSetups(from);
        if (setups.Count == 0) return;
        var had = VehicleChanges.Open(from);
        foreach (var s in setups)
        {
            if (had.Own.Copies.Concat(had.Shared.Copies).FirstOrDefault(c => Is(c, s)) is not { } copy) continue;
            Drop(changes, s);
            changes.Of(Vehicles.Joaat(s.Vehicle)).Copies.Add(copy);
        }
    }

    /// <summary>The lines of <see cref="SetupsFile"/> as the game has them. Those of the vehicle a mod makes a new car of (<paramref name="cars"/>, the lines
    /// of its cars.txt) are that car's, whose recipes vicerpf names after it (addon.rs): under the vehicle's name the spawner would make the stock one.</summary>
    public static IEnumerable<string> InGame(IEnumerable<string> lines, IEnumerable<string> cars)
    {
        var made = cars.Select(l => l.Split('\t')).Where(p => p.Length == 2).DistinctBy(p => p[1].Trim(), StringComparer.OrdinalIgnoreCase).ToDictionary(p => p[1].Trim(), p => p[0].Trim(), StringComparer.OrdinalIgnoreCase);
        foreach (var line in lines)
        {
            var p = line.Split('\t');
            yield return p.Length == 3 && made.TryGetValue(p[0], out var car) && uint.TryParse(p[1], System.Globalization.NumberStyles.HexNumber, null, out var recipe)
                ? $"{car}\t{Vehicles.Joaat($"{car.ToLowerInvariant()}_{recipe:x8}"):X8}\t{p[2]}" : line;
        }
    }

    public async Task DeleteSetupAsync(WheelSetup setup)
    {
        var changes = VehicleChanges.Open(Folder);
        Drop(changes, setup);
        await changes.SaveAsync();
        WriteSetups(Folder, ReadSetups(Folder).Where(s => s.Recipe != setup.Recipe).ToList());
    }

    /// <summary>The wheels of a setup, to put them on the vehicle here again; null when the mod's data doesn't have it any more.</summary>
    public WheelLook? LookOf(WheelSetup setup) =>
        FirstOf(setup.Vehicle) is { } recipe && PartsOf(setup, VehicleChanges.Open(Folder)) is { } parts ? LookFrom(new() { (recipe.Parts, parts) }) : null;

    private static uint[]? PartsOf(WheelSetup setup, VehicleChanges changes) =>
        changes.Own.Copies.Concat(changes.Shared.Copies).FirstOrDefault(c => Is(c, setup))?.Lists.GetValueOrDefault(Parts)?.Select(WheelCatalog.Hash).ToArray();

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
