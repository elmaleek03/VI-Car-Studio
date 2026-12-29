using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;

namespace GTA6TechStudio.Views;

/// <summary>A slider under a line that says what it is at; it moves in steps.</summary>
public sealed class SliderBox : StackPanel
{
    private readonly TextBlock _head = Ui.Text(size: 13);
    private readonly Slider _slider;
    private readonly double _step;

    /// <summary>It was moved, by hand or not.</summary>
    public event Action? Changed;

    public SliderBox(string head, double from, double to, double step, double value)
    {
        (_step, _head.Text) = (step, head);
        _slider = new Slider { Minimum = from, Maximum = to, SmallChange = step, LargeChange = step * 10, Value = value };
        Low(_slider);
        Children.Add(_head);
        Children.Add(_slider);
        double was = Value;
        _slider.PropertyChanged += (_, e) => { if (e.Property == RangeBase.ValueProperty && Value != was) { was = Value; Changed?.Invoke(); } };
    }

    /// <summary>Without the room the theme leaves above and below a slider.</summary>
    public static Slider Low(Slider s)
    {
        (s.Resources["SliderPreContentMargin"], s.Resources["SliderPostContentMargin"]) = (new GridLength(3), new GridLength(3));
        return s;
    }

    public string Head { get => _head.Text ?? ""; set => _head.Text = value; }
    public double Value { get => Math.Round(Math.Round(_slider.Value / _step) * _step, 4); set => _slider.Value = value; }
    public double Maximum { set => _slider.Maximum = value; }
}

/// <summary>A list to pick from, under its name.</summary>
public sealed class PickBox : StackPanel
{
    public ComboBox Box { get; } = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
    /// <summary>The user, or the page while it isn't <see cref="Filling"/>, picked something.</summary>
    public event Action? Picked;
    private bool _filling;

    public PickBox(string head, string? tip = null)
    {
        Spacing = 3;
        Children.Add(Ui.Text(head, 13));
        Children.Add(Box);
        if (tip != null) ToolTip.SetTip(Box, tip);
        Box.SelectionChanged += (_, _) => { if (!_filling) Picked?.Invoke(); };
    }

    /// <summary>Fills the list, and picks one of it, without <see cref="Picked"/>.</summary>
    public void Fill<T>(IReadOnlyList<T> items, int at)
    {
        _filling = true;
        if (Box.ItemsSource is not IReadOnlyList<T> had || !had.SequenceEqual(items)) Box.ItemsSource = items;
        Box.SelectedIndex = at;
        _filling = false;
    }

    public int At { get => Box.SelectedIndex; set => Box.SelectedIndex = value; }
}

/// <summary>
/// Picks the model a vehicle tool shows of a vehicle: one of the converted cars saved on it, or the game's own
/// (<see cref="Services.ConvertedCars"/>). It isn't there for a vehicle nothing was converted onto.
/// </summary>
public sealed class CarModelBox : StackPanel
{
    private readonly PickBox _box = new("Model");
    private readonly TextBlock _note = Ui.Text(size: 12, muted: true);
    private Models.VehicleInfo? _vehicle;
    private List<Services.SavedPartsMod> _cars = new();

    /// <summary>The user picked another model.</summary>
    public event Action? Picked;

    public CarModelBox()
    {
        Spacing = 4;
        Children.Add(_box);
        Children.Add(_note);
        IsVisible = false;
        _box.Picked += () =>
        {
            if (_vehicle == null || _box.At < 0) return;
            Services.ConvertedCars.Pick(_vehicle.Name, _cars.ElementAtOrDefault(_box.At));
            // once the list has closed: what follows fills it again
            Ui.Post(() => Picked?.Invoke());
        };
    }

    internal PickBox Box => _box;

    /// <summary>Lists the models there are of a vehicle and returns the one to show (null: the game's own).</summary>
    public async Task<Services.SavedPartsMod?> ShowAsync(Models.VehicleInfo vehicle)
    {
        var cars = await Services.ConvertedCars.OfAsync(vehicle);
        var car = Services.ConvertedCars.Shown(vehicle.Name, cars);
        (_vehicle, _cars) = (vehicle, cars);
        _box.Fill(cars.Select(c => c.AddOn == null ? c.Name : $"{c.Name} (new car: {c.AddOn})").Append("The game's own").ToList(), car == null ? cars.Count : cars.IndexOf(car));
        _box.IsVisible = cars.Count > 0;
        _note.Text = Services.ConvertedCars.Unsaved == vehicle.Name ? "The car you converted shows up here once it is saved in the Part Editor." : "";
        _note.IsVisible = _note.Text.Length > 0;
        IsVisible = _box.IsVisible || _note.IsVisible;
        return car;
    }
}

/// <summary>The game's cars with a search over them, for the pages that work on one.</summary>
public sealed class CarList : UserControl
{
    private readonly TextBox _search = new() { Watermark = "Search cars" };
    private readonly ListBox _list = Ui.List<Models.VehicleInfo>(v => Ui.Column(0, Ui.Text(v.Title, wrap: false), Ui.Text(v.Name, 11, muted: true, wrap: false)).With(c => c.Margin = new Thickness(6, 3)));
    private List<Models.VehicleInfo> _all = new();
    private Models.VehicleInfo? _now;
    private bool _filling;

    /// <summary>The user picked a car.</summary>
    public event Action<Models.VehicleInfo>? Picked;

    public CarList()
    {
        _search.TextChanged += (_, _) => Fill();
        _list.SelectionChanged += (_, _) => { if (!_filling && _list.SelectedItem is Models.VehicleInfo v && v != _now) Picked?.Invoke(v); };
        Content = Ui.Rows("Auto,*", _search, Ui.Card(_list).With(c => { c.Padding = new Thickness(6); c.Margin = new Thickness(0, 8, 0, 0); }));
    }

    public IReadOnlyList<Models.VehicleInfo> All => _all;
    internal TextBox Search => _search;
    internal ListBox List => _list;

    /// <summary>Reads the cars that fit; what was read stays.</summary>
    public async Task ReadAsync(Func<Models.VehicleInfo, bool> fits)
    {
        _all = (await Services.Vehicles.AllAsync()).Where(fits).ToList();
        Fill();
    }

    /// <summary>Marks the car the page shows.</summary>
    public void Show(Models.VehicleInfo? car)
    {
        _now = car;
        _filling = true;
        _list.SelectedItem = car;
        if (car != null) _list.ScrollIntoView(car);
        _filling = false;
    }

    private void Fill()
    {
        var words = (_search.Text ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
        _filling = true;
        _list.ItemsSource = _all.Where(v => words.All(w => v.Title.Contains(w, StringComparison.CurrentCultureIgnoreCase) || v.Name.Contains(w, StringComparison.OrdinalIgnoreCase))).ToList();
        _list.SelectedItem = _now;
        _filling = false;
    }
}
