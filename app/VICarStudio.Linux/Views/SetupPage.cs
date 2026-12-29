using Avalonia;
using Avalonia.Controls;
using GTA6TechStudio.Services;

namespace GTA6TechStudio.Views;

/// <summary>Where the game and PengVIn's mods folder are, and the mod loader.</summary>
public sealed class SetupPage : PageBase
{
    private readonly TextBlock _game = Ui.Text(), _mods = Ui.Text(), _work = Ui.Text();
    private readonly Bar _gameBar = new(), _modsBar = new(), _loaderBar;
    private readonly Button _loader, _own;
    private readonly CheckBox _whole = new() { Content = "Install whole copies of the archives (a car takes 81 GB)" };

    public SetupPage()
    {
        _loader = Ui.Button("Install mod loader", InstallLoader, accent: true);
        _own = Ui.Button("Use PengVIn's own", () => SetMods(""));
        _loaderBar = new Bar(_loader);
        ToolTip.SetTip(_whole, "Only if mods don't load otherwise. Installed mods change with \"Rebuild all\" in the Mod Manager.");
        _whole.IsCheckedChanged += (_, _) =>
        {
            if (App.Settings.FullCopies == (_whole.IsChecked == true)) return;
            App.Settings.FullCopies = _whole.IsChecked == true;
            App.Settings.Save();
        };
        Content = new ScrollViewer
        {
            Content = Ui.Column(16, Ui.Title("Game Setup"),
                Step("1. The game", "The folder with game_scarlett_master.exe and packs.rpf.", _game, Ui.Row(Ui.Button("Choose folder…", PickGameAsync)), _gameBar),
                Step("2. PengVIn's mods folder", "Found in PengVIn's settings. Choose another only if you use a different one.", _mods, Ui.Row(Ui.Button("Choose folder…", PickModsAsync), _own), _modsBar),
                Step("3. Mod loader", "A PengVIn mod that shows the game your changed files. The game's own files stay as they are.", null, _whole, _loaderBar),
                Step("Work folder", "Converted files and previews. It can grow large, and can be emptied.", _work, Ui.Row(Ui.Button("Choose folder…", PickWorkAsync), Ui.Button("Open", () => Ui.OpenFolderAsync(App.Settings.WorkFolder))), null),
                Step("Updates", "New versions come from VICS's page on GitHub. Nothing is looked up until you press the button.", Ui.Text($"Version {Updates.Current}"), Ui.Row(Ui.Button("Check for updates", UpdateView.CheckAsync)), null))
                .With(c => { c.Margin = new Thickness(28, 22); c.MaxWidth = 900; c.HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left; })
        };
    }

    private static Border Step(string title, string about, TextBlock? value, Control? buttons, Control? bar)
    {
        var c = Ui.Column(10, Ui.Text(title, 16, bold: true), Ui.Text(about, 13, muted: true));
        foreach (var x in new[] { value, buttons, bar }) if (x != null) c.Children.Add(x);
        c.MinWidth = 640;
        return Ui.Card(c);
    }

    public override Task ShownAsync() { Refresh(); return Task.CompletedTask; }

    private void Refresh()
    {
        var s = App.Settings;
        _game.Text = s.GameFolder.Length > 0 ? s.GameFolder : "Not chosen yet";
        if (s.GameFolderValid) _gameBar.Show(Severity.Success, "Game found", Vicerpf.GameBuild() is { } build ? $"Version {build}" : "");
        else _gameBar.Show(Severity.Warning, "No game here", "The folder needs game_scarlett_master.exe and packs.rpf.");
        _mods.Text = PengVin.ModsRoot;
        _own.IsEnabled = s.PengVinModsFolder.Length > 0;
        if (s.PengVinModsFolder.Length > 0 && PengVin.ModsRoot != PengVin.OwnModsRoot) _modsBar.Show(Severity.Warning, "PengVIn's settings name another folder", $"PengVIn loads mods from {PengVin.OwnModsRoot}.");
        else if (!PengVin.Found) _modsBar.Show(Severity.Warning, "PengVIn was not found", "Install it and start it once. You can edit and save mods without it.");
        else _modsBar.IsVisible = false;
        _work.Text = s.WorkFolder;
        _whole.IsChecked = s.FullCopies;
        _loader.Content = PengVin.LoaderInstalled ? "Install again" : "Install mod loader";
        if (!PengVin.LoaderInstalled) _loaderBar.Show(Severity.Warning, "Not installed", $"It goes into {PengVin.Package}.");
        else if (PengVin.SwitchedOff) _loaderBar.Show(Severity.Warning, "Installed, but switched off", "Turn on VICS on PengVIn's Mods page.");
        else _loaderBar.Show(Severity.Success, "Installed", PengVin.Package);
    }

    public void SetGame(string folder)
    {
        App.Settings.GameFolder = folder;
        App.Settings.Save();
        Refresh();
    }

    private void SetMods(string folder)
    {
        // a pick of the same folder follows PengVIn's settings from then on
        App.Settings.PengVinModsFolder = folder.TrimEnd('/') == PengVin.OwnModsRoot.TrimEnd('/') ? "" : folder;
        App.Settings.Save();
        Refresh();
    }

    private async Task PickGameAsync() { if (await Ui.PickFolderAsync("The game's folder") is { } f) SetGame(f); }
    private async Task PickModsAsync() { if (await Ui.PickFolderAsync("PengVIn's mods folder") is { } f) SetMods(f); }

    private async Task PickWorkAsync()
    {
        if (await Ui.PickFolderAsync("The work folder") is not { } f) return;
        App.Settings.WorkFolder = Path.Combine(f, "VICS work");
        App.Settings.Save();
        Refresh();
    }

    private void InstallLoader() { Vicerpf.InstallLoader(); Refresh(); }
}
