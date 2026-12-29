using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using GTA6TechStudio.Models;
using GTA6TechStudio.Scene;
using GTA6TechStudio.Services;

namespace GTA6TechStudio.Views;

/// <summary>Every vehicle of the game, whole: body, interior, glass, rims and tyres.</summary>
public sealed class VehiclesPage : PageBase
{
    private static readonly string[] Groups = { "All vehicles", "Cars", "Bikes and quads", "Vans, trucks, buses, trailers", "Emergency and military", "Boats", "Aircraft", "Other" };

    private List<VehicleInfo> _all = new();
    /// <summary>The game folder the list is of.</summary>
    private string? _listed;
    private VehicleInfo? _current;
    private string? _paint, _shown;   // linear RRGGBB, null: as the game's first version; the file in the view
    private bool _filling;
    private int _asked;

    private readonly TextBox _search = new() { Watermark = "Search vehicles" };
    private readonly ComboBox _group = new() { ItemsSource = Groups, SelectedIndex = 0, HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly ListBox _list;
    private readonly TextBlock _count = Ui.Text(size: 12, muted: true), _name = Ui.Text("", 20, bold: true, wrap: false), _about = Ui.Text(size: 13, muted: true, wrap: false);
    private readonly ComboBox _model = new() { Width = 210 }, _detail = new() { Width = 170 }, _part = new() { Width = 210, PlaceholderText = "Add-on parts" };
    private readonly WrapPanel _paints = new();
    private readonly Button _export, _bring, _edit;
    private readonly Bar _result;
    private bool _working;

    internal ModelView View { get; } = new();

    public VehiclesPage()
    {
        _list = Ui.List<VehicleInfo>(v => Ui.Column(0, Ui.Text(v.Title, 13, wrap: false), Ui.Text(v.Subtitle, 11, muted: true, wrap: false)));
        _list.SelectionChanged += async (_, _) => { if (_list.SelectedItem is VehicleInfo v && v != _current) await ChooseAsync(v); };
        _search.TextChanged += (_, _) => Filter();
        _group.SelectionChanged += (_, _) => Filter();
        _model.SelectionChanged += async (_, _) => { if (!_filling) await ShowAsync(); };
        _detail.SelectionChanged += async (_, _) => { if (!_filling) await ShowAsync(keep: true); };
        _part.SelectionChanged += async (_, _) => { if (!_filling) await ShowAsync(); };
        _export = Ui.Button("Export for Blender…", () => ExportAsync());
        _bring = Ui.Button("Put back from Blender…", () => BringAsync());
        ToolTip.SetTip(_export, "A .glb with everything the game's model has, and its textures beside it");
        ToolTip.SetTip(_bring, "Puts an edited .glb of this model into a mod. What wasn't edited stays exactly as it is.");
        _result = new Bar(Ui.Button("Close", () => _result!.IsVisible = false));
        _edit = Ui.Button("Edit its parts", EditAsync);
        var left = Ui.Rows("Auto,Auto,Auto,*", _search, _group.With(g => g.Margin = new Thickness(0, 8)), _count.With(c => c.Margin = new Thickness(4, 0, 0, 6)), Ui.Card(_list).With(c => c.Padding = new Thickness(6)));
        var tools = Ui.Wrap(_model, _detail, _part, Ui.Button("Whole vehicle", () => { if (_part.SelectedItem != null) _part.SelectedItem = null; else View.Reset(); }), _export, _bring, _edit);
        var right = Ui.Rows("Auto,Auto,Auto,Auto,*", Ui.Column(0, _name, _about), tools.With(t => t.Margin = new Thickness(0, 10, 0, 0)), _result.With(r => r.Margin = new Thickness(0, 6, 0, 6)), _paints, View.With(v => v.Margin = new Thickness(0, 4, 0, 0)));
        Content = Ui.Rows("Auto,*", Ui.Title("Vehicle Browser").With(t => t.Margin = new Thickness(0, 0, 0, 14)), Ui.Columns("290,16,*", left, new Panel(), right)).With(g => g.Margin = new Thickness(28, 22));
        View.Say("Choose a vehicle");
        Buttons();
    }

    internal IReadOnlyList<VehicleInfo> All => _all;
    internal IReadOnlyList<VehicleInfo> Listed => _list.ItemsSource as IReadOnlyList<VehicleInfo> ?? Array.Empty<VehicleInfo>();
    internal IReadOnlyList<string> Paints => _paints.Children.OfType<Button>().Select(b => (string)b.Tag!).ToList();
    internal string? Shown => _shown;
    internal void Search(string words) => _search.Text = words;
    internal void Pick(VehicleInfo v) => _list.SelectedItem = v;
    internal ComboBox DetailBox => _detail;
    internal ComboBox ModelBox => _model;
    internal ComboBox PartBox => _part;
    internal Bar Result => _result;
    internal bool CanTrip => _export.IsEnabled && _bring.IsEnabled;

    public override async Task ShownAsync()
    {
        if (!App.Settings.GameFolderValid) { _count.Text = "Set up the game first (Game Setup)."; return; }
        if (_listed != App.Settings.GameFolder)
        {
            _count.Text = "Reading the vehicles…";
            var game = App.Settings.GameFolder;
            _all = await Vehicles.AllAsync(again: _listed != null);
            _listed = game;
            Filter();
        }
        // a car may have been saved since
        else if (_current != null) FillModels(_current);
    }

    private void Filter()
    {
        var words = (_search.Text ?? "").Trim();
        var group = _group.SelectedIndex > 0 ? Groups[_group.SelectedIndex] : null;
        var found = _all.Where(v => (group == null || v.Group == group) &&
            (words.Length == 0 || v.Name.Contains(words, StringComparison.OrdinalIgnoreCase) || v.Title.Contains(words, StringComparison.OrdinalIgnoreCase) || v.ClassLabel.Contains(words, StringComparison.OrdinalIgnoreCase))).ToList();
        _list.ItemsSource = found;
        if (_current != null && found.Contains(_current)) _list.SelectedItem = _current;
        _count.Text = $"{found.Count:N0} of {_all.Count:N0}";
    }

    private sealed record Choice(string Label, SavedPartsMod? Car = null, string? Entry = null) { public override string ToString() => Label; }

    private void FillModels(VehicleInfo v)
    {
        var had = (_model.SelectedItem as Choice)?.Car?.Folder;
        var models = SavedPartsMods.All().Where(m => m.Vehicle == v.Name).Select(m => new Choice($"Mod: {m.Name}", m)).Prepend(new("The game's own")).ToList();
        _filling = true;
        _model.ItemsSource = models;
        _model.SelectedItem = models.FirstOrDefault(m => m.Car?.Folder == had) ?? models[0];
        _model.IsVisible = models.Count > 1;
        _filling = false;
    }

    private async Task ChooseAsync(VehicleInfo v)
    {
        _current = v;
        _paint = null;
        _result.IsVisible = false;
        (_name.Text, _about.Text) = (v.Title, v.Subtitle);
        _model.SelectedItem = null;
        FillModels(v);
        _filling = true;
        _detail.ItemsSource = new[] { new Choice("High detail", Entry: v.High), new Choice("Medium detail", Entry: v.Medium), new Choice("Low detail", Entry: v.Low) }.Where(c => c.Entry != null).ToList();
        _detail.SelectedIndex = 0;
        _part.ItemsSource = v.Parts.Select(p => new Choice(PartNames.Friendly(VehiclePart.LabelOf(v, p).Replace(' ', '_')), Entry: p)).ToList();
        _part.SelectedItem = null;
        _part.IsVisible = v.Parts.Count > 0;
        _filling = false;
        _paints.Children.Clear();
        await Task.WhenAll(ShowAsync(), PaintsAsync(v));
    }

    private async Task PaintsAsync(VehicleInfo v)
    {
        List<string> paints;
        try { paints = await Vehicles.PaintsAsync(v.Name); }
        catch (Exception ex) { App.Log($"paints of {v.Name}: {ex.Message}"); return; }
        if (_current != v) return;
        foreach (var (hex, i) in paints.Distinct().Select((p, i) => (p, i)))
        {
            var swatch = Ui.Button("", () => { _paint = hex; Mark(); return ShowAsync(keep: true); });
            (swatch.Width, swatch.Height, swatch.Margin, swatch.Tag, swatch.Padding) = (28, 28, new Thickness(0, 0, 6, 6), hex, new Thickness(0));
            swatch.Content = new Border { Width = 22, Height = 22, CornerRadius = new CornerRadius(3), Background = new SolidColorBrush(OnScreen(hex)) };
            ToolTip.SetTip(swatch, $"Game paint {i + 1}");
            _paints.Children.Add(swatch);
        }
        Mark();
    }

    private void Mark()
    {
        var on = _paint ?? Paints.FirstOrDefault();
        foreach (var b in _paints.Children.OfType<Button>()) (b.BorderThickness, b.BorderBrush) = (new Thickness(2), (string)b.Tag! == on ? Ui.Accent : Brushes.Transparent);
    }

    /// <summary>The game's paints are linear.</summary>
    internal static Color OnScreen(string hex)
    {
        int n = int.Parse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        static byte Encode(int v) => (byte)Math.Round(255 * (v / 255.0 is var s && s <= 0.0031308 ? 12.92 * s : 1.055 * Math.Pow(s, 1 / 2.4) - 0.055));
        return Color.FromRgb(Encode(n >> 16 & 255), Encode(n >> 8 & 255), Encode(n & 255));
    }

    internal async Task PaintAsync(string hex) { _paint = hex; Mark(); await ShowAsync(keep: true); }

    /// <summary>Shows what is chosen: the vehicle, or one of its add-on parts.</summary>
    internal async Task ShowAsync(bool keep = false)
    {
        if (_current is not { } v || (_detail.SelectedItem as Choice)?.Entry is not { } entry) return;
        int asked = ++_asked;
        _shown = null;
        Buttons();
        if (!keep) View.Clear();
        var part = _part.SelectedItem as Choice;
        var car = (_model.SelectedItem as Choice)?.Car;
        View.Say(View.Scene != null ? "" : $"Opening {part?.Label ?? car?.Name ?? v.Title}…", busy: true);
        try
        {
            var glb = part != null ? (car?.PlainFileOf(part.Entry!) is { } own ? await Vehicles.ConvertModAsync(part.Entry!, own, car.Name) : await Vehicles.ConvertAsync(part.Entry!)) : await WholeAsync(v, entry, car);
            // the next one is made into the same file: this one is read before another can be asked for
            if (asked != _asked || !await View.ShowAsync(glb, keep) || asked != _asked) return;
            _shown = glb;
        }
        catch (Exception ex)
        {
            App.Log($"vehicles: {v.Name}: {ex}");
            if (asked != _asked) return;
            View.Clear();
            View.Say($"{v.Title} can't be shown: {ex.Message.Split('\n')[0]}");
        }
        Buttons();
    }

    /// <summary>The model in pieces, which say what each surface is made of; where that can't be done, as it is.</summary>
    private async Task<string> WholeAsync(VehicleInfo v, string entry, SavedPartsMod? car)
    {
        try { return (await Vehicles.SceneAsync(v, _paint, car, seen: entry == v.Models.First() ? null : entry)).Glb; }
        catch (ToolException ex) { App.Log($"vehicles: {v.Name} in pieces: {ex.Message}"); }
        return await Vehicles.GlbAsync(v, entry, _paint ?? car?.Paint, car);
    }

    private void Buttons()
    {
        _export.IsEnabled = _bring.IsEnabled = _shown != null && !_working;
        _edit.IsEnabled = _current?.Models.Count > 0;
        _model.IsEnabled = _detail.IsEnabled = _part.IsEnabled = _current != null;
        if (_current == null) _model.IsVisible = _part.IsVisible = false;
    }

    /// <summary>Opens the vehicle, or the mod chosen for it, in the Part Editor.</summary>
    private async Task EditAsync()
    {
        if (_current is not { } v) return;
        var (car, paint) = ((_model.SelectedItem as Choice)?.Car, _paint);
        var page = (PartsPage)App.MainWindow.Navigate("Part Editor");
        await (car != null ? page.OpenSavedAsync(car.Folder) : page.OpenAsync(v, paint));
    }

    /// <summary>The model that is chosen: an add-on part, or the vehicle at the chosen distance.</summary>
    private string? Chosen => ((_part.SelectedItem ?? _detail.SelectedItem) as Choice)?.Entry;

    private async Task WorkAsync(string doing, string failed, Func<Task> work)
    {
        if (_working) return;
        _working = true;
        Buttons();
        _result.Show(Severity.Info, doing);
        try { await work(); }
        catch (Exception ex)
        {
            App.Log($"vehicles: {failed}: {ex}");
            _result.Show(Severity.Error, failed, ex.Message.Trim());
        }
        finally { _working = false; Buttons(); }
    }

    /// <param name="to">where to, asked for when not given</param>
    internal async Task ExportAsync(string? to = null)
    {
        if (_working || _current == null || Chosen is not { } entry) return;
        var car = (_model.SelectedItem as Choice)?.Car;
        if ((to ?? await Ui.SaveAsAsync(Path.GetFileNameWithoutExtension(entry) + (car == null ? "" : "-" + car.Name) + ".glb", "glb")) is not { } file) return;
        await WorkAsync("Exporting…", "Not exported", async () =>
        {
            var done = await BlenderTrip.ExportAsync(entry, car, file);
            _result.Show(Severity.Success, $"Exported {Path.GetFileName(done.File)}", $"{done.Pieces} pieces, {done.Vertices:N0} points{(done.Textures == null ? "" : ", textures in the folder beside it")}.\nIn Blender leave the material names and the UV map \"UVMap.001\" as they are, and export as glTF Binary (.glb).");
        });
    }

    /// <param name="glb">the edited file, and <paramref name="name"/> the new mod's name; asked for when not given</param>
    internal async Task BringAsync(string? glb = null, string? name = null)
    {
        if (_working || _current is not { } v || Chosen is not { } entry) return;
        var car = (_model.SelectedItem as Choice)?.Car;
        if ((glb ?? await Ui.PickModelAsync($"The edited .glb of {Path.GetFileNameWithoutExtension(entry)}")) is not { } file) return;
        if (car == null && (name ??= (await Choose.TextAsync("Name of the new mod", ModInstaller.NameOf($"{v.Title}-edited"), "Letters, numbers, - and _. To put it into a mod you have, choose that mod above first.", "Make the mod"))?.Trim()) == null) return;
        BlenderTrip.Brought? done = null;
        await WorkAsync("Putting it back…", "Not put back", async () => done = await BlenderTrip.BringAsync(v, entry, car, file, name ?? "", () =>
            App.ConfirmAsync("Use it for this car?", $"{Path.GetFileName(file)} was exported from another car, or from this one before it was saved again in the Part Editor or Car Converter.\n\nIt can be put on the {v.Title} all the same. Its materials are then matched by their numbers and may be the wrong ones.", "Use it", careful: true)));
        if (done == null) return;
        if (done.Folder == null) { _result.Show(done.Unchanged ? Severity.Info : Severity.Error, done.Unchanged ? "Nothing to put back" : "Not put back", done.Said); return; }
        var lines = new List<string> { $"{done.Edited} edited, {done.Same} exactly as before{(done.Gone > 0 ? $", {done.Gone} taken off" : "")}. {done.Folder}" };
        if (!done.Exact) lines.Add("The file has no point numbers (an older export, or its UV maps were taken out): pieces were matched by their materials and nearness.");
        if (done.Older) lines.Add("The file was exported from an earlier version of this mod's model: what was changed in the model since then is not in it.");
        lines.AddRange((done.Refused ?? Array.Empty<string>()).Take(4).Select(r => "Left as it was: " + r));
        if (_part.SelectedItem == null && _detail.ItemCount > 1) lines.Add("From other distances the car looks as before: do the same for the other details.");
        lines.Add("Install or share it with Edit its parts, or in the Mod Manager.");
        _result.Show(!done.Exact || done.Refused is { Count: > 0 } ? Severity.Warning : Severity.Success, $"Saved in {Path.GetFileName(done.Folder)}", string.Join("\n", lines));
        if (_current != v) return;
        FillModels(v);
        _filling = true;
        _model.SelectedItem = _model.Items.OfType<Choice>().FirstOrDefault(c => c.Car?.Folder == done.Folder) ?? _model.SelectedItem;
        _filling = false;
        await ShowAsync(keep: true);
    }
}
