using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using GTA6TechStudio.Models;
using GTA6TechStudio.Services;

namespace GTA6TechStudio.Views;

// What the car is heard with: its engine, its turbo and the backfire of every car.
public sealed partial class CarTuningPage
{
    private static readonly (string Name, EngineVoice? Voice)[] Voices =
    {
        ("The car's own", null), ("Three cylinders, turbo", new(3, true, false, true)), ("Four cylinders", new(4, false, false, true)), ("Four cylinders, turbo", new(4, true, false, true)),
        ("Five cylinders, turbo", new(5, true, false, true)), ("Straight six", new(6, false, false, true)), ("Straight six, turbo", new(6, true, false, true)),
        ("V6", new(6, false, false, true, true)), ("V6, turbo", new(6, true, false, true, true)), ("V8", new(8, false, false, true)), ("V8, turbo", new(8, true, false, true)),
        ("V10", new(10, false, false, true)), ("V12", new(12, false, false, true)), ("V12, turbo", new(12, true, false, true)), ("W16, turbo", new(16, true, false, true)), ("Diesel", new(6, true, true, false)),
    };

    private static readonly (string Name, string? Hex)[] FlameColours =
    {
        ("The game's orange", null), ("Blue", "1A66FF"), ("Green", "28FF50"), ("Purple", "9628FF"), ("Pink", "FF28C8"), ("Red", "FF1E14"), ("White", "EBF0FF")
    };

    private readonly TextBlock _voiceNote = Ui.Text("Choose a car"), _popsNote = Ui.Text(size: 12, muted: true), _silent = Ui.Text(size: 12, muted: true);
    private readonly PickBox _voiceBox = new("Play another engine, only here");
    private Button _forzaButton = null!, _turboReset = null!, _backfireReset = null!, _fireButton = null!;
    private EngineSource? _synth;
    /// <summary>The recordings of the car shown; null: not read yet, or it has none.</summary>
    private EngineRecordings? _recordings;
    /// <summary>An engine of Forza that was picked to be heard instead of the car's own, until another car is shown.</summary>
    private EngineRecordings? _forza;
    private EnginePlayer? _player;
    private int _voiceLoads;
    /// <summary>The saved conversion that is shown, if it is one.</summary>
    private SavedPartsMod? _car;

    private StackPanel MakeSound()
    {
        _voiceBox.Fill(Voices.Select(v => v.Name).ToList(), 0);
        _voiceBox.Picked += ChangeVoice;
        _forzaButton = Ui.Button("Forza Horizon 6 engine…", ForzaAsync);
        _forzaButton.HorizontalAlignment = HorizontalAlignment.Stretch;
        ToolTip.SetTip(_forzaButton, "Hear any engine of your Forza Horizon 6, and put it on a converted car");
        _silent.IsVisible = false;
        var engine = Section("Engine sound", "This car", null, _voiceNote, _silent, _forzaButton, _cams, _voiceBox);
        _cams.Changed += SetTune;
        ToolTip.SetTip(_cams, "The choppy idle of a V8 with big cams, for an engine sound from Forza");

        _turboReset = Ui.Button("Reset", ResetTurbo);
        ToolTip.SetTip(_turboReset, "The game's own turbo");
        _turbo.Changed += SetTune;
        _whistleBox.Picked += SetTune;
        _valveBox.Picked += SetTune;
        _turboClear.IsCheckedChanged += (_, _) => SetTune();
        ToolTip.SetTip(_turboClear, "The game's turbos are drowned out by the engine");
        _turboCard = Section("Turbo", "This car", _turboReset, _turbo, _whistleBox, _valveBox, _turboClear, Ui.Text("The dyno plays Forza's turbos, not the game's.", 12, muted: true));

        _backfireReset = Ui.Button("Reset", ResetBackfire);
        ToolTip.SetTip(_backfireReset, "The game's own backfire");
        var swatches = new WrapPanel();
        foreach (var (name, hex) in FlameColours)
        {
            var b = Ui.Button("", () => SetBackfire(_bf with { Colour = hex == null ? null : Fraction(hex) }));
            (b.Padding, b.Margin, b.CornerRadius, b.BorderThickness) = (new Thickness(2), new Thickness(0, 0, 4, 0), new CornerRadius(15), new Thickness(2));
            b.Content = new Border { Width = 20, Height = 20, CornerRadius = new CornerRadius(10), Background = Brush.Parse("#" + (hex ?? Hex(Backfire.GameOrange))) };
            ToolTip.SetTip(b, name);
            _swatches.Add(b);
            swatches.Children.Add(b);
        }
        _flameColour.Changed += (hex, _) => { if (!_bfFilling) SetBackfire(_bf with { Colour = Fraction(hex) }); };
        var colours = new Flyout { Content = _flameColour.With(c => c.Width = 240) };
        var more = new Button { Content = "Other…", Padding = new Thickness(8, 4), Flyout = colours };
        colours.Opening += (_, _) => { _bfFilling = true; _flameColour.Show(Hex(_bf.Colour ?? Backfire.GameOrange)); _bfFilling = false; };
        swatches.Children.Add(more);
        _popKindBox.Fill(new[] { "Bangs and crackles", "Bangs only", "Crackles only" }, 0);
        _flameSize.Changed += () => SetBackfire(_bf with { Size = Math.Round(_flameSize.Value, 1) });
        _flameLife.Changed += () => SetBackfire(_bf with { Life = Math.Round(_flameLife.Value * 2) / 2 });
        _loud.Changed += () => SetBackfire(_bf with { Loud = Math.Round(_loud.Value) });
        _popsBox.Picked += PickPops;
        _popKindBox.Picked += () => { if (_popKindBox.At >= 0) SetBackfire(_bf with { Kind = PopKinds[_popKindBox.At] }); };
        _fireButton = Ui.Button("Backfire now", () => Fire());
        ToolTip.SetTip(_fireButton, "One backfire, as loud beside the engine as in the game");
        var backfire = Section("Backfire", "Every car in the game", _backfireReset, Ui.Text("Flame colour", 13), swatches, _flameSize, _flameLife, _popsBox, _popKindBox, _loud, _popsNote, Ui.Wrap(_fireButton, Ui.Button("See the exhaust", SeeExhaust)));
        _bfFilling = false;
        return Ui.Column(10, engine, _turboCard, backfire);
    }

    // ---- the engine ----

    private void SetVolume()
    {
        float v = (float)_volume.Value / 100;
        if (_synth != null) _synth.Volume = v;
        if (_pops != null) _pops.Volume = v;
    }

    /// <summary>The car's own recordings, or a sound made up: of the kind that was picked, or by the car when it has no recordings.</summary>
    private EngineSource Synth(DynoCar car, float rpm)
    {
        var voice = Voices[Math.Max(_voiceBox.At, 0)].Voice;
        EngineSource made = voice == null && (_forza ?? _recordings) is { } own ? new RecordedEngine(own) : new EngineSynth(voice ?? EngineVoice.Of(car.Curve, _handling!.Game.PeakTorque));
        (made.Rpm, made.Redline, made.Volume) = (rpm, car.Redline, (float)_volume.Value / 100);
        if (made is RecordedEngine { Whistle: not null } turbo && _setUp != null) turbo.Whistle = _setUp.Whistle(_turbo.Value);
        return made;
    }

    /// <summary>Another engine sound: the one that plays changes over.</summary>
    private void ChangeVoice()
    {
        if (_run is not { } run || _handling == null || _player == null) return;
        _player.Dispose();
        _synth = Synth(run.Car, run.Rpm);
        _player = new EnginePlayer(_synth);
    }

    /// <summary>The game's exhaust upgrade that is picked, 1 to 3, which has recordings of its own; 0: none.</summary>
    private int ExhaustLevel => _draft.Upgrades.TryGetValue("exhausts", out int l) ? Math.Clamp(l + 1, 0, 3) : 0;

    /// <summary>The mod's sounds were changed: the car is heard with what it has now.</summary>
    private void ReloadVoice()
    {
        if (_vehicle is { } vehicle) _ = LoadVoiceAsync(_shows, vehicle, _car);
    }

    internal string VoiceText => _voiceNote.Text ?? "";
    internal EngineRecordings? Recordings => _recordings;
    internal string PopsText => _popsNote.Text ?? "";
    internal EngineSource? Playing => _synth;

    /// <summary>Reads what the car shown is heard with in the game, with the mod of a converted car, or for one of the game's cars with the open mod.</summary>
    private async Task LoadVoiceAsync(int show, VehicleInfo vehicle, SavedPartsMod? car)
    {
        int load = ++_voiceLoads;
        _recordings = _forza = null;
        _voiceNote.Text = "Reading the car's recordings…";
        EngineRecordings? found = null;
        try { found = await Sounds.EngineAsync(vehicle.Name, car?.Folder ?? (Directory.Exists(EditMod.Folder) ? EditMod.Folder : null), ExhaustLevel); }
        catch (Exception ex) { App.Log($"tuning sound of {vehicle.Name}: {ex}"); }
        if (show != _shows || load != _voiceLoads) return;
        _recordings = found;
        _voiceNote.Text = found == null ? "This car has no recordings that can be played here, so its sound is made up."
            : found.FromMod ? $"The recordings in {car?.Name ?? EditMod.Name}." : "The game's recordings.";
        if (found != null && _voiceBox.At <= 0) ChangeVoice();
    }

    private async Task ForzaAsync()
    {
        if (_vehicle is not { } vehicle) return;
        var (show, car) = (_shows, _car);
        var choice = new EngineChoice(car is { Converted: true } ? car.Folder : null);
        if (!await choice.AskAsync() || choice.Chosen is not { } sound || show != _shows) return;
        _forzaButton.IsEnabled = false;
        var name = Path.GetFileNameWithoutExtension(sound.Engine ?? sound.Exhaust);
        _voiceNote.Text = $"Reading {name}…";
        try
        {
            var heard = await EngineSounds.HearAsync(sound);
            if (show != _shows) return;
            _forza = heard;
            _voiceBox.At = 0;
            _voiceNote.Text = heard == null ? $"{name} can't be played here." : $"Forza's {name}, only heard here.";
            ChangeVoice();
            if (!choice.OnCar || car == null || heard == null) return;
            _voiceNote.Text = $"Putting {name} on the car…";
            var said = await EngineSounds.ChangeAsync(car.Folder, vehicle.Name, car.AddOn, sound, choice.Pops);
            if (Path.GetFullPath(EditMod.Folder) == Path.GetFullPath(car.Folder))
            {
                ReadBackfire();
                _ = LoadTuneAsync(vehicle);
            }
            EditMod.Raise();
            if (show != _shows) return;
            // from here on as the game will play it
            await LoadVoiceAsync(show, vehicle, car);
            _voiceNote.Text = $"{name} is on the car now, and sounds here as in the game. {said}".TrimEnd();
        }
        catch (Exception ex)
        {
            App.Log($"tuning Forza engine: {ex}");
            if (show == _shows) _voiceNote.Text = ex.Message;
        }
        finally { _forzaButton.IsEnabled = true; }
    }

    // ---- the turbo ----

    /// <summary>A whistle or a blow-off valve in the list: one of Forza's by its name, or the game's (which has no valve).</summary>
    private sealed record Valve(string? Name, string Title) { public override string ToString() => Title; }

    private readonly SliderBox _turbo = new("Turbo volume", -24, 3, 1, 0), _cams = new("Cams", 0, 100, 10, 0);
    private readonly PickBox _whistleBox = new("Whistle", "The turbo as it spins up; one of Forza's or the game's"), _valveBox = new("Blow-off valve", "The hiss when you lift; it goes with an engine from Forza");
    private readonly CheckBox _turboClear = new() { Content = Ui.Text("Loud enough to hear over the engine") };
    private Border _turboCard = null!;
    /// <summary>What was changed and not saved, by the car's hash.</summary>
    private readonly Dictionary<string, CarTune> _tunes = new();
    /// <summary>The car on the rollers as the mod has it; null: not known, or its sound can't be set.</summary>
    private CarTune? _tuneSaved;
    private SoundSetUp? _setUp;
    private bool _tuneFilling;
    private int _tuneLoads;
    private IReadOnlyList<Valve> _valves = Array.Empty<Valve>(), _whistles = Array.Empty<Valve>();

    private bool TunesChanged => _tunes.Count > 0;
    private CarTune? TuneNow => _tuneSaved is { } s ? _tunes.GetValueOrDefault(s.Car, s) : null;
    internal SliderBox TurboSlider => _turbo;
    internal bool HasTurbo => _setUp?.Turbo != null;

    private async Task LoadTuneAsync(VehicleInfo vehicle)
    {
        int load = ++_tuneLoads;
        (_tuneSaved, _setUp) = (null, null);
        FillTune();
        try
        {
            var folder = EditMod.Folder;
            var car = EngineSounds.SoundsOf(folder, vehicle.Name);
            var edits = new SoundEdits();
            edits.Load(folder);
            var of = await Sounds.SetUpAsync(car);
            var (valves, whistles) = (await BlowOff.NamesAsync(), await BlowOff.WhistlesAsync());
            if (load != _tuneLoads) return;
            var kept = edits.Tune(car);
            // the valve is in the engine sound that came from Forza
            var engine = EngineSounds.Of(folder);
            var valve = engine == null ? null : await BlowOff.OfAsync(engine);
            if (load != _tuneLoads) return;
            static List<Valve> All(string none, IReadOnlyList<string> names, string? has) => new[] { new Valve(null, none) }.Concat(names.Append(has).OfType<string>().Distinct().Select(n => new Valve(n, BlowOff.Title(n)))).ToList();
            (_valves, _whistles) = (All("None", valves, valve), All("The game's", whistles, kept.Whistle));
            _valveBox.IsEnabled = _cams.IsEnabled = engine?.Engine != null;
            (_tuneSaved, _setUp) = (kept with { Valve = valve, Cams = engine?.Cams ?? 0 }, of);
        }
        catch (Exception ex)
        {
            // a vehicle without sounds of its own: a boat, a trailer
            if (load == _tuneLoads) App.Log($"tuning turbo of {vehicle.Name}: {ex.Message}");
        }
        if (load == _tuneLoads) FillTune();
    }

    private void FillTune()
    {
        _tuneFilling = true;
        var now = TuneNow;
        _turboCard.IsVisible = HasTurbo;
        _turbo.Value = now?.Turbo ?? 0;
        _turboClear.IsChecked = now?.Clear == true;
        _cams.Value = Math.Round((now?.Cams ?? 0) * 100);
        if (now == null) _cams.IsEnabled = false;
        _valveBox.Fill(_valves, Math.Max(0, _valves.ToList().FindIndex(v => v.Name == now?.Valve)));
        _whistleBox.Fill(_whistles, Math.Max(0, _whistles.ToList().FindIndex(v => v.Name == now?.Whistle)));
        _tuneFilling = false;
        ShowTune();
    }

    private void ShowTune()
    {
        int db = (int)_turbo.Value;
        _turbo.Head = db == 0 ? "Turbo volume: the game's" : $"Turbo volume: {db.ToString("+0;-0", CultureInfo.CurrentCulture)} dB";
        _cams.Head = _cams.Value == 0 ? "Cams: stock" : $"Cams: {_cams.Value.ToString("0", CultureInfo.CurrentCulture)}% choppy idle";
        _turboReset.IsEnabled = TuneNow is { } t && (!t.Nothing || t.Valve != null);
        UpdateButtons();
    }

    private void SetTune()
    {
        if (_tuneFilling || _tuneSaved is not { } saved || _setUp == null) return;
        var tune = saved with { Turbo = _turbo.Value == 0 ? null : _turbo.Value, Clear = _turboClear.IsChecked == true, Valve = _valves.ElementAtOrDefault(_valveBox.At)?.Name, Whistle = _whistles.ElementAtOrDefault(_whistleBox.At)?.Name, Cams = _cams.Value / 100 };
        if (tune == saved) _tunes.Remove(saved.Car); else _tunes[saved.Car] = tune;
        // heard at once on the dyno; another whistle, once it is saved
        if (_synth is RecordedEngine { Whistle: not null } playing) playing.Whistle = _setUp.Whistle(_turbo.Value);
        ShowTune();
    }

    private void ResetTurbo()
    {
        _tuneFilling = true;
        _turbo.Value = 0;
        _turboClear.IsChecked = false;
        _valveBox.At = _whistleBox.At = 0;
        _tuneFilling = false;
        SetTune();
    }

    private async Task SaveTunesAsync()
    {
        var edits = new SoundEdits();
        edits.Load(EditMod.Folder);
        foreach (var t in _tunes.Values) edits.Set(t with { Valve = null, Cams = 0 });
        await edits.SaveAsync(EditMod.Folder);
        if (_tuneSaved is { } s)
        {
            var now = _tunes.GetValueOrDefault(s.Car, s);
            if (now.Valve != s.Valve || now.Cams != s.Cams) await EngineSounds.SetUpAsync(EditMod.Folder, now.Valve, now.Cams);
            edits.Load(EditMod.Folder);
            _tuneSaved = edits.Tune(s.Car) with { Valve = now.Valve, Cams = now.Cams };
        }
        _tunes.Clear();
        FillTune();
        ReloadVoice();
    }

    // ---- the backfire ----

    private static readonly string[] PopKinds = { "both", "bangs", "crackles" };
    private readonly SliderBox _flameSize = new("Flame size", 0.5, 4, 0.1, 1), _flameLife = new("Flame lasts", 0.5, 10, 0.5, 1), _loud = new("Pops volume", -12, 12, 1, 0);
    private readonly PickBox _popsBox = new("Pops"), _popKindBox = new("On the cars with");
    private readonly ColourBox _flameColour = new(light: true);
    private readonly List<Button> _swatches = new();
    private BackfireLook _bfSaved = BackfireLook.Stock, _bf = BackfireLook.Stock;
    /// <summary>True while the controls are set from the backfire (and while the page is made), so they change nothing.</summary>
    private bool _bfFilling = true;
    private List<string?> _banks = new() { null };
    /// <summary>Which pops the car on the rollers has in the game (bangs, crackles, none); null: not known yet.</summary>
    private string? _carPops;
    /// <summary>The pops it backfires with as the backfire is set now.</summary>
    private List<PopSound> _popSet = new();
    private int _popLoads, _popsLeft;
    private PopSource? _pops;
    private EnginePlayer? _popPlayer;
    private readonly Random _random = new();
    private double _quietFor;
    /// <summary>The throttle was open since the last backfire.</summary>
    private bool _armed;
    private float _nextPop;

    private static string Hex(double[] c) => string.Concat(c.Select(v => ((int)Math.Round(v * 255)).ToString("X2")));
    private static double[] Fraction(string hex) => Enumerable.Range(0, 3).Select(i => Math.Round(int.Parse(hex.AsSpan(i * 2, 2), NumberStyles.HexNumber) / 255.0, 3)).ToArray();

    private bool BackfireChanged => !_bf.SameAs(_bfSaved);
    internal BackfireLook Backfiring => _bf;
    internal SliderBox FlameSize => _flameSize;
    internal IReadOnlyList<Button> Swatches => _swatches;
    internal Button FireButton => _fireButton;
    internal int Fired { get; private set; }

    /// <summary>The backfire as the mod open has it.</summary>
    private void ReadBackfire()
    {
        _bfSaved = _bf = Backfire.Read(EditMod.Folder);
        FillBackfire();
    }

    /// <summary><c>vanilla-I4</c> as "Vanilla: I4".</summary>
    private static string PopsTitle(string? bank) => bank == null ? "The game's own" : bank.StartsWith(BlowOff.Vanilla) ? $"Vanilla: {bank[BlowOff.Vanilla.Length..]}" : $"{(Forza.HasModdedSounds ? "Modded" : "Forza")}: {bank}";

    private void FillBackfire()
    {
        _bfFilling = true;
        _flameSize.Value = _bf.Size;
        _flameLife.Value = _bf.Life;
        _banks = Backfire.Banks().Cast<string?>().Prepend(null).ToList();
        if (!_banks.Contains(_bf.Pops)) _banks.Add(_bf.Pops);
        _popsBox.Fill(_banks.Select(PopsTitle).ToList(), _banks.IndexOf(_bf.Pops));
        _popKindBox.Fill((IReadOnlyList<string>)_popKindBox.Box.ItemsSource!, Math.Max(0, Array.IndexOf(PopKinds, _bf.Kind)));
        _loud.Value = _bf.Over;
        _bfFilling = false;
        ShowBackfire();
    }

    private void SetBackfire(BackfireLook look)
    {
        if (_bfFilling) return;
        bool sound = look.Pops != _bf.Pops || look.Kind != _bf.Kind;
        _bf = look;
        ShowBackfire(sound);
    }

    private void PickPops()
    {
        if (_bfFilling || _popsBox.At < 0) return;
        var pops = _banks[_popsBox.At];
        // the game's volume leaves them under the engine
        SetBackfire(_bf with { Pops = pops, Loud = pops != null ? _bf.Loud ?? BackfireLook.Usual : _bf.Loud });
        _bfFilling = true;
        _loud.Value = _bf.Over;
        _bfFilling = false;
    }

    private void ShowBackfire(bool sound = true)
    {
        _stage.Room.FlameLook(_bf.Colour, (float)_bf.Size, (float)_bf.Life);
        for (int i = 0; i < _swatches.Count; i++)
            _swatches[i].BorderBrush = (FlameColours[i].Hex is { } c ? _bf.Colour != null && Fraction(c).SequenceEqual(_bf.Colour) : _bf.Colour == null) ? Ui.Accent : Brushes.Transparent;
        _flameSize.Head = Math.Abs(_bf.Size - 1) < 0.001 ? "Flame size: as big as the game's" : $"Flame size: {_bf.Size.ToString("0.0", CultureInfo.CurrentCulture)} times the game's";
        _flameLife.Head = Math.Abs(_bf.Life - 1) < 0.001 ? "Flame lasts: as long as the game's" : $"Flame lasts: {_bf.Life.ToString("0.0", CultureInfo.CurrentCulture)} times as long";
        _loud.Head = _bf.Over == 0 ? "Pops volume: the game's" : $"Pops volume: {_bf.Over.ToString("+0;-0", CultureInfo.CurrentCulture)} dB";
        _popKindBox.IsVisible = _bf.Pops != null;
        _backfireReset.IsEnabled = !_bf.IsStock;
        if (sound) _ = LoadPopsAsync();
        UpdateButtons();
    }

    private void ResetBackfire()
    {
        // the volume is chosen now: an engine sound doesn't raise it again
        _bf = BackfireLook.Stock with { Keys = _bf.Keys, Loud = _bfSaved.Loud == null ? null : 0 };
        FillBackfire();
    }

    /// <summary>Reads the game's pictures of the flame once.</summary>
    private static async Task LoadFlamePicturesAsync()
    {
        if (DynoRoom.Pictures != null) return;
        try { DynoRoom.Pictures = await BackfirePreview.FlamePicturesAsync(); }
        catch (Exception ex) when (ex is ToolException or IOException or System.Text.Json.JsonException or InvalidOperationException or KeyNotFoundException) { App.Log($"tuning: the flame's pictures: {ex.Message}"); }
    }

    /// <summary>Reads which pops the car on the rollers has, and makes them as the backfire is set.</summary>
    private async Task LoadPopsAsync()
    {
        int load = ++_popLoads;
        if (_vehicle is not { } vehicle) { _popsNote.Text = ""; _fireButton.IsEnabled = false; return; }
        _fireButton.IsEnabled = false;
        _popsNote.Text = "Making the pops…";
        try
        {
            var kind = _carPops ?? await BackfirePreview.KindAsync(vehicle.Name, _car?.Folder);
            if (load != _popLoads) return;
            _carPops = kind;
            // the pops picked go to the cars with the kind picked; the others keep the game's
            bool picked = _bf.Pops != null && (_bf.Kind == "both" || _bf.Kind == kind);
            var set = kind == "none" ? new List<PopSound>() : await BackfirePreview.PopsAsync(picked ? _bf.Pops : null);
            if (load != _popLoads) return;
            _popSet = set.Where(p => p.Bang == (kind == "bangs")).ToList();
            string what = kind == "bangs" ? "bangs" : "crackles";
            _popsNote.Text = kind == "none" ? $"{vehicle.Title} has no pops in the game, only the flame."
                : picked || _bf.Pops == null ? $"{vehicle.Title} has {what}, and you hear them as in the game."
                : $"{vehicle.Title} has {what}, so it keeps the game's own.";
        }
        catch (Exception ex) when (ex is ToolException or IOException)
        {
            if (load != _popLoads) return;
            _popSet = new();
            _popsNote.Text = $"The pops can't be played: {ex.Message.Split('\n')[0]}";
            App.Log($"tuning backfire of {vehicle.Name}: {ex}");
        }
        _fireButton.IsEnabled = true;
    }

    internal void SeeExhaust()
    {
        if (_stage.Scene == null) return;
        _view.Reset();
        bool front = _stage.Room.FirstExhaust is { } at && at.Z < (_stage.Room.Bounds.Minimum.Z + _stage.Room.Bounds.Maximum.Z) / 2;
        if (!front) _view.Camera.Yaw += MathF.PI;
        _view.Redraw();
    }

    /// <summary>One backfire: a pop the car has, and the flame with it.</summary>
    internal void Fire()
    {
        if (_stage.Scene == null) return;
        var pop = _popSet.Count > 0 ? _popSet[_random.Next(_popSet.Count)] : null;
        if (pop != null)
        {
            if (_pops == null)
            {
                _pops = new PopSource { Volume = (float)_volume.Value / 100 };
                _popPlayer = new EnginePlayer(_pops, "pops");
            }
            _pops.Pop(pop.Samples, _bf.Over);
        }
        // the flame when the sound is heard: it goes through a few blocks first
        _stage.Room.Fire(pop != null ? 0.08f : 0);
        Fired++;
        _quietFor = 0;
        Go();
    }

    /// <summary>A flame or a pop is out, or one just was.</summary>
    private bool Flaming => _stage.Room.Firing || _pops != null;

    private void Flames(float dt)
    {
        _stage.SeenFrom(_view.Camera.Eye, _view.Bounds.Height);
        _stage.Room.Animate(dt);
        (_silent.Text, _silent.IsVisible) = (SoundOut.Problem ?? "", SoundOut.Problem != null);
        if (_stage.Room.Firing || _pops is { Busy: true }) { _quietFor = 0; return; }
        // nothing for a while: the pops' sound is let go
        if ((_quietFor += dt) > 2) QuietPops();
    }

    private void QuietPops()
    {
        _popPlayer?.Dispose();
        (_popPlayer, _pops) = (null, null);
    }

    /// <summary>On the dyno: a backfire when the throttle shuts at high revs, and a few more while the engine runs down from them.</summary>
    private void Backfires(DynoRun run, float dt)
    {
        bool high = run.Rpm > 0.6f * run.Car.Redline;
        if (run.Throttle > 0.4f) _armed = true;
        if (_armed && run.Throttle < 0.15f && high)
        {
            _armed = false;
            Fire();
            _popsLeft = run.Phase == DynoPhase.SpinDown ? 3 : 0;
            _nextPop = 0.3f + 0.3f * (float)_random.NextDouble();
        }
        else if (_popsLeft > 0 && run.Throttle < 0.15f && run.Rpm > 0.5f * run.Car.Redline && (_nextPop -= dt) <= 0)
        {
            Fire();
            _popsLeft--;
            _nextPop = 0.25f + 0.4f * (float)_random.NextDouble();
        }
        if (run.Throttle < 0.15f) _armed = false;
    }
}
