using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Headless;
using Avalonia.Threading;
using Avalonia.VisualTree;
using GTA6TechStudio;
using GTA6TechStudio.Scene;
using GTA6TechStudio.Services;
using GTA6TechStudio.Views;
using System.Diagnostics;
using System.Text.RegularExpressions;
using GTA6TechStudio.Models;
using SkiaSharp;

var (output, services, what) = (args[0], args[1], args.ElementAtOrDefault(2) ?? "files");
int passed = 0, failed = 0;
var clock = Stopwatch.StartNew();

void Check(string what, bool ok, string more = "")
{
    if (ok) passed++; else failed++;
    Console.WriteLine($"{clock.Elapsed.TotalSeconds,6:0.0}s {(ok ? "PASS" : "FAIL")} {what}{(more.Length > 0 ? $" [{more}]" : "")}");
}

async Task Until(Func<bool> ready, string what, int seconds = 240)
{
    for (var t = Stopwatch.StartNew(); !ready(); await Task.Delay(30))
        if (t.Elapsed.TotalSeconds > seconds) throw new TimeoutException(what);
}

async Task Shot(string name)
{
    await Task.Delay(400);
    if (what != "window") App.MainWindow.CaptureRenderedFrame()?.Save(Path.Combine(output, "shots", name + ".png"));
}

/// Answers the question over the page with one of its buttons; returns what it said.
async Task<string> Answer(string button)
{
    await Until(() => App.MainWindow.Asking, $"a question with {button}", 60);
    await Task.Delay(100);
    var said = string.Join(" | ", App.MainWindow.Over.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text));
    App.MainWindow.Over.GetVisualDescendants().OfType<Button>().First(b => b.Content as string == button).RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
    await Until(() => !App.MainWindow.Asking, "the question to close", 10);
    return said;
}

(int Code, string Out) Run(string tool, params string[] more)
{
    var start = new ProcessStartInfo(ToolRunner.ToolPath(tool)) { RedirectStandardOutput = true, RedirectStandardError = true };
    foreach (var a in more) start.ArgumentList.Add(a);
    using var p = Process.Start(start)!;
    var err = p.StandardError.ReadToEndAsync();
    var said = p.StandardOutput.ReadToEnd();
    p.WaitForExit();
    return (p.ExitCode, said + err.Result);
}

/// Everything a mod to share needs is in its one file, and nothing of the project beside it. Read here on its own, as the loader does.
void CheckExport(string file, string folder)
{
    var all = File.ReadAllBytes(file);
    if (ModExport.IsDll(file))
    {
        var (dll, tool) = (File.ReadAllBytes(ModExport.WindowsLoader), File.ReadAllBytes(ModExport.WindowsBuilder));
        var n = Enumerable.Range(0, 5).Select(i => BitConverter.ToInt64(all, all.Length - 40 + 8 * i)).ToArray();
        Check("the .dll is the Windows loader, its builder and a mod", System.Text.Encoding.ASCII.GetString(all, all.Length - 48, 8) == "VCSDLL01" && n[1] == dll.Length && n[2] == tool.Length && n[3] == n[1] + n[2] && n[3] + n[4] + 48 == all.Length
            && all.AsSpan(0, dll.Length).SequenceEqual(dll) && all.AsSpan(dll.Length, tool.Length).SequenceEqual(tool), $"{all.Length / 1e6:0.0} MB");
        Check("a later version has a larger number", (ulong)n[0] == ModExport.Number(ModExport.Version) && ModExport.Number("0.7.0-linux.10") > ModExport.Number("0.7.0-linux.9") && ModExport.Number("0.8.0-linux.1") > ModExport.Number("0.7.0-linux.10"));
        CheckPacked(all, (int)n[3], (int)n[4], folder);
        return;
    }
    var loader = File.ReadAllBytes(ToolRunner.ToolPath(PengVin.Loader));
    int at = (int)BitConverter.ToInt64(all, all.Length - 16), length = (int)BitConverter.ToInt64(all, all.Length - 8);
    Check("the file is the loader and a mod behind it", all.AsSpan(0, loader.Length).SequenceEqual(loader) && at == loader.Length && at + length + 24 == all.Length && System.Text.Encoding.ASCII.GetString(all, all.Length - 24, 8) == "VCSCAR01");
    CheckPacked(all, at, length, folder);
}

void CheckPacked(byte[] all, int at, int length, string folder)
{
    using var r = new BinaryReader(new System.IO.Compression.GZipStream(new MemoryStream(all, at, length), System.IO.Compression.CompressionMode.Decompress));
    var there = new List<(string Path, byte[] Bytes)>();
    r.ReadBytes(4);
    for (int n; (n = r.ReadInt32()) > 0;) { var path = System.Text.Encoding.UTF8.GetString(r.ReadBytes(n)); r.ReadUInt64(); there.Add((path, r.ReadBytes((int)r.ReadUInt64()))); }
    var listed = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(Path.Combine(folder, "vicerpf-mod.json")))!["files"]!.AsArray().Select(f => f!.GetValue<string>()).Append("vicerpf-mod.json").ToList();
    Check("it holds the mod's files as they are", listed.Count > 1 && listed.All(f => there.Any(t => t.Path == "mod/" + f && t.Bytes.AsSpan().SequenceEqual(File.ReadAllBytes(Path.Combine(folder, f))))), $"{listed.Count} files");
    bool dll = System.Text.Encoding.ASCII.GetString(all, all.Length - 48, 8) == "VCSDLL01";
    if (!dll) Check("the builder is first", there[0].Path == "vicerpf-" + ModExport.Version && there[0].Bytes.AsSpan().SequenceEqual(File.ReadAllBytes(ToolRunner.ToolPath("vicerpf"))));
    var others = there.Skip(dll ? 0 : 1).Select(t => t.Path).Where(p => !p.StartsWith("mod/") || !listed.Contains(p[4..])).ToList();
    Check("and nothing else is in it", others.All(p => p == "README.md" || p.StartsWith("LICENSE")), string.Join(", ", others));
}

// the vehicles; on a real display (what: "window") also the 3D view of the window itself
async Task VehicleScenario()
{
    bool window = what == "window";
    var page = (VehiclesPage)App.MainWindow.Navigate("Vehicle Browser");
    await Until(() => page.All.Count > 0, "the vehicles", 60);
    Check("the vehicles are listed", page.All.Count > 300, $"{page.All.Count}, {page.All.Count(v => v.Display != null)} with the game's names");
    page.Search("cheetah"); await Task.Delay(300);
    Check("a search finds some", page.Listed.Count > 0 && page.Listed.Count < 20, string.Join(", ", page.Listed.Select(v => v.Title)));
    page.Search(""); await Task.Delay(300);

    var kinds = page.All.Where(v => v.High != null).GroupBy(v => v.Group).Select(g => g.OrderBy(v => v.Name).First()).ToList();
    if (window) kinds = kinds.Where(v => v.IsCar).Take(1).ToList();
    Gl? gl = null, es = null; Renderer? draw = null, drawEs = null;
    if (!window) { gl = OffScreen.Make(false); draw = new Renderer(gl); Console.WriteLine("        " + draw.Driver); }
    VehicleInfo? car = null;
    foreach (var v in kinds)
    {
        var t = Stopwatch.StartNew();
        page.Pick(v);
        await Until(() => page.Shown != null || page.View.GetVisualDescendants().OfType<TextBlock>().Any(x => x.Text?.Contains("can't be shown") == true), v.Name, 120);
        var scene = page.View.Scene;
        Check($"{v.Group}: {v.Title} opens", page.Shown != null && scene is { Triangles: > 500 }, scene == null ? "" : $"{scene.Triangles:N0} triangles, {scene.Images.Count} pictures, {t.Elapsed.TotalSeconds:0.0} s");
        if (scene == null) continue;
        if (v.IsCar) car ??= v;
        byte[] png;
        if (window)
        {
            await Until(() => page.View.Drawn || page.View.Problem != null, "the first picture", 30);
            Console.WriteLine($"        {page.View.Driver}{page.View.Problem}");
            if (page.View.Problem != null) { Check("it says why nothing is drawn", page.View.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == page.View.Problem)); return; }
            png = await page.View.SnapshotAsync();
        }
        else png = OffScreen.Draw(draw!, gl!, scene, page.View.Camera);
        File.WriteAllBytes(Path.Combine(output, "shots", $"3d-{v.Name}.png"), png);
        var (part, mean) = OffScreen.Seen(png);
        Check($"it is drawn", part is > 0.03 and < 0.9, $"{part:P0} of the view, {mean}");
        if (draw != null) Check("without a GL error", draw.Error() == 0);
    }
    if (car == null) { Check("there is a car", window); car = kinds[0]; }
    page.Pick(car); await Until(() => page.Shown != null, "the car", 60);
    await Until(() => page.Paints.Count > 0, "its paints", 30);
    var paints = page.Paints;
    Check("its paints are listed", paints.Count > 1, $"{paints.Count}");
    static int Bright(string hex) => Convert.ToInt32(hex[..2], 16) + Convert.ToInt32(hex[2..4], 16) + Convert.ToInt32(hex[4..], 16);
    async Task<byte[]> Picture() => window ? await page.View.SnapshotAsync() : OffScreen.Draw(draw!, gl!, page.View.Scene!, page.View.Camera);
    var (dark, light) = (paints.MinBy(Bright)!, paints.MaxBy(Bright)!);
    await page.PaintAsync(dark); var one = await Picture();
    await page.PaintAsync(light); var two = await Picture();
    File.WriteAllBytes(Path.Combine(output, "shots", "3d-paint.png"), two);
    static int Sum(SKColor c) => c.Red + c.Green + c.Blue;
    Check("a lighter paint is lighter", Sum(OffScreen.Seen(two).Mean) > Sum(OffScreen.Seen(one).Mean), $"{dark} {OffScreen.Seen(one).Mean}, {light} {OffScreen.Seen(two).Mean}");
    var triangles = page.View.Scene!.Triangles;
    // what the game has on the glass of its lamps
    var lamps = page.View.Scene.Materials.Select(m => m.Name).ToHashSet();
    Check("its lamps have clear, red and amber glass", !car.IsCar || new[] { "lamp clear", "lamp red", "lamp amber" }.All(lamps.Contains), string.Join(", ", lamps.Where(n => n.StartsWith("lamp"))));
    page.DetailBox.SelectedIndex = page.DetailBox.ItemCount - 1;
    await Task.Delay(100); await Until(() => page.Shown != null, "the low detail", 60);
    Check("low detail has fewer triangles", page.View.Scene!.Triangles < triangles, $"{page.View.Scene.Triangles:N0} of {triangles:N0}");
    if (!window) File.WriteAllBytes(Path.Combine(output, "shots", "3d-low.png"), await Picture());
    Check("low detail has its trim too", page.View.Scene.Materials.Any(m => m.Name.StartsWith("finish")));
    page.DetailBox.SelectedIndex = 0;
    await Task.Delay(100); await Until(() => page.Shown != null, "the high detail", 60);
    if (page.PartBox.ItemCount > 0)
    {
        page.PartBox.SelectedIndex = 0; await Task.Delay(100); await Until(() => page.Shown != null, "a part", 60);
        Check("an add-on part opens", page.View.Scene is { Triangles: > 0 }, $"{page.PartBox.SelectedItem}");
        page.PartBox.SelectedItem = null; await Task.Delay(100); await Until(() => page.Shown != null, "the car again", 60);
    }
    if (!window)
    {
        // another view, and the other kind of OpenGL
        var side = new Camera(); side.Fit(page.View.Scene!.Min, page.View.Scene.Max); side.Orbit(-2.2f, 0.1f); side.Zoom(1);
        File.WriteAllBytes(Path.Combine(output, "shots", "3d-back.png"), OffScreen.Draw(draw!, gl!, page.View.Scene, side));
        draw!.Dispose();
        es = OffScreen.Make(true); drawEs = new Renderer(es);
        var png = OffScreen.Draw(drawEs, es, page.View.Scene, page.View.Camera);
        Check("OpenGL ES draws it too", OffScreen.Seen(png).Part > 0.03 && drawEs.Error() == 0, drawEs.Driver);
    }
    else
    {
        // away and back: everything goes to the card again
        App.MainWindow.Navigate("Home"); await Task.Delay(600);
        App.MainWindow.Navigate("Vehicle Browser");
        await Until(() => page.View.Drawn, "the view after coming back", 30);
        Check("the model is there after another page", OffScreen.Seen(await page.View.SnapshotAsync()).Part > 0.03);
    }
    // one after another, before the pictures of the last are there
    foreach (var v in page.All.Where(v => v.IsCar).Take(5))
    {
        page.Pick(v); await Until(() => page.Shown != null, v.Name, 60); page.View.Clear(); await Task.Delay(40);
    }
    if (window) Check("changing quickly breaks nothing", page.View.Problem == null, page.View.Problem ?? "");
    page.Pick(car); await Until(() => page.Shown != null, "the car at the end", 60);
    await Shot("vehicles");
    var viewer = (ViewerPage)App.MainWindow.Navigate("3D Viewer");
    await viewer.OpenEntryAsync(car.Low!);
    Check("the 3D Viewer opens a model of the game", viewer.View.Scene is { Triangles: > 0 });
    await viewer.OpenEntryAsync("common.rpf/content.xml");
    Check("what is no model is told", viewer.View.Scene == null);
    if (window)
    {
        // the Part Editor in a real view: a part is moved by its handle, and the lamps at night
        var parts = (PartsPage)App.MainWindow.Navigate("Part Editor");
        await parts.OpenAsync(page.All.First(v => v.Title.Contains("Akane")));
        await Until(() => parts.Now != null && !parts.Busy && parts.FitReady && (parts.View.Drawn || parts.View.Problem != null), "the car in the Part Editor", 90);
        var desk = parts.Now!;
        desk.Select(desk.Project.Parts.First(p => p.IsStock && p.Bone == "door_dside_f").Id);
        var still = await parts.View.SnapshotAsync();
        var eyes = parts.View.Eyes;
        parts.View.Painted(eyes);
        var centre = eyes.Project(desk.Bench.Pivot(desk.Primary!))!.Value;
        var spot = Enumerable.Range(0, 1440).Select(i => centre + (24 + i / 72 * 6) * new System.Numerics.Vector2(MathF.Cos(i * 5 * MathF.PI / 180), MathF.Sin(i * 5 * MathF.PI / 180))).Cast<System.Numerics.Vector2?>().FirstOrDefault(at => desk.Gizmo.HandleAt(at!.Value, eyes) != default);
        Check("a handle can be taken", spot != null && parts.View.Grab!(spot.Value));
        for (int i = 1; i <= 20 && spot != null; i++) { parts.View.Dragged!(spot.Value + new System.Numerics.Vector2(3 * i, -3 * i), false); await Task.Delay(16); }
        parts.View.Dropped!();
        var moved = await parts.View.SnapshotAsync();
        Check("the part moves in the window", desk.Project.IsChanged && !moved.AsSpan().SequenceEqual(still) && OffScreen.Seen(moved).Part > 0.03);
        desk.Go(PartTab.Lights); desk.Night = true; desk.Select(0);
        await Until(() => parts.View.Scene?.Materials.Any(m => m.Name == "ground") == true, "the night", 60);
        File.WriteAllBytes(Path.Combine(output, "shots", "3d-parts-night.png"), await parts.View.SnapshotAsync());
        Check("the night is drawn in the window", parts.View.Problem == null, parts.View.Problem ?? "");
    }
    if (window) Check("the 3D views never failed", page.View.Problem == null && viewer.View.Problem == null);
    else Check("without OpenGL the view says so", page.View.Problem?.Contains("no OpenGL") == true, page.View.Problem ?? "");
}

// a car model made into a mod: the game's own '95 Cheetah, written as a .glb, on the Akane (what: "newcar": as a car of its own)
async Task ConvertScenario()
{
    bool fresh = what == "newcar";
    void Keep(string name, byte[] png) => File.WriteAllBytes(Path.Combine(output, "shots", $"{what}-{name}.png"), png);
    var all = await Vehicles.AllAsync();
    var source = all.First(v => v.Title.Contains("'95") && v.Title.Contains("Cheetah") || v.Title == "Cheetah Classic");
    var akane = all.First(v => v.Title.Contains("Akane"));
    Console.WriteLine($"        {source.Title} ({source.Name}) on {akane.Title} ({akane.Name})");
    var model = Path.Combine(output, "cheetah95.glb");
    File.Copy((await Vehicles.SceneAsync(source)).Glb, model);
    if (what == "kn5")
    {
        // the same car as an Assetto Corsa mod is downloaded
        var known = await Vehicles.MaterialsAsync(model, 0);
        model = Path.Combine(output, "test_cheetah.zip");
        Corsa.Pack(Path.Combine(output, "cheetah95.glb"), known.Materials.GroupBy(m => m.Name).ToDictionary(g => g.Key, g => g.First().Guess), model);
        Check("a pack of Assetto Corsa is known", Fivem.IsPack(model));
    }

    var page = (CarConverterPage)App.MainWindow.Navigate("Car Converter");
    await page.ImportAsync(model);
    Check("the model is read", page.Stats.Contains("Wheelbase 2.59 m"), page.Stats.Replace('\n', ' '));
    Check("the best match is the car itself", page.Matches.Count == 12 && page.Matches[0] == source, string.Join(", ", page.Matches.Take(4).Select(v => v.Title)));
    await Shot($"{what}-import");
    page.SetDonor(akane);
    await page.GoToAsync(1); await Shot($"{what}-configure");
    if (fresh)
    {
        page.AsNewCar(akane.Name); await Task.Delay(200);
        Check("a name the game has is refused", !page.CanConvert);
        page.AsNewCar("vcstest"[..Math.Min(7, akane.Name.Length)]); await Task.Delay(200);
        Check("a new name is taken", page.CanConvert);
    }
    await page.GoToAsync(2); await Shot($"{what}-materials");
    Check("its materials have finishes", page.Materials is { Count: > 3 } && page.Materials.All(m => m.Guess.Length > 0), string.Join(", ", page.Materials?.Select(m => $"{m.Name}={m.Guess}") ?? Array.Empty<string>()));
    var on = OffScreen.Make(false);
    using var draw = new Renderer(on);
    page.ModeBox.SelectedIndex = 1; await Until(() => page.View.Scene?.Materials.Any(m => m.Base < 0) == true, "the finishes", 30); await Task.Delay(300);
    Keep("classes", OffScreen.Draw(draw, on, page.View.Scene!, page.View.Camera));
    page.ModeBox.SelectedIndex = 0; await Task.Delay(500);

    await page.GoToAsync(3);
    await page.ConvertAsync();
    Check("it is converted", page.Bench != null && page.Result.Title == "Converted", $"{page.Result.Title} {page.Result.Message}");
    if (page.Bench is not { } bench) return;
    Console.WriteLine("        " + page.About.Replace("\n", "\n        "));
    var parts = bench.Project.Parts.Where(p => !p.IsStock && p.OnCar).ToList();
    foreach (var want in new[] { "door_dside_f", "door_pside_f", "bonnet", "boot" }) Check($"it has its own {want}", parts.Any(p => p.Bone.StartsWith(want)));
    Check("the Akane's body is gone", bench.Project.Parts.Where(p => p.IsStock && p.Bone == bench.BodyBone()).All(p => p.Hidden));
    var shown = page.View.Scene!;
    Keep("shown", OffScreen.Draw(draw, on, shown, page.View.Camera));
    await Shot($"{what}-build");

    var set = bench.Wheels!.Catalog.Sizes.Select(s => (s.Id, Front: bench.Wheels.SizeOf(akane.Name, s, WheelCatalog.Front), Rear: bench.Wheels.SizeOf(akane.Name, s, WheelCatalog.Rear))).ToList();
    var name = page.NameBox.Text!;
    await page.SaveAsync();
    Check("it is saved", page.Result.Title == "Saved", $"{page.Result.Title}: {page.Result.Message}");
    if (bench.Folder is not { } folder) return;
    await Shot($"{what}-saved");
    if (what == "kn5")
    {
        var so = Path.Combine(output, "shared.so");
        await page.ExportAsync(".so", so);
        Check("the car is exported", page.Result.Title == "Exported", page.Result.Message);
        await Shot("kn5-exported");
        CheckExport(so, folder);
        var dll = Path.Combine(output, "shared.dll");
        await page.ExportAsync(".dll", dll);
        Check("the car is exported for VODKA", page.Result.Title == "Exported" && page.Result.Message.Contains("VODKA"), page.Result.Message);
        CheckExport(dll, folder);
        return;
    }
    foreach (var f in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Where(f => !f.Contains("vcs-sources")).Take(40)) Console.WriteLine($"        {new FileInfo(f).Length,10:N0} {Path.GetRelativePath(folder, f)}");
    Check("what is told fits on the page", page.Result.Message.Split('\n').Length < 5, page.Result.Message);
    Check("as whole copies it would take 81 GB, and it isn't installed so", Room.Copied(folder) > 80_000_000_000 && Room.Needed(folder) == 0, $"{Room.Copied(folder) / 1e9:0} GB");
    if (fresh)
    {
        // the new car's own handling: driven by its rear wheels; its Akane stays as it is
        await EditMod.OpenAsync(Path.GetFileName(folder));
        var h = (await Handling.OfAsync(akane.Name))!;
        await Handling.SaveAsync(akane.Name, new TuneDraft { FinalDrive = h.Game.FinalDrive, Ratios = h.Game.Ratios, Drive = DriveKind.Rear }.Values(h));
        var rear = (await Handling.OfAsync(akane.Name))!;
        Check("the new car can have rear wheel drive", rear.NewCar != null && h.Values.Drive!.Kind == DriveKind.Front && rear.Values.Drive!.Kind == DriveKind.Rear && !File.Exists(Path.Combine(folder, "data.rpf", "data", "vehiclehandling.zmt.xml")), $"{rear.NewCar}: {string.Join(" ", rear.Values.Drive!.All)}");
    }
    // all of it, small
    var few = Path.Combine(output, "small-mods");
    Directory.CreateDirectory(few);
    var smallPut = Task.Run(() => Run("vicerpf.exe", "--exe", App.Settings.GameExe, "--small", "mod", "install", App.Settings.GameFolder, folder, "--mods", few));
    // really installed, but only what goes into the smaller archives (4.8 and 0.5 GB): levels.rpf alone would be written whole, 76 GB
    var (mods, some, archive) = (Path.Combine(output, "real-mods"), Path.Combine(output, "part-of-it"), fresh ? "data.rpf" : "packs.rpf");
    Directory.CreateDirectory(mods);
    foreach (var f in Directory.EnumerateFiles(Path.Combine(folder, archive), "*", SearchOption.AllDirectories))
    {
        var at = Path.Combine(some, Path.GetRelativePath(folder, f));
        Directory.CreateDirectory(Path.GetDirectoryName(at)!);
        File.Copy(f, at);
    }
    Check("a list of files is made", (await Vicerpf.ModInitAsync(some, "part-of-it")).Ok);
    var putting = Task.Run(() => Run("vicerpf.exe", "--exe", App.Settings.GameExe, "mod", "install", App.Settings.GameFolder, some, "--mods", mods));
    var changes = Run("vicerpf.exe", "--exe", App.Settings.GameExe, "mod", "check", App.Settings.GameFolder, folder, "--mods", App.Settings.ModsFolder);
    Check("vicerpf finds nothing wrong with it", changes.Code == 0, changes.Out.Trim().Split('\n').Last());
    var saved = SavedPartsMods.Read(folder);
    Check("it is listed as a conversion", saved is { Converted: true } && saved.Vehicle == akane.Name && (saved.AddOn != null) == fresh, saved?.Detail ?? "");

    // what the game gets: the models of the mod's own files, read back
    var vehicles = (VehiclesPage)App.MainWindow.Navigate("Vehicle Browser");
    await Until(() => vehicles.All.Count > 0, "the vehicles", 60);
    vehicles.Pick(akane); await Until(() => vehicles.Shown != null, "the Akane", 120);
    int own = vehicles.View.Scene!.Triangles;
    vehicles.ModelBox.SelectedIndex = 1; await Task.Delay(100); await Until(() => vehicles.Shown != null, "the mod's car", 120);
    Check("the built car can be read back", vehicles.View.Scene is { Triangles: > 5000 } && vehicles.View.Scene.Triangles != own, $"{vehicles.View.Scene?.Triangles:N0} triangles, the Akane has {own:N0}");
    Keep("built", OffScreen.Draw(draw, on, vehicles.View.Scene!, vehicles.View.Camera));
    // what the mod takes away of the Akane is a triangle of a millimetre in the game's files
    static System.Numerics.Vector3 Size(Scene3D s)
    {
        var (low, high) = (new System.Numerics.Vector3(float.MaxValue), new System.Numerics.Vector3(float.MinValue));
        foreach (var m in s.Meshes)
        {
            var at = Enumerable.Range(0, m.Vertices.Length / Mesh3D.Stride).Select(i => System.Numerics.Vector3.Transform(new System.Numerics.Vector3(m.Vertices.AsSpan(i * Mesh3D.Stride, 3)), m.Place)).ToList();
            var (l, h) = (at.Aggregate(System.Numerics.Vector3.Min), at.Aggregate(System.Numerics.Vector3.Max));
            if ((h - l).Length() > 0.005f) (low, high) = (System.Numerics.Vector3.Min(low, l), System.Numerics.Vector3.Max(high, h));
        }
        return high - low;
    }
    var (a, b) = (Size(shown), Size(vehicles.View.Scene!));
    // the converter shows the wheels as the mod has them, the browser the Akane's own: that alone may differ, by as much as the mod says
    static (float Low, float High) Upright(IEnumerable<ViewMesh> meshes)
    {
        var y = meshes.SelectMany(m => m.Geometry.Positions).Select(p => (float)p.Y).ToList();
        return (y.Min(), y.Max());
    }
    var (theirs, ours) = (Upright(bench.View.Meshes.Where(m => bench.Scene.Pieces.Any(p => p.Wheel && p.Name == m.Piece))), Upright(bench.WheelView!.Meshes));
    float lower = theirs.Low - ours.Low, larger = (ours.High - ours.Low) - (theirs.High - theirs.Low);
    double radius = set.First(s => s.Id == "size") is var grown ? Math.Max(grown.Front ?? 0, grown.Rear ?? 0) : 0;
    Check("the wheels are as large as the mod says", Math.Abs(larger - 2 * radius) < 0.01, $"{larger:0.000} m higher, {2 * radius:0.000} set");
    Check("it is as large as it was shown, but for the wheels", (a - b - new System.Numerics.Vector3(0, lower, 0)).Length() < 0.01f, $"{a} {b}, wheels {lower:0.000} lower and {larger:0.000} higher; {string.Join(", ", set.Select(s => $"{s.Id} {s.Front:0.###}/{s.Rear:0.###}"))}");

    // opened again it is the same, and can be saved over itself
    page = (CarConverterPage)App.MainWindow.Navigate("Car Converter");
    await page.OpenSavedAsync(folder);
    Check("it opens again", page.Bench is { } again && again != bench && again.Project.Parts.Count(p => !p.IsStock && p.OnCar && !p.Hidden) == parts.Count(p => !p.Hidden) && again.AddOn == bench.AddOn, page.About.Split('\n')[0]);
    var before = Directory.EnumerateFiles(folder, "*.rpf", SearchOption.AllDirectories).Concat(Directory.EnumerateFiles(folder, "*.zft", SearchOption.AllDirectories)).Order().ToDictionary(f => f, f => new FileInfo(f).Length);
    await page.SaveAsync();
    Check("it is saved again over itself", page.Result.Title == "Saved" && before.All(f => File.Exists(f.Key) && new FileInfo(f.Key).Length == f.Value), $"{page.Result.Title}: {page.Result.Message}");
    // it was copied beside all that
    var put = await putting;
    var made = new FileInfo(Path.Combine(mods, "rpf", archive));
    Check($"its {archive} installs", put.Code == 0 && made.Exists && made.Length >= new FileInfo(Path.Combine(App.Settings.GameFolder, archive)).Length, put.Code == 0 ? $"{made.Length:N0} bytes" : put.Out);
    Directory.Delete(mods, true);   // this run made it
    var done = await smallPut;
    var takes = done.Code == 0 ? Taken(Path.Combine(few, "rpf")) : 0;
    Check("all of it installs small", done.Code == 0 && takes is > 0 and < 500_000_000 && File.Exists(Path.Combine(few, "rpf", "levels.rpf")), done.Code == 0 ? $"{takes / 1e6:0} MB" : done.Out);
    if (fresh) return;

    // a downloaded pack: only a car's files come out of it, and only into its folder
    var (pack, to) = (Path.Combine(output, "pack.zip"), Path.Combine(output, "pack"));
    using (var zip = System.IO.Compression.ZipFile.Open(pack, System.IO.Compression.ZipArchiveMode.Create))
        foreach (var n in new[] { "stream\\car.yft", "stream/car.ytd", "readme.exe", "../outside.ytd" }) { using var w = new StreamWriter(zip.CreateEntry(n).Open()); w.Write("x"); }
    Directory.CreateDirectory(to);
    await Unpacking.CarAsync(pack, to);
    var got = Directory.EnumerateFiles(to, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(to, f)).Order().ToList();
    Check("a pack gives only the car's files", got.SequenceEqual(new[] { "stream/car.yft", "stream/car.ytd" }) && !File.Exists(Path.Combine(output, "outside.ytd")), string.Join(", ", got));
    var plate = Plates.Picture(null, "VICE 95", 512);
    Keep("plate", await Pictures.PngAsync(512, 256, plate));
    Check("a license plate is drawn", plate.Length == 512 * 256 * 4 && plate.Chunk(4).Select(c => c[1]).Distinct().Count() > 8);
}

// the room a folder takes on the disk, holes not counted
static long Taken(string of)
{
    using var du = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("du", new[] { "-s", "--block-size=1", of }) { RedirectStandardOutput = true })!;
    var said = du.StandardOutput.ReadToEnd();
    du.WaitForExit();
    return long.Parse(said.Split('\t')[0]);
}

/// Without the game: a finished mod (the folder MOD) as both files, and the buttons for it.
async Task ExportScenario()
{
    var mod = Environment.GetEnvironmentVariable("MOD")!;
    foreach (var kind in new[] { "so", "dll" })
    {
        var file = Path.Combine(output, "test-car." + kind);
        await ModExport.PutAsync(mod, file);
        CheckExport(file, mod);
        Check($"it is told what to do with the .{kind}", ModExport.HowTo(file).Contains(kind == "so" ? "PengVIn" : "VODKA"), ModExport.HowTo(file));
    }
    foreach (var bad in new[] { "ViceHook.dll", ".x.dll", "x.zip", "vice-city-studio.so" }) Check($"{bad} is refused", await ModExport.WriteAsync(mod, Path.Combine(output, bad)) != null && !File.Exists(Path.Combine(output, bad)));
    foreach (var name in new[] { "File Editor", "Part Editor", "Car Tuning Shop", "Livery Editor", "Car Converter" })
    {
        var page = App.MainWindow.Navigate(name);
        if (page is CarConverterPage c) await c.GoToAsync(3);
        await Shot("export-" + name.Replace(' ', '-').ToLowerInvariant());
        var buttons = page.GetVisualDescendants().OfType<Button>().Where(b => b.Content is string s && s.StartsWith("Export for ")).ToList();
        // not cut off at the window's edge; the converter shows its own once a car is converted
        bool fits = buttons.All(b => b.Bounds.Width > 100 && b.TranslatePoint(new Point(b.Bounds.Width, 0), App.MainWindow) is { } p && p.X <= App.MainWindow.Bounds.Width);
        Check($"{name} has both buttons", buttons.Count == 2 && (fits || page is CarConverterPage), string.Join(", ", buttons.Select(b => $"{b.Content} {b.Bounds.Width:0}")));
    }
}

async Task Scenario()
{
    var w = App.MainWindow;
    var s = App.Settings;

    // the names Compat.cs repeats
    foreach (var (file, type, name, value) in new[]
    {
        ("PartProject.cs", "PartProject", "FileName", PartProject.FileName), ("FaceSkins.cs", "FaceSkins", "Folder", FaceSkins.Folder), ("Animations.cs", "AnimationEdits", "Folder", AnimationEdits.Folder),
        ("World/MapEdits.cs", "MapEdits", "FileName", GTA6TechStudio.Services.World.MapEdits.FileName), ("World/LayerEdits.cs", "LayerEdits", "FileName", GTA6TechStudio.Services.World.LayerEdits.FileName)
    })
    {
        var text = File.ReadAllText(Path.Combine(services, file));
        var there = Regex.Match(text[Regex.Match(text, $@"class {type}\b").Index..], $@"const string {name} = ""([^""]+)""").Groups[1].Value;
        Check($"{type}.{name} is as in the Windows app", there == value, there);
    }

    Check("the game is found in PengVIn's settings", s.GameFolderValid, s.GameFolder);
    Check("the mods folder is PengVIn's default", PengVin.ModsRoot == Path.Combine(output, "data/PengVIn/mods"), PengVin.ModsRoot);
    w.Navigate("Home"); await Shot("home");
    w.Navigate("Game Setup"); await Shot("setup-before");
    Check("the loader is not there yet", !Vicerpf.LoaderInstalled);
    Vicerpf.InstallLoader();
    Check("the loader is installed", Vicerpf.LoaderInstalled && File.Exists(Path.Combine(s.ModsFolder, "mod.toml")));
    await w.Navigate("Game Setup").ShownAsync(); await Shot("setup");
    Directory.CreateDirectory(Path.Combine(PengVin.ModsRoot, ".pengvin"));
    var state = Path.Combine(PengVin.ModsRoot, ".pengvin", "state.toml");
    File.WriteAllText(state, "[enabled]\nvice-city-studio = false\n");
    Check("switched off in PengVIn is seen", PengVin.SwitchedOff);
    File.Delete(state);

    // archives
    var browser = (ArchiveBrowserPage)w.Navigate("Archive Browser");
    await browser.OpenArchiveAsync("common.rpf");
    Check("an archive is listed", browser.Entries.Count > 0, $"{browser.Entries.Count} rows");
    await Shot("archives");
    browser.Search("handling"); await Task.Delay(200);
    Check("a search finds entries", browser.Entries.Count > 0 && browser.Entries.All(e => e.Item!.Path.Contains("handling", StringComparison.OrdinalIgnoreCase)), $"{browser.Entries.Count}");
    browser.Search(""); await Task.Delay(200);

    // the list of files comes from the other tool
    var all = await GameFiles.AllAsync();
    Check("the list of editable files", all.Count > 1000, $"{all.Count:N0}");

    var editor = (FileEditorPage)w.Navigate("File Editor");
    var pick = GameFileDialog.PickAsync(); await Task.Delay(1500); await Shot("open-file"); await Answer("Cancel"); Check("the file dialog can be cancelled", await pick == null);

    // text
    var code = all.Select(f => f.Path).First(p => p.StartsWith("common.rpf/") && p.EndsWith(".xml"));
    var a = await editor.OpenAsync(code) as CodeFileView;
    Check("an XML file opens", a != null, $"{code} {editor.Mod.Said}");
    if (a != null)
    {
        var was = a.Text;
        Check("it is unchanged at first", !a.Changed && !a.CanUndo);
        a.Text = was + "<";
        Check("typing marks it changed", a.Changed && editor.Mod.Unsaved);
        Check("broken XML is not saved", !await editor.Mod.SaveAsync() && !File.Exists(a.File.In(EditMod.Folder)), editor.Mod.Said);
        a.Undo();
        Check("undo brings it back", a.Text == was && !a.Changed);
        a.Text = was.TrimEnd() + "\n<!-- made on Linux -->\n";
        await Shot("code");
        Check("it is saved", await editor.Mod.SaveAsync() && File.ReadAllText(a.File.In(EditMod.Folder)).Contains("made on Linux") && !a.Changed, editor.Mod.Said);
    }

    // words
    var words = all.Select(f => f.Path).Where(p => GameFiles.KindOf(p) == FileKind.Table).OrderBy(p => p.Contains("american") ? 0 : 1).First();
    var t = await editor.OpenAsync(words) as TableFileView;
    Check("a text table opens", t != null, $"{words} {editor.Mod.Said}");
    if (t != null)
    {
        var row = t.Texts.First(r => r.Words.Length is > 3 and < 40);
        t.Set(row.Label, "Words from Linux");
        await Shot("table");
        t.Undo(); Check("a text goes back", !row.Changed); t.Redo();
        Check("it is saved", await editor.Mod.SaveAsync() && !t.Changed, editor.Mod.Said);
        Check("only the changed text is kept", (await GameFiles.ReadTableAsync(t.File.In(EditMod.Folder))).Count == 1);
    }

    // pictures
    var picture = Path.Combine(output, "red.png");
    using (var red = new SkiaSharp.SKBitmap(64, 64)) { red.Erase(SkiaSharp.SKColors.Red); using var f = File.Create(picture); red.Encode(f, SkiaSharp.SKEncodedImageFormat.Png, 100); }
    var store = await editor.OpenAsync("data/ttdb/ui/platform.ttpf") as TextureFileView;
    Check("a texture store opens", store != null, editor.Mod.Said);
    if (store != null)
    {
        var tile = await store.OpenTextureAsync("a55e8be9366fb118");
        Check("a texture opens by its name", tile != null, tile?.Size ?? "");
        Check("a wrong name gives none", await store.OpenTextureAsync("no_such_texture") == null);
        if (tile != null)
        {
            await store.PutAsync(tile, picture);
            Check("a picture is scaled to the texture", tile.Edit != null && Pictures.Size(tile.Edit) == (tile.Width, tile.Height));
            Check("it is saved", await editor.Mod.SaveAsync(), editor.Mod.Said);
        }
    }
    var dictionary = all.Select(f => f.Path).FirstOrDefault(p => p.StartsWith("common.rpf/") && GameFiles.KindOf(p) == FileKind.Textures && !p.EndsWith(".ttpf")) ?? all.Select(f => f.Path).First(p => GameFiles.KindOf(p) == FileKind.Textures && !p.EndsWith(".ttpf"));
    var d = await editor.OpenAsync(dictionary) as TextureFileView;
    Check("a texture dictionary opens", d is { Textures.Count: > 0 }, $"{dictionary} {d?.Textures.Count} {editor.Mod.Said}");
    await Task.Delay(1500); await Shot("textures");

    Check("closing asks only when something is unsaved", App.Closing() == null);

    // to share
    var shared = Path.Combine(output, "shared.so");
    await editor.Mod.ExportAsync(".so", shared);
    Check("the mod is exported", editor.Mod.Said.StartsWith("Exported") && File.Exists(shared) && !File.Exists(shared + ".partial"), editor.Mod.Said);
    CheckExport(shared, EditMod.Folder);
    var forVodka = Path.Combine(output, "shared.dll");
    await editor.Mod.ExportAsync(".dll", forVodka);
    Check("the mod is exported for VODKA", editor.Mod.Said.StartsWith("Exported") && File.Exists(forVodka), editor.Mod.Said);
    CheckExport(forVodka, EditMod.Folder);
    Check("a name another program has is refused", await ModExport.WriteAsync(EditMod.Folder, Path.Combine(output, "ViceHook.dll")) != null);
    Check("a name PengVIn would not take is refused", await ModExport.WriteAsync(EditMod.Folder, Path.Combine(output, "shared.zip")) != null && await ModExport.WriteAsync(EditMod.Folder, Path.Combine(output, "vice-city-studio.so")) != null);
    await Shot("exported");

    // install, list, uninstall
    await editor.Mod.InstallAsync();
    Check("the mod installs", editor.Mod.Said.StartsWith("Installed"), editor.Mod.Said);
    await Shot("installed");
    var rpf = Path.Combine(s.ModsFolder, "rpf");
    var built = Directory.Exists(rpf) ? Directory.EnumerateFiles(rpf, "*", SearchOption.AllDirectories).ToList() : new();
    Check("archives are rebuilt in the loader's folder", built.Count == 3, string.Join(", ", built.Select(f => Path.GetRelativePath(rpf, f))));
    if (built.FirstOrDefault(f => f.EndsWith("common.rpf")) is { } common)
    {
        var (_, said) = await Task.Run(() => Run("vicerpf", "extract", common, "--exe", Path.Combine(s.GameFolder, "game_scarlett_master.exe"), "-p", "*content.xml", "-o", Path.Combine(output, "back")));
        var back = Directory.Exists(Path.Combine(output, "back")) ? Directory.EnumerateFiles(Path.Combine(output, "back"), "*", SearchOption.AllDirectories).ToList() : new();
        Check("the change is in the rebuilt archive", back.Any(f => File.ReadAllText(f).Contains("made on Linux")), back.Count == 0 ? said : "");
    }
    var manager = (ModManagerPage)w.Navigate("Mod Manager");
    await Until(() => manager.Mods.Count > 0, "the mod in the list", 60);
    Check("the Mod Manager lists it", manager.Mods.Count == 1 && manager.Mods[0].Name == EditMod.Name && manager.Mods[0].Folder != null, manager.Mods[0].Detail);
    await Shot("mods");

    if (built.Count > 0)
    {
        using (File.OpenRead(built[0]))
        {
            var held = manager.UninstallAsync(EditMod.Name); await Answer("Uninstall"); await held;
            Check("nothing is uninstalled while the game has the files open", File.Exists(built[0]) && manager.Mods.Count == 1, manager.Status);
        }
        var gone = manager.UninstallAsync(EditMod.Name); await Shot("question"); await Answer("Uninstall"); await gone;
        Check("the mod uninstalls", manager.Mods.Count == 0 && built.All(f => !File.Exists(f)), manager.Status);
        Check("the project stays", File.Exists(a!.File.In(EditMod.Folder)));
        // from its folder, as a downloaded mod is
        await manager.InstallAsync(EditMod.Folder);
        Check("a mod installs from its folder", manager.Mods.Count == 1 && manager.Status == "Installed.", manager.Status);
        // small, then whole as Game Setup can have it, and small again
        async Task<long> Rebuilt(bool whole)
        {
            s.FullCopies = whole;
            var said = await Vicerpf.ModRedeployAsync();
            return said.Ok ? PengVin.WholeCopies() : -1;
        }
        var (kept, copied, back2) = (PengVin.WholeCopies(), await Rebuilt(true), await Rebuilt(false));
        Check("mods are installed small, and can be rebuilt whole and small again", Vicerpf.Small && kept < 1_000_000 && copied > 100_000_000 && back2 == kept && PengVin.Outdated() == null, $"{kept:N0}, {copied:N0}, {back2:N0} bytes in whole copies");
    }

    // another mod
    w.Navigate("File Editor");
    var first = EditMod.Name;
    await editor.Mod.TakeNameAsync("second-mod");
    Check("a new name makes a copy", EditMod.Name == "second-mod" && EditMod.Files().Count == 3, $"{EditMod.Files().Count} files");
    await editor.Mod.TakeNameAsync(first);
    Check("the name of another mod opens it", EditMod.Name == first && editor.Current != null, editor.Mod.Said);

    if (editor.Current is { } open && await editor.OpenAsync(code) is CodeFileView again)
    {
        again.Text += "\n";
        Check("closing asks when something is unsaved", App.Closing() != null);
        w.Close(); await Shot("closing"); await Answer("Cancel");
        Check("the window stays when the answer is no", w.IsVisible);
    }
}

var app = AppBuilder.Configure<App>();
return (what == "window" ? app.UsePlatformDetect().With(new X11PlatformOptions
{
    RenderingMode = new[] { X11RenderingMode.Glx, X11RenderingMode.Egl, X11RenderingMode.Software },
    // SOFTGL=1: also with OpenGL that is only software, as a virtual machine has
    GlxRendererBlacklist = Environment.GetEnvironmentVariable("SOFTGL") == "1" ? Array.Empty<string>() : new[] { "llvmpipe" }
}) : app.UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })).WithInterFont().AfterSetup(_ =>
    Dispatcher.UIThread.Post(async () =>
    {
        try { await (what == "files" ? Scenario() : what == "export" ? ExportScenario() : what == "blender" ? new BlenderCheck(output, Check, Until, Shot, Answer).RunAsync() : what is "wheels" or "reopen" ? new WheelsCheck(output, what, Check, Until, Shot).RunAsync() : what is "parts" or "pieces" ? new PartsCheck(output, what, Check, Until, Shot).RunAsync() : what == "tuning" ? new TuningCheck(output, Check, Until, Shot).RunAsync() : what == "livery" ? new LiveryCheck(output, Check, Until, Shot).RunAsync() : what is "convert" or "newcar" or "kn5" ? ConvertScenario() : VehicleScenario()); }
        catch (Exception ex) { Check("the run goes to its end", false, ex.ToString()); }
        var log = File.Exists(App.LogPath) ? File.ReadAllLines(App.LogPath).Where(l => l.Contains("UI error")).ToList() : new();
        Check("no errors in the window", log.Count == 0, string.Join("\n", log));
        Console.WriteLine($"{passed} passed, {failed} failed");
        Environment.Exit(failed == 0 ? 0 : 1);
    }, DispatcherPriority.Background)).StartWithClassicDesktopLifetime(Array.Empty<string>(), ShutdownMode.OnExplicitShutdown);
