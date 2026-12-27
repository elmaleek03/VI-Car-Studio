using System.Diagnostics;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using GTA6TechStudio.Models;
using GTA6TechStudio.Scene;
using GTA6TechStudio.Services;

namespace GTA6TechStudio.Views;

/// <summary>
/// A dyno for the game's cars, as in the Windows app: the car on the rollers (<see cref="DynoStage"/>), a run with its sound and its sheet, sliders for the
/// torque and the gearing, the upgrades the game offers it, and kept runs to compare with. What is changed goes into the mod's copy of the handling.
/// </summary>
public sealed partial class CarTuningPage : PageBase
{
    private readonly CarList _cars = new();
    private readonly CarModelBox _model = new();
    private readonly ModelView _view = new() { Counts = false };
    private readonly DynoStage _stage = new();
    private readonly DynoChart _chart = new();
    private readonly DynoGauge _gauge = new();
    private readonly TextBlock _liveTitle = Ui.Text(size: 12, muted: true), _livePower = Figure("#64BEFF"), _liveTorque = Figure("#FFAA50"), _powerAt = Ui.Text(size: 12, muted: true), _torqueAt = Ui.Text(size: 12, muted: true);
    private readonly Border _liveBox;
    private readonly WrapPanel _runBar;
    private readonly Button _runButton, _keepButton, _stockButton;
    private readonly ComboBox _gears = new();
    private readonly Slider _volume = new() { Minimum = 0, Maximum = 100, Value = 70, Width = 90, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _shared = Ui.Text(size: 12, muted: true), _noRuns = Ui.Text("None yet. Do a run, then press Keep run.", 12, muted: true);
    private readonly SliderBox _torque = new("Torque", 50, 200, 1, 100), _final = new("Final drive", 1.5, 7, 0.01, 3.5);
    private readonly PickBox _drive = new("Drive", "The wheels the engine drives");
    private readonly SliderBox _front = new("Power to the front", 5, 95, 1, 30);
    private readonly StackPanel _ratioPanel = Ui.Column(2), _upgradePanel = Ui.Column(8), _slotPanel = Ui.Column(4);
    private readonly List<SliderBox> _ratios = new();
    private readonly Border _upgradeCard;
    private readonly TabControl _tabs;
    private readonly DispatcherTimer _timer;

    internal ModBar Mod { get; }

    private VehicleInfo? _vehicle;
    private VehicleHandling? _handling;
    private List<UpgradeSlot> _upgrades = new();
    private TuneProject? _project;
    private TuneDraft _draft = new();
    /// <summary>The run on the sheet (the one being made, or the last one), its tune until it is kept, and how long it pulled.</summary>
    private List<DynoPoint> _live = new();
    private TuneDraft? _liveDraft;
    private float? _liveSeconds;
    /// <summary>The kept run it is compared with.</summary>
    private TuneSlot? _ghost;
    /// <summary>The tyres' radius on the vehicle's model, in metres; null until it has loaded.</summary>
    private float? _tyre;
    private DynoRun? _run;
    private readonly Stopwatch _clock = new();
    private double _last, _still;
    private bool _filling, _slotsChanged;
    /// <summary>The engine or gearbox is shared with other vehicles, so it can't be changed here.</summary>
    private bool _engineLocked, _gearsLocked, _driveLocked;
    private string? _problem, _listedOf;
    /// <summary>The vehicle whose handling, upgrades and model have all been read.</summary>
    private string? _opened;
    private int _shows;
    /// <summary>Other vehicles' changes not saved yet: their handling drafts, and their runs.</summary>
    private readonly Dictionary<string, (VehicleHandling Handling, TuneDraft Draft)> _drafts = new();
    private readonly Dictionary<string, TuneProject> _projects = new();

    private static TextBlock Figure(string colour) => new() { FontSize = 26, FontWeight = FontWeight.SemiBold, Text = "0", Foreground = Brush.Parse(colour) };

    public CarTuningPage()
    {
        Mod = new ModBar(typeof(CarTuningPage), "Car Tuning Shop", SaveAsync, ReloadAsync);
        _cars.Picked += v => _ = Ui.Try("Car Tuning Shop", async () => { Stash(); _cars.Show(v); await OwnModAsync(v); await OpenVehicleAsync(v); });
        _model.Picked += () => _ = Ui.Try("Model", async () =>
        {
            if (_vehicle is not { } vehicle) return;
            Stash();
            if (await OwnModAsync(vehicle)) await OpenVehicleAsync(vehicle); else await ShowVehicleAsync(vehicle);
        });

        _runButton = Ui.Button("Start run", RunOrStop, accent: true);
        _runButton.MinWidth = 100;
        _keepButton = Ui.Button("Keep run", KeepRun);
        ToolTip.SetTip(_keepButton, "Keeps this run and its settings, to compare others with");
        ToolTip.SetTip(_gears, "The gear to pull in");
        ToolTip.SetTip(_volume, "Volume, only here in the app");
        _volume.PropertyChanged += (_, e) => { if (e.Property == Slider.ValueProperty) SetVolume(); };
        SliderBox.Low(_volume);
        _runBar = Ui.Wrap(_runButton, _gears, new Border { Background = Brush.Parse("#CC121418"), CornerRadius = new CornerRadius(5), Height = 32, Padding = new Thickness(10, 0), Child = _volume }, _keepButton);
        (_runBar.VerticalAlignment, _runBar.HorizontalAlignment, _runBar.Margin) = (VerticalAlignment.Bottom, HorizontalAlignment.Left, new Thickness(12, 0, 0, 4));
        static StackPanel Value(TextBlock number, string unit, TextBlock at) => Ui.Column(0, Ui.Row(number, new TextBlock { Text = unit, Foreground = number.Foreground, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 6) }).With(r => r.Spacing = 5), at);
        _liveBox = new Border
        {
            Background = Brush.Parse("#CC121418"), CornerRadius = new CornerRadius(8), Padding = new Thickness(12, 7, 12, 8), Margin = new Thickness(10), IsHitTestVisible = false,
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
            Child = Ui.Column(2, _liveTitle, Ui.Row(Value(_livePower, "hp", _powerAt), Value(_liveTorque, "N·m", _torqueAt)).With(r => r.Spacing = 14))
        };
        (_gauge.HorizontalAlignment, _gauge.VerticalAlignment, _gauge.Margin) = (HorizontalAlignment.Right, VerticalAlignment.Top, new Thickness(0, 10, 10, 0));
        _view.Paint = _stage.Paint;
        var middle = Ui.Rows("3*,10,2*", new Panel { Children = { _view, _liveBox, _gauge, _runBar } }, new Panel(), Ui.Card(_chart).With(c => c.Padding = new Thickness(6)));

        _stockButton = Ui.Button("Reset", Stock);
        ToolTip.SetTip(_stockButton, "The game's numbers");
        _torque.Changed += () => Tuned(d => d with { TorqueScale = (float)(_torque.Value / 100) });
        _final.Changed += () => Tuned(d => d with { FinalDrive = (float)_final.Value });
        _drive.Picked += () => { Tuned(d => d with { Drive = (DriveKind)Math.Max(_drive.At, 0) }); ShowFront(); };
        _front.Changed += () => Tuned(d => d with { FrontShare = (float)(_front.Value / 100) });
        ToolTip.SetTip(_front, "How much of the engine's power the front wheels get; the rear ones get the rest");
        _upgradeCard = Section("Upgrades to try", null, null, Ui.Text("The game's own, to see what they would do. They aren't put into the mod.", 12, muted: true), _upgradePanel);
        var power = Ui.Column(10, Section("Tune", null, _stockButton, _shared, _drive, _front, _torque, _final, _ratioPanel), _upgradeCard, Section("Kept runs", null, null, _noRuns, _slotPanel));
        TabItem Tab(string name, Control content) => new() { Header = Ui.Text(name, 15), MinHeight = 36, Padding = new Thickness(6, 0), Content = new ScrollViewer { Content = content.With(c => c.Margin = new Thickness(0, 6, 12, 0)) } };
        _tabs = new TabControl { Padding = new Thickness(0), ItemsSource = new[] { Tab("Performance", power), Tab("Sound and backfire", MakeSound()) } };

        var left = Ui.Rows("*,Auto", _cars, _model.With(m => m.Margin = new Thickness(0, 10, 0, 0)));
        Content = Ui.Rows("Auto,Auto,*", Ui.Title("Car Tuning Shop"), Mod.With(m => m.Margin = new Thickness(0, 10, 0, 12)), Ui.Columns("190,12,*,12,310", left, new Panel(), middle, new Panel(), _tabs)).With(g => g.Margin = new Thickness(28, 22));

        _timer = new DispatcherTimer(TimeSpan.FromMilliseconds(12), DispatcherPriority.Render, (_, _) => Tick());
        _timer.Stop();
        DetachedFromVisualTree += (_, _) => { Quiet(); QuietPops(); _timer.Stop(); };
        FillTune();
        Hint("Choose a car");
        UpdateButtons();
    }

    /// <summary>A card with a heading, what it is about, and a button at its right.</summary>
    private static Border Section(string title, string? about, Control? button, params Control[] items)
    {
        var head = Ui.Columns("*,Auto", Ui.Column(0, Ui.Text(title, bold: true), Ui.Text(about ?? "", 12, muted: true).With(t => t.IsVisible = about != null)), button ?? new Panel());
        return Ui.Card(Ui.Column(8, items.Prepend(head).ToArray())).With(c => c.Padding = new Thickness(12));
    }

    internal CarList Cars => _cars;
    internal ModelView View => _view;
    internal DynoStage Stage => _stage;
    internal DynoChart Chart => _chart;
    internal string? Opened => _opened;
    internal VehicleHandling? HandlingNow => _handling;
    internal TuneDraft Draft => _draft;
    internal IReadOnlyList<DynoPoint> Live => _live;
    internal DynoRun? Run => _run;
    internal string Said => $"{_liveTitle.Text}: {_livePower.Text} hp {_powerAt.Text}, {_liveTorque.Text} N·m {_torqueAt.Text}";
    internal SliderBox TorqueSlider => _torque;
    internal PickBox DriveBox => _drive;
    internal SliderBox FrontSlider => _front;
    internal IReadOnlyList<SliderBox> Ratios => _ratios;
    internal TabControl Tabs => _tabs;
    internal string? Problem => _problem;
    internal string SharedText => _shared.Text ?? "";
    internal TuneProject? Project => _project;
    internal IEnumerable<PickBox> UpgradeBoxes => _upgradePanel.Children.OfType<PickBox>();

    public override string? Unsaved => Mod.Unsaved ? "Car Tuning Shop" : null;

    public override async Task ShownAsync()
    {
        if (!App.Settings.GameFolderValid) { Hint("Set up the game first (Game Setup)."); return; }
        _ = LoadFlamePicturesAsync();
        if (!Mod.Unsaved) ReadBackfire();
        if (_listedOf != App.Settings.GameFolder)
        {
            await _cars.ReadAsync(v => v.IsCar);
            _listedOf = App.Settings.GameFolder;
        }
        // the vehicle open in the other vehicle tools; what is changed on this one is kept (Stash)
        if (ConvertedCars.Vehicle is { } name && name != _vehicle?.Name && _run == null && _cars.All.FirstOrDefault(v => v.Name == name) is { } vehicle)
        {
            Stash();
            _cars.Show(vehicle);
            await OwnModAsync(vehicle);
            await OpenVehicleAsync(vehicle);
        }
        // a car may have been saved since
        else if (_vehicle is { } same && _run == null) await ShowVehicleAsync(same);
    }

    /// <summary>
    /// A converted car is tuned in its own mod; not while the open mod has changes that aren't saved.
    /// Returns whether the mod was switched, and the vehicle has to be opened (again).
    /// </summary>
    private async Task<bool> OwnModAsync(VehicleInfo vehicle)
    {
        if (Mod.Unsaved || _drafts.Count > 0 || _projects.Count > 0) return false;
        if (ConvertedCars.Shown(vehicle.Name, await ConvertedCars.OfAsync(vehicle)) is not { } car || car.Name == EditMod.Name) return false;
        _vehicle = null;   // so that the switch reads nothing twice
        await Mod.SwitchToAsync(car.Name);
        return true;
    }

    /// <summary>Whether the sliders differ from what the mod has saved for the vehicle.</summary>
    private bool HandlingChanged => _handling != null && _draft.Fits(_handling) && !_draft.Values(_handling).Same(_handling.Values);

    /// <summary>Keeps what is changed on the vehicle shown until the mod is saved.</summary>
    private void Stash()
    {
        if (_vehicle == null) return;
        if (_handling is { } h && HandlingChanged) _drafts[_vehicle.Name] = (h, _draft); else _drafts.Remove(_vehicle.Name);
        if (_slotsChanged && _project != null) _projects[_vehicle.Name] = _project;
    }

    private async Task OpenVehicleAsync(VehicleInfo vehicle)
    {
        Quiet();
        _vehicle = vehicle;
        ConvertedCars.Vehicle = vehicle.Name;
        (_opened, _live, _liveDraft, _liveSeconds, _problem, _ghost, _handling, _tyre) = (null, new(), null, null, null, null, null, null);
        _engineLocked = _gearsLocked = _driveLocked = false;
        _upgrades = new();
        Hint($"Loading {vehicle.Title}…", true);
        _slotsChanged = _projects.TryGetValue(vehicle.Name, out var kept);
        _project = kept ?? await TuneProject.LoadAsync(EditMod.Folder, vehicle.Name);
        string? problem = null;
        VehicleHandling? handling = null;
        List<UpgradeSlot> upgrades = new();
        try { handling = await Handling.OfAsync(vehicle.Name); }
        catch (Exception ex) { problem = ex.Message; App.Log($"tuning: handling of {vehicle.Name}: {ex}"); }
        try { upgrades = await Handling.UpgradesAsync(vehicle.Name); }
        catch (Exception ex) { App.Log($"tuning: upgrades of {vehicle.Name}: {ex}"); }
        if (_vehicle?.Name != vehicle.Name) return;
        (_handling, _upgrades) = (handling, upgrades);
        _draft = _handling == null ? new TuneDraft()
            : _drafts.TryGetValue(vehicle.Name, out var draft) && draft.Draft.Fits(_handling) ? draft.Draft : TuneDraft.Of(_handling);
        _shared.Text = _handling == null ? "" : await SharedTextAsync(_handling);
        if (_vehicle?.Name != vehicle.Name) return;
        _shared.IsVisible = _shared.Text.Length > 0;
        FillControls();
        FillUpgrades();
        FillSlots();
        FillGears();
        UpdateSheet();
        if (_handling == null) _problem = problem ?? $"The game has no engine data for {vehicle.Title}.";
        UpdateButtons();
        await ShowVehicleAsync(vehicle);
        if (_vehicle?.Name == vehicle.Name) _opened = vehicle.Name;
    }

    /// <summary>
    /// Says which blocks other vehicles share, and locks them: one taken from a parent entry, and one of this vehicle's own entry that other
    /// vehicles' entries take from it. A change to either would change those vehicles too.
    /// </summary>
    private async Task<string> SharedTextAsync(VehicleHandling h)
    {
        var lines = new List<string>();
        if (h.NewCar != null) lines.Add($"Tunes your new car {h.NewCar} only.");
        var names = (await Vehicles.AllAsync()).Select(v => v.Name).ToList();
        async Task<bool> Say(string what, Task<List<string>> sharing, uint? from)
        {
            // a new car's own numbers are nobody else's; only what its donor takes from another entry is still shared
            if (from == null && h.NewCar != null) return false;
            var others = await sharing;
            if (from == null && others.Count == 0) return false;
            string list = $"{string.Join(", ", others.Take(4))}{(others.Count > 4 ? $" and {others.Count - 4} more" : "")}";
            lines.Add($"{what} shared with {(others.Count == 0 ? "other vehicles" : list)}: locked.");
            return true;
        }
        _engineLocked = await Say("Engine", Handling.SharingAsync(h.Vehicle, names, true), h.EngineFrom);
        _gearsLocked = await Say("Gearbox", Handling.SharingAsync(h.Vehicle, names, false), h.GearsFrom);
        if (h.Game.Drive != null) _driveLocked = await Say("Drive", Handling.SharingDriveAsync(h.Vehicle, names), h.DriveFrom);
        return string.Join("\n", lines);
    }

    /// <summary>Puts the draft into the sliders.</summary>
    private void FillControls()
    {
        _filling = true;
        var h = _handling;
        _torque.IsEnabled = h != null && !_engineLocked;
        _final.IsEnabled = h != null && !_gearsLocked;
        _torque.Value = _draft.TorqueScale * 100;
        if (h != null)
        {
            _final.Maximum = Math.Max(7, Math.Ceiling(Math.Max(_draft.FinalDrive, h.Game.FinalDrive) * 1.5));
            _final.Value = _draft.FinalDrive;
        }
        _drive.IsVisible = h?.Game.Drive != null;
        _drive.IsEnabled = _front.IsEnabled = !_driveLocked;
        var kinds = new[] { DriveKind.Front, DriveKind.Rear, DriveKind.All }.Select(DriveNumbers.Name);
        _drive.Fill(kinds.Prepend(h?.Game.Drive is { } own ? $"The game's own ({DriveNumbers.Name(own.Kind)}{(own.Kind == DriveKind.All ? $", {own.Front:P0} front" : "")})" : "").ToList(), (int)_draft.Drive);
        _front.Value = Math.Round(_draft.FrontShare * 100);
        ShowFront();
        _ratioPanel.Children.Clear();
        _ratios.Clear();
        for (int i = 0; i < _draft.Ratios.Length; i++)
        {
            int gear = i;
            var slider = new SliderBox("", 0.3, Math.Max(6, Math.Ceiling(Math.Max(_draft.Ratios[i], h?.Game.Ratios[i] ?? 0) * 1.6)), 0.01, _draft.Ratios[i]) { IsEnabled = h != null && !_gearsLocked };
            slider.Changed += () => Tuned(d => d with { Ratios = d.Ratios.Select((r, k) => k == gear ? (float)slider.Value : r).ToArray() });
            _ratios.Add(slider);
            _ratioPanel.Children.Add(slider);
        }
        _filling = false;
        UpdateHeaders();
    }

    private void ShowFront() => _front.IsVisible = _drive.IsVisible && _draft.Drive == DriveKind.All;

    private void UpdateHeaders()
    {
        _front.Head = $"Power: {_front.Value:0} % front · {100 - _front.Value:0} % rear";
        static string N(double v) => v.ToString("0.00", CultureInfo.CurrentCulture);
        if (_handling is not { } h) { (_torque.Head, _final.Head) = ("Torque", "Final drive"); return; }
        _torque.Head = $"Torque: {_draft.TorqueScale * 100:0} % · {h.Game.PeakTorque * _draft.TorqueScale:0} N·m";
        _final.Head = $"Final drive: {N(_draft.FinalDrive)}";
        var speeds = _tyre is { } tyre ? DynoCurves.GearSpeeds(h, _draft, tyre) : null;
        for (int i = 0; i < _ratios.Count && i < h.Game.Ratios.Length; i++)
            _ratios[i].Head = $"Gear {i + 1}: {N(_draft.Ratios[i])}" + (speeds != null ? $" · {speeds[i]:0} km/h" : "");
    }

    private void Tuned(Func<TuneDraft, TuneDraft> to)
    {
        if (_filling || _handling == null) return;
        _draft = to(_draft);
        UpdateHeaders();
        UpdateButtons();
    }

    internal void Stock()
    {
        if (_handling is not { } h) return;
        _draft = _draft with { Drive = DriveKind.Own, TorqueScale = 1, FinalDrive = h.Game.FinalDrive, Ratios = h.Game.Ratios.ToArray() };
        FillControls();
        UpdateButtons();
    }

    private void FillUpgrades()
    {
        _upgradePanel.Children.Clear();
        _upgradeCard.IsVisible = _upgrades.Count > 0;
        foreach (var slot in _upgrades)
        {
            var box = new PickBox(slot.Name);
            box.Fill(slot.Levels.Select(l => l.Modifiers.Count == 0 ? l.Name : $"{l.Name} · {l.Effect}").Prepend("Stock").ToList(),
                _draft.Upgrades.TryGetValue(slot.Kind, out int at) && at >= 0 && at < slot.Levels.Count ? at + 1 : 0);
            box.Picked += () =>
            {
                var upgrades = new Dictionary<string, int>(_draft.Upgrades);
                if (box.At <= 0) upgrades.Remove(slot.Kind); else upgrades[slot.Kind] = box.At - 1;
                int was = ExhaustLevel;
                _draft = _draft with { Upgrades = upgrades };
                if (was != ExhaustLevel) ReloadVoice();
                UpdateButtons();
            };
            _upgradePanel.Children.Add(box);
        }
    }

    // ---- the run ----

    private void Hint(string? text, bool busy = false)
    {
        _view.Say(text ?? _view.Problem ?? "", busy);
        _runBar.IsVisible = _liveBox.IsVisible = _gauge.IsVisible = text == null && _handling != null;
    }

    /// <summary>The car as it would go on the rollers now; null while its handling isn't known.</summary>
    private DynoCar? CarNow()
    {
        if (_handling is not { } h || !_draft.Fits(h) || h.Values.Curve.Length < 2 || DynoCurves.Range(h.Values.Curve).To <= 0) return null;
        float tyre = _tyre ?? 0.33f;
        var stock = new DynoCar(h.Game.Curve, h.Game.PeakTorque, h.Game.FinalDrive, h.Game.Ratios, tyre, 0);
        return new(h.Values.Curve, DynoCurves.PeakTorque(h, _draft, DynoCurves.Fitted(_draft, _upgrades).ToList()), _draft.FinalDrive, _draft.Ratios, tyre, DynoCar.LoadFor(stock));
    }

    private void FillGears()
    {
        _gears.ItemsSource = _draft.Ratios.Select((_, i) => $"Pull in gear {i + 1}").ToList();
        if (_draft.Ratios.Length > 0) _gears.SelectedIndex = DynoCar.PullGear(_handling?.Game.Ratios ?? _draft.Ratios);
    }

    internal void RunOrStop()
    {
        if (_run is { Running: true } going && going.Phase != DynoPhase.SpinDown) going.Stop();
        else StartRun();
    }

    private void StartRun()
    {
        if (CarNow() is not { } car || _stage.Scene == null) return;
        Quiet();
        _run = new DynoRun(car, Math.Max(_gears.SelectedIndex, 0));
        (_live, _liveDraft, _liveSeconds) = (_run.Points, _draft, null);
        _synth = Synth(car, car.Idle);
        _player = new EnginePlayer(_synth);
        _run.Start();
        (_armed, _popsLeft) = (false, 0);
        _still = 0;
        Go();
        UpdateSheet();
        UpdateButtons();
    }

    /// <summary>Starts the clock everything that moves goes by.</summary>
    private void Go()
    {
        if (_timer.IsEnabled) return;
        _clock.Restart();
        _last = _quietFor = 0;
        _timer.Start();
    }

    /// <summary>Ends the run at once, with its sound.</summary>
    private void Quiet()
    {
        _player?.Dispose();
        (_player, _synth, _run) = (null, null, null);
    }

    private void Tick()
    {
        double now = _clock.Elapsed.TotalSeconds;
        float dt = (float)Math.Clamp(now - _last, 0, 0.25);
        _last = now;
        if (_run is { } run) Moment(run, dt);
        Flames(Math.Min(dt, 0.1f));
        _stage.Moved();
        _view.Redraw();
        if (_run == null && !Flaming) _timer.Stop();
    }

    private void Moment(DynoRun run, float dt)
    {
        var (before, complete) = (run.Phase, run.Complete);
        run.Advance(dt);
        Backfires(run, dt);
        float pull = run.Torque / Math.Max(run.Car.Torque(run.Rpm), 1);
        if (_synth is { } synth) (synth.Rpm, synth.Throttle, synth.Load, synth.Speed) = (run.Rpm, run.Throttle, Math.Clamp(pull, 0, 1), run.Speed);
        _stage.Room.Move(run.Distance, run.Rpm, run.Throttle > 0.1f ? pull : -0.2f * Math.Min(run.Speed / 20, 1), run.Speed, dt, run.Car.Idle);
        _gauge.Show(run.Rpm, run.Gear, run.Speed * 3.6);
        if (run.Phase == DynoPhase.Pull)
        {
            _chart.InvalidateVisual();
            Show(run.Horsepower, run.Torque);
        }
        if (run.Complete && !complete) { _liveSeconds = run.PullSeconds; _chart.InvalidateVisual(); }
        if (run.Phase != before) { Figures(); UpdateButtons(); }
        // at rest again the engine idles a moment, then it is switched off
        if (run.Running || (_still += dt) < 1.5) return;
        Quiet();
        _stage.Room.Move(0, 0, 0, 0, 0, 1);
        _gauge.Show(0, 0, 0);
        Figures();
        UpdateButtons();
    }

    private void Show(float power, float torque) => (_livePower.Text, _liveTorque.Text) = ($"{Math.Max(power, 0):0}", $"{Math.Max(torque, 0):0}");

    /// <summary>The run's figures once its pull is over, with the difference from the kept run it is compared with.</summary>
    private void Figures()
    {
        var phase = _run?.Phase ?? DynoPhase.Idle;
        bool done = _live.Count > 1 && phase is DynoPhase.SpinDown or DynoPhase.Idle && _live.Count > 1;
        _liveTitle.Text = phase switch
        {
            DynoPhase.Launch or DynoPhase.Shift or DynoPhase.Settle => "Getting up to speed",
            DynoPhase.Pull => "Full throttle",
            _ => !done ? "Ready" : _liveSeconds is { } s ? $"Pulled in {s:0.0} s" : "Stopped early",
        };
        _powerAt.Text = _torqueAt.Text = "";
        if (!done) { if (phase != DynoPhase.Pull) Show(0, 0); return; }
        var (power, torque) = (_live.MaxBy(p => p.Horsepower)!, _live.MaxBy(p => p.Torque)!);
        Show(power.Horsepower, torque.Torque);
        static string Than(float now, float? then) => then is { } t && MathF.Round(now) - MathF.Round(t) is var d && d != 0 ? $" ({(d > 0 ? "+" : "−")}{MathF.Abs(d):0})" : "";
        static string At(float rpm) => $"at {MathF.Round(rpm / 10) * 10:0} rpm";
        _powerAt.Text = At(power.Rpm) + Than(power.Horsepower, _ghost?.Pull.Max(p => p.Horsepower));
        _torqueAt.Text = At(torque.Rpm) + Than(torque.Torque, _ghost?.Pull.Max(p => p.Torque));
    }

    /// <summary>The sheet for the car as it is tuned now, with the last run and the one it is compared with.</summary>
    private void UpdateSheet()
    {
        if (CarNow() is { } car)
        {
            var likely = DynoCurves.Sample(_handling!, _draft, DynoCurves.Fitted(_draft, _upgrades).ToList());
            _chart.Range(car.Redline, likely.Count == 0 ? 100 : likely.Max(p => Math.Max(p.Horsepower, p.Torque)));
            _gauge.Range(car.Redline);
        }
        _chart.Show(_live, _ghost?.Pull, _ghost?.Name ?? "");
        Figures();
    }

    // ---- kept runs ----

    private void FillSlots()
    {
        _slotPanel.Children.Clear();
        var slots = _project?.Slots ?? new();
        _noRuns.IsVisible = slots.Count == 0;
        foreach (var slot in slots)
        {
            var use = Ui.Button("Use", () => Use(slot));
            ToolTip.SetTip(use, "Puts its settings back into the sliders");
            var figures = slot.Pull.Count == 0 ? "" : $"{slot.Pull.Max(p => p.Horsepower):0} hp · {slot.Pull.Max(p => p.Torque):0} N·m";
            var row = new Border
            {
                CornerRadius = new CornerRadius(5), Padding = new Thickness(8, 5), Background = slot.Name == _ghost?.Name ? Brush.Parse("#50F58268") : Brush.Parse("#10FFFFFF"), Cursor = new Cursor(StandardCursorType.Hand),
                Child = Ui.Columns("*,Auto", Ui.Column(0, Ui.Text(slot.Name), Ui.Text(figures, 12, muted: true)), Ui.Row(use, Ui.Button("Delete", () => Delete(slot))).With(r => r.Spacing = 4))
            };
            ToolTip.SetTip(row, "Compares with it; again: with none");
            row.PointerPressed += (_, _) => Compare(slot.Name == _ghost?.Name ? null : slot);
            _slotPanel.Children.Add(row);
        }
    }

    internal void Compare(TuneSlot? slot)
    {
        _ghost = slot is { Pull.Count: > 1 } ? slot : null;
        FillSlots();
        UpdateSheet();
    }

    /// <summary>Puts a kept run's settings back into the sliders.</summary>
    internal void Use(TuneSlot slot)
    {
        if (_handling == null || !slot.Draft.Fits(_handling)) { Mod.Say(Severity.Info, "Its settings don't fit this car"); return; }
        _draft = slot.Draft;
        FillControls();
        FillUpgrades();
        Compare(slot);
        UpdateButtons();
    }

    private void Delete(TuneSlot slot)
    {
        _project!.Slots.Remove(slot);
        _slotsChanged = true;
        Compare(_ghost?.Name == slot.Name ? null : _ghost);
        UpdateButtons();
    }

    internal void KeepRun()
    {
        if (_project == null || _vehicle == null || _liveDraft == null || _live.Count < 2) return;
        int n = 1;
        while (_project.Slots.Any(s => s.Name == $"Run {n}")) n++;
        _project.Slots.Add(new TuneSlot($"Run {n}", _liveDraft, _live.ToList()));
        _liveDraft = null;   // kept once
        _slotsChanged = true;
        FillSlots();
        UpdateButtons();
    }

    // ---- the mod ----

    private async Task SaveAsync()
    {
        Stash();
        if (_drafts.Count > 0)
        {
            await Handling.SaveAsync(_drafts.Select(d => (d.Key, (HandlingValues?)d.Value.Draft.Values(d.Value.Handling))).ToList());
            _drafts.Clear();
            if (_vehicle != null) _handling = await Handling.OfAsync(_vehicle.Name);
        }
        foreach (var (vehicle, project) in _projects) await new TuneProject { Vehicle = vehicle, Slots = project.Slots.ToList() }.SaveAsync(EditMod.Folder);
        _projects.Clear();
        _slotsChanged = false;
        if (BackfireChanged)
        {
            await Backfire.SaveAsync(EditMod.Folder, _bf);
            _bfSaved = _bf = Backfire.Read(EditMod.Folder);
        }
        if (TunesChanged) await SaveTunesAsync();
        UpdateButtons();
    }

    /// <summary>Another mod is open: what was unsaved is dropped (the mod bar saved it first if asked).</summary>
    private async Task ReloadAsync()
    {
        _drafts.Clear();
        _projects.Clear();
        _slotsChanged = false;
        _tunes.Clear();
        if (App.Settings.GameFolderValid) ReadBackfire();
        if (_vehicle != null) await OpenVehicleAsync(_vehicle);
    }

    private void UpdateButtons()
    {
        if (Mod == null) return;
        var phase = _run?.Phase ?? DynoPhase.Idle;
        bool going = phase is not (DynoPhase.Idle or DynoPhase.SpinDown);
        _runButton.Content = going ? "Stop" : _live.Count > 1 ? "Run again" : "Start run";
        _runButton.IsEnabled = _stage.Scene != null && CarNow() != null;
        _gears.IsEnabled = !going;
        _keepButton.IsVisible = !going && _live.Count > 1 && _liveDraft != null;
        _stockButton.IsEnabled = _handling is { } h && (!_engineLocked || !_gearsLocked || !_driveLocked) && _draft.Fits(h) && !_draft.Values(h).Same(h.Game);
        Mod.Unsaved = HandlingChanged || _slotsChanged || BackfireChanged || TunesChanged || _drafts.Keys.Any(k => k != _vehicle?.Name) || _projects.Keys.Any(k => k != _vehicle?.Name);
    }

    // ---- the car on the rollers ----

    private async Task ShowVehicleAsync(VehicleInfo vehicle)
    {
        int show = ++_shows;
        Hint($"Loading {vehicle.Title}…", true);
        try
        {
            var car = await _model.ShowAsync(vehicle);
            if (show != _shows) return;
            if (car != null) Hint($"Loading {car.Name}…", true);
            (_car, _carPops) = (car, null);
            _ = LoadVoiceAsync(show, vehicle, car);
            _ = LoadPopsAsync();
            _ = LoadTuneAsync(vehicle);
            var scene = await Vehicles.SceneAsync(vehicle, null, car, await CarLook.OfAsync(vehicle, car));
            if (show != _shows || _vehicle?.Name != vehicle.Name) return;
            var view = await Task.Run(() => SceneBuilder.Build(GltfDocument.Load(scene.Glb)));
            if (show != _shows || _vehicle?.Name != vehicle.Name) return;
            Quiet();
            var stage = await Task.Run(() => _stage.Show(view, car != null, scene.Lights));
            if (show != _shows || _vehicle?.Name != vehicle.Name) return;
            ShowBackfire(false);
            _gauge.Show(0, 0, 0);
            _tyre = _stage.Room.Tyre;
            _view.ShowNow(stage, fit: true);
            UpdateHeaders();
            UpdateSheet();
            Hint(_problem);
        }
        catch (Exception ex)
        {
            App.Log($"tuning preview {vehicle.Name}: {ex}");
            if (show != _shows) return;
            Hint(ex.Message.Split('\n')[0]);
        }
        UpdateButtons();
    }
}
