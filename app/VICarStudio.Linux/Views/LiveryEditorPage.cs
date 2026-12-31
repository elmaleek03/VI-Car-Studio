using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using GTA6TechStudio.Models;
using GTA6TechStudio.Scene;
using GTA6TechStudio.Services;

namespace GTA6TechStudio.Views;

/// <summary>
/// A car's livery, as in the Windows app: pictures laid on its paint in five views (each side, above, in front, behind), built into the edit mod as the car's
/// own models with the livery printed on them (backend/src/livery.rs), or in the place of a livery of the shops.
/// </summary>
public sealed partial class LiveryEditorPage : PageBase
{
    private enum Showing { Layout, Car, Stickers }

    private readonly CarList _cars = new();
    private readonly CarModelBox _model = new();
    private readonly ModelView _view = new() { Counts = false };
    private readonly LiveryScene _scene = new();
    private readonly RadioButton _asLayout = Way("Layout"), _asCar = Way("The car in 3D"), _asStickers = Way("Window stickers");
    private readonly Image _layout = new() { Stretch = Stretch.Fill };
    private readonly Canvas _names = new();
    private readonly TextBlock _hint = Ui.Text("Pick a car", muted: true);
    private readonly ProgressBar _busyBar = new() { IsIndeterminate = true, IsVisible = false, Height = 3, VerticalAlignment = VerticalAlignment.Top };
    private readonly Border _layoutHost;
    private readonly Button _add, _template, _build, _remove, _up, _down, _delete;
    private readonly PickBox _for = new("Livery for", "Every car of this model, or only those that wear the shop livery you pick."), _on = new("On"),
        _shows = new("Show on the car", "See how a livery from the game's tuning shops looks on this car.");
    private readonly TextBlock _about = Ui.Text("Pick a car", 12, muted: true), _built = Ui.Text(size: 12, muted: true);
    private readonly ListBox _layers = Ui.List<LiveryLayer>(l => Ui.Column(0, Ui.Text(l.Name, wrap: false), Ui.Text(l.Where, 11, muted: true, wrap: false)));
    private readonly CheckBox _windows = new() { Content = "On the windows too" }, _cover = new() { Content = "Cover the whole view" }, _mirror = new() { Content = "Mirror" }, _show = new() { Content = "Show" };
    private readonly SliderBox _x = new("Along", 0, 100, 0.5, 50), _y = new("Up and down", 0, 100, 0.5, 50), _size = new("Width", 5, 500, 1, 100), _turn = new("Turn", -180, 180, 1, 0), _strength = new("Strength", 0, 100, 1, 100);
    private readonly Border _picturesCard, _layerCard, _builtCard;

    internal ModBar Mod { get; }

    private VehicleInfo? _vehicle;
    /// <summary>The converted car the livery goes on (its mod is then the one edited), or null for the game's own.</summary>
    private SavedPartsMod? _car;
    private LiveryProject? _project;
    /// <summary>The shop livery that is replaced, or null: the livery is printed on every car of the model.</summary>
    private ShopLivery? _shop;
    private List<ShopLivery?> _goals = new(), _looks = new();
    /// <summary>The game's own livery the car is shown with, or null: the pictures laid on it here.</summary>
    private ShopLivery? _look;
    /// <summary>The mod that was open before a converted car's own took its place here: gone back to for a car of the game's own.</summary>
    private (string Mod, string Car)? _before;
    /// <summary>The layout that is shown, of the car that is open.</summary>
    private Liveries.Guide? _guide;
    /// <summary>The livery's picture as the build prints it.</summary>
    private byte[]? _picture;
    private bool _dirty, _filling, _building;
    /// <summary>The pictures were changed since they were built.</summary>
    private bool _stale;
    private int _opens, _busy;
    private CancellationTokenSource? _redraw;
    private Task _drawing = Task.CompletedTask;
    /// <summary>The wheels and upgrades the car is shown with (<see cref="CarLook.Key"/>), as the Part Editor has them; null: it isn't in the 3D view.</summary>
    private string? _lookShown;
    private string? _listedOf;
    /// <summary>The game's livery that is shown and draws nothing: the car keeps its own paint.</summary>
    private string? _plain;

    private static RadioButton Way(string name) => new() { Content = name, GroupName = "LiveryView" };

    public LiveryEditorPage()
    {
        Mod = new ModBar(typeof(LiveryEditorPage), "Livery Editor", SaveAsync, ReloadAsync);
        _cars.Picked += v => _ = Ui.Try("Livery Editor", () => OpenAsync(v));
        _model.Picked += () => _ = Ui.Try("Model", async () => { if (_vehicle is { } v) await OpenAsync(v); });

        _add = Ui.Button("Add picture", async () => { if (await Ui.PickPictureAsync() is { } file) await AddAsync(file); }, accent: true);
        _template = Ui.Button("Save template", async () =>
        {
            if (_guide is not { } guide || _vehicle is not { } v || await Ui.SaveAsAsync($"{_car?.Name ?? v.Name}-livery.png", "png") is not { } to) return;
            await SaveTemplateAsync(to);
        });
        ToolTip.SetTip(_template, "The layout as a large picture, to paint the whole car on in another program");
        _build = Ui.Button("Build into mod", async () => { await BuildAsync(); });
        _remove = Ui.Button("Remove from mod", RemoveAsync);
        _up = Ui.Button("Up", () => Move(1));
        _down = Ui.Button("Down", () => Move(-1));
        _delete = Ui.Button("Delete", DeleteLayer);
        ToolTip.SetTip(_up, "Draw it over the next one");
        ToolTip.SetTip(_down, "Draw it under the one before");
        ToolTip.SetTip(_windows, "Pictures also go on the glass where they lie over it, as a banner on the windscreen does.");

        foreach (var (way, what) in new[] { (_asLayout, Showing.Layout), (_asCar, Showing.Car), (_asStickers, Showing.Stickers) })
            way.IsCheckedChanged += (_, _) => { if (way.IsChecked == true) { Now = what; _ = Ui.Try("Livery Editor", ShowWayAsync); } };
        _for.Picked += () => _ = Ui.Try("Livery for", async () =>
        {
            var shop = _goals.ElementAtOrDefault(_for.At);
            if (_vehicle is not { } v || shop?.Look == _shop?.Look) return;
            // what was done to the other one is kept, in the mod
            if (_dirty) await SaveAsync();
            _shop = shop;
            await OpenAsync(v);
        });
        _shows.Picked += () => _ = Ui.Try("Show on the car", async () =>
        {
            var look = _looks.ElementAtOrDefault(_shows.At);
            if (look?.Look == _look?.Look) return;
            _look = look;
            await DrawAsync();
        });
        _layers.SelectionChanged += (_, _) => { if (_filling) return; FillLayerCard(); UpdateButtons(); };
        _on.Fill(LiveryLayer.Views.Select(v => v.Title).ToList(), 0);
        _on.Picked += TakeCard;
        foreach (var s in new[] { _x, _y, _size, _turn, _strength }) s.Changed += TakeCard;
        foreach (var c in new[] { _cover, _mirror, _show }) c.IsCheckedChanged += (_, _) => TakeCard();
        _windows.IsCheckedChanged += (_, _) => { if (!_filling) _ = Ui.Try("On the windows", SetWindowsAsync); };

        _hint.HorizontalAlignment = HorizontalAlignment.Center;
        _layoutHost = new Border
        {
            CornerRadius = new CornerRadius(8), ClipToBounds = true, Background = Brush.Parse("#2E3136"),
            Child = new Panel { Children = { new Viewbox { Margin = new Thickness(8), Child = new Panel { Children = { _layout, _names } } }, _hint } }
        };
        _picturesCard = Ui.Card(Ui.Column(8, _for, _shows, Ui.Text("Pictures", bold: true), _about, _layers.With(l => l.MaxHeight = 200), Ui.Row(_up, _down, _delete), _windows)).With(c => c.Padding = new Thickness(12));
        _layerCard = Ui.Card(Ui.Column(4, Ui.Text("Picture", bold: true), _on, _cover, _x, _y, _size, _turn, _strength, Ui.Row(_mirror, _show))).With(c => c.Padding = new Thickness(12));
        _builtCard = Ui.Card(Ui.Column(4, Ui.Text("Built", bold: true), _built)).With(c => { c.Padding = new Thickness(12); c.IsVisible = false; });
        _for.IsVisible = _shows.IsVisible = _layerCard.IsVisible = false;

        var left = Ui.Rows("*,Auto", _cars, _model.With(m => m.Margin = new Thickness(0, 10, 0, 0)));
        var ways = Ui.Wrap(_asLayout, _asCar, _asStickers);
        foreach (var w in ways.Children) w.Margin = new Thickness(0, 0, 18, 6);
        var middle = Ui.Rows("Auto,*,Auto", ways, new Panel { Children = { _layoutHost, _view, _busyBar } }, MakeStickers());
        var right = new ScrollViewer { Content = Ui.Column(10, Ui.Wrap(_add, _template, _build, _remove), _stickerCard, _picturesCard, _layerCard, _builtCard).With(c => c.Margin = new Thickness(0, 0, 12, 0)) };
        Content = Ui.Rows("Auto,Auto,*", Ui.Title("Livery Editor"), Mod.With(m => m.Margin = new Thickness(0, 10, 0, 12)), Ui.Columns("190,12,*,12,310", left, new Panel(), middle, new Panel(), right)).With(g => g.Margin = new Thickness(28, 22));
        _asLayout.IsChecked = true;
        UpdateButtons();
    }

    public override string? Unsaved => Mod.Unsaved ? "Livery Editor" : null;

    /// <summary>Not asked of the buttons: the one that was on still is while the next one tells.</summary>
    private Showing Now { get; set; }
    private bool ShowsStickers => Now == Showing.Stickers;

    // what the checks look at
    internal CarList Cars => _cars;
    internal ModelView View => _view;
    internal string? Opened { get; private set; }
    internal bool Idle => _busy == 0 && _drawing.IsCompleted && _redraw == null;
    internal LiveryProject? Project => _project;
    internal Liveries.Guide? GuideNow => _guide;
    internal byte[]? Picture => _picture;
    internal string Hint => _hint.IsVisible ? _hint.Text ?? "" : "";
    internal string BuiltText => _built.Text ?? "";
    internal PickBox ForBox => _for;
    internal PickBox OnBox => _on;
    internal PickBox ShowsBox => _shows;
    internal (SliderBox X, SliderBox Y, SliderBox Size, SliderBox Turn, SliderBox Strength) Sliders => (_x, _y, _size, _turn, _strength);
    internal CheckBox WindowsBox => _windows;
    internal LiveryScene LiveryScene => _scene;
    internal void ShowAs(int way) => new[] { _asLayout, _asCar, _asStickers }[way].IsChecked = true;

    private void Busy(int by) { _busy += by; _busyBar.IsVisible = _busy > 0; }

    private void Say(string? text)
    {
        (_hint.Text, _hint.IsVisible) = (text ?? "", text != null);
        if (text != null && Now != Showing.Layout) _view.Say(text);
    }

    public override async Task ShownAsync()
    {
        if (!App.Settings.GameFolderValid) { Say("Set up the game first (Game Setup)."); return; }
        if (_listedOf != App.Settings.GameFolder)
        {
            await _cars.ReadAsync(v => v.IsCar && v.Models.Count > 0);
            _listedOf = App.Settings.GameFolder;
        }
        // the vehicle open in the other vehicle tools
        if (!Mod.Unsaved && ConvertedCars.Vehicle is { } name && name != _vehicle?.Name && _cars.All.FirstOrDefault(v => v.Name == name) is { } wanted) await OpenAsync(wanted);
        // the converted car was picked or saved anew elsewhere
        else if (!Mod.Unsaved && _vehicle is { } open && ConvertedCars.Shown(open.Name, await ConvertedCars.OfAsync(open)) != _car) await OpenAsync(open);
        else if (_vehicle is { } same && _lookShown != null && (await CarLook.OfAsync(same, _car)).Key != _lookShown)
        {
            _lookShown = null;
            if (Now != Showing.Layout) await ShowCarAsync();
            await DrawAsync();
        }
    }

    // ---- the car, and what the livery is for ----

    internal async Task OpenAsync(VehicleInfo vehicle)
    {
        int open = ++_opens;
        Opened = null;
        Busy(1);
        Say($"Loading {vehicle.Title}…");
        try
        {
            // the car that was open keeps what was done to it, before its mod gives way to another
            if ((_dirty || _stickersDirty) && _vehicle != null) await SaveAsync();
            if (open != _opens) return;
            ConvertedCars.Vehicle = vehicle.Name;
            _cars.Show(vehicle);
            var car = await _model.ShowAsync(vehicle);
            if (open != _opens) return;
            _car = car;
            if (_car != null || _vehicle?.Name != vehicle.Name) _shop = _look = null;
            (_guide, _picture, _lookShown) = (null, null, null);
            if (_car != null && _car.Name != EditMod.Name)
            {
                var from = _before is { } was && was.Car == EditMod.Name ? was.Mod : EditMod.Name;
                // its livery is printed on the models in its own mod; nothing is open meanwhile, so the switch reads nothing again
                (_vehicle, _project) = (null, null);
                if (!await Mod.SwitchToAsync(_car.Name)) throw new InvalidOperationException($"{_car.Name} could not be opened, and the livery goes into it.");
                _before = (from, _car.Name);
                if (open != _opens) return;
            }
            else if (_car == null && _before is { } before)
            {
                _before = null;
                if (before.Car == EditMod.Name)
                {
                    // a livery for the game's own car must not go into the converted one's mod
                    (_vehicle, _project) = (null, null);
                    if (!await Mod.SwitchToAsync(before.Mod)) throw new InvalidOperationException($"{before.Mod} could not be opened again.");
                    if (open != _opens) return;
                }
            }
            _vehicle = vehicle;
            _builtCard.IsVisible = false;
            var project = await LiveryProject.LoadAsync(EditMod.Folder, vehicle.Name, _shop?.Look);
            if (open != _opens) return;
            (_project, _dirty, _stale) = (project, false, false);
            // one that is to be replaced is shown as the game has it until there is a picture
            if (_shop != null) _look = project.Layers.Any(l => l.Enabled) ? null : _shop;
            FillLayers(_project.Layers.FirstOrDefault());
            await FillForAsync(vehicle, open);
            if (open != _opens) return;
            if (Now != Showing.Layout) await ShowCarAsync();
            if (ShowsStickers) await ShowStickersAsync();
            await DrawAsync();
            if (open == _opens) Opened = vehicle.Name;
        }
        catch (Exception ex)
        {
            App.Log($"livery: {vehicle.Name}: {ex}");
            if (open == _opens) { _layout.Source = null; _names.Children.Clear(); Say(ex.Message); }
        }
        finally { Busy(-1); if (open == _opens) UpdateButtons(); }
    }

    /// <summary>Lists the liveries the shops sell for the car, to replace, those the mod replaces marked, and to look at. A converted car has none.</summary>
    private async Task FillForAsync(VehicleInfo vehicle, int open)
    {
        var goals = new List<ShopLivery?> { null };
        var titles = new List<string> { "Every car of this model" };
        var looks = new List<ShopLivery?> { null };
        if (_car == null)
        {
            try
            {
                var sold = await ShopLiveries.SoldAsync(vehicle.Name);
                looks.AddRange(sold);
                foreach (var l in sold.Where(l => l.TakesPicture))
                {
                    goals.Add(l);
                    titles.Add($"Shop livery: {l.Name}{(File.Exists(LiveryProject.FileOf(EditMod.Folder, vehicle.Name, l.Look)) ? " (yours)" : "")}");
                }
            }
            catch (Exception ex) { App.Log($"livery: {vehicle.Name}: {ex.Message}"); }
        }
        if (open != _opens) return;
        _goals = goals;
        _for.Fill(titles, Math.Max(0, goals.FindIndex(g => g?.Look == _shop?.Look)));
        _for.IsVisible = goals.Count > 1;
        _looks = looks;
        _shows.IsVisible = looks.Count > 1;
        PickLook();
    }

    /// <summary>Has the list say what the car is shown with.</summary>
    private void PickLook() => _shows.Fill(_looks.Select(l => l?.Name ?? "Your pictures").ToList(), Math.Max(0, _looks.FindIndex(l => l?.Look == _look?.Look)));

    // ---- the layout ----

    /// <summary>Draws the layout again a moment after the last change.</summary>
    private void Redraw()
    {
        _redraw?.Cancel();
        var cancel = _redraw = new CancellationTokenSource();
        _ = Later();
        async Task Later()
        {
            try { await Task.Delay(250, cancel.Token); } catch (TaskCanceledException) { return; }
            await DrawAsync();
            if (_redraw == cancel) _redraw = null;
        }
    }

    private async Task DrawAsync()
    {
        // one at a time, and only the last of those that wait
        var before = _drawing;
        var done = new TaskCompletionSource();
        _drawing = done.Task;
        await before;
        try
        {
            if (_vehicle is not { } vehicle || _project is not { } project) return;
            Busy(1);
            try
            {
                var look = _look;
                Liveries.Guide guide;
                string png, picture;
                _plain = null;
                if (look != null)
                {
                    (guide, png, picture, bool drawn) = await Liveries.ShopPreviewAsync(vehicle, look, project.Windows);
                    if (!drawn && look == _look) _plain = look.Name;
                }
                else (guide, png, picture) = await Liveries.PreviewAsync(vehicle, project, EditMod.Folder, _car);
                if (vehicle != _vehicle || project != _project || look != _look) return;
                var (shown, bytes) = await Task.Run(() => (new Bitmap(png), File.ReadAllBytes(picture)));
                if (vehicle != _vehicle || project != _project || look != _look) { shown.Dispose(); return; }
                (_guide, _picture) = (guide, bytes);
                ShowLayout(guide, shown);
                Say(null);
                PaintCar();
                if (Now != Showing.Layout && _scene.Loaded) _view.Say(_view.Problem ?? "");
            }
            finally { Busy(-1); }
        }
        catch (Exception ex)
        {
            App.Log($"livery: preview: {ex}");
            // the car stays, without the livery that was on it
            if (_look is { } not) { _picture = null; _layout.Source = null; _names.Children.Clear(); PaintCar(); Say($"{not.Name} can't be shown."); }
            else Say(ex.Message);
        }
        finally { done.SetResult(); UpdateButtons(); }
    }

    private void ShowLayout(Liveries.Guide guide, Bitmap picture)
    {
        (_names.Width, _names.Height) = (_layout.Width, _layout.Height) = (guide.Width, guide.Height);
        var was = _layout.Source as Bitmap;
        _layout.Source = picture;
        was?.Dispose();
        _names.Children.Clear();
        foreach (var v in guide.Views)
        {
            var name = new TextBlock { Text = v.Name.Length > 0 ? char.ToUpperInvariant(v.Name[0]) + v.Name[1..] : "", FontSize = 24, Opacity = 0.55, Foreground = Brushes.White };
            Canvas.SetLeft(name, v.Car[0]);
            Canvas.SetTop(name, v.Car[1] - 38);
            _names.Children.Add(name);
        }
    }

    // ---- the car in 3D ----

    private async Task ShowWayAsync()
    {
        bool car = Now != Showing.Layout, stickers = ShowsStickers;
        (_layoutHost.IsVisible, _view.IsVisible, _stickerPanel.IsVisible) = (!car, car, stickers);
        _picturesCard.IsVisible = _template.IsVisible = _build.IsVisible = _remove.IsVisible = !stickers;
        _add.Content = stickers ? "Add sticker" : "Add picture";
        if (stickers) _layerCard.IsVisible = _builtCard.IsVisible = _stickerCard.IsVisible = false;
        else { _stickerCard.IsVisible = false; FillLayerCard(); }
        UpdateButtons();
        // a car that is being opened is shown by that
        if (Opened == null) return;
        if (car && _lookShown == null) await ShowCarAsync(); else PaintCar();
        if (ShowsStickers) await ShowStickersAsync();
    }

    private async Task ShowCarAsync()
    {
        if (_vehicle is not { } vehicle) return;
        Busy(1);
        if (_lookShown == null) _view.Say($"Loading {vehicle.Title}…");
        try
        {
            var (car, windows) = (_car, _project?.Windows == true);
            var look = await CarLook.OfAsync(vehicle, car);
            var scene = await Vehicles.SceneAsync(vehicle, null, car, look);
            var guide = await Liveries.GuideAsync(vehicle, car, windows);
            var read = await Task.Run(() => LiveryScene.Read(scene.Glb, guide));
            if (vehicle != _vehicle || car != _car || windows != (_project?.Windows == true)) return;
            bool same = _lookShown != null;
            _scene.Take(read);
            _lookShown = look.Key;
            PaintCar(fit: !same);
        }
        catch (Exception ex)
        {
            App.Log($"livery: 3D: {ex}");
            Mod.Say(Severity.Warning, "Could not show the car", ex.Message);
            _view.Say("");
        }
        finally { Busy(-1); }
    }

    /// <summary>Shows the car with the livery's picture, and the sticker, as they are now.</summary>
    private void PaintCar(bool fit = false)
    {
        if (!_scene.Loaded || _lookShown == null) return;
        bool any = _picture != null && (_look != null || _project?.Layers.Any(l => l.Enabled) == true);
        _view.ShowNow(_scene.Make(any ? _picture : null, ShowsStickers ? _onGlass : null), fit);
    }

    // ---- the pictures ----

    /// <summary>The picture chosen in the list, as it is now.</summary>
    internal LiveryLayer? Selected => _layers.SelectedItem is LiveryLayer row ? _project?.Layers.FirstOrDefault(l => l.Id == row.Id) ?? row : null;

    internal void Select(int i) => _layers.SelectedIndex = i;

    private void FillLayers(LiveryLayer? select)
    {
        if (_project == null) return;
        FillList(select);
        FillLayerCard();
        UpdateButtons();
    }

    private void FillList(LiveryLayer? select)
    {
        _filling = true;
        _layers.ItemsSource = _project!.Layers.ToList();
        _layers.SelectedItem = select == null ? null : _project.Layers.FirstOrDefault(l => l.Id == select.Id);
        _filling = false;
    }

    private void FillLayerCard()
    {
        var l = Selected;
        _layerCard.IsVisible = l != null && !ShowsStickers;
        if (l == null) return;
        _filling = true;
        _on.Fill(LiveryLayer.Views.Select(v => v.Title).ToList(), Math.Max(0, Array.FindIndex(LiveryLayer.Views, v => v.Key == l.View)));
        (_cover.IsChecked, _mirror.IsChecked, _show.IsChecked) = (l.Cover, l.Mirror, l.Enabled);
        (_x.Value, _y.Value, _size.Value, _turn.Value, _strength.Value) = (l.X * 100, l.Y * 100, l.Size * 100, l.Turn, l.Strength * 100);
        _filling = false;
        Headers(l);
    }

    /// <summary>The sliders' names with their values, and which of them count.</summary>
    private void Headers(LiveryLayer l)
    {
        _x.Head = $"Along: {_x.Value:0.#} %";
        _y.Head = $"Up and down: {_y.Value:0.#} %";
        _size.Head = $"Width: {_size.Value:0} cm";
        _turn.Head = $"Turn: {_turn.Value:0}°";
        _strength.Head = $"Strength: {_strength.Value:0} %";
        bool whole = l.View == LiveryLayer.Whole;
        foreach (var s in new[] { _x, _y, _size, _turn }) s.IsEnabled = !l.Cover && !whole;
        _cover.IsEnabled = _mirror.IsEnabled = !whole;
    }

    /// <summary>The selected picture as the card has it now.</summary>
    private void TakeCard()
    {
        if (_filling || _project == null || Selected is not { } l) return;
        var now = l with
        {
            View = LiveryLayer.Views[Math.Max(0, _on.At)].Key, Cover = _cover.IsChecked == true,
            X = (float)(_x.Value / 100), Y = (float)(_y.Value / 100), Size = (float)(_size.Value / 100),
            Turn = (float)_turn.Value, Strength = (float)(_strength.Value / 100), Mirror = _mirror.IsChecked == true, Enabled = _show.IsChecked == true,
        };
        // where the views are on it, as the car is now
        if (now.View == LiveryLayer.Whole && now.Sheet == null) now = now with { Sheet = _guide?.Sheet };
        Headers(now);
        if (now == l) return;
        _project.Layers[_project.Layers.FindIndex(x => x.Id == l.Id)] = now;
        Changed();
        if (now.Where != l.Where) FillList(now);
        UpdateButtons();
        Redraw();
    }

    private void Changed()
    {
        _dirty = _stale = true;
        // the car is shown with it, not with the game's livery
        _look = null;
        PickLook();
    }

    /// <summary>Adds a picture: for the whole car if it has the template's shape, else for the sides; or a sticker.</summary>
    internal async Task AddAsync(string file)
    {
        if (ShowsStickers) { await AddStickerAsync(file); return; }
        if (_project is not { } project) return;
        var layer = new LiveryLayer { File = file, Title = Path.GetFileName(file) };
        var (w, h) = await Pictures.SizeAsync(file);
        // the layout may still be being drawn: without it a template would be taken for any picture
        if (_guide == null) await DrawAsync();
        if (_guide is { } g && w >= g.Width && Math.Abs(w * (double)g.Height / (h * (double)g.Width) - 1) < 0.002) layer = layer with { View = LiveryLayer.Whole, Sheet = g.Sheet };
        if (project != _project) return;
        project.Layers.Add(layer);
        Changed();
        FillLayers(layer);
        Redraw();
    }

    internal async Task SaveTemplateAsync(string to)
    {
        await Liveries.TemplateAsync(_guide!, to);
        Mod.Say(Severity.Success, "Template saved", "Paint on it, save only your layer as a PNG of the same size, and add it with Add picture.");
    }

    internal void DeleteLayer()
    {
        if (_project == null || Selected is not { } l) return;
        int i = _project.Layers.FindIndex(x => x.Id == l.Id);
        _project.Layers.RemoveAt(i);
        Changed();
        FillLayers(_project.Layers.ElementAtOrDefault(Math.Min(i, _project.Layers.Count - 1)));
        Redraw();
    }

    /// <summary>Moves the selected picture over (+1) or under (-1) its neighbour.</summary>
    internal void Move(int by)
    {
        if (_project == null || Selected is not { } l) return;
        int i = _project.Layers.FindIndex(x => x.Id == l.Id), j = i + by;
        if (j < 0 || j >= _project.Layers.Count) return;
        (_project.Layers[i], _project.Layers[j]) = (_project.Layers[j], _project.Layers[i]);
        Changed();
        FillLayers(l);
        Redraw();
    }

    private async Task SetWindowsAsync()
    {
        if (_project == null || _project.Windows == (_windows.IsChecked == true)) return;
        _project.Windows = _windows.IsChecked == true;
        Changed();
        UpdateButtons();
        // the surfaces that show it are others now
        if (Now != Showing.Layout) await ShowCarAsync(); else _lookShown = null;
        await DrawAsync();
    }

    // ---- into the mod ----

    /// <summary>Prints the livery on the car's models in the mod, or puts it in the shop livery's place. False: it wasn't done.</summary>
    internal async Task<bool> BuildAsync()
    {
        if (_vehicle is not { } vehicle || _project is not { } project || _building) return false;
        _building = true;
        Busy(1);
        UpdateButtons();
        // what is changed while it is printed stays unsaved
        (_dirty, _stale) = (false, false);
        try
        {
            await EditMod.RunAsync(async () =>
            {
                if (_shop is { } shop)
                {
                    var wrap = await Liveries.WrapAsync(vehicle, project, shop, EditMod.Folder);
                    foreach (var line in wrap.Lines) App.Log($"livery: {line}");
                    _built.Text = $"Your livery is in {EditMod.Name}, in the place of {shop.Name}.";
                    Mod.Say(Severity.Success, "Livery built", $"After installing, choose {shop.Name} for the {vehicle.Title} at a tuning shop.");
                    return;
                }
                var built = await Liveries.BuildAsync(vehicle, project, EditMod.Folder, _car);
                if (_car != null && await ModInstaller.PackageAsync(EditMod.Folder, EditMod.Name) is { } wrong) throw new InvalidOperationException(wrong);
                foreach (var line in built.Lines) App.Log($"livery: {line}");
                _built.Text = built.Added == 0 ? "Nothing was printed." : $"{built.Files.Count(f => f.EndsWith(".zft"))} models and the picture are in {EditMod.Name}." + (built.CloseOnly ? " It shows only up close." : "");
                if (built.Added == 0) Mod.Say(Severity.Warning, "No livery was printed", "None of the pictures is on the car's paint.");
                else if (built.CloseOnly) Mod.Say(Severity.Warning, "Livery built, seen only up close", "This car can carry a livery only on its closest model.");
                else if (built.Missed > 0.03) Mod.Say(Severity.Warning, "Livery built, with gaps", $"{built.Missed:P0} of the paint is without it: the car has more triangles than a livery can cover.");
                else Mod.Say(Severity.Success, "Livery built", "Press Install to put it into the game.");
            });
            _builtCard.IsVisible = !ShowsStickers;
            EditMod.Raise();
            FillLayers(Selected);
            await FillForAsync(vehicle, _opens);
            return true;
        }
        catch (Exception ex)
        {
            App.Log($"livery: build: {ex}");
            Changed();
            Mod.Say(Severity.Error, "Could not build the livery", ex.Message);
            return false;
        }
        finally { _building = false; Busy(-1); UpdateButtons(); }
    }

    private async Task RemoveAsync()
    {
        if (_vehicle == null || _project == null) return;
        if (!await App.ConfirmAsync($"Take {_vehicle.Title}'s livery out of {EditMod.Name}?",
            _shop == null ? "Install the mod again afterwards to make the car plain." : $"Install the mod again afterwards to have the shop's {_shop.Name} back.", "Remove", careful: true)) return;
        await TakeOutAsync();
    }

    internal async Task TakeOutAsync()
    {
        await Liveries.RemoveAsync(_project!, EditMod.Folder);
        _dirty = false;
        EditMod.Raise();
        await OpenAsync(_vehicle!);
    }

    private async Task SaveAsync()
    {
        await SaveStickersAsync();
        if (_project != null && _vehicle != null && _dirty)
        {
            _dirty = false;
            try { await _project.SaveAsync(EditMod.Folder); }
            catch { _dirty = true; throw; }
            FillLayers(Selected);
        }
        Mod.Unsaved = _dirty || _stickersDirty;
    }

    /// <summary>Another mod is open: its own conversion of this car is shown if it is one, else the game's car.</summary>
    private async Task ReloadAsync()
    {
        (_stickers, _stickersDirty) = (null, false);
        // also when the game's own was picked for its car while another mod was open
        var own = await Task.Run(() => SavedPartsMods.Read(EditMod.Folder));
        if (own is { Converted: true }) ConvertedCars.Pick(own.Vehicle, own);
        if (_vehicle is not { } vehicle) return;
        if (TopLevel.GetTopLevel(this) == null)
        {
            // another page's doing: read again when this one is shown
            (_vehicle, _project, _dirty, _lookShown, Opened) = (null, null, false, null, null);
            _cars.Show(null);
            UpdateButtons();
            return;
        }
        _dirty = false;
        if (_car != null && own?.Vehicle != vehicle.Name) ConvertedCars.Pick(vehicle.Name, (SavedPartsMod?)null);
        await OpenAsync(vehicle);
    }

    private void UpdateButtons()
    {
        bool open = _project != null, any = _project?.Layers.Any(l => l.Enabled) == true;
        _add.IsEnabled = open && (!ShowsStickers || _game != null && _windowIds.Count > 0);
        _template.IsEnabled = open && _guide != null;
        _filling = true;
        _windows.IsEnabled = open;
        // the shops' liveries are on the paint only
        _windows.IsVisible = _shop == null;
        _windows.IsChecked = _project?.Windows == true;
        _filling = false;
        _build.IsEnabled = any && !_building;
        _remove.IsEnabled = open && !_building && (_project!.Built.Count > 0 || File.Exists(LiveryProject.FileOf(EditMod.Folder, _project.Vehicle, _project.Look)));
        int at = Selected is { } l && open ? _project!.Layers.FindIndex(x => x.Id == l.Id) : -1;
        _up.IsEnabled = at >= 0 && at < _project!.Layers.Count - 1;
        _down.IsEnabled = at > 0;
        _delete.IsEnabled = at >= 0;
        _about.Text = !open ? "Pick a car" : _plain is { } own && _look != null ? $"{own} leaves the car in its own paint." : _project!.Layers.Count == 0 ? "None yet. A PNG with a clear background works best."
            : any && (_stale || _project.Built.Count == 0) ? "Not in the mod yet: press Build into mod." : _project.Built.Count > 0 ? "Built into this mod." : "All of them are hidden.";
        Mod.Unsaved = _dirty || _stickersDirty;
    }
}
