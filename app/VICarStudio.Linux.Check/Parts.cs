using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using GTA6TechStudio;
using GTA6TechStudio.Models;
using GTA6TechStudio.Scene;
using GTA6TechStudio.Services;
using GTA6TechStudio.Views;
using SkiaSharp;

/// <summary>The Part Editor, used as a person does: with the mouse, the keys and its boxes.</summary>
internal sealed class PartsCheck(string output, string what, Action<string, bool, string> check, Func<Func<bool>, string, int, Task> until, Func<string, Task> shot)
{
    private readonly Gl _gl = OffScreen.Make(false);
    private Renderer _draw = null!;
    private PartsPage _page = null!;
    private PartsDesk D => _page.Now!;

    private static Vector3 Middle((Vector3 Min, Vector3 Max) b) => (b.Min + b.Max) / 2;
    private PartState Part(string bone) => D.Project.Parts.First(p => p.IsStock && p.OnCar && !p.Light && p.Bone == bone);
    private static bool Near(Vector3 a, Vector3 b, float off = 0.002f) => Vector3.Distance(a, b) < off;

    private byte[] Keep(string name)
    {
        var camera = _page.View.Camera;
        _draw.Over = _page.View.Painted(new ViewCamera(camera, 1100, 650));
        var png = OffScreen.Draw(_draw, _gl, _page.View.Scene!, camera);
        _draw.Over = null;
        File.WriteAllBytes(Path.Combine(output, "shots", $"3d-{what}-{name}.png"), png);
        check($"{name}: drawn without a GL error", _draw.Error() == 0 && OffScreen.Seen(png).Part > 0.02, $"{OffScreen.Seen(png).Part:P0}");
        return png;
    }

    /// <summary>How many of a hundred points two pictures differ in.</summary>
    private static double Apart(byte[] a, byte[] b)
    {
        using var x = SKBitmap.Decode(a); using var y = SKBitmap.Decode(b);
        var (p, q) = (x.Pixels, y.Pixels);
        return 100.0 * p.Zip(q).Count(z => Math.Abs(z.First.Red - z.Second.Red) + Math.Abs(z.First.Green - z.Second.Green) + Math.Abs(z.First.Blue - z.Second.Blue) > 30) / p.Length;
    }

    private Point At(Vector2 pixel) => _page.View.TranslatePoint(new Point(pixel.X, pixel.Y), App.MainWindow)!.Value;

    private async Task ClickAt(Vector2 pixel, bool more = false)
    {
        var (at, with) = (At(pixel), more ? RawInputModifiers.Control : RawInputModifiers.None);
        App.MainWindow.MouseMove(at, with); App.MainWindow.MouseDown(at, MouseButton.Left, with); App.MainWindow.MouseUp(at, MouseButton.Left, with);
        await Task.Delay(60);
    }

    private async Task Press(Key key, PhysicalKey physical, bool ctrl = false)
    {
        App.MainWindow.KeyPress(key, ctrl ? RawInputModifiers.Control : RawInputModifiers.None, physical, null);
        await Task.Delay(60);
    }

    private async Task Settled() { await Task.Delay(50); await until(() => !_page.Busy && _page.FitReady, "the page to be ready", 90); await Task.Delay(50); }

    public async Task RunAsync()
    {
        _draw = new Renderer(_gl);
        var all = await Vehicles.AllAsync();
        var akane = all.First(v => v.Title.Contains("Akane"));
        _page = (PartsPage)App.MainWindow.Navigate("Part Editor");
        check("it asks for a vehicle first", _page.NothingText.Contains("Open a vehicle") && !_page.CanSaveNow, _page.NothingText);
        await shot($"{what}-empty");
        await _page.OpenAsync(akane);
        check("the Akane opens", _page.Now != null && D.Bench.Vehicle == akane && _page.View.Scene is { Triangles: > 5000 }, $"{_page.Result.Title} {_page.Result.Message}");
        await Settled();
        check("there is nothing to save yet", !_page.CanSaveNow && _page.Unsaved == null, _page.Unsaved ?? "");
        if (what == "parts") await Parts(akane, all); else await Pieces(akane, all);
        _draw.Dispose();
    }

    private async Task Parts(VehicleInfo akane, IReadOnlyList<VehicleInfo> all)
    {
        var plain = Keep("open");
        // ---- a click on the car ----
        var middle = new Vector2((float)_page.View.Bounds.Width / 2, (float)_page.View.Bounds.Height / 2);
        await ClickAt(middle);
        check("a click selects what is under it", D.Selection.Count == 1 && _page.PartList.SelectedItems!.Count == 1, _page.TitleText);
        await Press(Key.Escape, PhysicalKey.Escape);
        check("Esc lets go", D.Selection.Count == 0 && _page.NothingText.Length > 0, "");

        // ---- what it is hit by ----
        ToggleButton Box() => _page.GetVisualDescendants().OfType<ToggleButton>().First(b => b.Content is "Hitbox");
        void Push() => Box().RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Push(); await Settled();
        check("the hitbox is shown, and how it fits", D.Hitbox is { Count: > 500 } && _page.Result.Title == "Hitbox" && _page.Result.Message.Contains("cm from the body"), $"{D.Hitbox?.Count / 2} lines. {_page.Result.Title}: {_page.Result.Message}");
        var boxed = Keep("hitbox");
        check("it is over the car", Apart(plain, boxed) > 1, $"{Apart(plain, boxed):0.0} %");
        await shot("parts-hitbox");
        Push(); await Settled();
        check("and gone again", D.Hitbox == null && Box().IsChecked != true, "");

        // ---- moving a door, with what hangs on it ----
        var door = Part("door_dside_f");
        D.Select(door.Id);
        var with = D.Attached(door);
        var window = with.Select(id => D.Project[id]!).FirstOrDefault(p => !p.Light);
        check("things hang on the door", window != null, string.Join(", ", with.Select(id => D.Project[id]!.Label)));
        var (was, wasWindow) = (Middle(D.BoxOf(new[] { door })), window == null ? default : Middle(D.BoxOf(new[] { window })));
        _page.Numbers[1].Value = 20; await Task.Delay(60);
        check("20 cm up is 20 cm up", Near(Middle(D.BoxOf(new[] { Part("door_dside_f") })), was + new Vector3(0, 0.2f, 0)), $"{Middle(D.BoxOf(new[] { Part("door_dside_f") })) - was}");
        if (window != null) check("what hangs on it goes along", Near(Middle(D.BoxOf(new[] { D.Project[window.Id]! })), wasWindow + new Vector3(0, 0.2f, 0)), window.Label);
        var moved = Keep("door-up");
        check("the picture changed", Apart(plain, moved) > 0.5, $"{Apart(plain, moved):0.0} %");
        await shot("parts-door");
        _page.View.Focus(); _page.Focus();
        await Press(Key.Z, PhysicalKey.Z, true);
        check("Ctrl+Z takes it back, with all that went along", !D.Project.IsChanged && Near(Middle(D.BoxOf(new[] { Part("door_dside_f") })), was), "");
        await Press(Key.Y, PhysicalKey.Y, true);
        check("Ctrl+Y does it again", D.Project.IsChanged, "");
        D.Hitbox = new[] { Vector3.Zero, Vector3.One };
        D.Undo();
        check("a change takes the old hitbox away", D.Hitbox == null, "");

        // ---- the handles, with the mouse ----
        D.Select(door.Id); D.Gizmo.Mode = GizmoMode.Move;
        await Task.Delay(60);
        foreach (var mode in new[] { GizmoMode.Move, GizmoMode.Turn, GizmoMode.Size })
        {
            D.Gizmo.Mode = mode; _page.View.Paint!(new Overlay(_page.View.Eyes));
            var eyes = _page.View.Eyes;
            Vector2? handle = null;
            // where the handles are is found as the eye does: anywhere near the middle of the part
            var centre = eyes.Project(D.Bench.Pivot(door))!.Value;
            for (int r = 24; r < 160 && handle == null; r += 6)
                for (int a = 0; a < 360 && handle == null; a += 5)
                    if (centre + r * new Vector2(MathF.Cos(a * MathF.PI / 180), MathF.Sin(a * MathF.PI / 180)) is var spot && D.Gizmo.HandleAt(spot, eyes) != default) handle = spot;
            check($"{mode}: there is a handle", handle != null, "");
            if (handle is not { } from) continue;
            var yaw = _page.View.Camera.Yaw;
            // away from the middle; a ring is turned along it
            var out_ = Vector2.Normalize(from - centre);
            var to = from + (mode == GizmoMode.Turn ? new Vector2(-out_.Y, out_.X) * 40 : out_ * 40 + new Vector2(14, 9));
            App.MainWindow.MouseMove(At(from)); App.MainWindow.MouseDown(At(from), MouseButton.Left);
            for (int i = 1; i <= 8; i++) { App.MainWindow.MouseMove(At(Vector2.Lerp(from, to, i / 8f)), RawInputModifiers.LeftMouseButton); await Task.Delay(15); }
            App.MainWindow.MouseUp(At(to), MouseButton.Left); await Task.Delay(60);
            var pose = Part("door_dside_f").Pose;
            check($"{mode}: dragging it changes that and not the view", (mode == GizmoMode.Move ? pose.Move.Length() > 0.01f : mode == GizmoMode.Turn ? pose.Degrees.Length() > 1 : (pose.Size - Vector3.One).Length() > 0.01f) && _page.View.Camera.Yaw == yaw, string.Join(" ", PartsDesk.Numbers(pose).Select(n => $"{n:0.#}")));
            if (mode == GizmoMode.Turn) Keep("turned");
            D.Undo();
            check($"{mode}: one undo takes the whole drag back", !D.Project.IsChanged, "");
        }
        D.Gizmo.Mode = GizmoMode.Move;

        // ---- copies, the other side, taking off ----
        D.Select(Part("door_dside_f").Id);
        int count = D.Project.Parts.Count();
        D.OtherSide();
        var copy = D.Primary!;
        var over = Middle(D.BoxOf(new[] { copy }));
        check("a copy goes to the other side", D.Project.Parts.Count() == count + 1 && !copy.IsStock && Near(over, was * new Vector3(-1, 1, 1), 0.01f), $"{was} {over}");
        D.Remove();
        check("an added one goes away for good", D.Project.Parts.All(p => p.Id != copy.Id) && !D.Project.Parts.Any(p => !p.IsStock), "");
        D.Select(Part("door_pside_f").Id); D.Remove();
        check("one of the game's is only taken off", Part("door_pside_f").Hidden && Apart(plain, Keep("without-door")) >= 0, "");
        D.Undo();

        // ---- a part of another car ----
        var source = all.First(v => v.Title.Contains("'95") && v.Title.Contains("Cheetah") || v.Title == "Cheetah Classic");
        var its = await PickedPart.OfAsync(source);
        D.Select(Part("bonnet_mesh").Id);
        var hood = Middle(D.BoxOf(new[] { D.Primary! }));
        await _page.AddPickedAsync(its.First(p => p.Name == "bonnet_mesh"), true); await Settled();
        var put = D.Primary!;
        check("another car's hood takes the place of the hood", put is { IsStock: false } && Part("bonnet_mesh").Hidden && Near(Middle(D.BoxOf(new[] { put })), hood, 0.35f), $"{put.Label}, off by {Vector3.Distance(Middle(D.BoxOf(new[] { put })), hood) * 100:0.0} cm");
        check("it has this car's paint", _page.View.Scene!.Materials.Any(m => m.Name.StartsWith("drawable") && m.Colour == _page.View.Scene.Materials[_page.View.Scene.Meshes.First(x => x.Name.StartsWith("bodyshell")).Material].Colour), "");
        Keep("hood-painted");
        check("lamps have the colours of their glass", new[] { "lamp clear", "lamp red" }.All(n => _page.View.Scene.Materials.Any(m => m.Name == n)), "");
        check("it can have a finish", D.Finishes().Count > 5, string.Join(", ", D.Finishes().Take(9).Select(f => f.Name)));
        D.SetFinish(D.Finishes().First(f => f.Value?.StartsWith('#') == true).Value);
        Keep("other-hood"); await shot("parts-hood");
        D.SetFinish(null);

        // ---- names, and what parts hang on ----
        await Press(Key.F2, PhysicalKey.F2); await shot("parts-rename"); await Press(Key.Escape, PhysicalKey.Escape);
        var called = put.Label;
        D.Rename(put.Id, "  Shaker hood "); await Task.Delay(60);
        check("a part takes another name", D.Primary!.Label == "Shaker hood" && _page.TitleText == "Shaker hood", _page.TitleText);
        D.Undo();
        check("undo gives the old one back", D.Primary!.Label == called && D.Primary.Was == null, "");
        D.Redo(); D.Rename(put.Id, "");
        check("an empty name is the first one", D.Primary!.Label == called && D.Primary.Was == null, "");
        D.Rename(Part("door_pside_f").Id, "Right door");
        check("one of the game's takes one too, and that is no change to the game", Part("door_pside_f") is { Label: "Right door", IsChanged: false }, "");
        var (onHood, box) = (put.Bone, D.BoxOf(new[] { D.Project[put.Id]! }));
        D.Select(put.Id); D.Duplicate(); var second = D.Primary!.Id;
        D.Select(new[] { put.Id, second });
        check("several parts can be attached at once", D.Attachable.Count == 2 && D.Places().Count > 10, string.Join(", ", D.Places().Take(5).Select(p => $"{p.Name} ({p.Detail})")));
        D.SetBone("door_dside_f"); await Task.Delay(60);
        check("they hang on the door", D.Selected.All(p => p.Bone == "door_dside_f") && D.Attached(Part("door_dside_f")).Contains(second), "");
        check("and stay where they are", Near(Middle(D.BoxOf(new[] { D.Project[put.Id]! })), Middle(box)), "");
        var with2 = Middle(D.BoxOf(new[] { D.Project[second]! }));
        D.Select(Part("door_dside_f").Id); D.EditPose(p => p with { Move = new(0, 0.3f, 0) });
        check("what moves the door moves them", Near(Middle(D.BoxOf(new[] { D.Project[second]! })), with2 + new Vector3(0, 0.3f, 0)), "");
        D.Undo(); D.Undo();
        check("one undo takes them all off it", D.Project[put.Id]!.Bone == onHood && D.Project[second]!.Bone == onHood, "");
        // ---- several parts as one ----
        D.Select(new[] { put.Id, second });
        var (apart, parts2) = (D.BoxOf(D.Selected), D.Listed("", null).Count);
        D.Join(); await Task.Delay(60);
        check("two parts become one", D.Units == 1 && D.Selection.Count == 2 && D.CanTakeApart && D.Listed("", null).Count == parts2 - 1 && Near(Middle(D.BoxOf(D.Selected)), Middle(apart)), _page.TitleText);
        D.Select(0); D.Select(second);
        D.EditPose(p => p with { Move = p.Move + new Vector3(0, 0.3f, 0) });
        check("and move as one", D.Selection.Count == 2 && Near(Middle(D.BoxOf(D.Selected)), Middle(apart) + new Vector3(0, 0.3f, 0)), "");
        D.Undo(); D.TakeApart();
        check("they can be taken apart", D.Units == 2 && Near(Middle(D.BoxOf(D.Selected)), Middle(apart)), "");
        D.Undo(); D.Undo();
        D.Select(second); D.Remove(); D.Select(put.Id);
        await shot("parts-attach");
        D.Select(Part("door_dside_f").Id);
        check("the game's own part can't leave its bone", D.Attachable.Count == 0, "");
        D.Select(put.Id);

        // ---- upgrades ----
        D.Go(PartTab.Upgrades); await Settled();
        Console.WriteLine($"        {D.Bench.Options.Count} options: {string.Join(", ", D.Bench.Options.GroupBy(o => o.Slot).Select(g => $"{CarOptions.SlotOf(g.Key).Name} {g.Count()}"))}");
        if (D.Bench.Options.Count > 0)
        {
            var bare = Keep("upgrades");
            var option = D.Bench.Options.FirstOrDefault(o => CarOptions.SlotOf(o.Slot).Name.Contains("poiler")) ?? D.Bench.Options[0];
            D.Wear(option.Slot, option.Key); await Settled();
            check("an upgrade is seen on the car", D.In(option.Key).Any(p => D.Bench.ShapeOf(p) != null) && Apart(bare, Keep("upgrade")) > 0.05, $"{_page.TitleText}: {_page.DetailText}");
            check("its line in the list is the one picked", _page.UpgradeList.SelectedItem != null, "");
            await shot("parts-upgrade");
            await _page.AddPickedAsync(its.First(p => p.Name == "bonnet_mesh"), true); await Settled();
            check("another part can take its place", D.In(option.Key).Any(p => !p.IsStock) && D.CanResetUpgrade, D.Holds(option.Key));
            D.Reset();
            check("and it can be the game's again", D.In(option.Key).All(p => p.IsStock && !p.IsChanged), "");
            D.Wear(option.Slot, null);
        }

        // ---- lamps ----
        D.Go(PartTab.Lights); await D.Bench.LampsAsync(); await Settled();
        var lamps = D.Project.Parts.Where(p => p.Light && !CarBench.IsPlace(p)).ToList();
        var lamp = lamps.First(p => VehicleLamps.KindOf(p.Bone).Id == "headlight" && D.OtherLamp(p) != null);
        D.Select(lamp.Id);
        var other = D.OtherLamp(lamp)!;
        D.Tune(t => t with { Colour = "7A1EFF", Power = 3 });
        check("a lamp's colour goes to the other side too", D.Project[lamp.Id]!.Tune?.Colour == "7A1EFF" && D.Project[other.Id]!.Tune?.Colour == "7A1EFF", $"{lamps.Count} lamps");
        D.EditPose(p => p with { Move = new(0.05f, 0.1f, 0) });
        check("the other side moves as in a mirror", Near(D.Project[other.Id]!.Pose.Move, new(-0.05f, 0.1f, 0), 0.02f), $"{D.Project[other.Id]!.Pose.Move}");
        Keep("lamp"); await shot("parts-lamp");
        await ClickAt(_page.View.Eyes.Project(D.Bench.Place(D.Project[other.Id]!).Translation)!.Value);
        check("a click selects a lamp", D.Primary?.Light == true, D.Primary?.Label ?? "none");
        await Spots();

        // ---- plates ----
        D.Go(PartTab.Plates); await D.ReadPlatesAsync(); await Settled();
        check("license plates are listed", _page.PlateList.ItemCount > 5, $"{_page.PlateList.ItemCount}, now {D.PlateStock.Text}");
        if (D.HasPlaces)
        {
            _page.View.Camera.Yaw = MathF.PI - 0.5f;
            var stock = Keep("plates");
            D.ChangePlate(l => l with { Text = "LINUX 6" });
            check("the plate on the car has the new text", Apart(stock, Keep("plate-text")) > 0.01, "");
            await shot("parts-plates");
            _page.View.Reset();
        }

        // ---- paint, and the mod ----
        D.Go(PartTab.Parts);
        var red = Keep("before-paint");
        D.SetPaint("123FA8");
        check("the paint is seen on the car", Apart(red, Keep("blue")) > 3, $"{Apart(red, Keep("blue")):0} %");
        D.Select(Part("door_dside_f").Id);
        D.EditPose(p => p with { Move = new(0, 0.2f, 0) });
        check("closing would ask", App.Closing()?.ToString()?.Length > 0 && _page.Unsaved != null, _page.Unsaved ?? "");
        _page.NameBox.Text = "akane-parts-check"; await Task.Delay(60);
        await _page.SaveAsync();
        check("it is saved", _page.Result.Title == "Saved" && _page.Unsaved == null, $"{_page.Result.Title}: {_page.Result.Message}");
        if (D.Bench.Folder is not { } folder) return;
        var built = _page.View.Scene!;
        foreach (var f in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Where(f => !f.Contains("vcs-sources")).Take(30)) Console.WriteLine($"        {new FileInfo(f).Length,10:N0} {Path.GetRelativePath(folder, f)}");
        var changes = await ToolCheck(folder);
        check("vicerpf finds nothing wrong with it", changes.Ok, changes.Said);

        // what the game gets, read back
        var vehicles = (VehiclesPage)App.MainWindow.Navigate("Vehicle Browser");
        await until(() => vehicles.All.Count > 0, "the vehicles", 60);
        vehicles.Pick(akane); await until(() => vehicles.Shown != null, "the Akane", 120);
        vehicles.ModelBox.SelectedIndex = 1; await Task.Delay(100); await until(() => vehicles.Shown != null, "the mod's car", 120);
        File.WriteAllBytes(Path.Combine(output, "shots", "parts-built.png"), OffScreen.Draw(_draw, _gl, vehicles.View.Scene!, vehicles.View.Camera));
        check("the built car can be read back", vehicles.View.Scene is { Triangles: > 5000 }, $"{vehicles.View.Scene?.Triangles:N0} triangles, {built.Triangles:N0} were shown");

        // opened again
        App.MainWindow.Navigate("Part Editor");
        var old = D.Bench;
        await _page.OpenSavedAsync(folder); await Settled();
        check("it opens again as it was", D.Bench != old && Near(Part("door_dside_f").Pose.Move, new(0, 0.2f, 0)) && D.Project.Colour == "123FA8" && D.Project[lamp.Id]?.Tune?.Colour == "7A1EFF" && D.Look.Text == "LINUX 6"
            && Part("door_pside_f").Label == "Right door" && Part("bonnet_mesh").Hidden && D.Project.Parts.Any(p => !p.IsStock && p.Bone == put.Bone), $"{_page.Result.Title} {_page.Result.Message}");
        await _page.SaveAsync();
        check("it is saved again over itself", _page.Result.Title == "Saved", $"{_page.Result.Title}: {_page.Result.Message}");
    }

    private static async Task<(bool Ok, string Said)> ToolCheck(string folder) => await Task.Run(() =>
    {
        var start = new System.Diagnostics.ProcessStartInfo(ToolRunner.ToolPath("vicerpf.exe")) { RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var a in new[] { "--exe", App.Settings.GameExe, "mod", "check", App.Settings.GameFolder, folder, "--mods", App.Settings.ModsFolder }) start.ArgumentList.Add(a);
        using var p = System.Diagnostics.Process.Start(start)!;
        var err = p.StandardError.ReadToEndAsync();
        var said = p.StandardOutput.ReadToEnd();
        p.WaitForExit();
        return (p.ExitCode == 0, (said + err.Result).Trim().Split('\n').Last());
    });

    /// <summary>A headlight as makers model it, all in one: a housing, a round projector and a strip that bends round it, on both sides.</summary>
    private static string Headlight(Vector3 at)
    {
        var points = new List<Vector3>();
        var faces = new List<int[]>();
        void Face(params Vector3[] c) { faces.Add(Enumerable.Range(points.Count + 1, c.Length).ToArray()); points.AddRange(c); }
        foreach (int side in new[] { -1, 1 })
        {
            Vector3 On(float x, float y, float z) => new(side * (MathF.Abs(at.X) + x), at.Y + y, at.Z + z);
            // the strip: a quarter of a ring 1.5 cm high and 2 cm deep
            Vector3 Arc(int i, float r, float z) => On(r * MathF.Cos(i * MathF.PI / 40), r * MathF.Sin(i * MathF.PI / 40), z);
            for (int i = 0; i < 20; i++)
            {
                Face(Arc(i, 0.12f, 0), Arc(i + 1, 0.12f, 0), Arc(i + 1, 0.135f, 0), Arc(i, 0.135f, 0));
                Face(Arc(i, 0.12f, 0), Arc(i + 1, 0.12f, 0), Arc(i + 1, 0.12f, 0.02f), Arc(i, 0.12f, 0.02f));
            }
            for (int i = 0; i < 24; i++)
                Face(On(0, 0, -0.01f), On(0.04f * MathF.Cos(i * MathF.PI / 12), 0.04f * MathF.Sin(i * MathF.PI / 12), 0.01f), On(0.04f * MathF.Cos((i + 1) * MathF.PI / 12), 0.04f * MathF.Sin((i + 1) * MathF.PI / 12), 0.01f));
            Face(On(-0.15f, -0.1f, 0.05f), On(0.15f, -0.1f, 0.05f), On(0.15f, 0.15f, 0.05f), On(-0.15f, 0.15f, 0.05f));
        }
        FormattableString Line(Vector3 v) => $"v {v.X} {v.Y} {v.Z}";
        return string.Join("\n", points.Select(p => FormattableString.Invariant(Line(p))).Concat(faces.Select(f => "f " + string.Join(" ", f)))) + "\n";
    }

    /// <summary>The spots a new headlight has for the lamps, and a lamp that is dragged to one.</summary>
    private async Task Spots()
    {
        LampShapeCheck.Run(check);
        PartState Lamp(string kind) => D.Project.Parts.First(p => p.Light && VehicleLamps.KindOf(p.Bone).Id == kind && p.Fit.M43 < 0 && p.Fit.M41 < -0.2f && D.OtherLamp(p) != null);
        Vector3 At3(PartState p) => D.Bench.Pivot(p) + p.Pose.Move;
        var home = D.Bench.Pivot(Lamp("headlight"));
        var file = Path.Combine(output, "headlight.obj");
        File.WriteAllText(file, Headlight(home));
        D.Select(0);
        int before = D.Project.Parts.Count(p => !p.IsStock);
        await D.AddFileAsync(file, false); await Settled();
        var light = D.Primary!;
        D.Project.Change(new[] { light.Id }, p => p with { Finish = "lamp:clear", Bone = Lamp("headlight").Bone });
        D.Select(Lamp("indicator").Id);
        await D.FindSpotsAsync(); await Settled();
        var found = D.Spots.For(D.Primary);
        check("the strip and the bulb of a headlight are found", found.Count(s => s.Kind == LampShapeKind.Strip) == 1 && found.Count(s => s.Kind == LampShapeKind.Round) == 1 && found[0].IsLong, string.Join("; ", found.Select(s => LampShapes.NameOf(s, found))));
        if (found.Count == 0) return;
        check("a headlight is offered the bulb first", D.Spots.For(Lamp("headlight"))[0].Kind == LampShapeKind.Round, "");
        var strip = found[0];
        _page.View.Camera.Yaw = MathF.PI + 0.25f; _page.View.Redraw(); await Settled();
        await shot("parts-spots");
        var eyes = _page.View.Eyes;
        _page.View.Paint!(new Overlay(eyes));
        var (from, to) = (eyes.Project(At3(D.Primary!))!.Value, eyes.Project(strip.Middle)!.Value + new Vector2(5, -4));
        App.MainWindow.MouseMove(At(from)); App.MainWindow.MouseDown(At(from), MouseButton.Left);
        for (int i = 1; i <= 8; i++) { App.MainWindow.MouseMove(At(Vector2.Lerp(from, to, i / 8f)), RawInputModifiers.LeftMouseButton); await Task.Delay(15); }
        bool held = D.Spots.Held != null;
        App.MainWindow.MouseUp(At(to), MouseButton.Left);
        await D.Dropping; await Settled();
        var (lamp, other) = (Lamp("indicator"), D.OtherLamp(Lamp("indicator"))!);
        check("a lamp dragged near the strip is drawn to it", held && strip.DistanceTo(At3(lamp)) < 0.015f, $"{strip.DistanceTo(At3(lamp)) * 100:0.0} cm from it");
        var own = D.Project.Parts.Where(p => p.Strip != null).ToList();
        check("the strips are the indicators' own on both sides", own.Count == 2 && D.Spots.Shines(lamp) && D.Spots.Shines(other) && own.All(p => D.Bench.ShapeOf(p)?.Triangles == 80), string.Join(", ", own.Select(p => $"{p.Bone} {D.Bench.ShapeOf(p)?.Triangles}")));
        await shot("parts-strip");
        D.Undo(); await Settled();
        check("one undo takes the strip and the drag back", D.Project.Parts.All(p => p.Strip == null) && D.Bench.Pivot(lamp) + Lamp("indicator").Pose.Move is var back && Near(back, D.Bench.Pivot(lamp)), "");
        await D.FindSpotsAsync();
        await D.Spots.PutAsync(Lamp("indicator"), D.Spots.For(Lamp("indicator"))[0]);
        await D.FindSpotsAsync();
        await D.Spots.ShineAsync(Lamp("indicator"), false);
        check("a strip can be given back", D.Project.Parts.All(p => p.Strip == null) && D.Project.Parts.Count(p => !p.IsStock) == before + 3, $"{D.Project.Parts.Count(p => !p.IsStock) - before} parts");
        while (D.CanUndo && D.Project[light.Id] != null) D.Undo();
        D.Go(PartTab.Lights); D.Select(0);
        _page.View.Reset();
        await Settled();
    }

    /// <summary>A picture of one's own on the car: placed by a click, laid otherwise, taken off a part again.</summary>
    private async Task Pictures()
    {
        var file = Path.Combine(output, "head unit.png");
        using (var b = new SKBitmap(800, 480))
        {
            b.Erase(SKColors.Magenta);
            using var data = b.Encode(SKEncodedImageFormat.Png, 90);
            File.WriteAllBytes(file, data.ToArray());
        }
        int before = D.Project.Parts.Count(p => !p.IsStock);
        bool Pink(string name)
        {
            using var map = SKBitmap.Decode(Keep(name));
            return map.Pixels.Count(c => c.Red > 120 && c.Blue > 120 && c.Green < c.Red / 2) > 20;
        }
        var bonnet = D.BoxOf(new[] { D.Project.Parts.First(p => p.IsStock && p.Bone.StartsWith("bonnet")) });
        _page.View.Camera.GoTo(bonnet.Min, bonnet.Max);
        await _page.PlacePictureAsync(file); await Settled();
        check("a picture waits for a click", D.Placing != null, _page.Result.Message ?? "");
        await ClickAt(new Vector2((float)_page.View.Bounds.Width / 2, (float)_page.View.Bounds.Height / 2));
        for (int i = 0; i < 100 && D.Project.Parts.Count(p => !p.IsStock) == before; i++) await Task.Delay(50);
        await Settled();
        var made = D.Primary;
        check("a click puts it on the car", made is { IsStock: false, Picture: not null } && D.Placing == null, $"{made?.Label} on {made?.Bone}, {made?.Finish} {_page.Result.Message}");
        if (made?.Picture == null) return;
        D.Select(0); await Settled();
        check("it is seen there", Pink("picture"), "");
        D.Select(made.Id);
        await _page.LayAsync(p => p with { Lit = true }); await Settled();
        check("it can shine", D.Primary is { Finish: PartPictures.Shines, Picture.Lit: true }, D.Primary?.Finish ?? "");
        // on a part of one's own, and off it
        D.Select(D.Project.Parts.First(p => p.IsStock && p.Bone.StartsWith("bonnet")).Id); D.Duplicate(); await Settled();
        var was = D.Primary!;
        await _page.PutPictureAsync(file); await Settled();
        check("a part can have it", D.Primary is { Finish: PartPictures.Look, Picture.Of: not null } on && D.Bench.ShapeOf(on) != null, D.Primary?.Finish ?? "");
        await D.TakePictureOffAsync(null); await Settled();
        check("and be as it was", D.Primary?.Source == was.Source && D.Primary?.Picture == null, "");
        while (D.CanUndo && D.Project.Parts.Count(p => !p.IsStock) > before) D.Undo();
        D.Select(0); await Settled();
    }

    private async Task Pieces(VehicleInfo akane, IReadOnlyList<VehicleInfo> all)
    {
        await Pictures();
        // ---- a model of one's own ----
        var source = all.First(v => v.Title.Contains("'95") && v.Title.Contains("Cheetah") || v.Title == "Cheetah Classic");
        var model = Path.Combine(output, "own-part.glb");
        File.Copy((await Vehicles.SceneAsync(source)).Glb, model);
        check("the game's own parts are one piece", !D.CanPick, "");
        D.Select(0);
        await _page.AddFileAsync(model, false); await Settled();
        var own = D.Primary!;
        check("a model file is put on the car", own is { IsStock: false, Light: false } && D.CanPick, $"{own.Label}: {_page.DetailText} {_page.Result.Message}");
        foreach (var p in D.Project.Parts.Where(p => p.IsStock && p.OnCar && !p.Light).ToList()) D.Project.Change(new[] { p.Id }, x => x with { Hidden = true });
        D.Select(0);
        Keep("own");

        // ---- pieces ----
        var its = D.BoxOf(new[] { D.Project[own.Id]! });
        _page.View.Camera.GoTo(its.Min, its.Max);
        D.SetPieces(true);
        var middle = new Vector2((float)_page.View.Bounds.Width / 2, (float)_page.View.Bounds.Height / 2);
        await ClickAt(middle);
        check("a click picks a piece", D.PickedCount == 1 && D.PickedTriangles > 0, $"{D.PickedTriangles:N0} triangles");
        var first = D.PickedBoxes()[0];
        using (var map = SKBitmap.Decode(Keep("first-piece")))
            check("the piece picked is seen in yellow", map.Pixels.Count(c => c.Red > 150 && c.Green > 130 && c.Blue < c.Green * 0.75) > 40, $"{map.Pixels.Count(c => c.Red > 150 && c.Green > 130 && c.Blue < c.Green * 0.75)} points");
        await ClickAt(middle);
        check("clicked again it is the one behind", D.PickedCount == 1 && D.PickedBoxes()[0] != first, "");
        Keep("picked"); await shot("pieces-picked");
        D.PickInside();
        check("what is inside is picked too", D.PickedCount >= 1, $"{D.PickedCount}");
        int whole = D.Bench.ShapeOf(D.Project[own.Id]!)!.Triangles, cut = D.PickedTriangles;
        var at = D.Focus()!.Value;
        await _page.CutAsync(true); await Settled();
        var taken = D.Primary!;
        check("cut off it is a part of its own", taken.Label.EndsWith("(piece)") && D.Bench.ShapeOf(taken)!.Triangles == cut && D.Bench.ShapeOf(D.Project[own.Id]!)!.Triangles == whole - cut, $"{cut:N0} of {whole:N0} triangles, {_page.Result.Message}");
        check("and stays where it was", Near(Middle(D.BoxOf(new[] { taken })), Middle(at), 0.005f), $"{Middle(D.BoxOf(new[] { taken })) - Middle(at)}");
        D.EditPose(p => p with { Move = p.Move + new Vector3(0, 0.6f, 0) });
        Keep("cut");
        D.Undo(); D.Undo();
        check("undo puts it together again", D.Bench.ShapeOf(D.Project[own.Id]!)!.Triangles == whole, "");
        await _page.OpenAsync(akane, asked: true); await Settled();

        // ---- what opens ----
        D.Go(PartTab.Animations); await Task.Delay(60);
        check("doors, hood and trunk open", D.OpeningsHere.Count >= 3, string.Join(", ", D.OpeningsHere.Select(o => o.Name)));
        var shut = Keep("shut");
        var before = D.OpeningsHere.ToDictionary(o => o.Bone, o => Seen(o));
        foreach (var o in D.OpeningsHere) D.OpenTo(o, true);
        for (int i = 0; i < 60 && D.SwingOn(0.05); i++) { }
        _page.View.ShowNow(D.Picture());
        check("the car is seen open", Apart(shut, Keep("doors")) > 1, "");
        foreach (var o in D.OpeningsHere)
        {
            var go = Seen(o) - before[o.Bone];
            check($"{o.Name} goes the right way", o.Door ? go.X * MathF.Sign(before[o.Bone].X) > 0.1f : go.Y > 0.05f, $"{go}");
        }
        await shot("pieces-doors");
        check("nothing of it is a change", !D.Project.IsChanged, "");
        Vector3 Seen(Opening o)
        {
            var p = Part(o.Bone);
            var s = D.Bench.ShapeOf(p)!;
            return Vector3.Transform((s.Min + s.Max) / 2, D.Shown(p));
        }

        // ---- the night ----
        D.Go(PartTab.Lights); await D.Bench.LampsAsync();
        _page.View.Reset();
        var day = Keep("day");
        D.Night = true; D.Select(0); await Settled();
        await until(() => _page.View.Scene?.Materials.Any(m => m.Name == "ground") == true, "the light on the ground", 60); await Settled();
        var night = Keep("night");
        check("the night is dark, and lit", Apart(day, night) > 20, $"{Apart(day, night):0} %");
        await shot("pieces-night");
        // a lamp dragged about: each step has a new picture of the ground, and the old ones have to go
        var lamp = D.Project.Parts.First(p => p.Light && VehicleLamps.KindOf(p.Bone).Id == "headlight");
        D.Select(lamp.Id);
        for (int i = 1; i <= 30; i++)
        {
            D.EditPose(p => p with { Move = new(0, 0.02f * i, 0) }, "drag"); await Settled();
            OffScreen.Draw(_draw, _gl, _page.View.Scene!, _page.View.Camera, 300, 180);
        }
        check("the graphics card doesn't fill up", _draw.Held.Pictures <= _page.View.Scene!.Images.Count + 14 && _draw.Error() == 0, $"{_draw.Held}, {_page.View.Scene.Images.Count} in the scene");
        D.Undo(); D.Select(0); await Settled();
        if (D.Has("brakelight"))
        {
            _page.View.Camera.Yaw = MathF.PI - 0.5f;
            var off = Keep("night-back");
            D.Switched.Add("brakelight"); D.Select(0); await Task.Delay(300); await Settled();
            check("the brake lights go on", Apart(off, Keep("night-brakes")) > 0.05, $"{Apart(off, Keep("night-brakes")):0.0} %");
        }
        D.Go(PartTab.Parts); await Settled();
        check("another tab is day again", !D.Night && _page.View.Scene!.Night == null, "");
    }
}
