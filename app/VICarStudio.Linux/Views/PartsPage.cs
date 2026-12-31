using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Data;
using Avalonia.Data.Converters;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using GTA6TechStudio.Models;
using GTA6TechStudio.Scene;
using GTA6TechStudio.Services;

namespace GTA6TechStudio.Views;

/// <summary>A line of the list of parts.</summary>
public sealed class PartRow : ObservableObject
{
    public int Id { get; init; }
    private string _label = "", _detail = "";
    private double _opacity = 1;
    private IBrush? _colour;
    public string Label { get => _label; set => SetProperty(ref _label, value); }
    public string Detail { get => _detail; set => SetProperty(ref _detail, value); }
    public double Opacity { get => _opacity; set => SetProperty(ref _opacity, value); }
    public IBrush? Colour { get => _colour; set => SetProperty(ref _colour, value); }
}

/// <summary>Moves, turns, resizes, replaces, adds and takes off the parts of a vehicle, with its upgrades, lamps and license plates. What it does is in <see cref="PartsDesk"/>.</summary>
public sealed partial class PartsPage : PageBase
{
    private sealed record Named(string Name, string? Value) { public override string ToString() => Name; }
    private sealed record Place(string Name, string Bone, string Detail);
    private sealed record PlateRow(uint? Part, string Name, string Detail);

    private static readonly (string, string)[] Lights = { ("White", "FFFFFF"), ("Warm white", "FFC27A"), ("Yellow", "FFD000"), ("Orange", "FF6A00"), ("Red", "FF0000"), ("Pink", "FF1E9B"), ("Purple", "7A1EFF"), ("Blue", "1440FF"), ("Ice blue", "8CC8FF") };
    private static readonly (string, string)[] Paints = { ("White", "F2F2F0"), ("Silver", "A9ADB2"), ("Black", "0A0A0C"), ("Red", "A80F12"), ("Orange", "E0560B"), ("Yellow", "F2C200"), ("Green", "0F6B35"), ("Teal", "13A3A1"), ("Blue", "123FA8"), ("Purple", "5A2391"), ("Pink", "E8458F") };

    private PartsDesk? _desk;
    private EngineSound? _engine;
    private bool _busy, _syncing;
    private string _groupsOf = "", _upgradesOf = "", _choicesOf = "";

    // ---- top ----
    private readonly TextBlock _car = Ui.Text("No vehicle open", 15, muted: true, wrap: false);
    private readonly Button _undo, _redo, _resetAll;
    private readonly ToggleButton[] _tabs;
    private static readonly (PartTab Tab, string Name)[] TabNames = { (PartTab.Parts, "Parts"), (PartTab.Upgrades, "Upgrades"), (PartTab.Wheels, "Wheels"), (PartTab.Lights, "Lights and places"), (PartTab.Plates, "License plates"), (PartTab.Animations, "Animations") };
    // ---- left ----
    private readonly TextBox _search = new() { Watermark = "Search" };
    private readonly ComboBox _group = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly ListBox _parts, _upgrades, _plates;
    private readonly Button _add;
    private readonly Control _listCard;
    // ---- over the view ----
    private readonly ToggleButton _select, _pieces, _move, _turn, _size, _beams, _night, _hitbox;
    private readonly WrapPanel _modes, _nightBar = new() { IsVisible = false };
    private readonly TextBlock _hint = Ui.Text(size: 11, muted: true);
    // ---- right ----
    private readonly TextBlock _nothing = Ui.Text(muted: true), _title = Ui.Text("", 17, bold: true), _detail = Ui.Text(size: 12, muted: true);
    private readonly StackPanel _partPanel, _posePanel, _lampPanel, _tunePanel, _spotPanel, _spotButtons = Ui.Column(4), _newPanel, _picturePanel, _upgradePanel, _piecePanel, _pieceButtons, _platePanel, _animPanel = Ui.Column(8), _sizeRow;
    private readonly NumericUpDown[] _numbers = new NumericUpDown[9];
    private readonly CheckBox _keepShape = new() { Content = "Keep proportions", IsChecked = true }, _along = new() { IsChecked = true }, _both = new() { Content = "Both sides", IsChecked = true }, _strip = new() { Content = "All of this shape shines" }, _snap = new() { Content = "Snap to shapes while dragging", IsChecked = true }, _finer = new() { Content = "Smaller pieces" };
    private readonly Button _other, _flip, _copy, _remove, _reset, _replace, _putInto, _swap, _hides, _same, _pickPieces, _rename, _attach, _join, _apart;
    private readonly ComboBox _finish = new() { HorizontalAlignment = HorizontalAlignment.Stretch }, _bone = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly TextBlock _lampText = Ui.Text(size: 12, muted: true), _colourText = Ui.Text(size: 12), _hidesText = Ui.Text(size: 12, muted: true), _pieceTitle = Ui.Text("", 17, bold: true), _pieceDetail = Ui.Text(size: 12, muted: true);
    private readonly ColourBox _lampColour = new(true, Lights);
    private readonly Button _colourBack;
    private readonly (string Name, double Min, double Max, Func<LampTune, double> Get, Func<LampTune, double, LampTune> Set, Func<LightValues, double> Game, string Unit)[] _tunes =
    {
        ("Brightness", 0, 10, t => t.Power, (t, v) => t with { Power = v }, _ => 1, "×"),
        ("Reach", 0.1, 5, t => t.Reach, (t, v) => t with { Reach = v }, l => l.Reach, "m"),
        ("Beam width", 0.2, 2, t => t.Width, (t, v) => t with { Width = v }, l => l.Outer, "°")
    };
    private readonly Slider[] _tuneSliders = new Slider[3];
    private readonly TextBlock[] _tuneTexts = new TextBlock[3];
    private readonly Button[] _tuneBacks = new Button[3];
    // plates
    private readonly Image _platePicture = new() { Height = 110 };
    private readonly TextBox _plateText = new() { MaxLength = 8 };
    private readonly ComboBox _plateFront = new() { ItemsSource = new[] { "As in the game", "Yes", "No" }, HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly CheckBox _plateFill = new() { Content = "Stretch it over the whole plate" }, _plateBare = new() { Content = "No letters on it" }, _plateNoFrame = new() { Content = "No frame around it" };
    private readonly Button _plateOwn, _plateNoOwn;
    private readonly TextBlock _plateNote = Ui.Text(size: 12, muted: true);
    private readonly Control _plateFrontRow;
    // ---- bottom ----
    private readonly TextBox _name = new() { Watermark = "Mod name", Width = 190 }, _addOnName = new() { Watermark = "Spawn name", Width = 120, IsVisible = false }, _gameTitle = new() { Watermark = "Name in the game", Width = 150, IsVisible = false };
    private readonly CheckBox _clean = new() { Content = "Clean paint" }, _addOn = new() { Content = "Add as a new car" };
    private readonly TextBlock _addOnText = Ui.Text(size: 12, muted: true), _busyText = Ui.Text(size: 12, muted: true);
    private readonly Button _paint, _save, _install, _export, _exportDll;
    private readonly ColourBox _paintBox = new(false, Paints), _shineBox = new(false, Paints);
    private readonly ComboBox _coat = new() { ItemsSource = PaintCoat.All.Select(c => c.Name).Prepend("The game's").ToList(), HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly Bar _result = new(), _finding;
    private readonly Button _fix;
    private Action? _doFix;
    private readonly ProgressBar _bar = new() { IsIndeterminate = true, IsVisible = false, Height = 3 };

    internal ModelView View { get; } = new();

    public PartsPage()
    {
        Focusable = true;
        BuildWheels();
        _undo = Ui.Button("Undo", () => Desk(d => d.Undo()));
        _redo = Ui.Button("Redo", () => Desk(d => d.Redo()));
        _resetAll = Ui.Button("Reset all", () => Desk(d => d.ResetAll()));
        _tabs = TabNames.Select(t => Toggle(t.Name, () => Go(t.Tab))).ToArray();
        _tabs[0].IsChecked = true;

        // left
        _parts = Ui.List<PartRow>(_ => RowOf());
        _parts.SelectionMode = SelectionMode.Multiple;
        _parts.SelectionChanged += (_, _) => PartsPicked();
        _parts.DoubleTapped += (_, _) => Frame();
        _upgrades = new ListBox();
        _upgrades.Classes.Add("plain");
        _upgrades.SelectionChanged += (_, _) => { if (!_syncing && _upgrades.SelectedItem is ListBoxItem { Tag: UpgradeRow r }) _desk?.Wear(r.Slot, r.Key); };
        _plates = Ui.List<PlateRow>(p => Ui.Column(0, Ui.Text(p.Name, 13, wrap: false), Ui.Text(p.Detail, 11, muted: true, wrap: false)));
        _plates.SelectionChanged += (_, _) => { if (!_syncing && _plates.SelectedItem is PlateRow r) _desk?.ChangePlate(l => l with { Style = r.Part is { } p ? $"{p:X8}" : null }); };
        _search.TextChanged += (_, _) => FillList();
        _group.SelectionChanged += (_, _) => { if (!_syncing) FillList(); };
        _add = Ui.Button("Add part ▾", () => { });
        _add.Flyout = MenuOf(("From a model file…", () => AddFileAsync(false)), ("From a vehicle of the game…", () => AddFromVehicleAsync(false)), ("A picture (a screen, a badge)…", AddPictureAsync));

        // over the view
        _select = Toggle("Select", () => SetMode(GizmoMode.None), "Q");
        _pieces = Toggle("Pieces", () => _desk?.SetPieces(!_desk.Pieces), "P: single things of a converted car's parts");
        _move = Toggle("Move", () => SetMode(GizmoMode.Move), "G");
        _turn = Toggle("Rotate", () => SetMode(GizmoMode.Turn), "R");
        _size = Toggle("Scale", () => SetMode(GizmoMode.Size), "S");
        _beams = Toggle("All beams", () => Desk(d => d.AllBeams = !d.AllBeams));
        _night = Toggle("Generate lights", () => Desk(d => d.Night = !d.Night), "The car at night with its lamps on");
        _hitbox = Toggle("Hitbox", HitboxAsync, "What other cars and walls hit, as lines over the car. A converted car's is fitted to its new body when you save.");
        _modes = Ui.Wrap(_select, _pieces, _move, _turn, _size, _beams, Ui.Button("Frame", Frame).With(b => ToolTip.SetTip(b, "F: comes near what is selected")), _hitbox, _night);
        foreach (var (kind, name) in PartsDesk.Switches)
            _nightBar.Children.Add(Toggle(name, () => Desk(d => { if (!d.Switched.Remove(kind)) d.Switched.Add(kind); })).With(t => { t.Tag = kind; t.Margin = new Thickness(0, 0, 8, 8); }));

        // right: the part
        for (int i = 0; i < 9; i++)
        {
            int field = i;
            var n = _numbers[i] = new NumericUpDown { ShowButtonSpinner = false, FormatString = "0.##", Increment = field < 3 ? 1 : 5, MinWidth = 0, FontSize = 12, Padding = new Thickness(6, 4), HorizontalAlignment = HorizontalAlignment.Stretch };
            n.ValueChanged += (_, e) => { if (_syncing) return; if (e.NewValue is { } v) _desk?.SetNumber(field, (double)v, _keepShape.IsChecked == true); else Sync(); };
        }
        Control Three(string label, int from) => Ui.Column(3, Ui.Text(label, 12, muted: true), Ui.Columns("*,4,*,4,*", _numbers[from], new Panel(), _numbers[from + 1], new Panel(), _numbers[from + 2]));
        var quarters = Ui.Row(Ui.Text("Turn 90°", 12, muted: true), Ui.Button("X", () => Desk(d => d.Quarter(0))), Ui.Button("Y", () => Desk(d => d.Quarter(1))), Ui.Button("Z", () => Desk(d => d.Quarter(2))));
        _sizeRow = Ui.Column(4, Three("Size, %", 6), _keepShape);
        _along.IsCheckedChanged += (_, _) => { if (!_syncing && _desk != null) _desk.TakeAlong = _along.IsChecked == true; };
        _both.IsCheckedChanged += (_, _) => { if (!_syncing && _desk != null) _desk.BothSides = _both.IsChecked == true; };
        _other = Ui.Button("Copy to other side", () => Desk(d => d.OtherSide()));
        _flip = Ui.Button("Flip left and right", () => Desk(d => d.Flip()));
        _copy = Ui.Button("Duplicate", () => Desk(d => d.Duplicate()));
        _remove = Ui.Button("Remove", () => Desk(d => d.Remove()));
        _reset = Ui.Button("Reset", () => Desk(d => d.Reset()));
        _replace = Ui.Button("Replace ▾", () => { });
        _pickPieces = Ui.Button("Pick single pieces", () => _desk?.SetPieces(true));
        _rename = Ui.Button("Rename…", RenameAsync);
        ToolTip.SetTip(_rename, "F2: what it is called here. The game knows it by its bone.");
        _attach = Ui.Button("Moves with…", AttachAsync);
        _join = Ui.Button("Combine into one part", () => Desk(d => d.Join()));
        ToolTip.SetTip(_join, "One part of all that are selected, where they are now (Ctrl+J)");
        _apart = Ui.Button("Take apart again", () => Desk(d => d.TakeApart()));
        ToolTip.SetTip(_apart, "Each is a part of its own again, where it is now");
        ToolTip.SetTip(_attach, "Hangs it on a door, the hood, the trunk or another part: it opens and comes off with that. It stays where it is.");
        _posePanel = Ui.Column(8, Three("Moved, cm: right, up, back", 0), Three("Turned, degrees", 3), quarters, _sizeRow, _along);
        _finish.SelectionChanged += (_, _) => { if (!_syncing && _finish.SelectedItem is Named n) _ = FinishAsync(n.Value); };
        _bone.SelectionChanged += (_, _) => { if (!_syncing && _bone.SelectedItem is Named { Value: { } b }) _desk?.SetBone(b); };
        _picturePanel = PicturePanel();
        _newPanel = Ui.Column(8, Labelled("Finish", _finish), _picturePanel, Labelled("Moves with", _bone));

        // a lamp
        _same = Ui.Button("", () => Desk(d => d.Select(d.SameKind().Select(p => p.Id))));
        _colourBack = Ui.Button("↺", () => _desk?.Tune(t => t with { Colour = null }));
        ToolTip.SetTip(_colourBack, "As the game has it");
        _lampColour.Changed += (hex, moving) => { if (!_syncing) _desk?.Tune(t => t with { Colour = Bright(hex) }, moving ? "colour" : ""); };
        _tunePanel = Ui.Column(6, Ui.Columns("*,Auto", _colourText, _colourBack), _lampColour);
        for (int i = 0; i < 3; i++)
        {
            var (t, slider) = (_tunes[i], _tuneSliders[i] = new Slider { Minimum = -100, Maximum = 100 });
            // the middle of the slider is the game's own
            slider.PropertyChanged += (_, e) =>
            {
                if (_syncing || e.Property != RangeBase.ValueProperty) return;
                double at = slider.Value / 100;
                _desk?.Tune(x => t.Set(x, Math.Round(at >= 0 ? 1 + (t.Max - 1) * at * at : 1 + (1 - t.Min) * at, 2)), t.Name);
            };
            _tuneTexts[i] = Ui.Text(size: 12);
            _tuneBacks[i] = Ui.Button("↺", () => _desk?.Tune(x => t.Set(x, 1)));
            ToolTip.SetTip(_tuneBacks[i], "As the game has it");
            _tunePanel.Children.Add(Ui.Column(0, Ui.Columns("*,Auto", _tuneTexts[i], _tuneBacks[i]), slider));
        }
        ToolTip.SetTip(_strip, "In the game the whole strip lights up with this lamp, and no longer with the headlight or tail light it was part of");
        ToolTip.SetTip(_snap, "Hold Ctrl to place it freely");
        _strip.Click += async (_, _) => { if (_desk is { SpotLamp: { } p } d) await d.SpotAsync(() => d.Spots.ShineAsync(p, _strip.IsChecked == true)); Sync(); };
        _snap.Click += (_, _) => { if (_desk is { } d) d.Spots.Snap = _snap.IsChecked == true; };
        var spotTitle = Ui.Text("Put it on", 12);
        ToolTip.SetTip(spotTitle, "The strips, rings, projectors and bulbs, and the rows, circles and blocks of LEDs found in this car's lamps, those that suit this one first. They are drawn on the car.");
        _spotPanel = Ui.Column(4, spotTitle, _spotButtons, _strip, _snap);
        _lampPanel = Ui.Column(8, Ui.Wrap(_same, _both), _spotPanel, _lampText, _tunePanel);

        // an upgrade
        _putInto = Ui.Button("Put into a tuning option…", PutIntoAsync);
        _swap = Ui.Button("Make it the car's own", () => Desk(d => { d.Swap(); _result.Show(Severity.Info, "On the car now", "Every one of this car in the game has it. What it replaced is in its place among the upgrades."); }));
        _hides = Ui.Button("Change what it hides…", HidesAsync);
        _upgradePanel = Ui.Column(8, _hidesText, Ui.Wrap(_hides, _swap, _putInto));
        _partPanel = Ui.Column(12, Ui.Column(2, _title, _detail), _upgradePanel, _lampPanel, _posePanel, _newPanel, Ui.Wrap(_join, _apart, _rename, _attach, _replace, _other, _flip, _copy, _pickPieces, _remove, _reset));

        // pieces
        _finer.IsCheckedChanged += (_, _) => { if (!_syncing) _desk?.SetFiner(_finer.IsChecked == true); };
        _pieceButtons = Ui.Column(8, Ui.Button("Pick what is inside it too", () => Desk(d => d.PickInside())), Ui.Button("Make it a part of its own", () => CutAsync(true)), Ui.Button("Remove", () => CutAsync(false)));
        _piecePanel = Ui.Column(10, _pieceTitle, _pieceDetail, _finer, _pieceButtons, Ui.Text("Open, to reach what is inside", 12, muted: true), OpenButtons());

        // plates
        _plateText.TextChanged += (_, _) =>
        {
            if (_syncing) return;
            var text = Plates.Allowed(_plateText.Text ?? "");
            if (text != _plateText.Text) { _syncing = true; _plateText.Text = text; _plateText.CaretIndex = text.Length; _syncing = false; }
            _desk?.ChangePlate(l => l with { Text = text.Trim().Length == 0 ? null : text }, "plate text");
        };
        _plateOwn = Ui.Button("Own picture…", async () => { if (await Pictures.PickAsync() is { } file) await WhileAsync("Reading the picture…", "The picture can't be used", () => _desk!.UsePlatePictureAsync(file)); });
        _plateNoOwn = Ui.Button("No picture", () => _desk?.ChangePlate(l => l with { Picture = null, Bare = false }));
        _plateFill.IsCheckedChanged += async (_, _) => { if (!_syncing && _desk is { } d) await Ui.Try("License plates", () => d.StretchPlateAsync(_plateFill.IsChecked == true)); };
        _plateBare.IsCheckedChanged += (_, _) => { if (!_syncing) _desk?.ChangePlate(l => l with { Bare = _plateBare.IsChecked == true }); };
        _plateNoFrame.IsCheckedChanged += (_, _) => { if (!_syncing) _desk?.ChangePlate(l => l with { NoFrame = _plateNoFrame.IsChecked == true }); };
        _plateFront.SelectionChanged += (_, _) => { if (!_syncing) _desk?.ChangePlate(l => l with { Front = _plateFront.SelectedIndex switch { 1 => true, 2 => false, _ => null } }); };
        _plateFrontRow = Labelled("Plate at the front", _plateFront);
        _platePanel = Ui.Column(10, _platePicture, Labelled("Text", _plateText), Ui.Wrap(_plateOwn, _plateNoOwn), _plateFill, _plateBare, _plateNoFrame, _plateFrontRow,
            Ui.Wrap(Ui.Button("Move it…", () => { Go(PartTab.Lights); if (_desk?.PlatePlaces().FirstOrDefault() is { } p) _desk.Select(p.Id); }), Ui.Button("Reset", () => Desk(d => d.Reset()))), _plateNote);

        // bottom
        _paintBox.Changed += (hex, _) => { if (!_syncing) _desk?.SetPaint(hex); };
        _shineBox.Changed += (hex, _) => { if (!_syncing) _desk?.SetShine(hex); };
        _coat.SelectionChanged += (_, _) => { if (!_syncing && _coat.SelectedIndex >= 0) _desk?.SetCoat(_coat.SelectedIndex == 0 ? null : PaintCoat.All[_coat.SelectedIndex - 1].Id); };
        _paint = new Button { Content = "Paint: the game's" };
        _paint.Flyout = new Flyout
        {
            Placement = PlacementMode.Top,
            Content = Ui.Column(10, Ui.Text("Paint colour", bold: true), Ui.Text("Every one of this car in the game gets it.", 12, muted: true), _paintBox, Ui.Button("Use the game's colours", () => Desk(d => d.SetPaint(null))),
                Ui.Text("Shine", bold: true), Ui.Text("What it flashes where light catches it; only the game shows it.", 12, muted: true), _shineBox, Ui.Button("Use the paint's own", () => Desk(d => d.SetShine(null))),
                Labelled("Finish (only the game shows it)", _coat)).With(c => c.Width = 270)
        };
        _clean.IsCheckedChanged += (_, _) => { if (!_syncing && _desk is { } d) { d.Project.Clean = _clean.IsChecked == true; d.Saved = false; } };
        ToolTip.SetTip(_clean, "Keeps the game car's rust, dirt and odd panels off the parts you put on");
        _addOn.IsCheckedChanged += (_, _) => AddOnChanged();
        _addOnName.TextChanged += (_, _) => AddOnChanged();
        _gameTitle.TextChanged += (_, _) => AddOnChanged();
        _name.TextChanged += (_, _) => Buttons();
        _save = Ui.Button("Save mod", SaveAsync, accent: true);
        _install = Ui.Button("Install in PengVIn", InstallAsync);
        _export = Ui.Button("Export for PengVIn…", () => ExportAsync(".so"));
        ToolTip.SetTip(_export, "Makes one .so file of the car to share: it loads on its own in PengVIn, without VICS.");
        _exportDll = Ui.Button("Export for Windows…", () => ExportAsync(".dll"));
        ToolTip.SetTip(_exportDll, "Makes one .dll file of the car to share: it loads on its own on Windows in " + Launchers.ForDll + ", without VICS.");
        _fix = Ui.Button("", () => { });
        _fix.Click += (_, _) => { _finding!.IsVisible = false; _doFix?.Invoke(); if (_desk != null) { _desk.Saved = false; Sync(); } };
        _finding = new Bar(_fix);

        var top = Ui.Columns("Auto,16,*,Auto", Ui.Title("Part Editor"), new Panel(), _car, Ui.Row(Ui.Button("Open vehicle…", OpenVehicleAsync), Ui.Button("Open saved…", OpenSavedAsync), _undo, _redo, _resetAll));
        var left = Ui.Rows("Auto,Auto,Auto,*,Auto", _kinds, _search, _group.With(g => g.Margin = new Thickness(0, 8)), _listCard = Ui.Card(new Panel { Children = { _parts, _upgrades, _plates, _wheels } }).With(c => c.Padding = new Thickness(4)), new Panel { Margin = new Thickness(0, 8, 0, 0), Children = { _add, _importWheel } });
        var middle = Ui.Rows("Auto,Auto,*,Auto", _modes, _nightBar, View, _hint.With(h => h.Margin = new Thickness(4, 6, 0, 0)));
        var right = Ui.Card(new ScrollViewer { Content = new Panel { Children = { _nothing.With(t => t.VerticalAlignment = VerticalAlignment.Top), _partPanel, _piecePanel, _platePanel, _animPanel, _wheelPanel } } }).With(c => c.Padding = new Thickness(12, 12, 8, 12));
        var bottom = Ui.Column(6, _finding, _result, _bar, _busyText, Ui.Wrap(_name, _paint, _clean, _addOn, _addOnName, _gameTitle, _save, _install, _export, _exportDll, Ui.Button("Open folder", () => _desk?.Bench.Folder is { } f ? Ui.OpenFolderAsync(f) : Task.CompletedTask)), _addOnText);
        Content = Ui.Rows("Auto,Auto,*,Auto", top, Ui.Wrap(_tabs).With(t => t.Margin = new Thickness(0, 12, 0, 4)), Ui.Columns("230,12,*,12,270", left, new Panel(), middle, new Panel(), right), bottom.With(b => b.Margin = new Thickness(0, 10, 0, 0)))
            .With(g => g.Margin = new Thickness(20, 16, 20, 8));

        View.Grab = at => _desk is { } d && !_busy && d.Grab(at, View.Eyes);
        View.Dragged = (at, steps) => _desk?.Drag(at, steps, View.Eyes);
        View.Dropped = () => _desk?.Drop(View.Eyes);
        View.Pressed = () => Focus();
        View.Clicked = (at, more) => { if (!_busy) _desk?.Click(at, more, View.Eyes); };
        View.Hovered = at => { if (_desk is { } d && d.Primary != null) { d.Gizmo.Hover(at, View.Eyes); View.Redraw(); } };
        View.Paint = over => _desk?.Paint(over);
        View.Say("Open a vehicle to edit its parts");
        AddHandler(KeyDownEvent, Key_Down, RoutingStrategies.Tunnel);
        _swing.Tick += (_, _) => Swing();
        Sync();
    }

    private static Control RowOf()
    {
        var spot = new Border { Width = 10, Height = 10, CornerRadius = new CornerRadius(5), Margin = new Thickness(0, 0, 8, 0), [!Border.BackgroundProperty] = new Binding(nameof(PartRow.Colour)), [!IsVisibleProperty] = new Binding(nameof(PartRow.Colour)) { Converter = ObjectConverters.IsNotNull } };
        var (label, detail) = (Ui.Text(size: 13, wrap: false), Ui.Text(size: 11, muted: true, wrap: false));
        label[!TextBlock.TextProperty] = new Binding(nameof(PartRow.Label));
        detail[!TextBlock.TextProperty] = new Binding(nameof(PartRow.Detail));
        detail[!IsVisibleProperty] = new Binding(nameof(PartRow.Detail)) { Converter = StringConverters.IsNotNullOrEmpty };
        var eye = new Button { Padding = new Thickness(5, 3), Background = Brushes.Transparent, Content = Ui.Icon("eye", 15) };
        ToolTip.SetTip(eye, "Show or hide");
        eye.Click += (s, _) => { if (s is Button { DataContext: PartRow r } && App.MainWindow.Page is PartsPage { _busy: false, _desk: { } d } && d.Project[r.Id] is { } p) d.Toggle(p); };
        return Ui.Columns("Auto,*,Auto", spot, Ui.Column(0, label, detail).With(c => c.VerticalAlignment = VerticalAlignment.Center), eye).With(g => g[!OpacityProperty] = new Binding(nameof(PartRow.Opacity)));
    }

    private static Control Labelled(string label, Control box) => Ui.Column(4, Ui.Text(label, 12, muted: true), box);

    /// <summary>A button that shows whether something is on: the click changes that something, and <see cref="Sync"/> the button.</summary>
    private ToggleButton Toggle(string text, Action click, string? tip = null)
    {
        var b = new ToggleButton { Content = text };
        if (tip != null) ToolTip.SetTip(b, tip);
        b.Click += (_, _) => { if (!_busy) click(); Sync(); };
        return b;
    }

    private MenuFlyout MenuOf(params (string Name, Func<Task> Do)[] items)
    {
        var menu = new MenuFlyout();
        foreach (var (name, work) in items)
        {
            var item = new MenuItem { Header = name };
            item.Click += async (_, _) => await Ui.Try(name, work);
            menu.Items.Add(item);
        }
        return menu;
    }

    private static string Bright(string hex)
    {
        var c = LampTune.Parts(hex);
        float top = Math.Max(0.001f, c.Max());
        return LampTune.Hex(c[0] / top, c[1] / top, c[2] / top);
    }

    // ---- for the checks ----
    internal PartsDesk? Now => _desk;
    internal Bar Result => _result;
    internal TextBox NameBox => _name;
    internal ListBox PartList => _parts;
    internal ListBox UpgradeList => _upgrades;
    internal ListBox PlateList => _plates;
    internal NumericUpDown[] Numbers => _numbers;
    internal string TitleText => _title.Text ?? "";
    internal string DetailText => _detail.Text ?? "";
    internal string NothingText => _nothing.IsVisible ? _nothing.Text ?? "" : "";
    internal bool Busy => _busy;
    internal bool CanSaveNow => _save.IsEnabled;
    internal bool FitReady => !_reading && !_lighting && !_readingWheels && !_dressing;
    internal ListBox WheelList => _wheels;
    internal string WheelTitle => _wheelTitle.Text ?? "";
    internal void Search(string words) => _search.Text = words;
    internal void AsNewCar(string? name) { _addOn.IsChecked = name != null; if (name != null) _addOnName.Text = name; }

    public override string? Unsaved => _desk is { Saved: false } d ? $"Part Editor: {d.Bench.Vehicle.Title}" : null;

    // ---- opening ----

    private void Desk(Action<PartsDesk> work) { if (_desk is { } d && !_busy) { work(d); Sync(); } }

    private async Task WhileAsync(string text, string wrong, Func<Task> work)
    {
        if (_busy) return;
        (_busy, _bar.IsVisible, _result.IsVisible) = (true, true, false);
        Say(text);
        Sync();
        try { await work(); }
        catch (Exception ex)
        {
            App.Log($"parts: {ex}");
            _result.Show(Severity.Error, wrong, ex.Message);
        }
        finally
        {
            (_busy, _bar.IsVisible) = (false, false);
            Say(null);
            Sync();
        }
    }

    private async void HitboxAsync()
    {
        if (_desk is not { } d) return;
        if (d.Hitbox != null) { d.Hitbox = null; View.Redraw(); return; }
        await WhileAsync(d.Project.IsConverted ? "Fitting the hitbox to the new body…" : "Reading the hitbox…", "The hitbox can't be shown", async () =>
        {
            var plan = d.Project.IsConverted ? d.Project.Plan(d.Bench.Pivot, d.Bench.Vehicle.Parts.Concat(d.Bench.Vehicle.Loose), d.Bench.Options) : null;
            var seen = await Vehicles.HitboxAsync(d.Bench.Vehicle, plan);
            if (_desk != d) return;
            d.Hitbox = seen.Lines;
            View.Redraw();
            _result.Show(Severity.Info, "Hitbox", seen.Fit);
        });
    }

    private void Say(string? text) => Ui.Post(() => (_busyText.Text, _busyText.IsVisible) = (text ?? "", text != null));

    private async Task<bool> MayLeaveAsync() => _desk is not { Saved: false } d || await App.ConfirmAsync("Leave without saving?", $"The changes to the {d.Bench.Vehicle.Title} are not saved.", "Leave", careful: true);

    private async Task OpenVehicleAsync()
    {
        if (_busy || !await MayLeaveAsync()) return;
        if (await Choose.VehicleAsync("Open a vehicle", _desk?.Bench.Vehicle) is { } v) await OpenAsync(v, null, asked: true);
    }

    internal async Task OpenAsync(VehicleInfo vehicle, string? paint = null, bool asked = false)
    {
        if (_busy || !asked && !await MayLeaveAsync()) return;
        await WhileAsync($"Opening {vehicle.Title}…", "Could not open the vehicle", async () => Take(await CarBench.OpenAsync(vehicle, paint), $"{vehicle.Name}-parts", true));
    }

    private async Task OpenSavedAsync()
    {
        if (_busy || !await MayLeaveAsync()) return;
        var mods = (await Task.Run(SavedPartsMods.All)).ToList();
        if (mods.Count == 0) { await App.ShowMessageAsync("Open saved", "No car was saved yet."); return; }
        if (await Choose.SavedAsync("Open a saved car", mods) is { } m) await OpenSavedAsync(m.Folder, asked: true);
    }

    internal async Task OpenSavedAsync(string folder, bool asked = false)
    {
        if (_busy || !asked && !await MayLeaveAsync()) return;
        IReadOnlyList<string> lost = Array.Empty<string>();
        await WhileAsync($"Opening {Path.GetFileName(folder)}…", "Could not open it", async () =>
        {
            (var bench, lost) = await CarBench.OpenSavedAsync(folder);
            Take(bench, Path.GetFileName(folder), true);
            await CheckAsync();
        });
        if (lost.Count > 0) _result.Show(Severity.Warning, "Not all of it is shown here", string.Join("\n", lost.Take(6)));
    }

    /// <summary>Goes on with a car another page has on its bench.</summary>
    internal async Task OpenAsync(CarBench bench, string name, bool saved, EngineSound? engine)
    {
        if (_busy || bench != _desk?.Bench && !await MayLeaveAsync()) return;
        Take(bench, name, saved);
        _engine = engine;
        await CheckAsync();
    }

    private void Take(CarBench bench, string name, bool saved)
    {
        var tab = _desk?.Tab ?? PartTab.Parts;
        _swing.Stop();
        _desk = new PartsDesk(bench) { Saved = saved };
        _desk.Gizmo.Mode = GizmoMode.Move;
        _desk.Changed += Changed;
        _desk.SpotFailed += ex => _result.Show(Severity.Error, "The lamp could not take this shape", ex.Message);
        (_engine, _groupsOf, _upgradesOf, _choicesOf) = (null, "", "", "");
        _syncing = true;
        (_name.Text, _addOn.IsChecked, _addOnName.Text, _gameTitle.Text, _clean.IsChecked) = (name, bench.AddOn != null, bench.AddOn ?? "", bench.Project.Title ?? "", bench.Project.Clean);
        _syncing = false;
        _car.Text = bench.Vehicle.Title;
        _finding.IsVisible = _result.IsVisible = false;
        _fit = true;
        if (tab != PartTab.Parts) Go(tab); else Sync();
        _ = Ui.Try("Part Editor", ReadPlatesAsync);
    }

    private async Task ReadPlatesAsync()
    {
        if (_desk is not { } d) return;
        if (await d.ReadPlatesAsync() is { } said) _result.Show(Severity.Warning, "License plate", said);
    }

    private bool _fit;

    private void Changed()
    {
        // while a handle is dragged only what moves is shown anew
        if (_desk is { Gizmo.Dragging: true } d) { View.ShowNow(d.Picture()); ShowNumbers(d); _ = LightAsync(); }
        else Sync();
    }

    internal void Go(PartTab tab)
    {
        if (_desk is not { } d) return;
        _syncing = true;
        _search.Text = "";
        _syncing = false;
        d.Go(tab);
        if (tab == PartTab.Wheels) _ = Ui.Try("Wheels", ReadWheelsAsync);
        if (tab == PartTab.Lights) _ = Ui.Try("Lights and places", async () => { await d.Bench.LampsAsync(); if (_desk == d) Sync(); });
        Sync();
    }

    private void SetMode(GizmoMode mode)
    {
        if (_desk is not { } d) return;
        if (d.Pieces) d.SetPieces(false);
        d.Gizmo.Mode = mode;
        Sync();
    }

    private void Frame()
    {
        if (_desk is not { } d) return;
        if (d.Focus() is { } box) { View.Camera.GoTo(box.Min, box.Max); View.Redraw(); } else View.Reset();
    }

    private void Key_Down(object? sender, KeyEventArgs e)
    {
        if (_desk is not { } d || _busy || e.Source is TextBox) return;
        bool ctrl = e.KeyModifiers.HasFlag(KeyModifiers.Control);
        Action? act = e.Key switch
        {
            Key.Z when ctrl => d.Undo, Key.Y when ctrl => d.Redo, Key.D when ctrl => d.Duplicate, Key.J when ctrl => d.Join,
            Key.Delete => () => { if (d.PickedCount > 0) _ = CutAsync(false); else d.Remove(); },
            _ when ctrl => null,
            Key.Q => () => SetMode(GizmoMode.None), Key.G or Key.W => () => SetMode(GizmoMode.Move), Key.R or Key.E => () => SetMode(GizmoMode.Turn),
            Key.S when d.Tab != PartTab.Lights => () => SetMode(GizmoMode.Size), Key.F => Frame, Key.P => () => d.SetPieces(!d.Pieces), Key.F2 => () => _ = Ui.Try("Rename", RenameAsync), Key.Escape when d.Placing != null => d.StopPlacing, Key.Escape => d.PickNone, _ => null
        };
        if (act == null) return;
        act();
        e.Handled = true;
    }

    // ---- showing it all ----

    private void Sync()
    {
        bool was = _syncing;
        _syncing = true;
        try { Show(); }
        finally { _syncing = was; }
        if (_desk is not { } d) return;
        _ = ReadFittedAsync();
        _ = LightAsync();
        _ = DressAsync();
        WheelsAgain();
    }

    private void Show()
    {
        var d = _desk;
        var tab = d?.Tab ?? PartTab.Parts;
        for (int i = 0; i < _tabs.Length; i++) (_tabs[i].IsChecked, _tabs[i].IsEnabled) = (TabNames[i].Tab == tab, d != null);
        var mode = d?.Gizmo.Mode ?? GizmoMode.None;
        bool pieces = d?.Pieces == true;
        (_select.IsChecked, _pieces.IsChecked, _move.IsChecked, _turn.IsChecked, _size.IsChecked) = (mode == GizmoMode.None && !pieces, pieces, mode == GizmoMode.Move && !pieces, mode == GizmoMode.Turn && !pieces, mode == GizmoMode.Size && !pieces);
        _modes.IsVisible = d != null;
        foreach (var b in new[] { _select, _move, _turn }) b.IsVisible = tab is PartTab.Parts or PartTab.Upgrades or PartTab.Lights;
        _size.IsVisible = tab is PartTab.Parts or PartTab.Upgrades;
        _pieces.IsVisible = d?.CanPick == true;
        (_beams.IsVisible, _beams.IsChecked, _beams.IsEnabled) = (tab == PartTab.Lights, d?.AllBeams == true, d?.Night != true);
        (_night.IsVisible, _night.IsChecked, _night.Content) = (tab == PartTab.Lights, d?.Night == true, d?.Night == true ? "Back to editing" : "Generate lights");
        _hitbox.IsChecked = d?.Hitbox != null;
        _nightBar.IsVisible = d?.Night == true;
        if (d != null) foreach (var b in _nightBar.Children.OfType<ToggleButton>()) (b.IsVisible, b.IsChecked) = (d.Has((string)b.Tag!), d.Switched.Contains((string)b.Tag!));
        _hint.Text = d == null ? "" : d.Placing != null && tab == PartTab.Parts ? "Click a screen or any other place on the car: the picture goes there  ·  Ctrl+click: not in the screen's shape  ·  Drag: look around  ·  Escape: don't add it" : tab == PartTab.Lights ? "Drag a selected lamp or its arrows: move it, it snaps to the car's strips and bulbs  ·  Ctrl: don't snap  ·  Drag: look around  ·  Shift+drag: pan" : pieces ? "Click: pick a piece  ·  Click again: the one behind it  ·  Ctrl+click: pick more  ·  Delete: remove"
            : tab is PartTab.Plates or PartTab.Animations or PartTab.Wheels ? "Drag: look around  ·  Shift+drag: move sideways  ·  Wheel: come closer"
            : "Click: select  ·  Ctrl+click: select more  ·  Drag: look around  ·  Shift+drag: move sideways  ·  Ctrl while dragging a handle: in steps";
        FillList();
        if (d != null)
        {
            View.ShowNow(d.Picture(), _fit);
            _fit = false;
        }
        ShowPanels(d);
        Buttons();
    }

    private void Buttons()
    {
        var d = _desk;
        bool ready = d != null && !_busy;
        _undo.IsEnabled = ready && d!.CanUndo;
        _redo.IsEnabled = ready && d!.CanRedo;
        _resetAll.IsEnabled = ready && d!.CanResetAll;
        _add.IsVisible = d?.Tab is PartTab.Parts or PartTab.Upgrades;
        _importWheel.IsVisible = d?.Tab == PartTab.Wheels;
        _importWheel.Content = d?.Tyres == true ? "Import a tyre ▾" : "Import a rim ▾";
        // Forza's tyres are not read
        ((MenuItem)((MenuFlyout)_importWheel.Flyout!).Items[1]!).IsEnabled = d?.Tyres != true;
        _importWheel.IsEnabled = _wheels.IsEnabled = _wheelPanel.IsEnabled = _kinds.IsEnabled = ready && d!.HasWheels;
        _add.IsEnabled = ready && (d!.Tab != PartTab.Upgrades || d.OptionOf(d.Upgrade) != null);
        _partPanel.IsEnabled = _piecePanel.IsEnabled = _platePanel.IsEnabled = _animPanel.IsEnabled = _parts.IsEnabled = _upgrades.IsEnabled = _plates.IsEnabled = _paint.IsEnabled = _clean.IsEnabled = _addOn.IsEnabled = _name.IsEnabled = ready;
        _save.IsEnabled = ready && d!.CanSave && ModInstaller.IsValidName((_name.Text ?? "").Trim()) && (d.Bench.AddOn is not { } n || Vehicles.AddOnProblem(n, d.Project.Vehicle) == null);
        _exportDll.IsEnabled = _export.IsEnabled = _install.IsEnabled = ready && (_save.IsEnabled || d!.Bench.Folder != null && d.Saved);
        if (d == null) return;
        var p = d.Project;
        _paint.Content = (p.Colour == null ? "Paint: the game's" : $"Paint: #{p.Colour}") + (p.Shine != null ? $", shine #{p.Shine}" : "") + (PaintCoat.Of(p.Coat) is { } c ? $", {c.Name.ToLowerInvariant()}" : "");
        bool was = _syncing;
        _syncing = true;
        if (p.Colour != null) _paintBox.Show(p.Colour);
        if ((p.Shine ?? p.Colour) is { } shine) _shineBox.Show(shine);
        _shineBox.IsEnabled = p.Colour != null;
        _coat.SelectedIndex = Array.FindIndex(PaintCoat.All, x => x.Id == p.Coat) + 1;
        _syncing = was;
    }

    // ---- the list ----

    private void FillList()
    {
        if (_desk is not { } d) { _group.IsVisible = _upgrades.IsVisible = _plates.IsVisible = _wheels.IsVisible = _kinds.IsVisible = false; return; }
        bool was = _syncing;
        _syncing = true;
        var groups = d.GroupsNow();
        if ($"{d.Tab} {string.Join("|", groups)}" is var of && of != _groupsOf)
        {
            var had = _groupsOf.StartsWith($"{d.Tab} ") ? _group.SelectedItem as string : null;
            _groupsOf = of;
            _group.ItemsSource = groups;
            _group.SelectedItem = had != null && groups.Contains(had) ? had : groups[0];
        }
        (_group.IsVisible, _search.IsVisible) = (d.Tab != PartTab.Animations, d.Tab != PartTab.Animations);
        _listCard.IsVisible = d.Tab != PartTab.Animations;
        (_parts.IsVisible, _upgrades.IsVisible, _plates.IsVisible) = (d.Tab is PartTab.Parts or PartTab.Lights, d.Tab == PartTab.Upgrades, d.Tab == PartTab.Plates);
        _wheels.IsVisible = _kinds.IsVisible = d.Tab == PartTab.Wheels;
        var (text, group) = (_search.Text ?? "", _group.SelectedItem as string);
        if (_parts.IsVisible)
        {
            var listed = d.Listed(text, group);
            var rows = _parts.ItemsSource as List<PartRow>;
            if (rows == null || !rows.Select(r => r.Id).SequenceEqual(listed.Select(p => p.Id))) _parts.ItemsSource = rows = listed.Select(p => new PartRow { Id = p.Id }).ToList();
            foreach (var (r, p) in rows.Zip(listed)) Fill(d, r, p);
            var now = rows.Where(r => d.Selection.Contains(r.Id)).ToList();
            if (!_parts.SelectedItems!.OfType<PartRow>().ToHashSet().SetEquals(now) && _parts.SelectedItems is { } picked)
            {
                picked.Clear();
                foreach (var r in now) picked.Add(r);
                if (now.Find(r => r.Id == d.Selection[^1]) is { } last) _parts.ScrollIntoView(last);
            }
        }
        else if (_wheels.IsVisible) FillWheels(d, text, group);
        else if (_upgrades.IsVisible) FillUpgrades(d, text, group);
        else if (_plates.IsVisible)
        {
            var rows = d.PlateRows(text, group).Select(r => new PlateRow(r.Part, r.Name, r.Detail)).ToList();
            if (_plates.ItemsSource is not List<PlateRow> old || !old.SequenceEqual(rows)) _plates.ItemsSource = rows; else rows = old;
            _plates.SelectedItem = rows.FirstOrDefault(r => r.Part == d.Look.Part);
        }
        _syncing = was;
    }

    private static void Fill(PartsDesk d, PartRow r, PartState p)
    {
        (r.Label, r.Opacity) = (d.Project.NameOf(p), p.Hidden ? 0.45 : 1);
        r.Detail = p.Hidden ? p.Light ? "Off" : "Taken off" : d.CoveredBy(p) is { } by ? $"Not drawn while {by} is fitted" : !p.IsStock ? "New" : p.IsChanged ? "Changed" : "";
        if (p.Light && d.ColourOf(p) is var c && (r.Colour as SolidColorBrush)?.Color is var had && Color.FromRgb((byte)(c.X * 255), (byte)(c.Y * 255), (byte)(c.Z * 255)) is var now && had != now) r.Colour = new SolidColorBrush(now);
    }

    private void FillUpgrades(PartsDesk d, string text, string? group)
    {
        var groups = d.UpgradeGroups(text, group);
        var of = string.Join("\n", groups.Select(g => $"{g.Name}\t{string.Join("\t", g.Rows)}"));
        if (of != _upgradesOf)
        {
            _upgradesOf = of;
            var at = _upgrades.Scroll?.Offset;
            var items = new List<ListBoxItem>();
            foreach (var (name, rows) in groups)
            {
                items.Add(new ListBoxItem { Content = Ui.Text(name, 13, bold: true), IsEnabled = false, Margin = new Thickness(0, 6, 0, 0) });
                items.AddRange(rows.Select(r => new ListBoxItem
                {
                    Tag = r, Content = Ui.Column(0, Ui.Text(r.Name, 13, bold: r.Worn && r.Key != null, wrap: false), Ui.Text(r.Changed && r.Detail.Length == 0 ? "Changed" : r.Detail, 11, muted: true, wrap: false).With(t => t.IsVisible = t.Text!.Length > 0))
                }));
            }
            _upgrades.ItemsSource = items;
            if (at is { } offset) Ui.Post(() => { if (_upgrades.Scroll is { } s) s.Offset = offset; });
        }
        _upgrades.SelectedItem = d.Upgrade == null ? null : (_upgrades.ItemsSource as List<ListBoxItem>)?.FirstOrDefault(i => (i.Tag as UpgradeRow)?.Key == d.Upgrade);
    }

    private void PartsPicked()
    {
        if (_syncing || _desk is not { } d) return;
        var now = _parts.SelectedItems!.OfType<PartRow>().Select(r => r.Id).ToList();
        // the last one picked stays the last
        d.Select(d.Selection.Where(id => d.Project[id] is { } p && now.Contains(d.Project.LeadOf(p).Id)).Concat(now.Except(d.Selection)).ToList());
    }

    // ---- the panel ----

    private void ShowPanels(PartsDesk? d)
    {
        var tab = d?.Tab ?? PartTab.Parts;
        var p = d?.Primary;
        var upgrade = tab == PartTab.Upgrades ? d?.Upgrade : null;
        _platePanel.IsVisible = tab == PartTab.Plates && d?.HasPlaces == true;
        _animPanel.IsVisible = tab == PartTab.Animations;
        _piecePanel.IsVisible = d?.Pieces == true;
        _wheelPanel.IsVisible = tab == PartTab.Wheels && d?.HasWheels == true;
        _partPanel.IsVisible = d != null && !_platePanel.IsVisible && !_animPanel.IsVisible && !d.Pieces && (p != null || upgrade != null);
        _nothing.IsVisible = !_partPanel.IsVisible && !_platePanel.IsVisible && !_animPanel.IsVisible && !_piecePanel.IsVisible && !_wheelPanel.IsVisible;
        if (d == null) { _nothing.Text = "Open a vehicle of the game, or a car you saved"; return; }
        if (d.Hint != null && _nothing.IsVisible) _nothing.Text = d.Hint;
        else _nothing.Text = tab switch
        {
            PartTab.Upgrades => d.Bench.Options.Count == 0 && d.SparesNow().Count == 0 ? "The game has no tuning parts for this vehicle" : "Pick an upgrade on the left to see it on the car" + Note(d.Bench.UpgradeNote),
            PartTab.Lights => "Click a lamp, an exhaust or a license plate to edit it" + Note(d.Bench.LampNote),
            PartTab.Wheels => d.Wheels == null ? "Reading the game's wheels…" : "This vehicle has no wheels to change",
            PartTab.Plates => "This vehicle has no place for a license plate",
            _ => "Click a part to edit it"
        };
        static string Note(string? n) => n == null ? "" : $"\n\n{n}";
        if (_platePanel.IsVisible) ShowPlate(d);
        if (_animPanel.IsVisible) ShowOpenings(d);
        if (_wheelPanel.IsVisible) ShowWheels(d);
        if (_piecePanel.IsVisible) ShowPieces(d);
        if (_partPanel.IsVisible) ShowPart(d, p, upgrade);
    }

    private void ShowPart(PartsDesk d, PartState? p, string? upgrade)
    {
        var all = d.Selected.ToList();
        bool light = all.Any(x => x.Light), gone = all.Count > 0 && all.All(x => x.Hidden), one = d.Units == 1;
        var option = d.OptionOf(upgrade);
        _title.Text = upgrade != null ? d.NameOfWorn(upgrade) : one ? d.Project.NameOf(p!) : $"{d.Units} {(!light ? "parts" : all.Any(CarBench.IsPlace) ? "places" : "lamps")}";
        if (upgrade != null)
        {
            var on = d.In(upgrade).Where(x => !x.Hidden).ToList();
            int triangles = on.Sum(x => d.Bench.ShapeOf(x)?.Triangles ?? 0);
            var holds = option == null ? "Not in the game yet" : d.Holds(upgrade) is { Length: > 0 } said ? said : "The game's own";
            _detail.Text = one && on.Count > 1 ? $"{p!.Label}, one part of it. Click it in the list for all." : triangles > 0 ? $"{holds}  ·  {triangles:N0} triangles" : holds;
            var hidden = d.HiddenFor(upgrade).Select(b => b.StartsWith("0x") ? b : PartNames.Friendly(b)).ToList();
            _hidesText.Text = option == null ? "" : hidden.Count == 0 ? "Hides nothing of the car" : $"Not drawn while it is fitted: {string.Join(", ", hidden)}";
            (_hides.IsVisible, _swap.IsVisible, _putInto.IsVisible) = (option != null, d.CanSwap, option == null && d.Bench.Options.Count > 0);
        }
        else if (!one) _detail.Text = string.Join(", ", d.Project.Leads(all).Select(d.Project.NameOf));
        else if (d.CoveredBy(p!) is { } by) _detail.Text = $"Not drawn while {by} is fitted (Upgrades tab)";
        else if (light)
        {
            var at = (d.Bench.Pivot(p!) + p!.Pose.Move) * 100;
            _detail.Text = $"{MathF.Abs(at.X):0.#} cm {(at.X < 0 ? "left" : "right")}, {MathF.Abs(at.Y):0.#} {(at.Y < 0 ? "down" : "up")}, {MathF.Abs(at.Z):0.#} to the {(at.Z < 0 ? "front" : "back")}";
        }
        else
        {
            var (min, max) = d.BoxOf(all);
            var size = (max - min) * 100;
            _detail.Text = $"{size.X:0.#} × {size.Y:0.#} × {size.Z:0.#} cm  ·  {all.Sum(x => d.Bench.ShapeOf(x)?.Triangles ?? 0):N0} triangles"
                + (all.Count > 1 ? $"\n{all.Count} combined: {string.Join(", ", Enumerable.Reverse(all).Select(x => x.Label))}" : "");
        }
        _upgradePanel.IsVisible = upgrade != null;
        _posePanel.IsVisible = p != null;
        _sizeRow.IsVisible = !light;
        _lampPanel.IsVisible = light;
        if (p != null) ShowNumbers(d);
        int attached = all.SelectMany(d.Attached).Distinct().Count(id => !d.Selection.Contains(id));
        (_along.IsVisible, _along.IsChecked) = (attached > 0, d.TakeAlong);
        _along.Content = p != null && CarBench.IsPlate(p) ? "Take its light along" : attached == 1 ? "Take the attached part along" : $"Take {attached} attached parts along";
        if (light) ShowLamp(d, p!);

        (_flip.IsVisible, _copy.IsVisible, _other.IsVisible) = (p != null && !light, p != null && !light, p != null && (!light || all.Any(x => d.OtherLamp(x) != null)));
        _other.Content = light ? "Mirror to other side" : "Copy to other side";
        _pickPieces.IsVisible = one && d.CanPick && all.Any(PartsDesk.HasPieces);
        _remove.IsVisible = p != null;
        _rename.IsVisible = one;
        (_join.IsVisible, _apart.IsVisible) = (d.CanJoin, d.CanTakeApart);
        // the game's own parts are on bones of their own, and what is in a tuning option hangs where the option does
        var free = d.Attachable;
        (_attach.IsVisible, _attach.IsEnabled) = (!light && upgrade == null && p != null, free.Count == all.Count);
        ToolTip.SetTip(_attach, _attach.IsEnabled ? "Hangs it on a door, the hood, the trunk or another part: it opens and comes off with that. It stays where it is."
            : "The game car's own parts stay on their bones. Duplicate it for one that can, or combine it with another part.");
        ToolTip.SetShowOnDisabled(_attach, true);
        _remove.Content = light ? all.Any(CarBench.IsPlate) ? gone ? "Put back" : "Take off" : gone ? "Switch on" : "Switch off" : gone ? "Put back" : "Remove";
        _reset.Content = upgrade != null && option != null ? "Use the game's" : "Reset";
        _reset.IsEnabled = upgrade != null ? d.CanResetUpgrade : true;
        _replace.IsVisible = upgrade != null ? option != null : !light;
        if (_replace.IsVisible)
        {
            var items = new List<(string, Func<Task>)> { ("With a model file…", () => AddFileAsync(true)), ("With a part of a vehicle…", () => AddFromVehicleAsync(true)) };
            if (option != null) items.AddRange(d.SparesNow().Select(s => ($"With {s.Name}", (Func<Task>)(() => { d.PutInto(s.Key, option); return Task.CompletedTask; }))));
            _replace.Flyout = MenuOf(items.ToArray());
        }
        var added = all.Where(x => !x.IsStock).ToList();
        _newPanel.IsVisible = one && added.Count > 0 && (upgrade == null || all.Count == 1);
        if (!_newPanel.IsVisible) return;
        var (finishes, bones) = (d.Finishes(), d.Bones());
        if ($"{string.Join("|", finishes)}{bones.Count}" is var of && of != _choicesOf)
        {
            _choicesOf = of;
            _finish.ItemsSource = finishes.Select(f => new Named(f.Name, f.Value)).ToList();
            _bone.ItemsSource = bones.Select(b => new Named(b.Name, b.Bone)).ToList();
        }
        bool mixed = added.Select(x => x.Finish).Distinct().Count() > 1;
        _finish.PlaceholderText = mixed ? "Several" : null;
        var now = PartPictures.Is(added[^1].Finish) ? PartPictures.Look : PartFinishes.Of(added[^1].Finish)?.Value ?? added[^1].Finish;
        ShowPicture(mixed ? null : added[^1].Picture);
        _finish.SelectedItem = mixed ? null : ((List<Named>)_finish.ItemsSource!).FirstOrDefault(f => f.Value == now) ?? ((List<Named>)_finish.ItemsSource!)[0];
        _bone.SelectedItem = ((List<Named>)_bone.ItemsSource!).FirstOrDefault(b => b.Value == p!.Bone);
        ((Control)_bone.Parent!).IsVisible = all.All(x => x is { IsStock: false, OnCar: true });
    }

    private async Task RenameAsync()
    {
        if (_desk is not { Units: 1, Primary: { } p } d || _busy) return;
        if (await Choose.TextAsync("Rename", p.Label, $"Only for you, here in the editor: the game calls it {p.Bone}. Leave it empty for \"{p.Was ?? p.Label}\".", "Rename") is { } name) d.Rename(p.Id, name);
    }

    private async Task AttachAsync()
    {
        if (_desk is not { } d || _busy || d.Attachable is not { Count: > 0 } those) return;
        var places = d.Places().Select(p => new Place(p.Name, p.Bone, p.Detail)).ToList();
        var now = those.Select(p => p.Bone).Distinct().Count() == 1 ? places.FirstOrDefault(p => p.Bone == those[0].Bone) : null;
        if (await Choose.FromAsync(those.Count == 1 ? $"What {those[0].Label} moves with" : $"What these {those.Count} parts move with", places, p => (p.Name, $"{p.Detail}  ·  {p.Bone}"), "Choose", now) is { } to) d.SetBone(to.Bone);
    }

    private void ShowNumbers(PartsDesk d)
    {
        if (d.Primary is not { } p) return;
        bool was = _syncing;
        _syncing = true;
        var values = PartsDesk.Numbers(p.Pose);
        for (int i = 0; i < 9; i++)
        {
            var v = (decimal)(Math.Round(values[i], i < 3 ? 2 : 1) + 0.0);
            if (_numbers[i].Value != v) _numbers[i].Value = v;
        }
        _syncing = was;
    }

    private void ShowLamp(PartsDesk d, PartState p)
    {
        int same = d.SameKind().Count;
        (_same.IsVisible, _same.Content) = (same > d.Selection.Count, $"Select all {same}");
        (_both.IsVisible, _both.IsChecked) = (d.Selected.Any(x => x.Light && d.OtherLamp(x) != null), d.BothSides);
        _lampText.Text = d.About(p);
        _lampText.IsVisible = _lampText.Text.Length > 0;
        ToolTip.SetTip(_lampText, !CarBench.IsPlace(p) && d.Bench.Lamps?.Also is { Count: > 6 } also ? string.Join(", ", also) : null);
        ShowSpots(d);
        var light = p.Hidden ? null : d.Bench.Lamps?.Of(p.Bone)?.Light;
        _tunePanel.IsVisible = light != null;
        if (light == null) return;
        var tune = p.Tune ?? LampTune.Stock;
        _colourText.Text = tune.Colour == null ? "Colour: the game's" : $"Colour: #{tune.Colour}";
        _colourBack.IsVisible = tune.Colour != null;
        // what is under the pointer isn't moved
        if (Bright(_lampColour.Colour) is var shown && (tune.Colour ?? LampTune.Hex(light.Colour[0] / 255, light.Colour[1] / 255, light.Colour[2] / 255)) is var its && shown != its) _lampColour.Show(its);
        for (int i = 0; i < 3; i++)
        {
            var t = _tunes[i];
            double f = t.Get(tune), at = f >= 1 ? Math.Sqrt((f - 1) / (t.Max - 1)) : (f - 1) / (1 - t.Min);
            _tuneTexts[i].Text = $"{t.Name}: {f * t.Game(light):0.##} {t.Unit}";
            _tuneBacks[i].IsVisible = f != 1;
            if (Math.Abs(_tuneSliders[i].Value - at * 100) > 1.5) _tuneSliders[i].Value = at * 100;
        }
    }

    private string _spotsListed = "";

    private void ShowSpots(PartsDesk d)
    {
        _ = d.FindSpotsAsync();
        var spots = d.Spots.For(d.SpotLamp);
        _spotPanel.IsVisible = spots.Count > 0;
        if (d.SpotLamp is not { } lamp || spots.Count == 0) return;
        (_strip.IsVisible, _strip.IsChecked, _snap.IsChecked) = (d.Spots.CanShine(lamp), d.Spots.Shines(lamp), d.Spots.Snap);
        var on = d.Spots.Held ?? d.Spots.Under(lamp);
        var listed = $"{lamp.Id} {string.Join("|", spots.Select(s => $"{s.Middle} {s.Length} {s == on}"))}";
        if (listed == _spotsListed) return;
        _spotsListed = listed;
        _spotButtons.Children.Clear();
        d.Pointed = null;
        foreach (var s in spots)
        {
            var button = Ui.Button((s == on ? "● " : "") + LampShapes.NameOf(s, spots), async () => { if (_desk == d && d.SpotLamp is { } p) await d.SpotAsync(() => d.Spots.PutAsync(p, s)); });
            button.HorizontalAlignment = HorizontalAlignment.Stretch;
            // it is shown on the car before it is chosen
            button.PointerEntered += (_, _) => { d.Pointed = s; View.Redraw(); };
            button.PointerExited += (_, _) => { d.Pointed = null; View.Redraw(); };
            _spotButtons.Children.Add(button);
        }
    }

    private void ShowPlate(PartsDesk d)
    {
        var look = d.Look;
        var px = d.PlatePicture(384);
        var map = new WriteableBitmap(new PixelSize(384, 192), new Avalonia.Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Premul);
        using (var to = map.Lock()) for (int y = 0; y < 192; y++) System.Runtime.InteropServices.Marshal.Copy(px, y * 384 * 4, to.Address + y * to.RowBytes, 384 * 4);
        _platePicture.Source = map;
        if (Plates.Allowed(_plateText.Text ?? "") != (look.Text ?? "")) _plateText.Text = look.Text ?? "";
        _plateText.Watermark = d.PlateStock.Text?.Trim() is { Length: > 0 } t ? t : "The game's own";
        _plateText.IsEnabled = !d.IsBare;
        _plateOwn.Content = look.Picture == null ? "Own picture…" : "Other picture…";
        _plateNoOwn.IsVisible = _plateFill.IsVisible = _plateBare.IsVisible = look.Picture != null;
        (_plateFill.IsChecked, _plateBare.IsChecked, _plateNoFrame.IsChecked) = (look.Picture?.Stretch == true, look.Bare, look.NoFrame);
        _plateFrontRow.IsVisible = d.PlatePlaces().Any(p => p.Bone == "plate_f");
        _plateFront.SelectedIndex = look.Front switch { true => 1, false => 2, _ => 0 };
        var off = d.PlatePlaces().Where(p => p.Hidden).ToList();
        _plateNote.Text = off.Count > 0 ? $"The {off[0].Label.ToLowerInvariant()} is taken off on the Lights and places tab." : look.Picture != null ? $"{look.Picture.Title}. The letters are those of the plate picked on the left." : "An own picture covers the whole plate: twice as wide as high fits best.";
    }

    private void ShowOpenings(PartsDesk d)
    {
        var here = d.OpeningsHere;
        var of = $"{d.Bench.Vehicle.Name} {here.Count}";
        if (_animPanel.Tag as string != of)
        {
            _animPanel.Tag = of;
            _animPanel.Children.Clear();
            _animPanel.Children.Add(Ui.Text(here.Count == 0 ? "Nothing of this vehicle opens" : "Only shown here: the game opens them by itself.", 12, muted: true));
            foreach (var o in here)
            {
                var on = new ToggleSwitch { OnContent = o.Name, OffContent = o.Name, Tag = o };
                on.IsCheckedChanged += (_, _) => { if (!_syncing) Open(o, on.IsChecked == true); };
                _animPanel.Children.Add(on);
            }
            if (here.Count > 0) _animPanel.Children.Add(Ui.Wrap(Ui.Button("Open all", () => Desk(x => { foreach (var o in x.OpeningsHere) Open(o, true); })), Ui.Button("Shut all", () => Desk(x => { foreach (var o in x.OpeningsHere) Open(o, false); }))));
        }
        foreach (var t in _animPanel.Children.OfType<ToggleSwitch>()) t.IsChecked = d.IsOpen(here.First(o => o.Bone == ((Opening)t.Tag!).Bone));
    }

    private Control OpenButtons() => Ui.Wrap(new[] { ("Hood", "bonnet"), ("Trunk", "boot"), ("Doors", "door") }.Select(b => (Control)Toggle(b.Item1, () =>
    {
        var these = _desk?.OpeningsHere.Where(o => o.Bone.StartsWith(b.Item2)).ToList() ?? new();
        bool open = !these.Any(o => _desk!.IsOpen(o));
        foreach (var o in these) Open(o, open);
    }).With(t => { t.Tag = b.Item2; _openButtons.Add(t); })).ToArray());

    private readonly List<ToggleButton> _openButtons = new();

    private void ShowPieces(PartsDesk d)
    {
        foreach (var b in _openButtons)
        {
            var these = d.OpeningsHere.Where(o => o.Bone.StartsWith((string)b.Tag!)).ToList();
            (b.IsEnabled, b.IsChecked) = (these.Count > 0, these.Any(d.IsOpen));
        }
        int n = d.PickedCount;
        _pieceButtons.IsVisible = n > 0;
        _finer.IsChecked = d.Finer;
        if (n == 0) { (_pieceTitle.Text, _pieceDetail.Text) = ("Pieces", d.Hint ?? (d.Tab == PartTab.Upgrades ? "Pick an upgrade on the left, then click a piece of it" : "Click a single thing on the car")); return; }
        var box = d.Focus()!.Value;
        var size = (box.Max - box.Min) * 100;
        (_pieceTitle.Text, _pieceDetail.Text) = (n == 1 ? "1 piece" : $"{n} pieces", $"{size.X:0.#} × {size.Y:0.#} × {size.Z:0.#} cm  ·  {d.PickedTriangles:N0} triangles\nOf {string.Join(", ", d.PickedOf)}");
    }

    // ---- what goes on by itself ----

    private readonly DispatcherTimer _swing = new() { Interval = TimeSpan.FromMilliseconds(16) };
    private readonly Stopwatch _swung = new();

    private void Open(Opening o, bool open)
    {
        _desk?.OpenTo(o, open);
        _swung.Restart();
        _swing.Start();
    }

    private void Swing()
    {
        if (_desk is not { } d) { _swing.Stop(); return; }
        double seconds = _swung.Elapsed.TotalSeconds;
        _swung.Restart();
        if (!d.SwingOn(seconds)) _swing.Stop();
        View.ShowNow(d.Picture());
    }

    private bool _reading, _lighting, _lightAgain;

    /// <summary>Reads the models of what is fitted, the first time it is.</summary>
    private async Task ReadFittedAsync()
    {
        if (_reading || _desk is not { } d) return;
        _reading = true;
        IReadOnlyList<string>? wrong = null;
        try { wrong = await d.ReadFittedAsync(); }
        catch (Exception ex) { wrong = new[] { ex.Message }; App.Log($"upgrades: {ex}"); }
        finally { _reading = false; }
        if (wrong == null || _desk != d) return;
        if (wrong.Count > 0) _result.Show(Severity.Error, "Could not be shown", string.Join("\n", wrong.Take(3)));
        Sync();
    }

    /// <summary>Brings the night's light to the lamps' state; of several changes in a row the last one is drawn.</summary>
    private async Task LightAsync()
    {
        if (_desk is not { } d || _lighting) { _lightAgain = true; return; }
        _lighting = true;
        try
        {
            do
            {
                _lightAgain = false;
                if (await d.LightUpAsync() && _desk == d) View.ShowNow(d.Picture());
            }
            while (_lightAgain && _desk == d);
        }
        catch (Exception ex)
        {
            App.Log($"lights at night: {ex}");
            _result.Show(Severity.Error, "The lights could not be drawn", ex.Message);
        }
        finally { _lighting = false; }
    }

    // ---- bigger steps ----

    private async Task AddFileAsync(bool replace)
    {
        if (_desk is not { } d || _busy) return;
        var found = await App.MainWindow.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "A 3D model", FileTypeFilter = new[] { new FilePickerFileType("3D models") { Patterns = new[] { ".glb", ".gltf", ".obj", ".zip" }.SelectMany(t => new[] { "*" + t, "*" + t.ToUpperInvariant() }).ToList() } }
        });
        if (found.Count > 0 && found[0].TryGetLocalPath() is { } file) await AddFileAsync(file, replace);
    }

    internal Task AddFileAsync(string file, bool replace) => WhileAsync($"Opening {Path.GetFileName(file)}…", "Could not open the part", () => _desk!.AddFileAsync(file, replace));

    private async Task AddFromVehicleAsync(bool replace)
    {
        if (_desk is not { } d || _busy) return;
        if (await Choose.VehicleAsync("A part of which vehicle?", d.Bench.Vehicle) is not { } vehicle) return;
        List<PickedPart>? parts = null;
        await WhileAsync($"Reading the parts of the {vehicle.Title}…", "Its parts could not be read", async () => parts = await PickedPart.OfAsync(vehicle));
        if (parts == null || _desk != d) return;
        var wanted = replace ? d.Wanted() : null;
        var first = wanted == null ? null : parts.FirstOrDefault(p => p.Name == wanted) ?? parts.FirstOrDefault(p => p.Title.Contains(wanted, StringComparison.OrdinalIgnoreCase));
        if (await Choose.FromAsync($"A part of the {vehicle.Title}", parts, p => (p.Title, p.Detail), "Use this part", first) is { } part) await AddPickedAsync(part, replace);
    }

    internal Task AddPickedAsync(PickedPart part, bool replace) => WhileAsync($"Opening {part.Title}…", "Could not open the part", () => _desk!.AddPickedAsync(part, replace));

    internal Task CutAsync(bool keep) => _desk is not { PickedCount: > 0 } d ? Task.CompletedTask : WhileAsync("Cutting…", "The part could not be cut", () => d.CutAsync(keep));

    private async Task PutIntoAsync()
    {
        if (_desk is not { Upgrade: { } key } d) return;
        if (await Choose.FromAsync("Which tuning option?", d.Bench.Options, o => ($"{CarOptions.SlotOf(o.Slot).Name}: {o.Label}", d.Holds(o.Key) is { Length: > 0 } has ? has : "The game's own"), "Put it there") is { } option) d.PutInto(key, option);
    }

    /// <summary>Which of the car's parts aren't drawn while the upgrade is fitted.</summary>
    private async Task HidesAsync()
    {
        if (_desk is not { Upgrade: { } key } d || d.OptionOf(key) == null) return;
        var now = d.HiddenFor(key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var boxes = d.Project.Parts.Where(p => p.OnCar && !p.Light && !p.Hidden).Select(p => p.Bone).Concat(now).Distinct(StringComparer.OrdinalIgnoreCase).Select(b => (Bone: b, Name: b.StartsWith("0x") ? b : PartNames.Friendly(b)))
            .OrderBy(b => !now.Contains(b.Bone)).ThenBy(b => b.Name, StringComparer.CurrentCultureIgnoreCase).Select(b => new CheckBox { Content = b.Name, Tag = b.Bone, IsChecked = now.Contains(b.Bone) }).ToList();
        var answer = await App.MainWindow.OverlayAsync<string>(done =>
        {
            var list = new StackPanel();
            list.Children.AddRange(boxes);
            return Ui.Column(12, Ui.Text("Not drawn while it is fitted", 18, bold: true), new ScrollViewer { MaxHeight = 400, Content = list },
                Ui.Row(Ui.Button("Use these", () => done("these"), accent: true), Ui.Button("Automatic", () => done("auto")).With(b => b.IsEnabled = d.HidesChosen), Ui.Button("Cancel", () => done(null)))).With(c => c.Width = 420);
        });
        if (answer == "auto") d.SetHides(null);
        else if (answer != null) d.SetHides(boxes.Where(b => b.IsChecked == true).Select(b => (string)b.Tag!).ToList());
    }

    // ---- the mod ----

    private void AddOnChanged()
    {
        bool on = _addOn.IsChecked == true;
        _addOnName.IsVisible = _gameTitle.IsVisible = on;
        _addOnText.IsVisible = on && _desk != null;
        if (_desk is not { } d) return;
        var (name, title) = (on ? (_addOnName.Text ?? "").Trim() : null, on && (_gameTitle.Text ?? "").Trim() is { Length: > 0 } t ? t : null);
        if (!_syncing && (name != d.Bench.AddOn || title != d.Project.Title)) d.Saved = false;
        (d.Bench.AddOn, d.Project.Title) = (name, title);
        if (on) _addOnText.Text = Vehicles.AddOnProblem(name!, d.Project.Vehicle) ?? "The game car stays as it is. Under PengVIn nothing can put a new car into the game yet, as scripts don't run there.";
        Buttons();
    }

    /// <summary>Tells the first thing its maker may not expect of a converted car.</summary>
    private async Task CheckAsync()
    {
        if (_desk is not { } d) return;
        var found = await d.Bench.CheckAsync();
        if (_desk != d) return;
        _finding.IsVisible = false;
        if (found == null) return;
        _finding.Show(Severity.Warning, found.Title, found.Text);
        (_fix.IsVisible, _fix.Content, _doFix) = (found.Do != null, found.Fix, found.Do);
    }

    internal Task SaveAsync() => _desk is not { } d ? Task.CompletedTask : WhileAsync("Building…", "Not saved", async () =>
    {
        if (ModInstaller.FolderOf((_name.Text ?? "").Trim()) is var into && BlenderTrip.IsEdited(into)
            && !await App.ConfirmAsync("Take out the edits from Blender?", $"The model of {Path.GetFileName(into)} was edited in Blender. The Part Editor makes the model anew, without those edits. To keep them, save under another name.", "Save without them", careful: true)) return;
        var saved = await d.Bench.SaveAsync((_name.Text ?? "").Trim(), Say, _engine);
        if (saved.Folder == null) { _result.Show(Severity.Error, "Not saved", saved.Wrong ?? ""); return; }
        (d.Saved, _engine) = (true, null);
        _result.Show(Severity.Success, "Saved", string.Join("\n", saved.Notes.Where(n => !n.Contains(".zft:")).Prepend(saved.Folder)));
        await CheckAsync();
    });

    /// <summary>The mod's folder, holding what is seen; none when it could not be saved.</summary>
    private async Task<string?> AsSeenAsync()
    {
        if (_desk is not { } d || _busy) return null;
        if (!d.Saved || d.Bench.Folder == null || Path.GetFileName(d.Bench.Folder) != (_name.Text ?? "").Trim()) { await SaveAsync(); if (!d.Saved) return null; }
        return d.Bench.Folder;
    }

    /// <summary>Packs the car for people without VICS; asks where to, unless <paramref name="to"/> says it.</summary>
    /// <param name="kind">.so for PengVIn, .dll for the Windows launchers</param>
    internal async Task ExportAsync(string kind, string? to = null)
    {
        if (await AsSeenAsync() is not { } folder) return;
        if ((to ?? await Ui.SaveAsAsync(ModExport.IdOf(Path.GetFileName(folder)) + kind, kind[1..])) is not { } file) return;
        await WhileAsync("Exporting…", "Not exported", async () =>
        {
            var wrong = await ModExport.WriteAsync(folder, file, Say);
            if (wrong == null) _result.Show(Severity.Success, "Exported", ModExport.HowTo(file)); else _result.Show(Severity.Error, "Not exported", wrong);
        });
    }

    internal async Task InstallAsync()
    {
        if (await AsSeenAsync() is not { } folder) return;
        await WhileAsync("Installing (rebuilding archives)…", "Not installed", async () =>
        {
            if (!await Room.AskAsync(folder)) return;
            var wrong = await ModInstaller.InstallAsync(folder, Say);
            if (wrong == null) _result.Show(Severity.Success, "Installed", "Start the game with PengVIn to see it."); else _result.Show(Severity.Error, "Not installed", wrong);
        });
    }
}
