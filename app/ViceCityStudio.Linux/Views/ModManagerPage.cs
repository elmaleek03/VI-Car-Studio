using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Controls;
using GTA6TechStudio.Services;

namespace GTA6TechStudio.Views;

/// <param name="Shared">the files other installed mods change too, in short; <paramref name="SharedDetail"/>: what comes of each</param>
/// <param name="Folder">the mod's own folder, when it is among the app's</param>
public sealed record ModRow(string Order, string Name, string Detail, string Shared, string SharedDetail, string? Folder);

/// <summary>The installed mods, in load order.</summary>
public sealed class ModManagerPage : PageBase
{
    private readonly Bar _loader, _older;
    private readonly Button _loaderButton;
    private readonly ItemsControl _list = new();
    private readonly TextBlock _empty = Ui.Text("No mods installed yet", muted: true), _status = Ui.Text(size: 12, muted: true);
    private readonly TextBox _log = new() { IsReadOnly = true, AcceptsReturn = true, Height = 150, FontFamily = "monospace", FontSize = 12, TextWrapping = Avalonia.Media.TextWrapping.Wrap };
    private readonly ProgressBar _busy = new() { IsIndeterminate = true, IsVisible = false, Height = 3 };
    private readonly WrapPanel _actions;

    public ModManagerPage()
    {
        _loaderButton = Ui.Button("Install mod loader", async () => { Log($"Mod loader copied to {Vicerpf.InstallLoader()}"); await RefreshAsync(); });
        _loader = new Bar(_loaderButton);
        _older = new Bar(Ui.Button("Rebuild", RedeployAsync));
        _actions = Ui.Wrap(Ui.Button("Install a mod…", PickAsync, accent: true), Ui.Button("Rebuild all", RedeployAsync), Ui.Button("Refresh", RefreshAsync),
            Ui.Button("Open my mods", () => Ui.OpenFolderAsync(App.Settings.ProjectsFolder)));
        _list.ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<ModRow>((m, _) => m == null ? new Panel() : Row(m));
        Content = Ui.Rows("Auto,Auto,Auto,Auto,Auto,*,Auto,Auto", Ui.Title("Mod Manager"), _loader.With(b => b.Margin = new Thickness(0, 14, 0, 0)), _older.With(b => b.Margin = new Thickness(0, 8, 0, 0)),
            _actions.With(a => a.Margin = new Thickness(0, 14, 0, 4)), _busy, new Panel { Children = { new ScrollViewer { Content = _list }, _empty.With(e => e.HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center) } },
            _status.With(s => s.Margin = new Thickness(0, 8)), _log).With(g => g.Margin = new Thickness(28, 22));
    }

    private Control Row(ModRow m)
    {
        var about = Ui.Column(2, Ui.Text(m.Name, 15, bold: true), Ui.Text(m.Detail, 12, muted: true));
        if (m.Shared.Length > 0) about.Children.Add(Ui.Text(m.Shared, 12).With(t => { t.Foreground = Ui.Accent; ToolTip.SetTip(t, m.SharedDetail); }));
        var buttons = Ui.Row(Ui.Button("Uninstall", () => UninstallAsync(m.Name)));
        if (m.Folder != null)
        {
            buttons.Children.Insert(0, Ui.Button("Open folder", () => Ui.OpenFolderAsync(m.Folder)));
            buttons.Children.Add(Ui.Button("Delete…", () => DeleteAsync(m.Name)));
        }
        return Ui.Card(Ui.Columns("36,*,Auto", Ui.Text(m.Order, 15, muted: true), about, buttons)).With(c => c.Margin = new Thickness(0, 0, 0, 8));
    }

    internal IReadOnlyList<ModRow> Mods => _list.ItemsSource as IReadOnlyList<ModRow> ?? Array.Empty<ModRow>();
    internal string Status => _status.Text ?? "";

    private void Log(string line) => Ui.Post(() => { _log.Text += line + "\n"; _log.CaretIndex = _log.Text.Length; });

    private void Busy(bool busy, string text = "")
    {
        _busy.IsVisible = busy;
        _status.Text = text;
        _list.IsEnabled = _actions.IsEnabled = _loader.IsEnabled = _older.IsEnabled = !busy;
    }

    /// <summary>A step that takes a while. The page works again after it, however it ends.</summary>
    private async Task<T> WhileAsync<T>(string text, Func<Task<T>> work)
    {
        Busy(true, text);
        try { return await work(); }
        finally { Busy(false); }
    }

    public override Task ShownAsync() => _busy.IsVisible ? Task.CompletedTask : RefreshAsync();

    internal async Task RefreshAsync()
    {
        var s = App.Settings;
        _loaderButton.Content = Vicerpf.LoaderInstalled ? "Update mod loader" : "Install mod loader";
        if (!Vicerpf.LoaderInstalled) _loader.Show(Severity.Warning, "Mod loader not installed", $"The game only loads mods with it. It goes into {s.ModsFolder}.");
        else if (PengVin.SwitchedOff) _loader.Show(Severity.Warning, "The mod loader is switched off", "Turn on Vice City Studio on PengVIn's Mods page.");
        else _loader.Show(Severity.Success, "Mod loader installed", s.ModsFolder);
        if (!s.GameFolderValid) { _status.Text = "Set up the game first (Game Setup)."; return; }

        var (result, folders) = await WhileAsync("Reading the installed mods…", async () =>
        {
            var said = await Vicerpf.ModListAsync();
            var names = ToolRunner.ParseJsonLines(said.StdOut).Select(o => o["name"]?.GetValue<string>()).OfType<string>().Concat(ModActions.AllInstalled().Select(m => m.Name)).Distinct().ToList();
            return (said, await Task.Run(() => names.ToDictionary(n => n, ModInstaller.ProjectOf)));
        });
        var told = ToolRunner.ParseJsonLines(result.StdOut).ToList();
        var shared = told.Where(o => o["conflict"] != null).Select(o => (File: o["conflict"]!.ToString(), Mods: o["mods"]!.AsArray().Select(m => m!.ToString()).ToList(), Outcome: o["outcome"]!.ToString())).ToList();
        var rows = new List<ModRow>();
        foreach (var o in told)
        {
            if (o["name"]?.GetValue<string>() is not { } name) continue;
            static string? Count(JsonNode? n, string of) => n switch { JsonArray a => $"{a.Count} {of}", JsonValue v when v.TryGetValue<int>(out var i) => $"{i} {of}", _ => null };
            var detail = string.Join("  ·  ", new[] { o["version"] is { } v ? $"v{v}" : null, Count(o["files"], "files"), o["build"] is { } b ? $"for {b}" : null }.OfType<string>());
            var mine = shared.Where(c => c.Mods.Contains(name)).ToList();
            var also = mine.Count == 0 ? "" : $"{(mine.Count == 1 ? Path.GetFileName(mine[0].File) : $"{mine.Count} files")} also changed by {string.Join(", ", mine.SelectMany(c => c.Mods).Where(m => m != name).Distinct())}";
            rows.Add(new(o["order"]?.ToString() ?? $"{rows.Count + 1}", name, detail, also, string.Join("\n", mine.Take(12).Select(c => $"{c.File}: {c.Outcome}")), folders[name]));
        }
        foreach (var m in ModActions.AllInstalled())
        {
            const string note = "has scripts or button actions, which don't run under PengVIn yet";
            int at = rows.FindIndex(r => r.Name == m.Name);
            if (at < 0) rows.Add(new($"{rows.Count + 1}", m.Name, note, "", "", folders[m.Name]));
            else if (m.Actions + m.Scripts > 0) rows[at] = rows[at] with { Detail = rows[at].Detail + "  ·  " + note };
        }
        _list.ItemsSource = rows;
        _empty.IsVisible = rows.Count == 0;
        _status.Text = result.Ok ? "" : "The installed mods could not be read: see the output.";
        if (!result.Ok) Log(result.Combined);
        if (rows.Count > 0 && Vicerpf.BuiltByOlder()) _older.Show(Severity.Warning, "Mods were built for another version", "Rebuild them, so they fit the game and this app.");
        else if (rows.Count > 0 && PengVin.Outdated() is { } old) _older.Show(Severity.Warning, "The game's files have changed", $"No mods load until they are rebuilt: {old} is not the one they were made from.");
        else if (rows.Count > 0 && Vicerpf.Small && PengVin.WholeCopies() is > 1L << 30 and var whole) _older.Show(Severity.Warning, $"Installed mods take {whole / 1e9:0} GB", "They are whole copies of the game's archives. Rebuilt, they take only what the mods change.");
        else _older.IsVisible = false;
    }

    private async Task PickAsync()
    {
        if (!App.Settings.GameFolderValid) { await App.ShowMessageAsync("Set up the game first", "Choose its folder in Game Setup."); return; }
        if (await Ui.PickFolderAsync("The mod's folder") is { } folder) await InstallAsync(folder);
    }

    internal async Task InstallAsync(string folder)
    {
        if (ModActions.Any(folder))
        {
            if (!ModActions.HasGameFiles(folder)) { await App.ShowMessageAsync("This mod doesn't work here yet", "It is made of scripts or button actions only, which don't run under PengVIn yet."); return; }
            if (!await App.ConfirmAsync("Part of this mod won't work", "Its scripts and button actions don't run under PengVIn yet. Its changed files do.", "Install")) return;
        }
        if (!File.Exists(Path.Combine(folder, "vicerpf-mod.json")))
        {
            if (!ModActions.HasGameFiles(folder)) { await App.ShowMessageAsync("No mod in this folder", "Choose the folder that holds vicerpf-mod.json, or folders named like the game's archives."); return; }
            var name = new DirectoryInfo(folder).Name;
            if (!await App.ConfirmAsync("No manifest", $"{folder} has no vicerpf-mod.json. Write one now, naming the mod \"{name}\"?", "Write manifest")) return;
            if (await Vicerpf.ModInitAsync(folder, name, Log) is { Ok: false }) { _status.Text = "The mod's list of files could not be written: see the output."; return; }
        }
        if (!await Room.AskAsync(folder)) { _status.Text = "Not installed."; return; }
        var error = await WhileAsync("Installing (rebuilding archives)…", async () =>
        {
            try { return await ModInstaller.InstallAsync(folder, Log); }
            catch (Exception ex) { App.Log($"install {folder}: {ex}"); return ex.Message; }
        });
        if (error != null) Log(error);
        await RefreshAsync();
        _status.Text = error == null ? "Installed." : "Not installed: see the output.";
    }

    internal async Task UninstallAsync(string name)
    {
        if (!await App.ConfirmAsync("Uninstall", $"Remove {name} and rebuild the archives of the other mods?{ModInstaller.ParkedNote(name)}", "Uninstall")) return;
        var result = await WhileAsync($"Uninstalling {name}…", () => Vicerpf.ModUninstallAsync(name, Log));
        if (!result.Ok) Log(result.Combined);
        await RefreshAsync();
        _status.Text = result.Ok ? $"{name} removed." : result.Combined.Contains("the game is running") ? "Close the game first: nothing was changed." : "Uninstall failed: nothing was changed.";
    }

    private async Task DeleteAsync(string name)
    {
        if (ModInstaller.ProjectOf(name) is not { } folder) { await RefreshAsync(); return; }
        if (!await App.ConfirmAsync($"Uninstall and delete {name}?", $"This takes the mod out of the game and deletes its folder, with everything you made in it:\n\n{folder}\n\nIt can't be undone.{ModInstaller.ParkedNote(name)}", "Uninstall and delete", careful: true)) return;
        var wrong = await WhileAsync($"Removing {name}…", () => ModInstaller.RemoveAsync(name, Log));
        if (wrong != null) Log(wrong);
        await RefreshAsync();
        _status.Text = wrong ?? $"{name} uninstalled and deleted.";
    }

    private async Task RedeployAsync()
    {
        if (!Vicerpf.Small && App.Settings.FullCopies && !await App.ConfirmAsync("Rebuild as whole copies?", "Whole copies are switched on in Game Setup. Each archive a mod changes is then copied out of the game: 81 GB for a car.", "Rebuild")) return;
        var result = await WhileAsync("Rebuilding every installed mod…", () => Vicerpf.ModRedeployAsync(Log));
        if (!result.Ok) Log(result.Combined);
        await RefreshAsync();
        _status.Text = result.Ok ? "Rebuilt." : "Rebuilding failed: see the output.";
    }
}
