using Avalonia.Controls;
using GTA6TechStudio;
using GTA6TechStudio.Models;
using GTA6TechStudio.Scene;
using GTA6TechStudio.Services;
using GTA6TechStudio.Views;
using SkiaSharp;

/// <summary>The Part Editor's Wheels tab (wheels), and a saved conversion that is gone on with in the Car Converter (reopen).</summary>
internal sealed class WheelsCheck(string output, string what, Action<string, bool, string> check, Func<Func<bool>, string, int, Task> until, Func<string, Task> shot)
{
    private readonly Gl _gl = OffScreen.Make(false);
    private Renderer _draw = null!;

    private byte[] Keep(string name, ModelView view)
    {
        var png = OffScreen.Draw(_draw, _gl, view.Scene!, view.Camera);
        File.WriteAllBytes(Path.Combine(output, "shots", $"3d-{what}-{name}.png"), png);
        return png;
    }

    private static double Apart(byte[] a, byte[] b)
    {
        using var x = SKBitmap.Decode(a); using var y = SKBitmap.Decode(b);
        var (p, q) = (x.Pixels, y.Pixels);
        return 100.0 * p.Zip(q).Count(z => Math.Abs(z.First.Red - z.Second.Red) + Math.Abs(z.First.Green - z.Second.Green) + Math.Abs(z.First.Blue - z.Second.Blue) > 30) / p.Length;
    }

    public async Task RunAsync()
    {
        _draw = new Renderer(_gl);
        var all = await Vehicles.AllAsync();
        var akane = all.First(v => v.Title.Contains("Akane"));
        var source = all.First(v => v.Title.Contains("'95") && v.Title.Contains("Cheetah") || v.Title == "Cheetah Classic");
        var model = Path.Combine(output, "cheetah95.glb");
        File.Copy((await Vehicles.SceneAsync(source)).Glb, model);
        if (what == "wheels") await Wheels(akane, model); else await Reopen(akane, model);
        _draw.Dispose();
    }

    private async Task Wheels(VehicleInfo akane, string model)
    {
        var page = (PartsPage)App.MainWindow.Navigate("Part Editor");
        PartsDesk D() => page.Now!;
        async Task Settled() { await Task.Delay(50); await until(() => !page.Busy && page.FitReady, "the page to be ready", 200); await Task.Delay(50); }
        await page.OpenAsync(akane); await Settled();
        var stock = Keep("stock", page.View);
        page.Go(PartTab.Wheels); await Settled();
        var tiles = page.WheelList.ItemsSource!.OfType<ListBoxItem>().ToList();
        check("the rims that fit are listed", D().HasWheels && tiles.Count > 50, $"{tiles.Count}, {page.WheelTitle}");
        int drawn = tiles.Count(t => ((StackPanel)t.Content!).Children[0] is Image { Source: not null });
        check("each has its picture", drawn == tiles.Count, $"{drawn} of {tiles.Count}");
        check("the car's own is marked", page.WheelList.SelectedItem is ListBoxItem { Tag: WheelModel m0 } && m0 == D().StockWheel, page.WheelTitle);
        check("nothing is changed by looking", !page.CanSaveNow && page.Unsaved == null, "");
        await shot("wheels-open");

        // as a click does
        var other = tiles.First(t => ((WheelModel)t.Tag!).Model != D().StockWheel?.Model && ((WheelModel)t.Tag!).Style != D().StockWheel?.Style);
        page.WheelList.SelectedItem = other; await Settled();
        var rim = (WheelModel)other.Tag!;
        check("a click puts a rim on", D().WheelNow == rim && page.WheelTitle == rim.Name && page.CanSaveNow, page.WheelTitle);
        check("the car is seen with it", D().Bench.WheelView != null && Apart(stock, Keep("rim", page.View)) > 0.3, $"{Apart(stock, Keep("rim", page.View)):0.0} %");
        var w = D().Wheels!;
        var red = w.Catalog.Paints[0].MinBy(p => Math.Abs((p.Color >> 16) - 230) + (p.Color >> 8 & 255) + (p.Color & 255))!;
        var plain = Keep("rim", page.View);
        D().PaintWheel(0, red.Part); await Settled();
        check("a rim takes a colour", w.ColorsOf(akane.Name)[0] == red.Color && Apart(plain, Keep("red", page.View)) > 0.05, $"#{red.Color:X6}, {Apart(plain, Keep("red", page.View)):0.00} %");
        var size = w.Catalog.Sizes.First(s => !s.Absolute && s.Id != WheelCatalog.Height);
        D().Axle = 2;
        for (int i = 1; i <= 4; i++) D().SizeWheel(size, size.Max * size.Scale * i / 4, moving: true);
        await Settled();
        check("the rear alone takes a size", D().WheelsNow.Of(size.Id, WheelCatalog.Rear) is > 0 && D().WheelsNow.Of(size.Id, WheelCatalog.Front) == null, $"{size.Name} {D().WheelSizeNow(size).Value} {size.Unit}");
        await shot("wheels-changed");
        D().Undo(); await Settled();
        check("one undo takes a whole slide back", D().WheelsNow.Of(size.Id, WheelCatalog.Rear) == null && w.ColorsOf(akane.Name)[0] == red.Color, "");
        D().Redo(); await Settled();
        page.Go(PartTab.Parts); await Settled();
        check("the parts have an undo of their own", !D().CanUndo && D().Bench.WheelView != null, "");

        // wheels alone make a mod
        page.NameBox.Text = "akane-wheels-check"; await Task.Delay(60);
        await page.SaveAsync(); await Settled();
        check("wheels alone can be saved", page.Result.Title == "Saved" && page.Unsaved == null, $"{page.Result.Title}: {page.Result.Message}");
        if (D().Bench.Folder is not { } folder) return;
        var look = (await WheelMod.OpenAsync(null, folder)).LookOf(akane.Name);
        check("the mod has them", look.Rim == rim.Part && look.Paints[0] == red.Part && look.Of(size.Id, WheelCatalog.Rear) != null, $"{look.Rim:X8}");

        // a rim from outside the game
        await page.OpenSavedAsync(folder); await Settled();
        check("opened again it has them", D().Bench.WheelView != null, "");
        page.Go(PartTab.Wheels); await Settled();
        check("and they are marked", D().WheelNow == rim, page.WheelTitle);
        var own = (await Vehicles.SplitAsync(model, akane, "wheels", 0, "wheels-check")).OwnWheel!;
        await page.ImportWheelAsync(own, _ => Task.FromResult(true)); await Settled();
        var slot = D().WheelNow!;
        check("a rim of one's own goes on", page.Result.Title == "Your rim is on" && D().Wheels!.ImportOf(slot.Model) != null && page.WheelTitle.StartsWith("Your rim"), $"{page.Result.Title} {page.Result.Message}");
        var (put, metal) = (D().WheelsNow, w.Catalog.Finishes.Where(f => f.Name is "Metal" or "Chrome").ToList());
        check("it has all three colours, and none on bare metal", put.Paints.All(p => p != 0) && Enumerable.Range(0, 3).All(l => put.Finishes[l] != 0 && metal.All(f => f.Parts[l] != put.Finishes[l])), $"{string.Join(",", put.Paints.Select(p => $"{p:X8}"))} {string.Join(",", put.Finishes.Select(p => $"{p:X8}"))}");
        check("a colour chosen before stays", put.Paints[0] == red.Part, "");
        check("the growler's bare metal isn't kept under a paint", w.Catalog.Finishes[0].Name == "Gloss" && w.FinishToPaint("growler", 0) == w.Catalog.Finishes[0].Parts[0], $"{w.FinishOf("growler", 0)?.Name}");
        check("it is first in the list, with a picture", page.WheelList.ItemsSource!.OfType<ListBoxItem>().First() is { Tag: WheelModel first, Content: StackPanel tile } && first == slot && tile.Children[0] is Image { Source: not null }, "");
        var mine = Keep("own", page.View);
        string File0(string d) => Path.Combine(WheelMod.ModelsIn(folder), slot.Model + d + ".zdr");
        check("the saved mod is as it was until it is saved", !File.Exists(File0("")), "");
        await page.TurnWheelAsync(); await Settled();
        check("it can be turned round", D().Wheels!.ImportOf(slot.Model)!.Flip && Apart(mine, Keep("turned", page.View)) > 0.02, $"{Apart(mine, Keep("turned", page.View)):0.00} %");
        await shot("wheels-own");
        await page.SaveAsync(); await Settled();
        check("the mod has its model", page.Result.Title == "Saved" && File.Exists(File0("")), page.Result.Message);
        await until(() => !page.Busy, "", 30);
        var checkedMod = await Vicerpf.ModCheckAsync(folder);
        check("vicerpf finds nothing wrong with it", checkedMod.Ok, checkedMod.Combined.Trim().Split('\n').Last());
        // back to one of the game's: the model goes
        await until(() => page.WheelTitle.StartsWith("Your rim") && D().HasWheels, "", 60); await Settled();
        check("the tab goes on after saving", D().Tab == PartTab.Wheels && D().HasWheels && D().WheelNow == slot, page.WheelTitle);
        D().PutWheel(rim); await Settled();
        await page.SaveAsync(); await Settled();
        check("a rim that is no longer on goes out of the mod", page.Result.Title == "Saved" && !File.Exists(File0("")) && !File.Exists(Path.Combine(folder, WheelMod.ImportsFile)), page.Result.Message);
    }

    private async Task Reopen(VehicleInfo akane, string model)
    {
        var page = (CarConverterPage)App.MainWindow.Navigate("Car Converter");
        await page.ImportAsync(model);
        page.SetDonor(akane);
        await page.GoToAsync(2);
        var one = page.Materials!.First(m => !m.Wheel && m.Guess == "paint");
        var two = page.Materials!.First(m => !m.Wheel && m != one && m.Guess != "chrome");
        page.SetFinish(two, "chrome");
        page.FitBox.SelectedIndex = 1;
        await page.ConvertAsync();
        check("it is converted", page.Bench != null && page.Result.Title == "Converted", $"{page.Result.Title} {page.Result.Message}");
        var straight = Keep("converted", page.View);
        var wheel = SteeringAt(page.Bench!);
        page.NameBox.Text = "my-cheetah"; await page.SaveAsync();
        var folder = page.Bench!.Folder!;
        check("the mod knows what it was made from", Conversion.Read(folder) is { Fit: "uniform" } r && r.Model == model && r.Finishes[two.Name] == "chrome", "");
        var bench = page.Bench;

        // another model comes between
        await page.ImportAsync(model);
        check("a new import knows nothing of it", page.Finishes.Count == 0, "");
        await page.OpenSavedAsync(folder);
        check("the saved car opens with its model", page.Bench != null && page.Bench != bench && page.Model == model && page.Donor == akane && page.Finishes.GetValueOrDefault(two.Name) == "chrome" && page.FitBox.SelectedIndex == 1, $"{page.Result.Title} {page.Result.Message}");
        check("every step can be gone to", Enumerable.Range(0, 4).All(page.StepOpen), "");
        var opened = page.Bench;
        await page.GoToAsync(1); await until(() => page.Matches.Count > 0, "the matches", 60); await shot("reopen-configure");
        await page.GoToAsync(2); await shot("reopen-materials");
        check("looking at them changes nothing", page.Bench == opened && page.Materials is { Count: > 3 }, "");

        // other settings: made anew, with its name and paint
        page.Bench!.Project.Colour = "123FA8";
        page.SetFinish(one, "chrome");
        check("another finish asks for converting again", page.Bench == null, "");
        await page.GoToAsync(1); page.FitBox.SelectedIndex = 0;
        await shot("reopen-changed");
        await page.GoToAsync(3); await page.ConvertAsync();
        check("it is converted again under its own name", page.Result.Title == "Converted" && page.NameBox.Text == "my-cheetah" && page.Bench?.Project.Colour == "123FA8", $"{page.Result.Title} {page.Result.Message} {page.NameBox.Text}");
        check("it looks different", Apart(straight, Keep("again", page.View)) > 1, "");
        await page.SaveAsync();
        check("it is saved over itself", page.Result.Title == "Saved" && page.Bench!.Folder == folder && Conversion.Read(folder) is { Fit: "wheels" } n && n.Finishes.Count == 2, $"{page.Result.Title}: {page.Result.Message}");

        // the Part Editor keeps it too
        var parts = (PartsPage)App.MainWindow.Navigate("Part Editor");
        await parts.OpenSavedAsync(folder);
        await until(() => !parts.Busy && parts.FitReady, "the Part Editor", 120);
        var body = parts.Now!.Project.Parts.First(p => !p.IsStock && p.OnCar);
        parts.Now.Rename(body.Id, "My body");
        await parts.SaveAsync();
        check("saving in the Part Editor keeps it", parts.Result.Title == "Saved" && Conversion.Read(folder) != null, $"{parts.Result.Title}: {parts.Result.Message}");
        check("a new name is kept", PartProject.Read(Path.Combine(folder, PartProject.FileName)).Parts.Any(p => p.Label == "My body" && p.Was == body.Label), "");

        // the model went somewhere else; then a car of an older version
        page = (CarConverterPage)App.MainWindow.Navigate("Car Converter");
        var moved = Path.Combine(output, "moved.glb");
        File.Move(model, moved);
        await page.OpenSavedAsync(folder); await page.GoToAsync(2);
        check("it says which model is gone", page.Bench != null && page.Needs.Contains("cheetah95.glb") && !page.StepOpen(2) && page.StepOpen(3), page.Needs);
        await shot("reopen-gone");
        await page.ImportAsync(moved, resume: true); await page.GoToAsync(2);
        check("chosen again, all is as it was", page.Bench != null && page.Needs == "" && page.StepOpen(2) && page.Finishes.Count == 2 && page.Donor == akane, $"{page.Result.Title} {page.Result.Message}");
        File.Delete(Path.Combine(folder, "vcs-sources", "conversion.json"));
        await page.OpenSavedAsync(folder); await page.GoToAsync(1);
        check("a car of an older version asks for its model", page.Needs.Contains("before") && page.Bench != null, page.Needs);
        await page.ImportAsync(moved, resume: true);
        check("and goes on with it", page.StepOpen(1) && page.Bench != null && page.NameBox.Text == "my-cheetah", "");
        await page.ImportAsync(moved);
        check("a plain import is a new car", page.Bench == null && page.Needs == "" && page.FitBox.SelectedIndex == 0, "");

        // a car with its steering wheel on the right: it stays there, out of the driver's reach
        var right = Path.Combine(output, "right.glb");
        Mirror(moved, right);
        await page.ImportAsync(right); page.SetDonor(akane);
        await page.GoToAsync(2); await shot("reopen-right");
        check("a steering wheel on the right is told", page.MaterialsText.Contains(Vehicles.OnTheRight), page.MaterialsText);
        await page.ConvertAsync();
        Keep("right", page.View);
        check("and turns with nobody", wheel < -0.2 && page.Bench != null && SteeringAt(page.Bench) == null, $"{wheel:0.00}");
    }

    /// <summary>The same model as in a mirror: a node above all others turns it over.</summary>
    private static void Mirror(string from, string to)
    {
        var all = File.ReadAllBytes(from);
        int size = BitConverter.ToInt32(all, 12);
        var json = System.Text.Json.Nodes.JsonNode.Parse(all.AsSpan(20, size))!;
        var nodes = json["nodes"]!.AsArray();
        var scene = json["scenes"]![(int?)json["scene"] ?? 0]!;
        nodes.Add(new System.Text.Json.Nodes.JsonObject { ["name"] = "mirror", ["scale"] = new System.Text.Json.Nodes.JsonArray(-1, 1, 1), ["children"] = scene["nodes"]!.DeepClone() });
        scene["nodes"] = new System.Text.Json.Nodes.JsonArray(nodes.Count - 1);
        var text = System.Text.Encoding.UTF8.GetBytes(json.ToJsonString());
        var padded = text.Concat(Enumerable.Repeat((byte)' ', (4 - text.Length % 4) % 4)).ToArray();
        using var w = new BinaryWriter(File.Create(to));
        w.Write(all, 0, 8); w.Write(12 + 8 + padded.Length + all.Length - 20 - size); w.Write(padded.Length); w.Write(all, 16, 4); w.Write(padded); w.Write(all, 20 + size, all.Length - 20 - size);
    }

    /// <summary>How far right the converted car's steering wheel is, metres.</summary>
    private static float? SteeringAt(CarBench bench)
    {
        // the cabin's points that aren't alike on both sides say where the driver is
        var points = bench.Project.Parts.Where(p => !p.IsStock && p.OnCar && !p.Hidden && p.Label.Contains("steering", StringComparison.OrdinalIgnoreCase)).ToList();
        if (points.Count == 0) return null;
        return points.Select(p => System.Numerics.Vector3.Transform((bench.ShapeOf(p)!.Min + bench.ShapeOf(p)!.Max) / 2, bench.Place(p)).X).Average();
    }
}
