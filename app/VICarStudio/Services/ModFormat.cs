using System.Text.Json;
using System.Text.Json.Serialization;

namespace GTA6TechStudio.Services;

/// <summary>What a mod's folder can hold besides cars. Mods made with Vice City Studio have these, and they are still opened, installed
/// and left as they are.</summary>
internal static class ModFormat
{
    /// <summary>Folders of what other editors made their files from.</summary>
    public const string SkinsFolder = "skins", AnimationsFolder = "animations";
    /// <summary>The map editor's own files beside the game's.</summary>
    public const string MapFile = "map.json", LayersFile = "layers.json";

    /// <summary>How the app writes its own files in a mod, and reads the backend's answers.</summary>
    public static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull, PropertyNameCaseInsensitive = true
    };
}
