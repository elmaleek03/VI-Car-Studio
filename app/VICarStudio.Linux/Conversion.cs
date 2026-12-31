using System.Text.Json;
using GTA6TechStudio.Services;

namespace GTA6TechStudio;

/// <summary>What a converted car was made of and how, kept in its mod so that the Car Converter can go on with it later.</summary>
/// <param name="Model">the model's full path (of a pack: the car taken out of it)</param>
/// <param name="From">the pack it came out of, or null</param>
/// <param name="Finishes">the user's finish by the material's name</param>
/// <param name="Textures">with the pictures the model is drawn with</param>
public sealed record Conversion(string Model, string? From, string Fit, int Turn, bool SwapEnds, bool KeepSide, bool Rims, int? Mods, Dictionary<string, string> Finishes, bool Textures = true)
{
    /// <summary>Beside what else is the app's own of a mod: it goes into no game and no export.</summary>
    private const string FileName = "vcs-sources/conversion.json";
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    public static Conversion? Read(string folder)
    {
        var file = Path.Combine(folder, FileName);
        try { return File.Exists(file) && JsonSerializer.Deserialize<Conversion>(File.ReadAllText(file)) is { Model.Length: > 0, Finishes: not null } c ? c : null; }
        catch (JsonException ex) { App.Log($"conversion: {file}: {ex.Message}"); return null; }
    }

    public void Write(string folder)
    {
        var file = Path.Combine(folder, FileName);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, JsonSerializer.Serialize(this, Options));
    }
}
