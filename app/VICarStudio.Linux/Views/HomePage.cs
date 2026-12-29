using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using GTA6TechStudio.Services;

namespace GTA6TechStudio.Views;

public sealed class HomePage : PageBase
{
    private readonly TextBlock _state = Ui.Text(muted: true);

    public HomePage()
    {
        var head = new Border
        {
            Background = Ui.Accent, Height = 130,
            Child = Ui.Column(2, Ui.Text("VICS - VI Car Studio", 32, bold: true).With(t => t.Foreground = Brushes.Black), Ui.Text("Car modding tools for GTA VI").With(t => t.Foreground = Brushes.Black))
                .With(c => { c.HorizontalAlignment = HorizontalAlignment.Center; c.VerticalAlignment = VerticalAlignment.Center; })
        };
        var tiles = new UniformGrid { Columns = 2, MaxWidth = 820, Margin = new Thickness(24) };
        foreach (var (name, icon, about) in new[]
        {
            ("Vehicle Browser", "search", "View any vehicle"), ("Car Converter", "car", "Make a car model into a mod"),
            ("Part Editor", "parts", "Parts, upgrades, lamps and plates"), ("Livery Editor", "brush", "Pictures on the paint, window stickers"), ("Car Tuning Shop", "gauge", "Power, gears, turbo and backfire on a dyno"),
            ("3D Viewer", "model", "Open any 3D model"),
            ("Archive Browser", "archive", "All files of the game"), ("File Editor", "edit", "Data, texts and textures"),
            ("Mod Manager", "mods", "Install and remove mods"), ("Game Setup", "setup", "The game, PengVIn and the mod loader")
        })
        {
            var tile = Ui.Button(name, () => { App.MainWindow.Navigate(name); });
            tile.Classes.Add("tile");
            tile.Margin = new Thickness(6);
            tile.Content = Ui.Row(Ui.Icon(icon, 30, Ui.Accent), Ui.Column(2, Ui.Text(name, 15, bold: true), Ui.Text(about, 13, muted: true))).With(r => r.Spacing = 18);
            tiles.Children.Add(tile);
        }
        var soon = Ui.Text("The wheel, UV and sound editors, and those for characters and the map, are still only in the Windows app.", 13, muted: true).With(t => { t.HorizontalAlignment = HorizontalAlignment.Center; t.Margin = new Thickness(24, 0); });
        _state.HorizontalAlignment = HorizontalAlignment.Center;
        _state.Margin = new Thickness(24, 12);
        Content = Ui.Rows("Auto,*,Auto", head, new ScrollViewer { Content = Ui.Column(0, tiles, soon) }, _state);
    }

    public override Task ShownAsync()
    {
        var s = App.Settings;
        _state.Text = !s.GameFolderValid ? "Set up the game first (Game Setup)." : $"{s.GameFolder}  ·  PengVIn  ·  {(Vicerpf.LoaderInstalled ? "mod loader installed" : "mod loader not installed")}";
        return Task.CompletedTask;
    }
}
