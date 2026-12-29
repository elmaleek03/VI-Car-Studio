using System.Diagnostics;
using System.Text.Json.Nodes;
using GTA6TechStudio;
using GTA6TechStudio.Models;
using GTA6TechStudio.Scene;
using GTA6TechStudio.Services;
using GTA6TechStudio.Views;

/// <summary>A car exported for Blender, edited there (the program BLENDER) and put back into a mod, through the Vehicle Browser.</summary>
internal sealed class Holder : IDisposable
{
    public Gl Gl { get; } = OffScreen.Make(false);
    public Renderer Draw { get; }
    public Holder() => Draw = new Renderer(Gl);
    public void Dispose() => Draw.Dispose();
}

internal sealed class BlenderCheck(string output, Action<string, bool, string> check, Func<Func<bool>, string, int, Task> until, Func<string, Task> shot, Func<string, Task<string>> answer)
{
    /// <summary>Opens and writes, with nothing done; or: the highest points of the first material 30 cm up, and one material's piece taken out.</summary>
    private const string Script = """
        import bpy, sys
        a, b, edit = sys.argv[sys.argv.index('--') + 1:]
        bpy.ops.wm.read_factory_settings(use_empty=True)
        bpy.ops.import_scene.gltf(filepath=a)
        if edit == 'material':
            o = bpy.data.objects['bonnet_mesh']
            plastic = next(m for m in bpy.data.materials if m.name.startswith('Black plastic [0.'))
            for i, s in enumerate(o.material_slots):
                if s.material.name.startswith('Body paint'): s.material = next((m for m in bpy.data.materials if m.name.startswith('Black plastic ' + s.material.name.split(' ')[-1])), plastic)
        elif edit != 'no':
            o = max((o for o in bpy.data.objects if o.type == 'MESH' and len(o.data.uv_layers) > 1), key=lambda o: len(o.data.vertices))
            top = max(v.co.z for v in o.data.vertices)
            for v in o.data.vertices:
                if v.co.z > top - 0.15: v.co.z += 0.3
        bpy.ops.export_scene.gltf(filepath=b, export_format='GLB')
        """;

    private async Task<string> InBlenderAsync(string from, string to, bool edit, bool material = false)
    {
        var script = Path.Combine(output, "edit.py");
        await File.WriteAllTextAsync(script, Script);
        var start = new ProcessStartInfo(Environment.GetEnvironmentVariable("BLENDER")!) { RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var a in new[] { "-b", "--factory-startup", "-P", script, "--", from, to, material ? "material" : edit ? "yes" : "no" }) start.ArgumentList.Add(a);
        if (Environment.GetEnvironmentVariable("BLENDER_LIBS") is { } libs) start.Environment["LD_LIBRARY_PATH"] = libs;
        using var p = Process.Start(start)!;
        var said = await Task.WhenAll(p.StandardOutput.ReadToEndAsync(), p.StandardError.ReadToEndAsync());
        await p.WaitForExitAsync();
        return File.Exists(to) ? to : throw new IOException("Blender wrote nothing: " + string.Join("\n", said));
    }

    /// <summary>The names of the materials in a .glb; of one part only with <paramref name="part"/>.</summary>
    private static HashSet<string> MaterialsOf(string glb, string? part = null)
    {
        var bytes = File.ReadAllBytes(glb);
        var doc = JsonNode.Parse(bytes.AsSpan(20, BitConverter.ToInt32(bytes, 12)))!;
        var names = doc["materials"]!.AsArray().Select(m => (string)m!["name"]!).ToList();
        return part == null ? names.ToHashSet() : doc["meshes"]!.AsArray().Where(m => (string?)m!["name"] == part).SelectMany(m => m!["primitives"]!.AsArray()).Select(p => names[(int)p!["material"]!]).ToHashSet();
    }

    /// <summary>The names of the meshes' nodes in a .glb, without the number Blender gives a second of the same name.</summary>
    private static HashSet<string> PartsOf(string glb)
    {
        var bytes = File.ReadAllBytes(glb);
        var doc = JsonNode.Parse(bytes.AsSpan(20, BitConverter.ToInt32(bytes, 12)))!;
        return doc["nodes"]!.AsArray().Where(n => n!["mesh"] != null).Select(n => System.Text.RegularExpressions.Regex.Replace((string)n!["name"]!, @"\.\d{3}$", "")).ToHashSet();
    }

    private static async Task<JsonNode> CompareAsync(string entry, string? a, string b)
    {
        var args = new List<string> { "model-compare", "--game", App.Settings.GameFolder, "--entry", entry, "--b", b };
        if (a != null) args.AddRange(new[] { "--a", a });
        return ToolRunner.ParseJson(await ToolRunner.RunAsync(ToolRunner.ToolPath("gta6ts-core"), args), "compare");
    }

    public async Task RunAsync()
    {
        var page = (VehiclesPage)App.MainWindow.Navigate("Vehicle Browser");
        await until(() => page.All.Count > 0, "the vehicles", 60);
        var car = page.All.First(v => v.Title.Contains("Akane"));
        page.Pick(car);
        await until(() => page.CanTrip, "the car", 60);
        string File1(string n) => Path.Combine(output, n);
        await page.ExportAsync(File1("akane.glb"));
        check("exported", File.Exists(File1("akane.glb")) && page.Result.Title.StartsWith("Exported"), page.Result.Message);
        var parts0 = PartsOf(File1("akane.glb"));
        check("its parts have their names", parts0.Count > 100 && new[] { "bodyshell", "bonnet_mesh", "door_dside_f", "bumper_f" }.All(parts0.Contains) && !parts0.Any(n => n.StartsWith("drawable")), $"{parts0.Count}: {string.Join(", ", parts0.Take(5))}");
        var made = MaterialsOf(File1("akane.glb"));
        check("its materials are called what they are", new[] { "Body paint", "Black plastic", "Chrome", "Window glass", "Lamp glass", "Leather", "Tyre", "Rim" }.All(n => made.Any(m => m.StartsWith(n + " ["))) && !made.Any(m => m.StartsWith("drawable") || m.StartsWith("Other")), string.Join(", ", made.OrderBy(m => m)));
        check("its textures are beside it", Directory.GetFiles(File1("akane textures"), "*.png").Length > 20, "");
        await shot("exported");

        var (plain, edited) = (await InBlenderAsync(File1("akane.glb"), File1("plain.glb"), false), await InBlenderAsync(File1("akane.glb"), File1("edited.glb"), true));
        check("Blender has them by these names too", PartsOf(plain).SetEquals(parts0), "");
        await page.BringAsync(plain, "akane-plain");
        check("through Blender unedited it is the same", page.Result.Title == "Nothing to put back" && !Directory.Exists(ModInstaller.FolderOf("akane-plain")), page.Result.Message);

        await page.BringAsync(edited, "akane-edited");
        var folder = ModInstaller.FolderOf("akane-edited");
        check("the edited one is a mod", page.Result.Title == "Saved in akane-edited" && File.Exists(Path.Combine(folder, "vicerpf-mod.json")), page.Result.Title + ": " + page.Result.Message);
        var mod = SavedPartsMods.Read(folder)!;
        check("it is listed and shown", (page.ModelBox.SelectedItem?.ToString() ?? "").Contains("akane-edited") && page.Shown?.Contains("akane-edited") == true, mod.Detail);
        var differs = await CompareAsync(car.High!, null, mod.FileOf(car.High!)!);
        int all = (int)differs["geometries"]!, changed = differs["changed"]!.AsObject().Count;
        check("only what was edited is another", changed > 0 && changed < all / 2, $"{changed} of {all} pieces");
        check("the car is taller now", page.View.Scene!.Max.Y > 1.4f || page.View.Scene.Max.Z > 1.4f, $"{page.View.Scene.Max}");
        await shot("edited");
        using (var gl = new Holder()) File.WriteAllBytes(Path.Combine(output, "shots", "3d-edited.png"), OffScreen.Draw(gl.Draw, gl.Gl, page.View.Scene, page.View.Camera));

        // the other models of the car are the game's
        page.DetailBox.SelectedIndex = 1;
        await until(() => page.CanTrip, "the medium detail", 60);
        check("another distance is shown too", page.View.Scene != null, page.View.Problem ?? "");
        page.DetailBox.SelectedIndex = 0;
        await until(() => page.CanTrip, "the high detail", 60);

        // from the mod, and the first file once more
        File.Copy(mod.FileOf(car.High!)!, File1("first.zft"));
        await page.ExportAsync(File1("again.glb"));
        await page.BringAsync(await InBlenderAsync(File1("again.glb"), File1("again-plain.glb"), false));
        check("the mod's own model comes back the same", page.Result.Title == "Nothing to put back", page.Result.Message);
        await page.BringAsync(plain);
        check("an older file goes into the model it was made of", (await CompareAsync(car.High!, null, mod.FileOf(car.High!)!))["changed"]!.AsObject().Count == 0 && page.Result.Message.Contains("earlier version"), page.Result.Message);
        await page.BringAsync(edited);
        check("and the edited one again", (await CompareAsync(car.High!, File1("first.zft"), mod.FileOf(car.High!)!))["changed"]!.AsObject().Count == 0, page.Result.Message);

        // the hood of black plastic, chosen among the materials in Blender
        var hood = await InBlenderAsync(File1("akane.glb"), File1("hood.glb"), true, material: true);
        page.ModelBox.SelectedIndex = 0;
        await until(() => page.CanTrip, "the game's own again", 60);
        await page.BringAsync(hood, "akane-hood");
        await until(() => page.CanTrip, "the car with another hood", 60);
        await page.ExportAsync(File1("hood-again.glb"));
        var (hoodWas, hoodIs) = (MaterialsOf(File1("akane.glb"), "bonnet_mesh"), MaterialsOf(File1("hood-again.glb"), "bonnet_mesh"));
        check("another material chosen in Blender is the car's", hoodWas.Any(m => m.StartsWith("Body paint")) && !hoodIs.Any(m => m.StartsWith("Body paint")) && hoodIs.Any(m => m.StartsWith("Black plastic")), $"{page.Result.Title}: {string.Join(", ", hoodWas)} -> {string.Join(", ", hoodIs)}");
        check("the rest is as it was", MaterialsOf(File1("hood-again.glb"), "bodyshell").SetEquals(MaterialsOf(File1("akane.glb"), "bodyshell")), "");
        await shot("hood");
        using (var gl = new Holder()) File.WriteAllBytes(Path.Combine(output, "shots", "3d-hood.png"), OffScreen.Draw(gl.Draw, gl.Gl, page.View.Scene!, page.View.Camera));

        // a file of another car
        var other = page.All.First(v => v.IsCar && v != car);
        page.Pick(other);
        await until(() => page.CanTrip, "another car", 60);
        var wrongCar = page.BringAsync(edited, "wrong-car");
        await Task.Delay(3000); await shot("another-car");
        var asked = await answer("Cancel"); await wrongCar;
        check("a file of another car is asked about", asked.Contains("another car") && !Directory.Exists(ModInstaller.FolderOf("wrong-car")), page.Result.Title + ": " + page.Result.Message);

        // the Part Editor says that it doesn't have it
        var parts = (PartsPage)App.MainWindow.Navigate("Part Editor");
        await parts.OpenSavedAsync(folder);
        await until(() => parts.Now != null && !parts.Busy, "the mod in the Part Editor", 90);
        check("the Part Editor tells of the edits", parts.Now!.Bench.Folder == folder && BlenderTrip.IsEdited(folder), "");
        await shot("parts");
        if (ModExport.IdOf("akane-edited") is { } id)
        {
            var wrong = await ModExport.WriteAsync(folder, File1(id + ".so"));
            check("it can be shared as .so", wrong == null && new FileInfo(File1(id + ".so")).Length > 1_000_000, wrong ?? "");
        }
    }
}
