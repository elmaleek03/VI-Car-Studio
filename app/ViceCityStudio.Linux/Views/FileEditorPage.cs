using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using GTA6TechStudio.Services;

namespace GTA6TechStudio.Views;

/// <summary>Edits files of the game: XML and text, the game's words, textures. Edits are kept in a mod's folder.</summary>
public sealed class FileEditorPage : PageBase
{
    private readonly ModBar _mod;
    private readonly ListBox _files;
    private readonly TabControl _tabs = new() { Padding = new Thickness(0) };
    private readonly TextBlock _none = Ui.Text("Nothing changed yet", 13, muted: true), _empty = Ui.Text("Open a file of the game to change it", 16, muted: true);
    private readonly Button _undo, _redo, _revert;
    private readonly ProgressBar _busy = new() { IsIndeterminate = true, IsVisible = false, Height = 3 };

    public FileEditorPage()
    {
        _mod = new ModBar(GetType(), "File Editor", SaveAllAsync, ReloadAsync);
        _files = Ui.List<GameFileRow>(f => Ui.Column(0, Ui.Text(f.Name, 13, wrap: false), Ui.Text(f.Folder, 11, muted: true, wrap: false)).With(c => ToolTip.SetTip(c, f.Path)));
        _files.SelectionChanged += async (_, _) => { if (_files.SelectedItem is GameFileRow f) { _files.SelectedItem = null; await OpenAsync(f.Path); } };
        _undo = Ui.Button("Undo", () => Current?.Undo());
        _redo = Ui.Button("Redo", () => Current?.Redo());
        _revert = Ui.Button("Back to original", RevertAsync);
        _tabs.SelectionChanged += (_, _) => Buttons();
        EditMod.Changed += () => Ui.Post(ListFiles);
        foreach (var t in new[] { _empty, _none }) t.HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center;
        var left = Ui.Card(Ui.Rows("Auto,*", Ui.Text("Changed in this mod", 13, bold: true).With(t => t.Margin = new Thickness(8, 4, 0, 8)), new Panel { Children = { _files, _none } })).With(c => c.Padding = new Thickness(6));
        var right = Ui.Rows("Auto,Auto,*", Ui.Wrap(Ui.Button("Open file…", PickAsync, accent: true), _undo, _redo, _revert), _busy, new Panel { Children = { _tabs, _empty } });
        Content = Ui.Rows("Auto,Auto,*", Ui.Title("File Editor"), _mod.With(m => m.Margin = new Thickness(0, 14)), Ui.Columns("260,16,*", left, new Panel(), right)).With(g => g.Margin = new Thickness(28, 22));
        Buttons();
    }

    protected override async void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled || e.KeyModifiers != KeyModifiers.Control) return;
        switch (e.Key)
        {
            case Key.S: e.Handled = true; if (_mod.Unsaved) await _mod.SaveAsync(); break;
            case Key.O: e.Handled = true; await Ui.Try("Open file", PickAsync); break;
            case Key.F: e.Handled = true; Current?.Find(); break;
        }
    }

    internal ModBar Mod => _mod;
    private IEnumerable<TabItem> Tabs => _tabs.Items.OfType<TabItem>();
    private static IFileView ViewOf(TabItem tab) => (IFileView)tab.Content!;
    internal IFileView? Current => _tabs.SelectedItem is TabItem t ? ViewOf(t) : null;

    public override Task ShownAsync() { ListFiles(); return Task.CompletedTask; }

    private void ListFiles()
    {
        var files = EditMod.Files().Select(f => new GameFileRow { Path = f }).ToList();
        _files.ItemsSource = files;
        _none.IsVisible = files.Count == 0;
        Buttons();
    }

    private async Task PickAsync()
    {
        if (!App.Settings.GameFolderValid) { _mod.Say(Severity.Warning, "Set up the game first", "Choose its folder in Game Setup."); return; }
        if (await GameFileDialog.PickAsync() is { } entry) await OpenAsync(entry);
    }

    private readonly Dictionary<string, Task<IFileView?>> _opening = new(StringComparer.OrdinalIgnoreCase);

    public Task<IFileView?> OpenAsync(string entry)
    {
        // asked for twice while it opens, it is opened once
        if (_opening.TryGetValue(entry, out var going)) return going;
        var task = OpenOnceAsync(entry);
        if (!task.IsCompleted) { _opening[entry] = task; _ = task.ContinueWith(_ => Ui.Post(() => _opening.Remove(entry))); }
        return task;
    }

    private async Task<IFileView?> OpenOnceAsync(string entry)
    {
        if (Tabs.FirstOrDefault(t => ViewOf(t).File.Entry.Equals(entry, StringComparison.OrdinalIgnoreCase)) is { } open) { _tabs.SelectedItem = open; return ViewOf(open); }
        if (!App.Settings.GameFolderValid) { _mod.Say(Severity.Warning, "Set up the game first"); return null; }
        _busy.IsVisible = true;
        _empty.Text = $"Opening {entry[(entry.LastIndexOf('/') + 1)..]}…";
        try
        {
            var file = await GameFiles.OpenAsync(entry);
            IFileView view = file.Kind switch { FileKind.Table => new TableFileView(file), FileKind.Textures => new TextureFileView(file), _ => new CodeFileView(file) };
            await view.LoadAsync();
            var name = Ui.Text(file.Name, 13, wrap: false);
            var tab = new TabItem { Content = view };
            var close = Ui.Button("✕", () => CloseAsync(tab)).With(b => { b.Padding = new Thickness(5, 1); b.FontSize = 11; b.Background = Avalonia.Media.Brushes.Transparent; });
            tab.Header = Ui.Row(name, close);
            ToolTip.SetTip(tab, entry);
            view.StateChanged += () => { name.Text = (view.Changed ? "● " : "") + file.Name; Buttons(); };
            _tabs.Items.Add(tab);
            _tabs.SelectedItem = tab;
            return view;
        }
        catch (Exception ex)
        {
            App.Log($"open {entry}: {ex}");
            _mod.Say(Severity.Error, "Can't open this file", ex.Message);
            return null;
        }
        finally { _busy.IsVisible = false; Buttons(); }
    }

    /// <summary>Reads the open files again, from another mod.</summary>
    private async Task ReloadAsync()
    {
        var open = Tabs.Select(t => ViewOf(t).File.Entry).ToList();
        var at = Current?.File.Entry;
        _tabs.Items.Clear();
        foreach (var entry in open) await OpenOnceAsync(entry);
        if (at != null) await OpenOnceAsync(at);
        Buttons();
    }

    private void Buttons()
    {
        _undo.IsEnabled = Current?.CanUndo == true;
        _redo.IsEnabled = Current?.CanRedo == true;
        _revert.IsEnabled = Current is { } c && (c.Changed || File.Exists(c.File.In(EditMod.Folder)) || Directory.Exists(c.File.In(EditMod.Folder)));
        _mod.Unsaved = Tabs.Any(t => ViewOf(t).Changed);
        bool none = !Tabs.Any();
        _tabs.IsVisible = !none;
        _empty.IsVisible = none;
        if (none && !_busy.IsVisible) _empty.Text = "Open a file of the game to change it";
    }

    private async Task SaveAllAsync()
    {
        foreach (var tab in Tabs.Where(t => ViewOf(t).Changed).ToList())
        {
            try { await ViewOf(tab).SaveAsync(); }
            catch { _tabs.SelectedItem = tab; throw; }
        }
        Buttons();
    }

    private async Task CloseAsync(TabItem tab)
    {
        if (ViewOf(tab).Changed && !await App.ConfirmAsync($"Close {ViewOf(tab).File.Name}?", "Its unsaved changes are lost.", "Close", careful: true)) return;
        _tabs.Items.Remove(tab);
        Buttons();
    }

    private async Task RevertAsync()
    {
        if (_tabs.SelectedItem is not TabItem tab || !await App.ConfirmAsync($"Back to the original {ViewOf(tab).File.Name}?", "All your changes to this file are removed.", "Remove changes", careful: true)) return;
        var file = ViewOf(tab).File;
        EditMod.Revert(file);
        _tabs.Items.Remove(tab);
        await OpenAsync(file.Entry);
    }
}

/// <summary>Picks one of the game's files.</summary>
public static class GameFileDialog
{
    public static Task<string?> PickAsync() => App.MainWindow.OverlayAsync<string>(done =>
    {
        var words = new TextBox { Watermark = "Part of its name or path", Width = 420 };
        var groups = new ComboBox { ItemsSource = GameFiles.Groups.Select(g => g.Name).ToList(), SelectedIndex = 0, Width = 220 };
        var count = Ui.Text("Reading the list of files. The first time takes a while…", 12, muted: true);
        var list = Ui.List<GameFileRow>(f => Ui.Column(0, Ui.Text(f.Name, 13, wrap: false), Ui.Text(f.Folder, 11, muted: true, wrap: false)));
        list.Height = 400;
        List<GameFileRow> all = new();
        void Fill()
        {
            var has = GameFiles.Groups[Math.Max(0, groups.SelectedIndex)].Has;
            var parts = (words.Text ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var found = all.Where(f => has(f.Path) && parts.All(p => f.Path.Contains(p, StringComparison.OrdinalIgnoreCase))).ToList();
            list.ItemsSource = found;
            count.Text = $"{found.Count:N0} files";
        }
        async Task LoadAsync()
        {
            try { all = await GameFiles.AllAsync(); Fill(); words.Focus(); }
            catch (Exception ex) { App.Log($"list of files: {ex}"); count.Text = ex.Message; }
        }
        void Pick() { if (list.SelectedItem is GameFileRow f) done(f.Path); }
        words.TextChanged += (_, _) => { if (all.Count > 0) Fill(); };
        groups.SelectionChanged += (_, _) => { if (all.Count > 0) Fill(); };
        list.DoubleTapped += (_, _) => Pick();
        list.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; Pick(); } };
        _ = LoadAsync();
        return Ui.Column(12, Ui.Text("Open a file of the game", 18, bold: true), Ui.Row(words, groups), list, count,
            Ui.Row(Ui.Button("Open", Pick, accent: true), Ui.Button("Cancel", () => done(null))).With(r => r.HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right)).With(c => c.Width = 650);
    });
}
