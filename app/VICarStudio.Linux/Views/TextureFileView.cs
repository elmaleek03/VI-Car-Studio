using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using CommunityToolkit.Mvvm.ComponentModel;
using GTA6TechStudio.Services;

namespace GTA6TechStudio.Views;

/// <summary>A texture of the game and the picture put in its place.</summary>
public sealed class TextureTile : ObservableObject
{
    private string? _edit;
    private Bitmap? _picture;
    private bool _asked;

    public string Name { get; init; } = "";
    public string Stock { get; init; } = "";
    public uint Width { get; init; }
    public uint Height { get; init; }
    public string Size => $"{Width} × {Height}";

    /// <summary>The PNG that replaces the game's, when there is one.</summary>
    public string? Edit
    {
        get => _edit;
        set { if (SetProperty(ref _edit, value)) { _asked = false; OnPropertyChanged(nameof(Picture)); OnPropertyChanged(nameof(Edited)); } }
    }

    public bool Edited => Edit != null;

    /// <summary>Read when it is first asked for, in the background.</summary>
    public Bitmap? Picture
    {
        get
        {
            if (!_asked) { _asked = true; _ = ReadAsync(Edit ?? Stock); }
            return _picture;
        }
    }

    private static readonly SemaphoreSlim Few = new(4);

    private async Task ReadAsync(string file)
    {
        await Few.WaitAsync();
        try
        {
            var picture = await Task.Run(() => { using var s = File.OpenRead(file); return Bitmap.DecodeToWidth(s, (int)Math.Clamp(Width, 1, 280)); });
            // changed again meanwhile
            if (file != (Edit ?? Stock)) return;
            _picture = picture;
            Ui.Post(() => OnPropertyChanged(nameof(Picture)));
        }
        catch (Exception ex) { App.Log($"picture {file}: {ex.Message}"); }
        finally { Few.Release(); }
    }
}

/// <summary>The pictures of a texture dictionary or store.</summary>
public sealed class TextureFileView : UserControl, IFileView
{
    public GameFile File { get; }
    public bool Changed { get; private set; }
    public event Action? StateChanged;

    private readonly List<TextureTile> _all = new();
    private readonly HashSet<TextureTile> _edited = new();
    private readonly Dictionary<TextureTile, string?> _revisions = new();
    private readonly Stack<(TextureTile Tile, string? Was)> _undo = new(), _redo = new();
    private readonly ListBox _tiles;
    private readonly TextBox _search = new() { Width = 280 };
    private readonly TextBlock _info = Ui.Text(size: 12, muted: true);
    private readonly Button _replace, _export, _reset;

    /// <summary>A texture store holds thousands of pictures without their names: each is opened by its name.</summary>
    private bool IsStore => File.Entry.EndsWith(".ttpf", StringComparison.OrdinalIgnoreCase);

    public TextureFileView(GameFile file)
    {
        File = file;
        _search.Watermark = IsStore ? "Texture name, then Enter" : "Search";
        _tiles = Ui.List<TextureTile>(t => Ui.Column(4,
            new Border { Width = 150, Height = 130, Background = Avalonia.Media.Brush.Parse("#262626"), Child = new Image { [!Image.SourceProperty] = new Binding(nameof(TextureTile.Picture)) } },
            Ui.Text(t.Name, 12, wrap: false).With(n => { n.Width = 150; ToolTip.SetTip(n, t.Name); }),
            Ui.Row(Ui.Text(t.Size, 11, muted: true), Ui.Text("changed", 11).With(c => { c.Foreground = Ui.Accent; c.Bind(IsVisibleProperty, new Binding(nameof(TextureTile.Edited))); }))));
        _tiles.ItemsPanel = new FuncTemplate<Panel?>(() => new WrapPanel());
        ScrollViewer.SetHorizontalScrollBarVisibility(_tiles, Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled);
        _tiles.SelectionChanged += (_, _) => Buttons();
        _replace = Ui.Button("Replace…", async () => { if (Selected is { } t && await Ui.PickPictureAsync() is { } f) await PutAsync(t, f); });
        _export = Ui.Button("Export…", async () => { if (Selected is { } t && await Ui.SaveAsAsync(t.Name + ".png", "png") is { } to) System.IO.File.Copy(t.Edit ?? t.Stock, to, true); });
        _reset = Ui.Button("The game's own", () => { if (Selected is { Edit: not null } t) Set(t, null); });
        _search.TextChanged += (_, _) => { if (!IsStore) Filter(); };
        _search.KeyDown += async (_, e) => { if (IsStore && e.Key == Key.Enter) await Ui.Try("Could not open the texture", OpenTypedAsync); };
        DragDrop.SetAllowDrop(this, true);
        AddHandler(DragDrop.DragOverEvent, (_, e) => e.DragEffects = e.DataTransfer.Contains(DataFormat.File) ? DragDropEffects.Copy : DragDropEffects.None);
        AddHandler(DragDrop.DropEvent, async (_, e) => await DropAsync(e));
        Content = Ui.Rows("Auto,*", Ui.Wrap(_search, _replace, _export, _reset, _info).With(w => w.Margin = new Thickness(0, 10, 0, 0)), _tiles);
        Buttons();
    }

    private TextureTile? Selected => _tiles.SelectedItem as TextureTile;
    internal IReadOnlyList<TextureTile> Textures => _all;

    public async Task LoadAsync()
    {
        if (!IsStore) foreach (var f in Directory.EnumerateFiles(File.Stock, "*.png").Order(StringComparer.OrdinalIgnoreCase).ToList()) await AddAsync(f);
        else if (Directory.Exists(File.In(EditMod.Folder)))
            foreach (var f in Directory.EnumerateFiles(File.In(EditMod.Folder), "*.png").ToList()) await OpenTextureAsync(System.IO.Path.GetFileNameWithoutExtension(f));
        Filter();
    }

    private async Task<TextureTile> AddAsync(string stock)
    {
        var name = System.IO.Path.GetFileNameWithoutExtension(stock);
        var (w, h) = await Task.Run(() => Pictures.Size(stock));
        var mine = System.IO.Path.Combine(File.In(EditMod.Folder), name + ".png");
        var tile = new TextureTile { Name = name, Stock = stock, Width = w, Height = h, Edit = System.IO.File.Exists(mine) ? mine : null };
        _all.Add(tile);
        _revisions[tile] = GameFile.Revision(mine);
        return tile;
    }

    /// <summary>Opens one texture of a store by its name. Null when the store has none of that name.</summary>
    public async Task<TextureTile?> OpenTextureAsync(string name)
    {
        if (_all.FirstOrDefault(t => t.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) is { } have) return have;
        return await GameFiles.StoreTextureAsync(File.Entry, name) is { } png ? await AddAsync(png) : null;
    }

    private async Task OpenTypedAsync()
    {
        var name = (_search.Text ?? "").Trim();
        if (name.Length == 0) return;
        _info.Text = "Opening…";
        var tile = await OpenTextureAsync(name);
        Filter();
        if (tile == null) _info.Text = $"No texture called {name}";
        else { _tiles.SelectedItem = tile; _tiles.ScrollIntoView(tile); }
    }

    private void Filter()
    {
        var words = IsStore ? "" : (_search.Text ?? "").Trim();
        var rows = _all.Where(t => t.Name.Contains(words, StringComparison.OrdinalIgnoreCase)).ToList();
        _tiles.ItemsSource = rows;
        _info.Text = rows.Count > 0 ? $"{rows.Count:N0} textures" : IsStore ? "Type the name of a texture" : "No textures";
    }

    private void Buttons()
    {
        _replace.IsEnabled = _export.IsEnabled = Selected != null;
        _reset.IsEnabled = Selected?.Edit != null;
    }

    /// <summary>Puts a picture in place of a texture.</summary>
    public async Task PutAsync(TextureTile tile, string file)
    {
        try
        {
            var to = System.IO.Path.Combine(App.Settings.WorkFolder, "files", "pictures", $"{tile.Name}-{Guid.NewGuid():N}.png");
            await Task.Run(() => Pictures.Fit(file, to, tile.Width, tile.Height));
            Set(tile, to);
        }
        catch (Exception ex)
        {
            App.Log($"picture {file}: {ex}");
            _info.Text = $"{System.IO.Path.GetFileName(file)} can't be read as a picture";
        }
    }

    private async Task DropAsync(DragEventArgs e)
    {
        var at = (e.Source as StyledElement)?.DataContext as TextureTile ?? Selected;
        var files = (e.DataTransfer.TryGetFiles() ?? Array.Empty<IStorageItem>()).Select(f => f.TryGetLocalPath()).OfType<string>().Where(System.IO.File.Exists).ToList();
        // pictures named as textures go to those, one alone goes where it was dropped
        foreach (var f in files)
            if ((_all.FirstOrDefault(t => t.Name.Equals(System.IO.Path.GetFileNameWithoutExtension(f), StringComparison.OrdinalIgnoreCase)) ?? (files.Count == 1 ? at : null)) is { } to) await PutAsync(to, f);
    }

    private void Set(TextureTile tile, string? edit)
    {
        _undo.Push((tile, tile.Edit));
        _redo.Clear();
        Put(tile, edit);
    }

    private void Put(TextureTile tile, string? edit)
    {
        tile.Edit = edit;
        _edited.Add(tile);
        Changed = true;
        Buttons();
        StateChanged?.Invoke();
    }

    public async Task SaveAsync()
    {
        var folder = File.In(EditMod.Folder);
        var edits = _edited.Select(t => (Tile: t, t.Edit, Path: System.IO.Path.Combine(folder, t.Name + ".png"))).ToList();
        foreach (var e in edits) GameFile.CheckRevision(e.Path, _revisions[e.Tile]);
        await Task.Run(() =>
        {
            foreach (var (_, source, at) in edits)
            {
                if (source == null) { if (System.IO.File.Exists(at)) System.IO.File.Delete(at); }
                else if (source != at) { Directory.CreateDirectory(folder); System.IO.File.Copy(source, at, true); }
            }
        });
        if (Directory.Exists(folder) && !Directory.EnumerateFileSystemEntries(folder).Any()) Directory.Delete(folder);
        foreach (var e in edits)
        {
            _revisions[e.Tile] = GameFile.Revision(e.Path);
            if (e.Tile.Edit == e.Edit) _edited.Remove(e.Tile);
        }
        Changed = _edited.Count != 0;
        StateChanged?.Invoke();
    }

    private void Step(Stack<(TextureTile Tile, string? Was)> from, Stack<(TextureTile Tile, string? Was)> to)
    {
        if (!from.TryPop(out var s)) return;
        to.Push((s.Tile, s.Tile.Edit));
        Put(s.Tile, s.Was);
    }

    public void Undo() => Step(_undo, _redo);
    public void Redo() => Step(_redo, _undo);
    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;
    public void Find() => _search.Focus();
}
