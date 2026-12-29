using GTA6TechStudio.Models;
using GTA6TechStudio.Services;

namespace GTA6TechStudio.Views;

/// <summary>Something the title bar's search leads to.</summary>
public sealed record Found(string Title, string Detail, string Glyph, Action Go)
{
    /// <summary>What a screen reader says of it in the list.</summary>
    public override string ToString() => $"{Title}, {Detail}";
}

/// <summary>What the title bar's search finds: tools, saved cars and the game's vehicles.</summary>
public static class Finder
{
    private const int Most = 12;

    /// <summary>What <paramref name="text"/> finds, the best first; all tools and the newest cars for an empty one.</summary>
    public static async Task<List<Found>> FindAsync(string text)
    {
        var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        bool Has(params string[] said) => words.All(w => said.Any(s => s.Contains(w, StringComparison.CurrentCultureIgnoreCase)));

        var found = ShellPage.Tools.Where(t => Has(t.Name, t.Section, t.Words)).Select(t => new Found(t.Name, t.Section, t.Glyph, () => ShellPage.Current.Go(t.Tag))).ToList();
        var saved = await Task.Run(SavedPartsMods.All);
        var cars = saved.Where(m => Has(m.Name, m.Vehicle)).Take(5).Select(m => new Found(m.Name, "Your garage", "\uEC47", () => PartsPage.OpenSaved(m.Folder))).ToList();
        if (words.Length == 0) return cars.Concat(found).Take(Most).ToList();
        if (App.Settings.GameFolderValid)
            cars.AddRange((await Vehicles.AllAsync()).Where(v => v.Models.Count > 0 && Has(v.Title, v.Name)).Take(8).Select(v => new Found(v.Title, "Vehicle", v.Glyph, () => Open(v))));
        return found.Take(5).Concat(cars).Take(Most).ToList();
    }

    private static void Open(VehicleInfo vehicle) => PartsPage.Open(vehicle, null);
}
