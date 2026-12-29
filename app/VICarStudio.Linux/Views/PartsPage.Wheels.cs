using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using GTA6TechStudio.Services;

namespace GTA6TechStudio.Views;

/// <summary>The Wheels tab: the rims and tyres on the left, their colours and sizes on the right.</summary>
public sealed partial class PartsPage
{
    private static readonly string[] Layers = { "Colour", "Second colour", "Third colour" };

    private readonly ListBox _wheels = new() { ItemsPanel = new FuncTemplate<Panel?>(() => new WrapPanel()) };
    private ToggleButton _rims = null!, _tyres = null!;
    private ToggleButton[] _axles = Array.Empty<ToggleButton>();
    private StackPanel _kinds = null!;
    private Button _importWheel = null!, _turnWheel = null!, _gameWheel = null!;
    private readonly StackPanel _wheelPanel = Ui.Column(10).With(p => p.Margin = new Thickness(0, 0, 10, 0)), _sizeRows = Ui.Column(8);
    private readonly TextBlock _wheelTitle = Ui.Text("", 17, bold: true), _wheelAbout = Ui.Text(size: 12, muted: true);
    private readonly (Border Chip, Button Back, ComboBox Finish, WrapPanel Paints)[] _colours = new (Border, Button, ComboBox, WrapPanel)[3];
    private readonly Dictionary<string, (TextBlock Name, NumericUpDown Number, Slider Slider, Button Back)> _wheelSizes = new();
    /// <summary>The folder with the pictures of the game's rims and tyres, once they are drawn.</summary>
    private string? _pictures;
    private readonly Dictionary<string, Bitmap?> _bitmaps = new();
    private readonly Dictionary<string, string?> _ownPictures = new();
    private string _wheelsOf = "";

    private void BuildWheels()
    {
        _rims = Toggle("Rims", () => Desk(d => d.Tyres = false));
        _tyres = Toggle("Tyres", () => Desk(d => d.Tyres = true));
        _kinds = Ui.Row(_rims, _tyres);
        _kinds.Margin = new Thickness(0, 0, 0, 8);
        _wheels.Classes.Add("plain");
        ScrollViewer.SetHorizontalScrollBarVisibility(_wheels, ScrollBarVisibility.Disabled);
        _wheels.SelectionChanged += (_, _) => { if (!_syncing && _wheels.SelectedItem is ListBoxItem { Tag: WheelModel m }) _desk?.PutWheel(m); };
        _importWheel = Ui.Button("Import a rim ▾", () => { });
        _importWheel.Flyout = MenuOf(("From a model file (.glb, .zip)…", PickWheelAsync), ("From Forza Horizon 6…", async () => { if (await Choose.ForzaAsync(wheels: true) is { } file) await ImportWheelAsync(file); }));
        _turnWheel = Ui.Button("Turn it round", TurnWheelAsync);
        ToolTip.SetTip(_turnWheel, "For one that shows its back: the other side comes out");
        _gameWheel = Ui.Button("Use this car's own", () => Desk(d => { if (d.StockWheel is { } own) d.PutWheel(own); }));
        _wheelPanel.Children.AddRange(new Control[] { Ui.Column(2, _wheelTitle, _wheelAbout), Ui.Wrap(_turnWheel, _gameWheel) });

        for (int l = 0; l < 3; l++)
        {
            int layer = l;
            var chip = new Border { Width = 70, Height = 18, CornerRadius = new CornerRadius(4) };
            var finish = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch, PlaceholderText = "Its own" };
            finish.SelectionChanged += (_, _) => { if (!_syncing && finish.SelectedItem is Named { Value: { } n } && _desk?.Wheels is { } w) _desk.FinishWheel(layer, w.Catalog.Finishes.First(f => f.Name == n)); };
            var paints = new WrapPanel();
            var open = new Button { Content = chip, Padding = new Thickness(6, 5) };
            var flyout = new Flyout { Placement = PlacementMode.Left, Content = Ui.Column(10, Labelled("Finish", finish), new ScrollViewer { MaxHeight = 380, Content = paints }).With(c => c.Width = 300) };
            flyout.Opening += (_, _) => FillPaints(layer);
            open.Flyout = flyout;
            var back = Ui.Button("↺", () => Desk(d => d.UnpaintWheel(layer)));
            ToolTip.SetTip(back, "As the game has it");
            _colours[l] = (chip, back, finish, paints);
            _wheelPanel.Children.Add(Ui.Columns("*,Auto,6,34", Ui.Text(Layers[l], 13), open, new Panel(), back));
        }
        _axles = new[] { "Both axles", "Front", "Rear" }.Select((n, i) => Toggle(n, () => Desk(d => d.Axle = i))).ToArray();
        _wheelPanel.Children.AddRange(new Control[] { Ui.Wrap(_axles).With(w => w.Margin = new Thickness(0, 6, 0, -8)), _sizeRows });
    }

    /// <summary>The rows of the sizes, as soon as the game's options are known.</summary>
    private void BuildSizes(WheelMod wheels)
    {
        foreach (var s in wheels.Catalog.Sizes)
        {
            double a = Math.Round(s.Min * s.Scale, s.Decimals), b = Math.Round(s.Max * s.Scale, s.Decimals), low = Math.Min(a, b), high = Math.Max(a, b);
            var name = Ui.Text(s.Name, 13);
            if (s.Tip.Length > 0) ToolTip.SetTip(name, s.Tip);
            var number = new NumericUpDown { ShowButtonSpinner = false, Minimum = (decimal)low, Maximum = (decimal)high, ClipValueToMinMax = true, FormatString = s.Decimals > 0 ? "0.#" : "0", MinWidth = 0, Width = 62, FontSize = 12, Padding = new Thickness(6, 4) };
            number.ValueChanged += (_, e) => { if (!_syncing) Desk(d => d.SizeWheel(s, (double?)e.NewValue)); };
            var slider = new Slider { Minimum = low, Maximum = high, TickFrequency = s.Decimals > 0 ? 0.5 : 1, IsSnapToTickEnabled = true };
            slider.PropertyChanged += (_, e) => { if (!_syncing && e.Property == RangeBase.ValueProperty) _desk?.SizeWheel(s, slider.Value, moving: true); };
            var back = Ui.Button("↺", () => Desk(d => d.SizeWheel(s, null)));
            ToolTip.SetTip(back, "As the game has it");
            _wheelSizes[s.Id] = (name, number, slider, back);
            _sizeRows.Children.Add(Ui.Column(0, Ui.Columns("*,Auto,4,20,34", name, number, new Panel(), Ui.Text(s.Unit, 12, muted: true), back), slider));
        }
    }

    // ---- reading ----

    private bool _readingWheels, _dressing;

    private async Task ReadWheelsAsync()
    {
        if (_desk is not { } d || _readingWheels) return;
        _readingWheels = true;
        try
        {
            var wheels = await d.Bench.WheelsAsync(Say);
            Sync();
            if (_pictures == null)
            {
                Say("Drawing the rims and tyres (only the first time)…");
                _pictures = await WheelPictures.FolderAsync();
            }
            foreach (var w in wheels.Imported) await OwnPictureAsync(wheels, w);
        }
        finally { _readingWheels = false; Say(null); }
        Sync();
        // another car was opened meanwhile
        if (_desk != d && _desk is { Tab: PartTab.Wheels, Wheels: null }) await ReadWheelsAsync();
    }

    /// <summary>A saved car's wheels are read anew.</summary>
    private void WheelsAgain()
    {
        if (_desk is { Tab: PartTab.Wheels, Wheels: null } && !_busy) _ = Ui.Try("Wheels", ReadWheelsAsync);
    }

    private async Task OwnPictureAsync(WheelMod wheels, ImportedWheel w)
    {
        try { _ownPictures[KeyOf(w)] = await wheels.PictureAsync(w); }
        catch (Exception ex) { App.Log($"wheel picture {w.Model}: {ex.Message}"); _ownPictures[KeyOf(w)] = null; }
    }

    private static string KeyOf(ImportedWheel w) => $"{w.Model}|{w.From}|{w.Flip}";

    /// <summary>Has the changed wheels made to be looked at, on every tab.</summary>
    private async Task DressAsync()
    {
        if (_desk is not { } d || _dressing) return;
        _dressing = true;
        try { if (await d.Bench.ShowWheelsAsync() && _desk == d) View.ShowNow(d.Picture()); }
        catch (Exception ex)
        {
            App.Log($"wheels of {d.Bench.Vehicle.Name}: {ex}");
            if (_desk == d) _result.Show(Severity.Error, "These wheels can't be shown", ex.Message);
        }
        finally { _dressing = false; }
        if (_desk != d) await DressAsync();
    }

    // ---- showing ----

    private Bitmap? PictureOf(string? file)
    {
        if (file == null) return null;
        if (_bitmaps.TryGetValue(file, out var known)) return known;
        try { using var s = File.OpenRead(file); return _bitmaps[file] = Bitmap.DecodeToWidth(s, 96); }
        catch (Exception ex) { App.Log($"wheel picture {file}: {ex.Message}"); return _bitmaps[file] = null; }
    }

    private void FillWheels(PartsDesk d, string text, string? style)
    {
        (_rims.IsChecked, _tyres.IsChecked) = (!d.Tyres, d.Tyres);
        var all = d.HasWheels ? d.WheelChoices(text, style) : new();
        string? File(WheelModel m, ImportedWheel? own) => own != null ? _ownPictures.GetValueOrDefault(KeyOf(own)) : _pictures == null ? null : WheelPictures.Of(_pictures, m.Model);
        var of = $"{_pictures} {string.Join("|", all.Select(w => w.Own == null ? w.Model.Model : $"{KeyOf(w.Own)} {File(w.Model, w.Own)}"))}";
        if (of != _wheelsOf)
        {
            _wheelsOf = of;
            _wheels.ItemsSource = all.Select(w =>
            {
                var name = w.Own == null ? w.Model.Name : Path.GetFileNameWithoutExtension(w.Own.From);
                var tile = new ListBoxItem
                {
                    Tag = w.Model, Padding = new Thickness(6), Width = 98,
                    Content = Ui.Column(4, new Image { Source = PictureOf(File(w.Model, w.Own)), Width = 80, Height = 80 }, Ui.Text(name, 11, wrap: false).With(t => t.TextAlignment = TextAlignment.Center))
                };
                ToolTip.SetTip(tile, w.Own == null ? w.Model.Model : $"Made from {w.Own.From}, in the place of the game's {w.Model.Name} ({w.Model.Model})");
                return tile;
            }).ToList();
        }
        var now = d.HasWheels ? d.WheelNow?.Model : null;
        var at = (_wheels.ItemsSource as List<ListBoxItem>)?.FirstOrDefault(i => ((WheelModel)i.Tag!).Model == now);
        if (_wheels.SelectedItem != at) { _wheels.SelectedItem = at; if (at != null) _wheels.ScrollIntoView(at); }
    }

    private static IBrush BrushOf(int rgb) => new SolidColorBrush(Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb));

    private void ShowWheels(PartsDesk d)
    {
        var w = d.Wheels!;
        if (_wheelSizes.Count == 0) BuildSizes(w);
        var name = d.Bench.Vehicle.Name;
        var now = d.WheelNow;
        var own = now == null ? null : w.ImportOf(now.Model);
        _wheelTitle.Text = now == null ? $"A {(d.Tyres ? "tyre" : "rim")} of its own" : own != null ? $"Your {(d.Tyres ? "tyre" : "rim")}: {Path.GetFileNameWithoutExtension(own.From)}" : now.Name;
        int versions = w.Versions(name);
        _wheelAbout.Text = (now == null || own != null ? "" : now.Style) + (versions > 1 ? $"{(now == null || own != null ? "" : "  ·  ")}The game has {versions} versions of this car: all of them get it." : "");
        _turnWheel.IsVisible = own?.Source is { } from && File.Exists(from);
        _gameWheel.IsVisible = (d.Tyres ? d.WheelsNow.Tyre : d.WheelsNow.Rim) != null && d.StockWheel != null;
        var colours = w.ColorsOf(name);
        for (int l = 0; l < 3; l++)
        {
            var row = _colours[l];
            row.Chip.Background = colours[l] is { } c ? BrushOf(c) : Brushes.Transparent;
            row.Chip.Child = colours[l] == null ? Ui.Text("Its own", 11).With(t => t.HorizontalAlignment = HorizontalAlignment.Center) : null;
            row.Finish.ItemsSource ??= w.Catalog.Finishes.Select(f => new Named(f.Name, f.Name)).ToList();
            row.Finish.SelectedItem = ((List<Named>)row.Finish.ItemsSource).FirstOrDefault(f => f.Value == w.FinishOf(name, l)?.Name);
            row.Back.IsVisible = d.WheelsNow.Paints[l] != 0 || d.WheelsNow.Finishes[l] != 0;
        }
        for (int i = 0; i < 3; i++) _axles[i].IsChecked = d.Axle == i;
        foreach (var s in w.Catalog.Sizes)
        {
            var row = _wheelSizes[s.Id];
            var (value, differs, changed) = d.WheelSizeNow(s);
            row.Name.FontWeight = changed ? FontWeight.SemiBold : FontWeight.Normal;
            row.Back.IsVisible = changed;
            if (s.Id == WheelCatalog.Height)
            {
                bool has = w.HasHeights(name);
                (row.Number.IsEnabled, row.Slider.IsEnabled) = (has, has);
                ToolTip.SetTip(row.Name, has ? s.Tip : "The game has no ride heights for this vehicle");
            }
            row.Number.Watermark = differs ? "differs" : s.Absolute ? "own" : "0";
            if (row.Number.Value != (decimal?)value) row.Number.Value = (decimal?)value;
            // what is under the pointer isn't moved
            var at = value ?? (s.Absolute ? Math.Round(0.72 * s.Scale, s.Decimals) : 0);
            if (!row.Slider.IsPointerOver || value == null) row.Slider.Value = at;
        }
    }

    private void FillPaints(int layer)
    {
        if (_desk?.Wheels is not { } w || _colours[layer].Paints is not { Children.Count: 0 } list) return;
        // greys first, then around the colour wheel
        static (int, double) Order(int rgb)
        {
            double r = (rgb >> 16) / 255.0, g = (rgb >> 8 & 255) / 255.0, b = (rgb & 255) / 255.0, max = Math.Max(r, Math.Max(g, b)), d = max - Math.Min(r, Math.Min(g, b));
            if (max == 0 || d / max < 0.16) return (-1, 1 - max);
            double hue = max == r ? (g - b) / d : max == g ? 2 + (b - r) / d : 4 + (r - g) / d;
            return ((int)Math.Floor((hue + 6.5) % 6 * 2), 1 - max);
        }
        foreach (var p in w.Catalog.Paints[layer].DistinctBy(p => p.Color).OrderBy(p => Order(p.Color)))
        {
            var chip = Ui.Button("", () => Desk(d => d.PaintWheel(layer, p.Part)));
            (chip.Width, chip.Height, chip.Background, chip.Margin, chip.Padding) = (26, 26, BrushOf(p.Color), new Thickness(2), new Thickness(0));
            ToolTip.SetTip(chip, $"#{p.Color:X6}");
            list.Children.Add(chip);
        }
    }

    // ---- rims and tyres from outside the game ----

    private async Task PickWheelAsync()
    {
        var found = await App.MainWindow.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "A model of a wheel", FileTypeFilter = new[] { new FilePickerFileType("Wheel models") { Patterns = new[] { "*.glb", "*.GLB", "*.zip", "*.ZIP" } } }
        });
        if (found.Count > 0 && found[0].TryGetLocalPath() is { } file) await ImportWheelAsync(file);
    }

    /// <param name="go">what to do when other vehicles of the game have the model it takes the place of; asked when null</param>
    internal Task ImportWheelAsync(string file, Func<string, Task<bool>>? go = null) => _desk is not { HasWheels: true } d ? Task.CompletedTask
        : WhileAsync($"Opening {Path.GetFileName(file)}…", d.Tyres ? "The tyre could not be made" : "The rim could not be made", async () =>
    {
        var what = d.Tyres ? "tyre" : "rim";
        if (await d.WheelSlotAsync() is not var (slot, others)) throw new ToolException($"Every {what} of the game that fits this vehicle is a vehicle's own or holds an import already.");
        if (others.Count > 0)
        {
            var text = $"Every {what} of the game that fits is on some vehicle already. Yours takes the place of the {slot.Name}, so these get it too: {string.Join(", ", others.Take(8))}{(others.Count > 8 ? $" and {others.Count - 8} more" : "")}.";
            if (!await (go ?? (t => App.ConfirmAsync("Other vehicles get it too", t, "Go on")))(text)) return;
        }
        var made = await d.ImportWheelAsync(file, slot, false, Say);
        await OwnPictureAsync(d.Wheels!, made);
        _result.Show(Severity.Success, $"Your {what} is on", $"It takes the place of the game's {slot.Name}. If it shows its back, turn it round.");
    });

    internal Task TurnWheelAsync() => _desk is not { WheelNow: { } slot } d || d.Wheels!.ImportOf(slot.Model) is not { Source: { } source } own ? Task.CompletedTask
        : WhileAsync("Turning it round…", "It could not be turned round", async () => await OwnPictureAsync(d.Wheels!, await d.ImportWheelAsync(source, slot, !own.Flip, Say)));
}
