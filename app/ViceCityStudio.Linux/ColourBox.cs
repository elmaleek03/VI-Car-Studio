using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace GTA6TechStudio;

/// <summary>Picks a colour of the screen (RRGGBB): hue, strength and brightness, its number, or one of a few.</summary>
public sealed class ColourBox : StackPanel
{
    private readonly Slider _hue = new() { Maximum = 360 }, _strength = new() { Maximum = 100 }, _bright = new() { Maximum = 100 };
    private readonly TextBox _number = new() { Width = 96, Watermark = "RRGGBB" };
    private readonly Border _swatch = new() { Width = 32, Height = 32, CornerRadius = new CornerRadius(4), BorderThickness = new Thickness(1), BorderBrush = Brushes.Gray };
    private readonly bool _light;
    private bool _filling;

    /// <summary>The colour, and whether a slider is being moved.</summary>
    public event Action<string, bool>? Changed;
    public string Colour { get; private set; } = "FFFFFF";

    /// <param name="light">of a light: always as bright as it can be</param>
    public ColourBox(bool light, params (string Name, string Hex)[] few)
    {
        (_light, Spacing) = (light, 4);
        Children.Add(Ui.Row(_swatch, _number));
        if (few.Length > 0)
        {
            var chips = new WrapPanel();
            foreach (var (name, hex) in few)
            {
                var chip = Ui.Button("", () => { Show(hex); Changed?.Invoke(hex, false); });
                (chip.Padding, chip.Margin, chip.Content) = (new Thickness(3), new Thickness(0, 2, 4, 2), new Border { Width = 18, Height = 18, CornerRadius = new CornerRadius(9), Background = Brush.Parse("#" + hex) });
                ToolTip.SetTip(chip, name);
                chips.Children.Add(chip);
            }
            Children.Add(chips);
        }
        foreach (var (name, slider) in new[] { ("Hue", _hue), ("Strength", _strength), ("Brightness", _bright) })
        {
            slider.IsVisible = !(light && slider == _bright);
            if (slider.IsVisible) Children.Add(Ui.Columns("70,*", Ui.Text(name, 12, muted: true), slider));
            slider.PropertyChanged += (_, e) => { if (e.Property == Slider.ValueProperty && !_filling) Take(Of(_hue.Value, _strength.Value / 100, _light ? 1 : _bright.Value / 100), true); };
        }
        _number.TextChanged += (_, _) =>
        {
            var t = (_number.Text ?? "").Trim().TrimStart('#').ToUpperInvariant();
            if (_filling || t.Length != 6 || !t.All(Uri.IsHexDigit) || t == Colour) return;
            Show(t, typed: true);
            Changed?.Invoke(t, false);
        };
    }

    private void Take(string hex, bool moving)
    {
        if (hex == Colour) return;
        Paint(hex);
        _filling = true;
        _number.Text = hex;
        _filling = false;
        Changed?.Invoke(hex, moving);
    }

    private void Paint(string hex) => (Colour, _swatch.Background) = (hex, Brush.Parse("#" + hex));

    public void Show(string hex, bool typed = false)
    {
        if (hex == Colour && _number.Text == hex) return;
        _filling = true;
        Paint(hex);
        var hsv = Color.Parse("#" + hex).ToHsv();
        // grey has no hue, and black no strength: the sliders stay where they were
        if (hsv.S > 0 && hsv.V > 0) _hue.Value = hsv.H;
        if (hsv.V > 0) _strength.Value = hsv.S * 100;
        _bright.Value = hsv.V * 100;
        if (!typed) _number.Text = hex;
        _filling = false;
    }

    private static string Of(double h, double s, double v) => new HsvColor(1, h, s, v).ToRgb() is var c ? $"{c.R:X2}{c.G:X2}{c.B:X2}" : "";
}
