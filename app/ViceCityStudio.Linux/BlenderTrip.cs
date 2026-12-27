using System.Text.Json;
using System.Text.Json.Nodes;
using GTA6TechStudio.Models;
using GTA6TechStudio.Services;

namespace GTA6TechStudio;

/// <summary>A model written as a glTF for Blender with all that is known of it, and the edited one put back into a mod: what wasn't edited
/// stays as the game has it, and what was keeps its shader, bones and materials (backend/src/whole.rs).</summary>
public static class BlenderTrip
{
    private static AppSettings S => App.Settings;
    /// <summary>In a mod: the models its exports were made of. An edited file can be put back again after the mod's model changed.</summary>
    private const string Kept = "vcs-sources/blender";

    public sealed record Exported(string File, string? Textures, int Pieces, int Vertices);
    /// <param name="Folder">the mod's folder; null: nothing was written, <paramref name="Said"/> says why</param>
    public sealed record Brought(string? Folder, string Said, bool Exact = true, int Same = 0, int Edited = 0, int Gone = 0, IReadOnlyList<string>? Refused = null, bool Unchanged = false, bool Older = false);

    /// <summary>Whether a mod's models were edited in Blender, which the Part Editor doesn't know of.</summary>
    public static bool IsEdited(string folder) => File.Exists(NoteOf(folder));
    private static string NoteOf(string folder) => Path.Combine(folder, Kept, "edited.json");

    /// <summary>For a mod whose models were made anew.</summary>
    public static void Forget(string folder)
    {
        if (Directory.Exists(Path.Combine(folder, Kept))) Directory.Delete(Path.Combine(folder, Kept), true);
    }

    private static List<string> Common(string command, string first, string entry, string? file)
    {
        var args = new List<string> { command, first, "--game", S.GameFolder, "--entry", entry };
        if (file != null) args.AddRange(new[] { "--from", file });
        return args;
    }

    private static string Core => ToolRunner.ToolPath("gta6ts-core");

    /// <summary>Writes the game's model <paramref name="entry"/>, or the mod's version of it, to <paramref name="to"/> and its textures into a folder beside it.</summary>
    public static async Task<Exported> ExportAsync(string entry, SavedPartsMod? car, string to)
    {
        var file = car?.PlainFileOf(entry);
        var raw = file == null ? await Vehicles.ConvertAsync(entry) : await Vehicles.ConvertModAsync(entry, file, car!.Name);
        var textures = Path.Combine(Path.GetDirectoryName(to)!, Path.GetFileNameWithoutExtension(to) + " textures");
        var args = Common("model-export", raw, entry, file);
        if (file != null) args.AddRange(new[] { "--pictures", car!.Folder, "--keep", Path.Combine(car.Folder, Kept) });
        args.AddRange(new[] { "--out", to, "--textures", textures });
        var done = ToolRunner.ParseJson(await ToolRunner.RunAsync(Core, args), $"Exporting {Path.GetFileName(entry)}");
        return new(to, (int?)done["textures"] > 0 ? textures : null, (int)done["pieces"]!, (int)done["vertices"]!);
    }

    /// <summary>Puts the edited glTF into <paramref name="car"/>, or into a new mod <paramref name="name"/> of the vehicle.</summary>
    /// <param name="anyway">asks whether to take a file that was exported from another model</param>
    public static async Task<Brought> BringAsync(VehicleInfo vehicle, string entry, SavedPartsMod? car, string glb, string name, Func<Task<bool>> anyway)
    {
        if (car == null && !ModInstaller.IsValidName(name)) return new(null, "Use a mod name made of letters, numbers, - or _.");
        var folder = car?.Folder ?? ModInstaller.FolderOf(name);
        if (car == null && Directory.Exists(folder) && Directory.EnumerateFileSystemEntries(folder).Any()) return new(null, $"There is a mod named {name} already. Choose it at the top to put the file into it, or take another name.");
        if (car?.AddOn != null && car.FileOf(entry) == null) return new(null, $"{car.Name} has no {Path.GetFileName(entry)}.");
        using var hold = EditMod.Hold();
        bool open = car != null && CarWheels.SameFolder(folder, EditMod.Folder);
        if (open) await EditMod.SaveEditorsAsync();
        var work = Path.Combine(S.WorkFolder, "blender");
        if (Directory.Exists(work)) Directory.Delete(work, true);
        Directory.CreateDirectory(work);
        var (made, keep) = (Path.Combine(work, Path.GetFileName(entry)), Path.Combine(work, "kept"));
        var args = Common("model-bring", glb, entry, car?.PlainFileOf(entry));
        if (car != null) args.AddRange(new[] { "--bases", Path.Combine(folder, Kept) });
        args.AddRange(new[] { "--gltf", glb, "--out", made, "--keep", keep });
        async Task<JsonNode> Run() => ToolRunner.ParseJson(await ToolRunner.RunAsync(Core, args), $"Reading {Path.GetFileName(glb)}");
        var said = await Run();
        if ((bool?)said["foreign"] == true)
        {
            if (!await anyway()) return new(null, "The file was exported from another model.");
            args.Add("--anyway");
            said = await Run();
        }
        var report = said["report"]!;
        int N(string what) => (int?)report[what] ?? 0;
        var refused = report["refused"].Deserialize<List<string>>() ?? new();
        var result = new Brought(folder, "", (bool)said["exact"]!, N("untouched"), N("replaced"), N("cleared"), refused, Older: (bool?)said["older"] == true);
        // (with an older model of a mod, as it was is a change too)
        if ((bool?)report["changed"] != true && (car?.PlainFileOf(entry) is not { } now || await SameAsync(now, made)))
            return result with { Folder = null, Said = "The file has the model as it is: nothing was changed in it.", Unchanged = true };
        string? wrong = null;
        await ProjectFolder.ReplaceAsync(folder, keepFiles: car != null, async stage =>
        {
            var mod = (car ?? new SavedPartsMod(folder, vehicle.Name, false, DateTime.UtcNow)) with { Folder = stage };
            var target = mod.PlainFileOf(entry) ?? Path.Combine(stage, entry.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(made, target, true);
            Directory.CreateDirectory(Path.Combine(stage, Kept));
            foreach (var f in Directory.Exists(keep) ? Directory.GetFiles(keep) : Array.Empty<string>()) File.Copy(f, Path.Combine(stage, Kept, Path.GetFileName(f)), true);
            await File.WriteAllTextAsync(NoteOf(stage), new JsonObject { ["from"] = Path.GetFileName(glb), ["entry"] = entry }.ToJsonString());
            if (car == null)
            {
                new PartProject(vehicle.Name, vehicle.Models, Array.Empty<string>()).Save(Path.Combine(stage, PartProject.FileName), null);
                PartProject.OwnFiles(stage);
            }
            // the livery is printed on the models: again on the new one
            else if (File.Exists(LiveryProject.FileOf(stage, vehicle.Name)) && await LiveryProject.LoadAsync(stage, vehicle.Name) is { Built.Count: > 0 } livery && livery.Layers.Any(l => l.Enabled))
                await Liveries.BuildAsync(vehicle, livery, stage, mod);
            wrong = await ModInstaller.PackageAsync(stage, car == null ? name : Path.GetFileName(folder));
            if (wrong != null) throw new ToolException($"The game would not take this: {wrong}");
        });
        if (open) await EditMod.ReloadEditorsAsync();
        App.Log($"blender: {Path.GetFileName(glb)} put into {folder}: {report.ToJsonString()}");
        return result;
    }

    private static Task<bool> SameAsync(string a, string b) =>
        Task.Run(() => new FileInfo(a).Length == new FileInfo(b).Length && File.ReadAllBytes(a).AsSpan().SequenceEqual(File.ReadAllBytes(b)));
}
