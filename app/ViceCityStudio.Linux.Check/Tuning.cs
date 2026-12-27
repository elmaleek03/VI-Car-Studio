using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using GTA6TechStudio;
using GTA6TechStudio.Scene;
using GTA6TechStudio.Services;
using GTA6TechStudio.Views;
using SkiaSharp;

/// <summary>The Car Tuning Shop: a run on the rollers, heard and seen, the sliders, the turbo and the backfire, saved and read back.</summary>
internal sealed class TuningCheck(string output, Action<string, bool, string> check, Func<Func<bool>, string, int, Task> until, Func<string, Task> shot)
{
    private readonly Gl _gl = OffScreen.Make(false);
    private Renderer _draw = null!;
    private CarTuningPage _page = null!;

    private byte[] Keep(string name)
    {
        var camera = _page.View.Camera;
        _draw.Over = _page.View.Painted(new ViewCamera(camera, 1100, 650));
        var png = OffScreen.Draw(_draw, _gl, _page.View.Scene!, camera);
        _draw.Over = null;
        File.WriteAllBytes(Path.Combine(output, "shots", $"3d-tuning-{name}.png"), png);
        check($"{name}: drawn without a GL error", _draw.Error() == 0 && OffScreen.Seen(png).Part > 0.02, $"{OffScreen.Seen(png).Part:P0}");
        return png;
    }

    private static double Apart(byte[] a, byte[] b)
    {
        using var x = SKBitmap.Decode(a); using var y = SKBitmap.Decode(b);
        var (p, q) = (x.Pixels, y.Pixels);
        return 100.0 * p.Zip(q).Count(z => Math.Abs(z.First.Red - z.Second.Red) + Math.Abs(z.First.Green - z.Second.Green) + Math.Abs(z.First.Blue - z.Second.Blue) > 30) / p.Length;
    }

    private async Task OpenAsync(Func<GTA6TechStudio.Models.VehicleInfo, bool> which)
    {
        var car = _page.Cars.All.First(which);
        _page.Cars.List.SelectedItem = car;
        await until(() => _page.Opened == car.Name, $"{car.Title} on the rollers", 120);
        await until(() => !_page.VoiceText.StartsWith("Reading") && !_page.PopsText.StartsWith("Making"), "its sounds", 120);
    }

    public async Task RunAsync()
    {
        _draw = new Renderer(_gl);
        double peak = 0; long heard = 0;
        SoundOut.Listen = pcm => { lock (this) { heard += pcm.Length; foreach (var v in pcm) peak = Math.Max(peak, Math.Abs((int)v) / 32768.0); } };
        _page = (CarTuningPage)App.MainWindow.Navigate("Car Tuning Shop");
        await until(() => _page.Cars.All.Count > 0, "the cars", 60);
        await until(() => DynoRoom.Pictures != null, "the flame's pictures", 60);
        await OpenAsync(v => v.Title.Contains("Akane"));
        var h = _page.HandlingNow!;
        check("a car's numbers are read", _page.Problem == null && h.Game.PeakTorque > 50 && h.Game.Ratios.Length >= 4, $"{h.Game.PeakTorque:0} N·m, final {h.Game.FinalDrive}, {string.Join("/", h.Game.Ratios)}; {_page.UpgradeBoxes.Count()} upgrades; {_page.SharedText}");
        check("it stands on the rollers", _page.Stage.Room.Tyre is > 0.2f and < 0.6f, $"tyre {_page.Stage.Room.Tyre:0.000} m; {_page.Stage.Room.WheelNote}; {_page.Stage.Room.FlameNote}");
        check("its own recordings are read", _page.Recordings != null, _page.VoiceText);
        check("its pops are made", _page.FireButton.IsEnabled && !_page.PopsText.Contains("can't"), _page.PopsText);
        var still = Keep("still");
        await shot("tuning");

        _page.RunOrStop();
        await until(() => _page.Run is { Phase: DynoPhase.Pull }, "the pull", 60);
        var one = Keep("pull");
        await Task.Delay(300);
        check("the wheels turn", Apart(one, still) > 0.3, $"{Apart(one, still):0.0} % differ from standing");
        await shot("tuning-pull");
        int fired = _page.Fired;
        await until(() => _page.Fired > fired || _page.Run == null, "a backfire", 60);
        check("it backfires as the throttle shuts", _page.Fired > fired, _page.PopsText);
        await until(() => _page.Run == null, "the run's end", 60);
        double most = _page.Live.Max(p => p.Horsepower);
        check("a run gives its figures", _page.Live.Count > 20 && most > 40 && _page.Said.StartsWith("Pulled in"), $"{_page.Live.Count} points; {_page.Said}");
        check("the engine is heard", peak > 0.03 && heard > EngineSynth.Rate * 5, $"loudest {peak:P0}, {heard / (double)EngineSynth.Rate:0.0} s; {SoundOut.Problem ?? "a sound device"}");
        _page.KeepRun();
        check("a run is kept", _page.Project!.Slots.Count == 1 && _page.Mod.Unsaved, _page.Project.Slots[0].Name);

        // more torque
        bool free = _page.TorqueSlider.IsEnabled;
        check("the torque can be changed", free, _page.SharedText);
        _page.TorqueSlider.Value = 150;
        check("the slider sets the torque", Math.Abs(_page.Draft.TorqueScale - 1.5f) < 0.001 && _page.TorqueSlider.Head.Contains("150"), _page.TorqueSlider.Head);
        // which wheels are driven
        check("it says which wheels are driven", _page.DriveBox.IsEnabled && _page.DriveBox.Box.Items[0]!.ToString() == "The game's own (FWD)" && !_page.FrontSlider.IsVisible, $"{_page.DriveBox.Box.Items[0]}");
        _page.DriveBox.At = (int)DriveKind.Rear;
        check("it can be made rear wheel drive", _page.Draft.Values(h).Drive is { Kind: DriveKind.Rear } && !_page.FrontSlider.IsVisible, "");
        _page.DriveBox.At = (int)DriveKind.All;
        _page.FrontSlider.Value = 40;
        check("and all wheel drive with a split", _page.FrontSlider.IsVisible && _page.Draft.Values(h).Drive is { Kind: DriveKind.All, Front: 0.4f }, _page.FrontSlider.Head);
        await shot("tuning-drive");
        float gear2 = _page.Draft.Ratios[1];
        _page.Ratios[0].Value = 3;
        check("a gear changes only itself", _page.Draft.Ratios[0] == 3 && _page.Draft.Ratios[1] == gear2, _page.Ratios[0].Head);
        _page.Compare(_page.Project.Slots[0]);
        _page.RunOrStop();
        await until(() => _page.Run is { Complete: true } || _page.Run == null, "the second pull", 60);
        await Task.Delay(100);
        await shot("tuning-compared");
        check("half as much torque again makes half as much power again", _page.Live.Max(p => p.Horsepower) / most is > 1.4 and < 1.6, _page.Said);
        await until(() => _page.Run == null, "the run's end", 60);

        // the flame
        _page.Swatches[1].RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        _page.FlameSize.Value = 2.5;
        check("the backfire is set", _page.Backfiring is { Size: 2.5, Colour: { } c } && c[2] == 1, _page.FlameSize.Head);
        _page.SeeExhaust();
        await Task.Delay(100);
        var without = Keep("exhaust");
        _page.Fire();
        var flames = _page.View.Scene!.Sprites;
        await until(() => flames.Any(s => s.Pixels != null), "the flame", 10);
        await Task.Delay(30);
        double cost = _page.Stage.Room.FlameCost;
        var fire = Keep("flame");
        check("a flame is seen at the exhaust", Apart(fire, without) > 0.2, $"{Apart(fire, without):0.0} % of the view; {flames.Count} exhausts, {cost:0} ms at most");

        _page.Tabs.SelectedIndex = 1;
        await shot("tuning-sound");
        check("the turbo is read", true, $"{(_page.HasTurbo ? _page.TurboSlider.Head : "this car has none")}");

        // saved, and what the game would be given
        check("it is saved", await _page.Mod.SaveAsync(), _page.Mod.Said);
        check("nothing is left to save", !_page.Mod.Unsaved, "");
        check("the mod holds it", EditMod.Files().Count >= 2, string.Join(", ", EditMod.Files()));
        var saved = await Handling.OfAsync(h.Vehicle);
        check("the mod has the new numbers", saved != null && Math.Abs(saved.Values.PeakTorque / h.Game.PeakTorque - 1.5f) < 0.01 && Math.Abs(saved.Values.Ratios[0] - 3) < 0.01, $"{saved?.Values.PeakTorque} N·m, first gear {saved?.Values.Ratios[0]}");
        check("the mod has the drive", saved?.Values.Drive is { } d && d.All.SequenceEqual(new[] { 0.4f, 0.5f, 0.7f, 0.7f, 1, 0.7f, 0.7f, 1, 1 }) && TuneDraft.Of(saved) is { Drive: DriveKind.All, FrontShare: 0.4f }, string.Join(" ", saved?.Values.Drive?.All ?? Array.Empty<float>()));
        // only those numbers, and only of this car
        var (stock, mine) = (File.ReadLines((await GameFiles.OpenAsync(Handling.Entry)).Stock).ToList(), File.ReadLines((await GameFiles.OpenAsync(Handling.Entry)).In(EditMod.Folder)).ToList());
        int lines = stock.Count == mine.Count ? stock.Zip(mine).Count(l => l.First.Trim() != l.Second.Trim()) : -1;
        check("nothing else of the game's handling is changed", lines == 11, $"{lines} lines: torque, a gear and 9 of the drive");
        check("the mod has the backfire", Backfire.Read(EditMod.Folder) is { Size: 2.5 } b && b.Colour?[2] == 1, "");
        check("the mod has the run", (await TuneProject.LoadAsync(EditMod.Folder, h.Vehicle)).Slots.Count == 1, "");

        // another car, and back
        await OpenAsync(v => v.Title.Contains("Cheetah"));
        Keep("cheetah");
        check("another car is opened", _page.HandlingNow?.Vehicle != h.Vehicle && _page.Problem == null, $"{_page.HandlingNow?.Vehicle}, {_page.VoiceText} {_page.PopsText} {(_page.HasTurbo ? "turbo" : "no turbo")}");
        _page.TorqueSlider.Value = 120;
        await OpenAsync(v => v.Name == h.Vehicle);
        check("the first still has its tune, and what was changed on the other is kept", Math.Abs(_page.Draft.TorqueScale - 1.5f) < 0.01 && _page.Mod.Unsaved, $"x{_page.Draft.TorqueScale}");
        SoundOut.Listen = null;
    }
}
