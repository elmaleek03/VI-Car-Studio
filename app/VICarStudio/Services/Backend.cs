using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using GTA6TechStudio.Models;

namespace GTA6TechStudio.Services;

/// <summary>
/// gta6ts-core: OpenVI's formats adapter over SixNG's decoders. Reads the game's models and
/// textures, and builds changed ones. Everything it writes goes to the work folder.
/// </summary>
public static class Backend
{
    private const string Exe = "gta6ts-core.exe";
    private static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true };

    private static AppSettings S => App.Settings;

    internal static Action<string>? ProgressSink(IProgress<ScanProgress>? progress)
    {
        if (progress == null) return null;
        return line =>
        {
            try
            {
                if (JsonNode.Parse(line)?["progress"] is JsonObject p)
                {
                    progress.Report(new ScanProgress(
                        p["phase"]?.GetValue<string>() ?? "",
                        p["done"]?.GetValue<ulong>() ?? 0,
                        p["total"]?.GetValue<ulong>() ?? 0));
                }
            }
            catch (JsonException)
            {
            }
        };
    }

    public static async Task<List<MaterialReport>> MaterialsAsync(string glb)
    {
        var node = ToolRunner.ParseJson(await ToolRunner.RunAsync(Exe, new[] { "materials", glb }), "Reading materials");
        return node["materials"].Deserialize<List<MaterialReport>>(Json) ?? new();
    }

    /// <summary>The rim (or the tyre) of a model in the place of the game's wheel model <paramref name="model"/>, written into the mod <paramref name="folder"/> (see <c>wheel-build</c>).</summary>
    /// <param name="mesh">only the meshes of this name (a converted Forza car's WheelLF)</param>
    /// <param name="face">"low" or "high": the end of the model's axle its face is at, when that is known (Forza's: high); null finds it</param>
    public static async Task<JsonNode> WheelBuildAsync(string glb, string model, bool tyre, string? mesh, bool flip, string folder, string? face = null, int[]? paints = null)
    {
        var args = new List<string> { "wheel-build", "--game", S.GameFolder, "--model", glb, "--as", model, "--out", folder };
        if (tyre) args.Add("--tyre");
        if (flip) args.Add("--flip");
        if (mesh != null) args.AddRange(new[] { "--mesh", mesh });
        if (face != null) args.AddRange(new[] { "--face", face });
        if (paints != null) args.AddRange(new[] { "--paints", string.Join(',', paints) });
        return ToolRunner.ParseJson(await ToolRunner.RunAsync(Exe, args), tyre ? "Building the tyre" : "Building the rim");
    }

    /// <summary>
    /// Writes an edited glTF of a model (vicerpf's of the same entry) into the decoded entry. Where only points were
    /// moved all else of the model stays; a rebuilt mesh takes the place of the old one ("rebuilt").
    /// </summary>
    public static async Task<JsonNode> ModelEditAsync(string entry, ulong virt, string glb, string output)
    {
        var args = new List<string> { "model-edit", entry, "--virt", virt.ToString(CultureInfo.InvariantCulture), "--gltf", glb, "--out", output };
        return ToolRunner.ParseJson(await ToolRunner.RunAsync(Exe, args), "Writing the edited glTF");
    }

    /// <summary>
    /// Writes other UVs into a decoded model: those <paramref name="edited"/> has in place of <paramref name="stock"/>'s,
    /// which is vicerpf's glTF of it, or of the same thing for another distance.
    /// </summary>
    public static async Task<JsonNode> WriteUvsAsync(string entry, ulong virt, string stock, string edited, string output) =>
        ToolRunner.ParseJson(await ToolRunner.RunAsync(Exe, new[]
        {
            "model-uv", entry, "--virt", virt.ToString(CultureInfo.InvariantCulture), "--before", stock, "--gltf", edited, "--out", output
        }), "Writing the UVs");

    /// <summary>The glTF with the UVs a decoded model has, and which primitives are its own (a car's glTF has wheels too).</summary>
    public static async Task<JsonNode> ReadUvsAsync(string entry, ulong virt, string stock, string output, bool other = false) =>
        ToolRunner.ParseJson(await ToolRunner.RunAsync(Exe, new[]
        {
            "model-uv-read", entry, "--virt", virt.ToString(CultureInfo.InvariantCulture), "--before", stock, "--out", output
        }), other ? "Reading the mod's version" : "Reading the UVs");

    public static async Task<JsonNode> ArchivesAsync()
    {
        var result = await ToolRunner.RunAsync(Exe, new[] { "archives", "--game", S.GameFolder });
        return ToolRunner.ParseJson(result, "Listing archives");
    }

    public static string NormalizePath(string path) => path.Replace('/', Path.DirectorySeparatorChar);
}

public sealed record ScanProgress(string Phase, ulong Done, ulong Total)
{
    public double Percent => Total == 0 ? 0 : Done * 100.0 / Total;
    public string Label => Phase switch
    {
        "carving" => "Scanning archive",
        "naming" => "Recovering names",
        _ => Phase
    };
}
