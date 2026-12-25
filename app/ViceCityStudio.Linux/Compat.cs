// What the shared services use of parts of the Windows app that are not here yet. The names have to be the same as there:
// ViceCityStudio.Linux.Check compares them.
namespace GTA6TechStudio.Services
{
    internal static class FaceSkins { public const string Folder = "skins"; }
    internal static class Outfits
    {
        public static readonly System.Text.Json.JsonSerializerOptions Json = new()
        {
            PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase, DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull, PropertyNameCaseInsensitive = true
        };
    }
    internal static class AnimationEdits { public const string Folder = "animations"; }
}

namespace GTA6TechStudio.Services.World
{
    internal static class MapEdits { public const string FileName = "map.json"; }
    internal static class LayerEdits { public const string FileName = "layers.json"; }
}
