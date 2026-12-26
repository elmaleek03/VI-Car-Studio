using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using GTA6TechStudio.Models;
using GTA6TechStudio.Scene;
using GTA6TechStudio.Services;

namespace GTA6TechStudio.Views;

/// <summary>Makes a car model into a mod for one of the game's cars, or into a new car: import, configure, materials, build.</summary>
public sealed class CarConverterPage : PageBase
{
    private static readonly string[] StepNames = { "1  Import", "2  Configure", "3  Materials", "4  Build" };
    private static readonly string[] Types = { ".glb", ".gltf", ".obj", ".zip", ".rar", ".7z", ".yft", ".fbx", ".kn5" };
    private static readonly string[] Fits = { "wheels", "uniform", "bounds", "none" };

    private static readonly Dictionary<string, string> FinishNames = new()
    {
        ["paint"] = "Paint", ["glass"] = "Glass", ["headlight"] = "Headlight", ["taillight"] = "Tail light", ["brakelight"] = "Brake light",
        ["indicator"] = "Indicator", ["marker"] = "Side marker", ["reverselight"] = "Reversing light", ["foglight"] = "Fog light", ["platelight"] = "Plate light", ["metal"] = "Metal",
        ["chrome"] = "Chrome", ["darkmetal"] = "Dark metal", ["enginemetal"] = "Engine metal", ["enginepaint"] = "Engine paint", ["softtrim"] = "Soft plastic",
        ["leather"] = "Leather", ["fabric"] = "Fabric", ["carpet"] = "Carpet", ["cabin"] = "Leather in the car's own colour", ["rubber"] = "Rubber", ["plastic"] = "Black plastic", ["livery"] = "Livery", ["gauges"] = "Working gauges", ["none"] = "None (left out)"
    };

    private sealed record DonorRow(VehicleInfo Vehicle, string Match, string Detail);
    private sealed record Sound(string Label, string? File) { public override string ToString() => Label; }

    // ---- what is chosen ----
    private string _model = "";            // the file, or the glTF made of a pack's car
    private string? _from;                 // that pack
    private CarBench? _saved0;             // the saved car that was opened: the next one made takes its paint and its name
    private bool _opened;                  // it was opened from the list, not made here
    private bool _quiet;                   // what is set isn't the user's doing
    private CarWorkshopSnapshot? _workshop;
    private VehicleInfo? _donor;
    private bool _picked;                  // by the user, not the best match
    private List<CarMaterial>? _materials;
    private List<string> _finishList = new();
    private (string Path, int Turns, bool Side)? _materialsOf;
    private readonly Dictionary<string, string> _finishes = new();
    private ForzaEngine? _engineFound;
    private CarBench? _bench;
    private bool _busy;
    private int _step, _asked;

    // ---- controls ----
    private readonly Button[] _steps;
    private readonly StackPanel[] _cards = Enumerable.Range(0, 4).Select(_ => Ui.Column(12)).ToArray();
    private readonly Button _back, _next, _convert, _save, _install, _export, _exportDll, _openSaved;
    private readonly TextBox _file = new() { Watermark = ".glb, .gltf, .obj, .zip or a car pack" };
    private readonly Bar _warning = new(), _result = new(), _finding, _needs, _anew = new();
    private readonly Button _fix;
    private readonly TextBlock _donorText = Ui.Text("The best matches show up here", 12, muted: true), _addOnText = Ui.Text(size: 12, muted: true), _materialsText = Ui.Text(size: 12, muted: true),
        _buildText = Ui.Text(size: 13, muted: true), _busyText = Ui.Text(size: 12, muted: true), _stats = Ui.Text("No model loaded", 12, muted: true), _engineText = Ui.Text(size: 12, muted: true),
        _upgradesText = Ui.Text(size: 12, muted: true), _savedText = Ui.Text("None yet", 12, muted: true), _about = Ui.Text(size: 12, muted: true);
    private readonly ListBox _donors, _saved;
    private readonly CheckBox _addOn = new() { Content = "Add it as a new car instead (the game car stays)" }, _rims = new() { Content = "Bring its own rims", IsChecked = true },
        _swap = new() { Content = "Swap ends: its front is at the back" }, _keepSide = new() { Content = "Keep the steering wheel on the right", IsVisible = false },
        _swapSide = new() { Content = "Steering wheel to the other side (mirrors the cabin)" };
    private readonly TextBox _addOnName = new() { Watermark = "You spawn it by this name", IsVisible = false }, _name = new() { Watermark = "Mod name" };
    private readonly ComboBox _fit = new() { ItemsSource = new[] { "To the wheels", "To the wheels, same proportions", "Stretched to the body's size", "Keep its size" }, SelectedIndex = 0, HorizontalAlignment = HorizontalAlignment.Stretch },
        _turn = new() { ItemsSource = new[] { "Automatic", "90°", "180°", "270°" }, SelectedIndex = 0, HorizontalAlignment = HorizontalAlignment.Stretch },
        _mods = new() { ItemsSource = new[] { "Forza's own parts, the mod's as upgrades", "The mod's parts, Forza's own as upgrades" }, SelectedIndex = 0, IsVisible = false },
        _engine = new() { HorizontalAlignment = HorizontalAlignment.Stretch }, _exhaust = new() { HorizontalAlignment = HorizontalAlignment.Stretch },
        _mode = new() { ItemsSource = new[] { "Material", "What each part becomes" }, SelectedIndex = 0, Width = 220 };
    private readonly StackPanel _materialRows = Ui.Column(6), _engineBoxes, _saveRows;
    private readonly Border _upgradesCard;
    private readonly ProgressBar _bar = new() { IsIndeterminate = true, IsVisible = false, Height = 3 };

    internal ModelView View { get; } = new();

    public CarConverterPage()
    {
        _steps = StepNames.Select((n, i) => Ui.Button(n, () => GoToAsync(i))).ToArray();
        _back = Ui.Button("Back", () => GoToAsync(_step - 1));
        _next = Ui.Button("Next", () => GoToAsync(_step + 1), accent: true);
        _convert = Ui.Button("Convert", ConvertAsync, accent: true);
        _save = Ui.Button("Save the mod", SaveAsync, accent: true);
        _install = Ui.Button("Install in PengVIn", InstallAsync);
        _export = Ui.Button("Export for PengVIn…", () => ExportAsync(".so"));
        ToolTip.SetTip(_export, "Makes one .so file of the car to share: it loads on its own in PengVIn, without Vice City Studio.");
        _exportDll = Ui.Button("Export for VODKA…", () => ExportAsync(".dll"));
        ToolTip.SetTip(_exportDll, "Makes one .dll file of the car to share: it loads on its own in VODKA on Windows, and in its relatives with a mods folder, without Vice City Studio.");
        _fix = Ui.Button("", () => { });
        _fix.Click += Fix;
        _finding = new Bar(_fix);
        _needs = new Bar(Ui.Button("Choose it…", async () => { if (await PickAsync("The model this car was made from") is { } file) await ImportAsync(file, resume: true); }));
        _openSaved = Ui.Button("Open", () => _saved!.SelectedItem is SavedPartsMod m ? OpenSavedAsync(m.Folder) : Task.CompletedTask);
        _donors = Ui.List<DonorRow>(d => Ui.Columns("*,Auto", Ui.Column(0, Ui.Text(d.Vehicle.Title, 13, wrap: false), Ui.Text(d.Detail, 11, muted: true, wrap: false)), Ui.Text(d.Match, 12).With(t => t.Foreground = Ui.Accent)));
        _donors.MaxHeight = 300;
        _saved = Ui.List<SavedPartsMod>(m => Ui.Column(0, Ui.Text(m.Name, 13, wrap: false), Ui.Text(m.Detail, 11, muted: true, wrap: false)));
        _saved.MaxHeight = 240;

        _cards[0].Children.AddRange(new Control[]
        {
            Card("Your car model", Ui.Columns("*,8,Auto", _file, new Panel(), Ui.Button("Browse…", () => BrowseAsync())), Ui.Wrap(Ui.Button("Forza Horizon 6…", async () => { if (await Choose.ForzaAsync() is { } car) await ImportAsync(car); }),
                    Ui.Button("Assetto Corsa…", () => BrowseAsync("A car of Assetto Corsa: its .kn5, or the pack as downloaded", ".kn5", ".zip", ".rar", ".7z"))),
                Ui.Text("Best: a .glb with doors, hood and trunk as separate objects. Also: FiveM cars as downloaded (.zip, .rar, .7z) or the car's .yft, Assetto Corsa cars the same way or by their .kn5, and packs of Need for Speed cars.", 12, muted: true), _warning),
            Card("Saved conversions", _saved, _savedText, Ui.Wrap(_openSaved))
        });
        _engineBoxes = Ui.Column(8, Labelled("Engine", _engine), Labelled("Exhaust", _exhaust));
        _upgradesCard = Card("Upgrades", _upgradesText, _mods, _keepSide);
        _cards[1].Children.AddRange(new Control[]
        {
            Card("The game car it replaces", _donorText, _donors, Ui.Wrap(Ui.Button("Other vehicle…", OtherAsync)), _addOn, _addOnName, _addOnText),
            Card("How it fits", Labelled("Fit", _fit), Labelled("Turn", _turn), _swap, _swapSide, _rims),
            _upgradesCard,
            Card("Engine sound", _engineText, _engineBoxes, Ui.Wrap(Ui.Button("Folder of engine sounds…", EngineFolderAsync)))
        });
        _cards[2].Children.Add(Card("What each material becomes", _materialsText, _materialRows));
        _saveRows = Ui.Column(12, _finding, _about, Labelled("Mod name", _name), Ui.Wrap(_save, _install, _export, _exportDll, Ui.Button("Open in the Part Editor", PartsAsync), Ui.Button("Open folder", () => _bench?.Folder is { } f ? Ui.OpenFolderAsync(f) : Task.CompletedTask)));
        _cards[3].Children.Add(Card("Build", _buildText, Ui.Wrap(_convert), _saveRows));

        _file.TextChanged += async (_, _) => { if (Typed is { } path && path != _model && File.Exists(path)) await Ui.Try("Car Converter", () => ImportAsync(path)); else Sync(); };
        _donors.SelectionChanged += (_, _) => { if (_donors.SelectedItem is DonorRow d && d.Vehicle != _donor) { _picked = true; SetDonor(d.Vehicle); } };
        _saved.SelectionChanged += (_, _) => Sync();
        _addOn.IsCheckedChanged += (_, _) => AddOnChanged();
        _addOnName.TextChanged += (_, _) => AddOnChanged();
        _swap.IsCheckedChanged += (_, _) => Stale();
        _swapSide.IsCheckedChanged += (_, _) => Stale();
        _turn.SelectionChanged += (_, _) => Stale();
        _fit.SelectionChanged += (_, _) => Stale();
        _rims.IsCheckedChanged += (_, _) => Stale();
        _mods.SelectionChanged += (_, _) => Stale();
        _keepSide.IsCheckedChanged += async (_, _) => await Ui.Try("Car Converter", KeepSideAsync);
        _mode.SelectionChanged += async (_, _) => await Ui.Try("Car Converter", () => PreviewAsync(true));

        ToolTip.SetTip(_swapSide, "Drivers in the game sit on the left. For a model with its steering wheel on the right: the seats, the dashboard and the steering wheel change sides.");
        var left = Ui.Rows("Auto,Auto,*,Auto,Auto,Auto", Ui.Wrap(_steps), Ui.Column(8, _needs, _anew).With(c => c.Margin = new Thickness(0, 0, 0, 8)), new ScrollViewer { Content = new Panel { Children = { _cards[0], _cards[1], _cards[2], _cards[3] } } },
            _result.With(r => r.Margin = new Thickness(0, 8, 0, 0)), Ui.Column(4, _bar, _busyText).With(c => c.Margin = new Thickness(0, 8)), Ui.Row(_back, _next));
        var right = Ui.Rows("Auto,*,Auto", _mode, View.With(v => v.Margin = new Thickness(0, 10)), _stats);
        Content = Ui.Rows("Auto,*", Ui.Title("Car Converter").With(t => t.Margin = new Thickness(0, 0, 0, 14)), Ui.Columns("440,20,*", left, new Panel(), right)).With(g => g.Margin = new Thickness(28, 22));
        View.Say("Import a car model to see it here");
        ShowUpgrades(null);
        ShowStep();
    }

    private static Border Card(string title, params Control[] items) => Ui.Card(Ui.Column(10, items.Prepend(Ui.Text(title, 15, bold: true)).ToArray()));
    private static Control Labelled(string label, Control box) => Ui.Column(4, Ui.Text(label, 12, muted: true), box);

    // ---- for the checks ----
    internal CarBench? Bench => _bench;
    internal VehicleInfo? Donor => _donor;
    internal IReadOnlyList<VehicleInfo> Matches => (_donors.ItemsSource as IReadOnlyList<DonorRow>)?.Select(d => d.Vehicle).ToList() ?? new();
    internal IReadOnlyList<CarMaterial>? Materials => _materials;
    internal IReadOnlyDictionary<string, string> Finishes => _finishes;
    internal Bar Result => _result;
    internal string About => _about.Text ?? "";
    internal string Stats => _stats.Text ?? "";
    internal bool Busy => _busy;
    internal TextBox NameBox => _name;
    internal ComboBox ModeBox => _mode;
    internal void AsNewCar(string? name) { _addOn.IsChecked = name != null; if (name != null) _addOnName.Text = name; }
    internal bool CanConvert => _convert.IsEnabled;
    internal string Model => _model;
    internal string MaterialsText => _materialsText.Text ?? "";
    internal string Needs => _needs.IsVisible ? _needs.Message : "";
    internal CheckBox SwapSide => _swapSide;
    internal ComboBox FitBox => _fit;
    internal bool StepOpen(int step) => _steps[step].IsEnabled && (step == 3 || _cards[step].IsEnabled);

    public override Task ShownAsync() => ShowSavedAsync();

    // ---- steps ----

    private string? Typed => (_file.Text ?? "").Trim().Trim('"') is { Length: > 0 } t ? t : null;
    private bool Side => _swapSide.IsVisible && _swapSide.IsChecked == true;
    private int Turns => (Math.Max(0, _turn.SelectedIndex) + (_swap.IsChecked == true ? 2 : 0)) % 4;
    private string? AddOnName => _addOn.IsChecked == true ? (_addOnName.Text ?? "").Trim() : null;

    internal async Task GoToAsync(int step)
    {
        _step = Math.Clamp(step, 0, 3);
        ShowStep();
        if (_step == 2) await LoadMaterialsAsync();
    }

    private void ShowStep()
    {
        for (int i = 0; i < 4; i++)
        {
            _cards[i].IsVisible = i == _step;
            _steps[i].Classes.Set("accent", i == _step);
        }
        Sync();
    }

    private void Sync()
    {
        bool model = _model.Length > 0;
        bool name = AddOnName is not { } n || _donor == null || Vehicles.AddOnProblem(n, _donor.Name) == null;
        _back.IsEnabled = _step > 0 && !_busy;
        _next.IsVisible = _step < 3;
        _next.IsEnabled = !_busy && model && (_step != 1 || _donor != null && name);
        // a saved car's steps can be looked into; they need the model it was made from to do anything
        bool lacks = _saved0 != null && !model;
        for (int i = 0; i < 4; i++) _steps[i].IsEnabled = !_busy && (i == 0 || lacks || model && (i == 1 || _donor != null) || i == 3 && _bench != null);
        _convert.IsEnabled = !_busy && model && _donor != null && name;
        _convert.Content = _bench == null ? "Convert" : "Convert again";
        _saveRows.IsVisible = _bench != null;
        _save.IsEnabled = !_busy;
        _exportDll.IsEnabled = _export.IsEnabled = _install.IsEnabled = !_busy && _bench?.Folder != null;
        _openSaved.IsEnabled = !_busy && _saved.SelectedItem != null;
        for (int i = 0; i < 4; i++) _cards[i].IsEnabled = !_busy && !(lacks && i is 1 or 2);
        if (lacks && _step is 1 or 2) _needs.Show(Severity.Info, "Choose the model again", _saved0!.Recipe is { } r
            ? $"{Path.GetFileName(_from ?? r.Model)} isn't where it was ({Path.GetDirectoryName(_from ?? r.Model)}). What was set is kept." : "This car was saved before Vice City Studio kept what it was made from. Choose the file, then its settings can be changed.");
        else _needs.IsVisible = false;
        if (_saved0 != null && model && _bench == null) _anew.Show(Severity.Info, $"{Path.GetFileName(_saved0.Folder)} has other settings now", "Convert makes the car anew from its model: parts moved, renamed or added in the Part Editor and changed wheels are lost. Its paint, plates, livery, tuning and sound stay. The saved mod is as it was until you save.");
        else _anew.IsVisible = false;
        _buildText.Text = !model && _bench != null ? $"{_bench.Project.Parts.Count(p => !p.IsStock)} parts on the {_bench.Vehicle.Title}." : !model ? "Import a model first." : _donor == null ? "Pick the game car first (Configure)."
            : $"{Path.GetFileName(_model)} {(AddOnName is { } a ? $"as a new car, {a}, built on" : "in place of")} the {_donor.Title}: {((string)_fit.SelectedItem!).ToLowerInvariant()}{(Turns == 0 ? "" : $", turned {Turns * 90}°")}, "
            + (_finishes.Count == 0 ? "the finishes the converter chose." : $"{_finishes.Count} finish{(_finishes.Count == 1 ? "" : "es")} of your own.");
    }

    /// <summary>What was converted isn't what is set any more.</summary>
    private void Stale()
    {
        if (_bench != null && _model.Length > 0 && !_busy && !_quiet) { _bench = null; _ = Ui.Try("Car Converter", () => PreviewAsync(true)); }
        Sync();
    }

    private void Say(string? text) => Ui.Post(() => _busyText.Text = text ?? "");

    private async Task WhileAsync(string text, string wrong, Func<Task> work)
    {
        (_busy, _bar.IsVisible, _result.IsVisible) = (true, true, false);
        Say(text);
        Sync();
        try { await work(); }
        catch (Exception ex)
        {
            App.Log($"converter: {ex}");
            _result.Show(Severity.Error, wrong, ex.Message);
        }
        finally
        {
            (_busy, _bar.IsVisible) = (false, false);
            Say(null);
            Sync();
        }
    }

    // ---- 1: the model ----

    private async Task BrowseAsync(string title = "A car model", params string[] types) { if (await PickAsync(title, types) is { } file) await ImportAsync(file); }

    private static async Task<string?> PickAsync(string title, params string[] types)
    {
        var found = await App.MainWindow.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = title, FileTypeFilter = new[] { new FilePickerFileType("Car models") { Patterns = (types.Length > 0 ? types : Types).SelectMany(t => new[] { "*" + t, "*" + t.ToUpperInvariant() }).ToList() }, FilePickerFileTypes.All }
        });
        return found.Count > 0 ? found[0].TryGetLocalPath() : null;
    }

    /// <summary>A pack's car as a glTF; null when the user cancels.</summary>
    private static async Task<string?> FromPackAsync(string path)
    {
        if (Fivem.IsPack(path))
        {
            using var pack = await Fivem.OpenAsync(path);
            var car = pack.Cars[0];
            int livery = 0;
            if (pack.Cars.Count > 1 || car.Liveries > 0)
                car = await Choose.FromAsync("Which car?", pack.Cars, c => (c.Name, c.Problem ?? (c.Liveries > 0 ? $"{c.Liveries} liveries" : "")), "Convert", more: c =>
                {
                    livery = 0;
                    if (c.Liveries == 0) return null;
                    var box = new ComboBox { ItemsSource = Enumerable.Range(0, c.Liveries + 1).Select(i => i == 0 ? (Fivem.IsCorsa(c.File) ? "No skin, plain paint" : "No livery") : Fivem.IsCorsa(c.File) ? $"Skin {i}" : $"Livery {i}").ToList(), SelectedIndex = 0, HorizontalAlignment = HorizontalAlignment.Stretch };
                    box.SelectionChanged += (_, _) => livery = Math.Max(0, box.SelectedIndex);
                    return Labelled(Fivem.IsCorsa(c.File) ? "Skin" : "Livery", box);
                });
            return car == null ? null : await Fivem.ToGlbAsync(pack, car, livery);
        }
        var cars = await Nfs.CarsAsync(path);
        var one = cars.Count == 1 ? cars[0] : await Choose.FromAsync("Which car?", cars, c => (c.Title, c.Name), "Convert");
        return one == null ? null : await Nfs.ToGlbAsync(path, one);
    }

    /// <summary>Reads a model.</summary>
    /// <param name="resume">it is what the saved car that is open was made from: the car and what is set for it stay</param>
    internal async Task ImportAsync(string path, bool resume = false)
    {
        if (_busy) return;
        resume &= _saved0 != null;
        var bench = resume ? _bench : null;
        int asked = ++_asked;
        (_model, _from, _workshop, _materials, _materialsOf, _bench, _engineFound) = ("", null, null, null, null, bench, null);
        if (!resume)
        {
            _finishes.Clear();
            _saved0 = null;
            _swapSide.IsChecked = false;
            // what was set for a saved car isn't for this one
            if (_opened) (_opened, _picked, _addOn.IsChecked, _addOnName.Text, _fit.SelectedIndex, _turn.SelectedIndex, _swap.IsChecked, _rims.IsChecked) = (false, false, false, "", 0, 0, false, true);
        }
        _warning.IsVisible = false;
        _donors.ItemsSource = null;
        if (!_picked) _donor = null;
        ShowUpgrades(null);
        View.Clear();
        View.Say($"Reading {Path.GetFileName(path)}…", busy: true);
        _stats.Text = "";
        bool read = false;
        await WhileAsync($"Reading {Path.GetFileName(path)}…", $"Could not read {Path.GetFileName(path)}", async () =>
        {
            if (!App.Settings.GameFolderValid) throw new ToolException("Set up the game first (Game Setup).");
            if (!Types.Contains(Path.GetExtension(path).ToLowerInvariant())) throw new ToolException($"A car model is one of {string.Join(", ", Types)}.");
            if (await Task.Run(() => !Forza.IsCarFile(path) && (Fivem.IsPack(path) || Nfs.IsPack(path))))
            {
                _from = path;
                if (await FromPackAsync(path) is not { } glb) { _from = null; View.Say("Import a car model to see it here"); _file.Text = ""; return; }
                path = glb;
            }
            var opened = await Task.Run(() => ModelFile.Open(path));
            bool shows = Path.GetExtension(opened).ToLowerInvariant() is ".glb" or ".gltf";
            _workshop = shows ? await Task.Run(() => CarWorkshopReport.Read(opened)) : null;
            _model = path;
            _file.Text = path;
            _swapSide.IsVisible = !Forza.IsCarFile(path);
            if (resume && bench?.Recipe is { } made) bench.Recipe = made with { Model = path, From = _from };
            var matches = Vehicles.DonorsAsync(opened);
            if (!Forza.IsCarFile(path)) Warn(path);
            _stats.Text = _workshop?.Stats is { } s ? $"{s.Triangles:N0} triangles · {s.Parts:N0} parts · {s.Materials:N0} materials · {s.Length:0.00} × {s.Width:0.00} × {s.Height:0.00} m\nWheelbase {s.Wheelbase?.ToString("0.00") ?? "?"} m · track {s.Track?.ToString("0.00") ?? "?"} m" : "";
            await PreviewAsync(false);
            await ShowMatchesAsync(matches);
            read = true;
        });
        if (!read && resume) { await PreviewAsync(false); return; }
        if (!read) { if (_result.IsVisible) View.Say("Import a car model to see it here"); return; }
        if (asked == _asked) _ = LoadEngineAsync();
    }

    private async Task ShowMatchesAsync(Task<List<Donor>> matches)
    {
        var model = _model;
        try
        {
            var near = await matches;
            var all = (await Vehicles.AllAsync()).ToDictionary(v => v.Name);
            var rows = near.Where(d => all.ContainsKey(d.Name)).Take(12).Select(d => new DonorRow(all[d.Name], $"{Math.Clamp(100 - d.Off * 50, 0, 100):0}%", $"{d.Length:0.0} m long, {d.Wheelbase:0.00} m between the axles")).ToList();
            if (model != _model) return;
            _donors.ItemsSource = rows;
            if ((_donor ?? rows.FirstOrDefault()?.Vehicle) is { } v) SetDonor(v);
        }
        catch (Exception ex)
        {
            App.Log($"converter matches: {ex}");
            _donorText.Text = $"No matches ({ex.Message.Split('\n')[0]}). Pick a vehicle yourself.";
        }
    }

    /// <summary>Tells of a model whose doors, hood and trunk are no objects of their own: they are cut out along the body's gaps, where it has any.</summary>
    private void Warn(string path)
    {
        string? said = null;
        if (_workshop == null) said = "It has no named parts: its doors, hood and trunk open only where the body has gaps around them.";
        else
        {
            var names = _workshop.Scene.Meshes.Select(m => m.Piece.ToLowerInvariant()).Distinct().ToList();
            bool Has(params string[] of) => names.Any(n => of.Any(n.Contains));
            var missing = new[] { Has("door") ? null : "doors", Has("hood", "bonnet") ? null : "hood", Has("trunk", "tailgate", "boot", "hatch") ? null : "trunk" }.OfType<string>().ToList();
            if (_workshop.Stats.Parts <= 1) said = "This model is one single part: its doors, hood and trunk open only where the body has gaps around them.";
            else if (missing.Count > 0) said = $"No part named for the {string.Join(", ", missing)}: {(missing.Count == 1 ? "it opens" : "they open")} only where the body has gaps around them.";
        }
        if (said != null) _warning.Show(Severity.Warning, "Not everything may open", said);
    }

    private async Task PreviewAsync(bool keep)
    {
        if (_bench is { } bench) { await View.ShowAsync(() => Assembled.Of(bench), keep); return; }
        if (_workshop is not { } w) { View.Clear(); View.Say(_model.Length == 0 ? "Import a car model to see it here" : "This kind of file can't be shown before it is converted"); return; }
        if (_mode.SelectedIndex == 1 && _materials == null) await LoadMaterialsAsync();
        var classes = _mode.SelectedIndex == 1 ? _materials?.ToDictionary(m => m.Name, m => _finishes.GetValueOrDefault(m.Name, m.Wheel ? "wheel" : m.Guess)) : null;
        await View.ShowAsync(() => Assembled.Of(w.Scene, classes == null ? null : m => classes.TryGetValue(m.Name, out var f) ? ClassColour(f) : null), keep);
    }

    /// <summary>Colours to tell the finishes apart (linear).</summary>
    private static Vector4 ClassColour(string finish) => finish switch
    {
        "paint" => new(0.52f, 0.013f, 0.01f, 1), "glass" => new(0.17f, 0.45f, 0.89f, 1), "headlight" or "foglight" or "reverselight" or "platelight" => new(1, 0.89f, 0.32f, 1),
        "taillight" or "brakelight" => new(0.79f, 0.05f, 0.21f, 1), "indicator" or "marker" => new(1, 0.26f, 0.01f, 1), "metal" => new(0.45f, 0.48f, 0.52f, 1), "chrome" => new(0.7f, 0.79f, 0.89f, 1),
        "darkmetal" => new(0.13f, 0.15f, 0.2f, 1), "enginemetal" => new(0.26f, 0.32f, 0.21f, 1), "enginepaint" => new(0.03f, 0.1f, 0.07f, 1), "cabin" => new(0.7f, 0.5f, 0.3f, 1), "leather" => new(0.26f, 0.08f, 0.03f, 1), "fabric" => new(0.1f, 0.13f, 0.32f, 1),
        "carpet" => new(0.1f, 0.05f, 0.13f, 1), "rubber" => new(0.007f, 0.007f, 0.007f, 1), "livery" => new(0.89f, 0.89f, 0.89f, 1), "gauges" => new(0.03f, 0.52f, 0.13f, 1), "wheel" => new(0.89f, 0.32f, 0.01f, 1),
        "none" => new(0.03f, 0.03f, 0.04f, 1), "softtrim" => new(0.04f, 0.05f, 0.07f, 1), _ => new(0.07f, 0.08f, 0.1f, 1)
    };

    // ---- 2: the game car ----

    private async Task OtherAsync() { if (await Choose.VehicleAsync("The game car it replaces", _donor) is { } v) { _picked = true; SetDonor(v); } }

    internal void SetDonor(VehicleInfo v)
    {
        bool other = v != _donor;
        _donor = v;
        _donors.SelectedItem = (_donors.ItemsSource as List<DonorRow>)?.FirstOrDefault(d => d.Vehicle == v);
        AddOnChanged();
        if (other) Stale();
    }

    private void AddOnChanged()
    {
        bool on = _addOn.IsChecked == true;
        _addOnName.IsVisible = _addOnText.IsVisible = on;
        if (_donor != null)
        {
            if (on && string.IsNullOrEmpty(_addOnName.Text)) _addOnName.Text = SuggestedName(_donor.Name);
            _donorText.Text = on ? $"Built on the {_donor.Title}, which stays as it is" : $"Replaces the {_donor.Title}";
            _addOnText.Text = Vehicles.AddOnProblem((_addOnName.Text ?? "").Trim(), _donor.Name) ?? $"Its name is {_addOnName.Text!.Trim()}. Under PengVIn nothing can put a new car into the game yet, as scripts don't run there: to see it in the game, replace a car.";
        }
        if (_bench != null && _model.Length > 0 && _bench.AddOn != AddOnName) Stale();
        Sync();
    }

    /// <summary>A model name from the model's file name that fits in the donor's.</summary>
    private string SuggestedName(string donor)
    {
        var stem = new string(Path.GetFileNameWithoutExtension(_model).ToLowerInvariant().Where(c => c is >= 'a' and <= 'z' or >= '0' and <= '9').ToArray()).TrimStart('0', '1', '2', '3', '4', '5', '6', '7', '8', '9');
        if (stem.Length == 0) stem = "addon";
        stem = stem[..Math.Min(stem.Length, donor.Length)];
        return stem == donor ? stem[..^1] + "x" : stem;
    }

    /// <summary>Says which upgrades a Forza car brings, and what of it a mod changed.</summary>
    private void ShowUpgrades(System.Text.Json.Nodes.JsonNode? forza)
    {
        var all = Vehicles.UpgradesOf(forza).Where(u => u.Kind != "body").ToList();
        static string Counted(IEnumerable<ForzaUpgrade> of) => string.Join(", ", of.GroupBy(u => CarOptions.KindName(u.Kind)).Select(g => g.Count() == 1 ? g.Key.ToLowerInvariant() : $"{g.Key.ToLowerInvariant()} ({g.Count()})"));
        var (own, swaps) = (all.Where(u => !u.Original).ToList(), all.Where(u => u is { Original: true, Slot: not null }).ToList());
        var said = new List<string>();
        if (own.Count > 0) said.Add($"{own.Count} upgrade{(own.Count == 1 ? " comes" : "s come")} with it for the tuning shops: {Counted(own)}.");
        if (swaps.Count > 0) said.Add($"A mod changed the car's {Counted(swaps)}; Forza's own {(swaps.Count == 1 ? "is" : "are")} kept too.");
        bool was = _quiet;
        _quiet = true;
        bool right = (string?)forza?["wheel"] == "right";
        if (right) said.Add("This car's steering wheel is on the right. People in the game only sit on the left, so its cabin is mirrored.");
        _upgradesText.Text = string.Join(" ", said);
        _mods.IsVisible = swaps.Count > 0;
        _mods.SelectedIndex = _saved0?.Recipe?.Mods ?? ((bool?)forza?["shell"] == true ? 1 : 0);
        _keepSide.IsVisible = right;
        _keepSide.IsChecked = right && Forza.KeepsSide(_model);
        _upgradesCard.IsVisible = said.Count > 0;
        // Forza's have their own box
        _swapSide.IsVisible = forza == null;
        _quiet = was;
    }

    /// <summary>Reads a right-hand-drive car again, with its cabin as it is or mirrored.</summary>
    private async Task KeepSideAsync()
    {
        bool keep = _keepSide.IsChecked == true;
        if (!_keepSide.IsVisible || _model.Length == 0 || Forza.KeepsSide(_model) == keep) return;
        Forza.KeepSide(_model, keep);
        await ImportAsync(_model);
    }

    // ---- the engine's sound ----

    private async Task LoadEngineAsync()
    {
        var model = _model;
        (_engineFound, _engine.ItemsSource, _exhaust.ItemsSource, _engineBoxes.IsVisible) = (null, null, null, false);
        _engineText.Text = "Looking for the car's engine sound…";
        try
        {
            var found = await EngineSounds.LookAsync(model, false);
            if (model != _model) return;
            _engineFound = found;
            Fill(_engine, found.Engine, found.Packs, "_Eng", _saved0 != null);
            Fill(_exhaust, found.Exhaust, found.Packs, "_Exh", _saved0 != null);
            bool own = found.Engine?.File != null || found.Exhaust?.File != null;
            _engineBoxes.IsVisible = own || found.Packs.Count > 0;
            _engineText.Text = own ? "The car's own sound comes with it. Installing it makes a changed copy of the game's sounds, which takes 28 GB on the mods folder's drive."
                : found.Packs.Count > 0 ? "No engine sound came with this car. You can choose one here; installing it takes 28 GB on the mods folder's drive."
                : "It sounds as the game car. To change that, choose a folder with engine sounds of Forza Horizon 6 or of GTA V cars (.awc).";
        }
        catch (Exception ex)
        {
            if (model != _model) return;
            App.Log($"converter engine: {ex}");
            _engineText.Text = $"It sounds as the game car: other engine sounds can't be read ({ex.Message.Split('\n')[0]}).";
        }
    }

    private static void Fill(ComboBox box, EngineChannel? own, List<EnginePack> packs, string kind, bool saved)
    {
        // an engine's place gets engines and an exhaust's exhausts, or whatever there is when there are none
        if (packs.Where(p => p.GtaV || p.Name.EndsWith(kind, StringComparison.OrdinalIgnoreCase)).ToList() is { Count: > 0 } fits) packs = fits;
        var words = (own?.Name ?? "").Split('_');
        var all = new List<Sound> { new("The game car's own", null) };
        if (own?.File != null) all.Add(new($"This car's own ({own.Name})", own.File));
        all.AddRange(packs.Where(p => p.File != own?.File).OrderByDescending(p => p.GtaV)
            .ThenByDescending(p => p.Name.Split('_').Zip(words).TakeWhile(w => w.First.Equals(w.Second, StringComparison.OrdinalIgnoreCase)).Count()).ThenBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
            .Select(p => new Sound(p.GtaV ? $"{p.Name} (GTA V)" : p.Name, p.File)));
        box.ItemsSource = all;
        // a saved car keeps the sound it has until another is chosen
        if (saved) all[0] = new("As it was saved", null);
        box.SelectedIndex = own?.File != null && !saved ? 1 : 0;
    }

    private EngineSound? ChosenEngine()
    {
        var (engine, exhaust) = ((_engine.SelectedItem as Sound)?.File, (_exhaust.SelectedItem as Sound)?.File);
        if (engine == null && exhaust == null) return null;
        // the car's own exhaust comes with its upgrades; so do its intake, speeds and blow-off valve with its own engine
        var levels = exhaust != null && exhaust == _engineFound?.Exhaust?.File ? _engineFound.LevelFiles : null;
        return engine != null && engine == _engineFound?.Engine?.File
            ? new(engine, exhaust, levels, _engineFound.Intake?.File, _engineFound.Scale, _engineFound.Valve, false, BlowOff.HasTurbo(engine) ? _engineFound.Turbo : null) : new(engine, exhaust, levels);
    }

    private async Task EngineFolderAsync()
    {
        if (await Ui.PickFolderAsync("A folder of engine sounds") is not { } folder) return;
        App.Settings.ForzaSounds = folder;
        App.Settings.Save();
        if (_model.Length > 0) await LoadEngineAsync();
    }

    // ---- 3: the materials ----

    /// <summary>Reads the model's materials once per model and turn, and lists them with their finishes.</summary>
    internal async Task LoadMaterialsAsync()
    {
        var key = (_model, Turns, Side);
        if (_model.Length == 0) return;
        if (_materialsOf != key || _materials == null)
        {
            _materialsText.Text = "Reading the materials…";
            _materialRows.Children.Clear();
            try
            {
                var (list, finishes, warnings, forza) = await Vehicles.MaterialsAsync(await Task.Run(() => ModelFile.Open(key._model)), key.Turns, key.Side);
                if ((_model, Turns, Side) != key) return;
                (_materials, _finishList, _materialsOf) = (list, finishes, key);
                foreach (var gone in _finishes.Keys.Where(k => list.All(m => m.Name != k)).ToList()) _finishes.Remove(gone);
                _materialsText.Text = string.Join(" ", warnings.Select(w => w == Vehicles.OnTheRight ? w + " Configure can bring it to the other side." : w));
                ShowUpgrades(forza);
            }
            catch (Exception ex)
            {
                App.Log($"converter materials: {ex}");
                _materialsText.Text = $"Could not read the materials: {ex.Message}";
                return;
            }
        }
        _materialsText.IsVisible = _materialsText.Text!.Length > 0;
        _materialRows.Children.Clear();
        foreach (var m in _materials.Where(m => !m.Wheel))
        {
            static byte B(float v) => (byte)(Math.Pow(Math.Clamp(v, 0, 1), 1 / 2.2) * 255);
            var c = m.Colour is { Length: >= 3 } k ? k : new[] { 0.5f, 0.5f, 0.5f };
            var box = new ComboBox { ItemsSource = _finishList.Select(f => FinishNames.GetValueOrDefault(f, f)).ToList(), SelectedIndex = Math.Max(0, _finishList.IndexOf(_finishes.GetValueOrDefault(m.Name, m.Guess))), HorizontalAlignment = HorizontalAlignment.Stretch };
            box.SelectionChanged += (_, _) => SetFinish(m, _finishList[Math.Max(0, box.SelectedIndex)]);
            _materialRows.Children.Add(Ui.Columns("22,*,8,150", new Border { Width = 14, Height = 14, CornerRadius = new CornerRadius(3), HorizontalAlignment = HorizontalAlignment.Left, Background = new SolidColorBrush(Color.FromRgb(B(c[0]), B(c[1]), B(c[2]))) },
                Ui.Column(0, Ui.Text(m.Name.Length == 0 ? "(no name)" : m.Name, 13, wrap: false), Ui.Text($"{m.Triangles:N0} triangles", 11, muted: true)), new Panel(), box));
        }
        if (_materials.Where(m => m.Wheel).Select(m => m.Name).ToList() is { Count: > 0 } wheels) _materialRows.Children.Add(Ui.Text($"{string.Join(", ", wheels)}: on the wheels, which are the game car's", 12, muted: true));
    }

    internal void SetFinish(CarMaterial m, string finish)
    {
        if (finish == m.Guess) _finishes.Remove(m.Name); else _finishes[m.Name] = finish;
        if (_bench != null) Stale();
        else if (_mode.SelectedIndex == 1) _ = Ui.Try("Car Converter", () => PreviewAsync(true));
        Sync();
    }

    // ---- 4: build ----

    internal Task ConvertAsync() => _donor is not { } donor || _busy ? Task.CompletedTask : WhileAsync($"Reading {Path.GetFileName(_model)}…", "Could not convert it", async () =>
    {
        var (addOn, mods) = (AddOnName, _mods.IsVisible ? _mods.SelectedIndex == 1 : (bool?)null);
        var model = await Task.Run(() => ModelFile.Open(_model));
        var name = ModInstaller.NameOf(Path.GetFileNameWithoutExtension(model));
        Say($"Fitting it to the {donor.Title}…");
        var car = await Vehicles.SplitAsync(model, donor, Fits[Math.Max(0, _fit.SelectedIndex)], Turns, name, _finishes, Side);
        if (_rims.IsChecked != true) car = car with { OwnWheel = null };
        Say($"Putting it on the {donor.Title}…");
        var bench = await CarBench.OpenAsync(donor);
        bench.AddOn = addOn;
        await bench.PutCarAsync(car, mods);
        var (moved, rims) = await bench.PutWheelsAsync(car, Say);
        bench.Recipe = new(_model, _from, Fits[Math.Max(0, _fit.SelectedIndex)], Math.Max(0, _turn.SelectedIndex), _swap.IsChecked == true, Side, _keepSide is { IsVisible: true, IsChecked: true }, _rims.IsChecked == true, _mods.IsVisible ? _mods.SelectedIndex : null, new(_finishes));
        if (_saved0 is { } old) TakeOver(old, bench); else _name.Text = addOn != null ? $"{name}-as-{addOn}" : $"{name}-on-{donor.Name}";
        _bench = bench;
        await ShowWheelsAsync(bench);
        await ShowBenchAsync(car.Warning, rims || moved ? $"The wheels {(moved ? "stand where the model's did" : "stay")}{(rims ? " and have its own rims" : "")}." : null);
        await PreviewAsync(false);
        _result.Show(Severity.Success, "Converted", "Look at it from all sides, then save the mod.");
    });

    /// <summary>What was chosen for a saved car and isn't of its model goes on the one made anew.</summary>
    private static void TakeOver(CarBench old, CarBench now)
    {
        now.Paint = old.Paint;
        (now.Project.Colour, now.Project.Shine, now.Project.Coat) = (old.Project.Colour, old.Project.Shine, old.Project.Coat);
        if (now.AddOn != null) now.Project.Title = old.Project.Title;
        if (old.Project.Parts.FirstOrDefault(p => p.Plate != null) is { } plate) now.Project.Change(now.Project.Parts.Where(p => p.Light && p.Bone == plate.Bone).Select(p => p.Id).ToList(), p => p with { Plate = plate.Plate });
    }

    /// <summary>The picture is without them when they can't be read, but the car is right.</summary>
    private static async Task ShowWheelsAsync(CarBench bench)
    {
        try { await bench.ShowWheelsAsync(); }
        catch (Exception ex) { App.Log($"converter: wheels: {ex}"); }
    }

    /// <summary>Says what became of the car that is on the bench, and what is the matter with it.</summary>
    private async Task ShowBenchAsync(params string?[] more)
    {
        if (_bench is not { } bench) return;
        _about.Text = string.Join("\n", new[] { $"{bench.Project.Parts.Count(p => !p.IsStock && p.OnCar)} parts on the {bench.Vehicle.Title}." }.Concat(more).Concat(new[] { bench.LampNote, bench.UpgradeNote }).Where(t => !string.IsNullOrEmpty(t)));
        if (await bench.CheckAsync() is { } found)
        {
            _finding.Show(Severity.Warning, found.Title, found.Text);
            _fix.IsVisible = found.Do != null;
            _fix.Content = found.Fix;
            _doFix = found.Do;
        }
        else _finding.IsVisible = false;
    }

    private Action? _doFix;

    private async void Fix(object? sender, Avalonia.Interactivity.RoutedEventArgs e) => await Ui.Try("Car Converter", async () =>
    {
        _doFix?.Invoke();
        await ShowBenchAsync();
        await PreviewAsync(true);
    });

    internal Task SaveAsync() => _bench is not { } bench || _busy ? Task.CompletedTask : WhileAsync("Building…", "Not saved", async () =>
    {
        var saved = await bench.SaveAsync((_name.Text ?? "").Trim(), Say, _model.Length > 0 ? ChosenEngine() : null);
        if (saved.Folder == null) { _result.Show(Severity.Error, "Not saved", saved.Wrong ?? ""); return; }
        // what is converted next with other settings is this car again
        _saved0 = bench;
        _result.Show(Severity.Success, "Saved", string.Join("\n", saved.Notes.Where(n => !n.Contains(".zft:")).Prepend(saved.Folder)));
        await ShowSavedAsync();
    });

    private Task InstallAsync() => _bench?.Folder is not { } folder || _busy ? Task.CompletedTask : WhileAsync("Installing (rebuilding archives)…", "Not installed", async () =>
    {
        if (!await Room.AskAsync(folder)) return;
        var wrong = await ModInstaller.InstallAsync(folder, Say);
        if (wrong == null) _result.Show(Severity.Success, "Installed", "Start the game with PengVIn to see it."); else _result.Show(Severity.Error, "Not installed", wrong);
    });

    /// <summary>Packs the saved car for people without Vice City Studio; asks where to, unless <paramref name="to"/> says it.</summary>
    /// <param name="kind">.so for PengVIn, .dll for VODKA</param>
    internal async Task ExportAsync(string kind, string? to = null)
    {
        if (_bench?.Folder is not { } folder || _busy) return;
        var name = Path.GetFileName(folder);
        if ((to ?? await Ui.SaveAsAsync(ModExport.IdOf(name) + kind, kind[1..])) is not { } file) return;
        await WhileAsync("Exporting…", "Not exported", async () =>
        {
            var wrong = await ModExport.WriteAsync(folder, file, Say);
            if (wrong == null) _result.Show(Severity.Success, "Exported", ModExport.HowTo(file)); else _result.Show(Severity.Error, "Not exported", wrong);
        });
    }

    /// <summary>Goes on with the car in the Part Editor; both show the same one.</summary>
    internal async Task PartsAsync()
    {
        if (_bench is not { } bench || _busy) return;
        await ((PartsPage)App.MainWindow.Navigate("Part Editor")).OpenAsync(bench, (_name.Text ?? "").Trim(), bench.Folder != null, _model.Length > 0 && bench.Folder == null ? ChosenEngine() : null);
    }

    // ---- saved ones ----

    private async Task ShowSavedAsync()
    {
        var cars = await Task.Run(SavedPartsMods.Conversions);
        _saved.ItemsSource = cars;
        _saved.IsVisible = cars.Count > 0;
        _savedText.IsVisible = cars.Count == 0;
        Sync();
    }

    internal Task OpenSavedAsync(string folder) => _busy ? Task.CompletedTask : WhileAsync($"Opening {Path.GetFileName(folder)}…", "Could not open it", async () =>
    {
        var (bench, lost) = await CarBench.OpenSavedAsync(folder);
        var recipe = bench.Recipe;
        _asked++;
        (_model, _from, _workshop, _materials, _materialsOf, _bench, _saved0, _donor, _picked, _stats.Text) = ("", recipe?.From, null, null, null, bench, bench, bench.Vehicle, true, "");
        _opened = true;
        _file.Text = "";
        _name.Text = Path.GetFileName(folder);
        _warning.IsVisible = false;
        _donors.ItemsSource = null;
        (_addOn.IsChecked, _addOnName.Text) = (bench.AddOn != null, bench.AddOn ?? "");
        _finishes.Clear();
        foreach (var (material, finish) in recipe?.Finishes ?? new()) _finishes[material] = finish;
        (_fit.SelectedIndex, _turn.SelectedIndex) = (Math.Max(0, Array.IndexOf(Fits, recipe?.Fit)), Math.Clamp(recipe?.Turn ?? 0, 0, 3));
        (_swap.IsChecked, _rims.IsChecked, _swapSide.IsChecked) = (recipe?.SwapEnds == true, recipe?.Rims != false, recipe?.SwapSide == true);
        ShowUpgrades(bench.Project.Forza);
        SetDonor(bench.Vehicle);
        await ShowWheelsAsync(bench);
        await ShowBenchAsync(lost.ToArray());
        await PreviewAsync(false);
        if (recipe != null && File.Exists(recipe.Model)) await ResumeAsync(recipe.Model);
        _step = 3;
        ShowStep();
        if (_model.Length > 0) _ = LoadEngineAsync();
    });

    /// <summary>Has the model of the saved car that is open again, so that every step can be gone back to.</summary>
    private async Task ResumeAsync(string model)
    {
        try
        {
            if (_saved0!.Recipe is { } r) Forza.KeepSide(model, r.KeepSide);
            var opened = await Task.Run(() => ModelFile.Open(model));
            _workshop = Path.GetExtension(opened).ToLowerInvariant() is ".glb" or ".gltf" ? await Task.Run(() => CarWorkshopReport.Read(opened)) : null;
            _model = model;
            _file.Text = model;
            _swapSide.IsVisible = !Forza.IsCarFile(model);
            _ = ShowMatchesAsync(Vehicles.DonorsAsync(opened));
        }
        catch (Exception ex)
        {
            // the car itself is there: its model can be chosen again
            App.Log($"converter: {model}: {ex}");
            (_model, _workshop) = ("", null);
        }
    }
}
