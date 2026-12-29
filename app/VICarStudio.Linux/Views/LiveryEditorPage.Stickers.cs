using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using GTA6TechStudio.Scene;
using GTA6TechStudio.Services;
using SkiaSharp;

namespace GTA6TechStudio.Views;

/// <summary>A window sticker in the list: the game's, as the mod has it, or one the mod adds.</summary>
internal sealed class StickerTile
{
    public WindowSticker Of { get; init; } = null!;
    public StickerChange? Change { get; set; }
    public Bitmap? Picture { get; set; }
    /// <summary>The picture's size in the list: of the shape it has on the glass.</summary>
    public double Width { get; init; }
    public double Height { get; init; }
    public string Name => Change?.Id != null ? Change.Title ?? "Own" : Of.Name;
    public string Note => Change == null ? "" : Change.Id != null ? "Added" : "Changed";
    /// <summary>Its picture, name or note is another now.</summary>
    public event Action? Changed;
    public void Raise() => Changed?.Invoke();
}

/// <summary>The Livery Editor's window stickers: those the car's shop offers, what the mod makes of them, and the mod's own.</summary>
public sealed partial class LiveryEditorPage
{
    private readonly PickBox _window = new("Window") { Orientation = Orientation.Horizontal, Spacing = 10 };
    private readonly List<string> _windowIds = new();
    private readonly StackPanel _offers = Ui.Column(4);
    private readonly Button _offer = new() { Content = "Add to the shop", VerticalAlignment = VerticalAlignment.Top };
    private readonly TextBlock _noStickers = Ui.Text("The shops offer no window stickers for this car. Add some with Add to the shop.", 13, muted: true);
    private readonly ListBox _tiles = new() { Classes = { "plain" } };
    private readonly Border _stickerPanel = Ui.Card(new Panel()), _stickerCard = Ui.Card(new Panel());
    private readonly TextBlock _stickerTitle = Ui.Text(bold: true, wrap: false), _stickerText = Ui.Text(size: 12, muted: true);
    private readonly PickBox _place = new("Place");
    private readonly StackPanel _colours = Ui.Row();
    private readonly CheckBox _stretch = new() { Content = "Stretch it over the whole place" };
    private Button _restore = null!, _deleteSticker = null!;

    private StickerProject? _stickers;
    private WindowStickers? _game;
    private bool _stickersDirty, _tilesFilling, _cardFilling;
    private int _drawn, _painted;
    /// <summary>The one sticker shown on the car's glass.</summary>
    private (StickerSpot Spot, byte[] Picture)? _onGlass;
    private CancellationTokenSource? _repaint;

    private Control MakeStickers()
    {
        _tiles.ItemsPanel = new FuncTemplate<Panel?>(() => new WrapPanel());
        ScrollViewer.SetHorizontalScrollBarVisibility(_tiles, Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled);
        _tiles.ItemTemplate = new FuncDataTemplate<StickerTile>((tile, _) =>
        {
            if (tile == null) return new Panel();
            var (picture, name, note) = (new Image { Width = tile.Width, Height = tile.Height, Stretch = Stretch.Fill }, Ui.Text(size: 12, wrap: false), Ui.Text(size: 11, wrap: false).With(t => t.Foreground = Ui.Accent));
            void Fill() => (picture.Source, name.Text, note.Text) = (tile.Picture, tile.Name, tile.Note);
            tile.Changed += Fill;
            Fill();
            return Ui.Column(4, new Border { Height = 58, CornerRadius = new CornerRadius(4), Background = Brush.Parse("#4A5058"), Padding = new Thickness(4), Child = picture }, Ui.Columns("*,Auto", name, note)).With(c => c.Width = 128);
        });
        _tiles.SelectionChanged += (_, _) => { if (!_tilesFilling) _ = Ui.Try("Window stickers", async () => { await FillStickerCardAsync(); UpdateButtons(); await PaintGlassAsync(); }); };
        ToolTip.SetTip(_offer, "Offer the game's stickers for a window this car's shop has none for. A converted car has the shop of the car it was made of.");
        _offer.Flyout = new Flyout { Content = _offers };
        _noStickers.HorizontalAlignment = HorizontalAlignment.Center;
        _stickerPanel.Child = Ui.Rows("Auto,*", Ui.Columns("*,Auto", _window, _offer).With(c => c.Margin = new Thickness(0, 0, 0, 6)), new Panel { Children = { _tiles, _noStickers } });
        (_stickerPanel.Padding, _stickerPanel.Height, _stickerPanel.Margin, _stickerPanel.IsVisible) = (new Thickness(10, 8), 230, new Thickness(0, 10, 0, 0), false);

        var picture = Ui.Button("Use own picture", async () => { if (Tile is { } t && await Ui.PickPictureAsync() is { } file) await UsePictureAsync(t, file); });
        _restore = Ui.Button("Back to the game's", RestoreAsync);
        _deleteSticker = Ui.Button("Delete", DeleteStickerAsync);
        foreach (var b in new[] { picture, _restore, _deleteSticker }) (b.HorizontalAlignment, b.HorizontalContentAlignment) = (HorizontalAlignment.Stretch, HorizontalAlignment.Center);
        _window.Box.MinWidth = 180;
        _window.Picked += () => _ = Ui.Try("Window stickers", () => FillTilesAsync(null));
        _place.Picked += () => { if (!_cardFilling) _ = Ui.Try("Place", PlaceAsync); };
        _stretch.IsCheckedChanged += (_, _) => { if (!_cardFilling && Tile is { Change: { } change } tile) Take(tile, change with { Stretch = _stretch.IsChecked == true }); };
        _stickerCard.Child = Ui.Column(10, Ui.Column(2, _stickerTitle, _stickerText), _place, _colours, picture, _stretch, _restore, _deleteSticker);
        (_stickerCard.Padding, _stickerCard.IsVisible) = (new Thickness(12), false);
        return _stickerPanel;
    }

    internal StickerTile? Tile => _tiles.SelectedItem as StickerTile;
    internal IReadOnlyList<StickerTile> Tiles => _tiles.ItemsSource as List<StickerTile> ?? new();
    internal void Pick(StickerTile tile) => _tiles.SelectedItem = tile;
    internal IEnumerable<string> WindowIds => _windowIds;
    internal IEnumerable<string> OfferIds => _offers.Children.OfType<CheckBox>().Select(c => (string)c.Tag!);
    internal string Window => _windowIds.ElementAtOrDefault(_window.At) ?? WindowStickers.Windows[0].Id;
    internal void ShowWindow(string id) => _window.At = _windowIds.IndexOf(id);
    internal string StickerText => _stickerText.Text ?? "";
    internal int Colours => _colours.IsVisible ? _colours.Children.Count : 0;
    internal StickerProject? Stickers => _stickers;
    internal int OnGlass => _onGlass is { } s && ShowsStickers ? _scene.Under(s.Spot).Count : 0;
    internal byte[]? GlassPicture => _onGlass?.Picture;

    private static bool Unreadable(Exception ex) => ex is IOException or UnauthorizedAccessException;

    /// <summary>Shows the stickers of the open car, the same window's as before where it has one.</summary>
    private async Task ShowStickersAsync()
    {
        if (_vehicle is not { } vehicle) return;
        Busy(1);
        try
        {
            _game ??= await WindowStickers.GetAsync();
            if (vehicle != _vehicle) return;
            if (_stickers == null)
            {
                _stickers = StickerProject.Load(EditMod.Folder);
                // a mod made with 0.6.2: the lists it offers were not in the game's shop
                if (_stickers.OfferedAsParts(EditMod.Folder))
                {
                    await _stickers.SaveAsync(EditMod.Folder, _game, vehicle.Name);
                    Mod.Say(Severity.Info, "Stickers added to the shop again", $"The window stickers {EditMod.Name} adds to the car's shop were not shown there. They are now: install the mod again.");
                }
            }
            var was = Window;
            var windows = WindowStickers.Windows.Where(w => _game.Of(vehicle.Name, w.Id, _stickers.More).Count > 0).ToList();
            _windowIds.Clear();
            _windowIds.AddRange(windows.Select(w => w.Id));
            _window.Fill(windows.Select(w => w.Title).ToList(), windows.Count == 0 ? -1 : Math.Max(0, _windowIds.IndexOf(was)));
            _window.IsVisible = windows.Count > 0;
            _noStickers.IsVisible = windows.Count == 0;
            FillOffers(vehicle.Name);
            await FillTilesAsync(null);
        }
        catch (Exception ex)
        {
            App.Log($"stickers: {ex}");
            Mod.Say(Severity.Error, "Could not list the window stickers", ex.Message);
        }
        finally { Busy(-1); }
    }

    /// <summary>
    /// The windows the car's shop has no stickers for, which the mod can offer the game's stickers for: a converted car keeps the shop of the
    /// vehicle it is made of. Ticked: offered by this mod; unticking takes them away again, with the stickers the mod added to them.
    /// </summary>
    private void FillOffers(string vehicle)
    {
        _offers.Children.Clear();
        if (_game is { } game && _stickers is { } own)
            foreach (var (id, title, _) in WindowStickers.Windows)
            {
                if (game.Of(vehicle, id).Count > 0 && id != "sides") continue;
                bool mine = ListsFor(id).Count > 0;
                if (!mine && game.OfferFor(vehicle, id) is null) continue;
                var box = new CheckBox { Content = title, IsChecked = mine, Tag = id };
                box.IsCheckedChanged += (_, _) => _ = Ui.Try("Add to the shop", () => OfferAsync(id, box.IsChecked == true));
                _offers.Children.Add(box);
            }
        _offer.IsVisible = _offers.Children.Count > 0;
    }

    /// <summary>The lists for a window that the mod offers.</summary>
    private HashSet<string> ListsFor(string window) =>
        _stickers!.More.Where(g => _game!.Groups[g].Any(p => _game.Parts.GetValueOrDefault(p)?.Window == window)).Select(g => $"{g:X8}").ToHashSet();

    /// <summary>Offers the game's stickers for a window in the car's shop, or takes them away again.</summary>
    internal async Task OfferAsync(string window, bool on)
    {
        if (_game is not { } game || _stickers is not { } own || _vehicle is not { } vehicle) return;
        var of = ListsFor(window);
        // only for a window the car's own shop has none for; and the sides, which the 22 cars that list them don't show without the menu the mod adds
        if (on && of.Count == 0 && (game.Of(vehicle.Name, window).Count == 0 || window == "sides") && game.OfferFor(vehicle.Name, window) is { } list) own.Offered.Add($"{list:X8}");
        if (!on)
        {
            own.Offered.RemoveAll(of.Contains);
            own.Stickers.RemoveAll(c => c.List != null && of.Contains(c.List));
        }
        _stickersDirty = true;
        await ShowStickersAsync();
        if (on && window != Window && _windowIds.Contains(window)) ShowWindow(window);
    }

    /// <summary>The tiles of the window that is picked: the mod's own first.</summary>
    /// <param name="select">the key of the one to select, or null for the first, with the car turned to the window</param>
    private async Task FillTilesAsync(string? select)
    {
        if (_game is not { } game || _stickers is not { } own || _vehicle is not { } vehicle) return;
        var tiles = new List<StickerTile>();
        if (_windowIds.Count > 0)
        {
            var lists = game.GroupsOf(vehicle.Name, own.More).Select(g => $"{g:X8}").ToHashSet();
            tiles.AddRange(own.Stickers.Where(c => c.Id != null && c.List != null && lists.Contains(c.List) && game.Parts.GetValueOrDefault(c.Of)?.Window == Window).Select(c => TileOf(game.Parts[c.Of], c)));
            tiles.AddRange(game.Of(vehicle.Name, Window, own.More).Select(s => TileOf(s, own.Of(s))));
        }
        _tilesFilling = true;
        _tiles.ItemsSource = tiles;
        _tiles.SelectedItem = tiles.FirstOrDefault(t => select != null && (t.Change?.Key ?? $"{t.Of.Part:X8}") == select) ?? tiles.FirstOrDefault(t => Fits(t.Of)) ?? tiles.FirstOrDefault();
        _tilesFilling = false;
        if (Tile is { } now) _tiles.ScrollIntoView(now);
        await FillStickerCardAsync();
        UpdateButtons();
        if (select == null) LookAtWindow();
        await PaintGlassAsync();
        int run = ++_drawn;
        foreach (var tile in tiles)
        {
            if (run != _drawn) return;
            await DrawTileAsync(tile);
        }
    }

    private StickerTile TileOf(WindowSticker of, StickerChange? change)
    {
        double aspect = _game!.Spots[of.Layout].Aspect * (of.Window == "sides" ? 2 : 1), width = Math.Min(118, 50 * aspect);
        return new() { Of = of, Change = change, Width = width, Height = width / aspect };
    }

    private async Task DrawTileAsync(StickerTile tile)
    {
        try
        {
            var (w, h, px, _) = await StickerPictures.PaintAsync(tile.Of, tile.Change, EditMod.Folder, _game!.Spots[tile.Of.Layout], 256);
            // both sides' pictures are in one: the left one's
            if (tile.Of.Window == "sides") h /= 2;
            tile.Picture = await Task.Run(() => new Bitmap(new MemoryStream(Pictures.Png(w, h, px, SKAlphaType.Unpremul))));
            tile.Raise();
        }
        catch (Exception ex) when (Unreadable(ex)) { App.Log($"stickers: {tile.Name}: {ex.Message}"); }
    }

    // ---- on the car ----

    /// <summary>Turns the car so that the window that is picked is seen.</summary>
    private void LookAtWindow()
    {
        if (!ShowsStickers || !_scene.Loaded || Tile is not { } tile) return;
        var boxes = _scene.Under(_game!.Spots[tile.Of.Layout]).Select(g => { g.UpdateBounds(); return g.Bound; }).Select(b => (Min: new Vector3(b.Minimum.X, b.Minimum.Y, b.Minimum.Z), Max: new Vector3(b.Maximum.X, b.Maximum.Y, b.Maximum.Z))).ToList();
        bool front = Window is "windscreen" or "sunstrip";
        var (camera, all) = (_view.Camera, _scene.Bounds);
        if (boxes.Count == 0) { (camera.Yaw, camera.Pitch) = (front ? 0.5f : MathF.PI - 0.5f, 0.3f); camera.Fit(all.Min, all.Max, turn: false); _view.Redraw(); return; }
        var box = Window == "sides" ? boxes[0] : boxes.Aggregate((a, b) => (Vector3.Min(a.Min, b.Min), Vector3.Max(a.Max, b.Max)));
        // 0 is from the front
        float side = (box.Min.X + box.Max.X) / 2 > (all.Min.X + all.Max.X) / 2 ? MathF.PI / 2 : -MathF.PI / 2;
        (camera.Yaw, camera.Pitch) = (Window == "sides" ? side : front ? 0.25f : MathF.PI - 0.25f, Window == "sides" ? 0.1f : 0.35f);
        camera.GoTo(box.Min, box.Max);
        _view.Redraw();
    }

    /// <summary>Puts the selected sticker on the car's glass, where the game has it.</summary>
    private async Task PaintGlassAsync()
    {
        int paint = ++_painted;
        if (!ShowsStickers || _game == null || Tile is not { } tile) { _onGlass = null; PaintCar(); return; }
        var spot = _game.Spots[tile.Of.Layout];
        byte[]? picture = null;
        try
        {
            var (w, h, px, _) = await StickerPictures.PaintAsync(tile.Of, tile.Change, EditMod.Folder, spot, 1024);
            picture = await Pictures.PngAsync(w, h, px);
        }
        catch (Exception ex) when (Unreadable(ex)) { App.Log($"stickers: {tile.Name}: {ex.Message}"); }
        // something else was picked or changed meanwhile, and is drawn by its own call
        if (paint != _painted) return;
        _onGlass = picture == null ? null : (spot, picture);
        PaintCar();
    }

    // ---- the selected one ----

    /// <summary>How large a place on the glass is on the open car, in centimetres; null where it has no such window.</summary>
    private (double Width, double Height)? SizeOf(StickerSpot spot)
    {
        double area = 0, flat = 0;
        foreach (var g in _scene.Under(spot))
            for (int i = 0; i + 2 < g.Indices.Count; i += 3)
            {
                var (a, b, c) = (g.Indices[i], g.Indices[i + 1], g.Indices[i + 2]);
                var (u, v) = (g.TextureCoordinates![b] - g.TextureCoordinates[a], g.TextureCoordinates[c] - g.TextureCoordinates[a]);
                area += SharpDX.Vector3.Cross(g.Positions[b] - g.Positions[a], g.Positions[c] - g.Positions[a]).Length();
                flat += Math.Abs(u.X * v.Y - u.Y * v.X);
            }
        if (flat <= 0) return null;
        double cm = 100 * Math.Sqrt(area / flat);
        return (spot.Size[0] * cm, spot.Size[1] * cm);
    }

    /// <summary>Whether the car has a window the sticker goes on: a list for the side windows has some for rear doors and some for quarter windows.</summary>
    private bool Fits(WindowSticker s) => _scene.Under(_game!.Spots[s.Layout]).Count > 0;

    private string PlaceName(WindowSticker s)
    {
        var spot = _game!.Spots[s.Layout];
        double sides = s.Window == "sides" ? 2 : 1;
        return SizeOf(spot) is { } cm ? $"About {cm.Width:0} × {cm.Height / sides:0} cm" : $"{spot.Aspect * sides:0.#} : 1, on a window this model does not have";
    }

    /// <summary>The places an added sticker of this window can have: one of the game's stickers for each.</summary>
    private List<WindowSticker> Places(string window) => _game!.Of(_vehicle!.Name, window, _stickers?.More).GroupBy(s => s.Layout).Select(g => g.First()).OrderByDescending(Fits).ThenByDescending(s => _game.Spots[s.Layout].Size[0]).ToList();

    private async Task FillStickerCardAsync()
    {
        _stickerCard.IsVisible = Tile != null && ShowsStickers;
        if (Tile is not { } tile || _game is not { } game) return;
        bool own = tile.Change?.File != null, added = tile.Change?.Id != null;
        int shared = game.VehiclesWith(added ? new[] { Convert.ToUInt32(tile.Change!.List, 16) } : game.ListsWith(tile.Of.Part));
        _cardFilling = true;
        _stickerTitle.Text = tile.Name;
        _stickerText.Text = $"{PlaceName(tile.Of)}. {(shared == 1 ? "Only this vehicle has it." : $"The shops offer it for {shared} vehicles.")}";
        _place.IsVisible = added;
        if (added)
        {
            var places = Places(tile.Of.Window);
            _place.Fill(places.Select(PlaceName).ToList(), places.FindIndex(p => p.Layout == tile.Of.Layout));
        }
        (_stretch.IsVisible, _stretch.IsChecked) = (own, tile.Change?.Stretch == true);
        (_restore.IsVisible, _restore.IsEnabled, _deleteSticker.IsVisible, _colours.IsVisible) = (!added, tile.Change != null, added, false);
        _cardFilling = false;
        if (own || !tile.Of.Look.Tint) return;
        bool[] used;
        try { (_, _, _, used) = await StickerPictures.PaintAsync(tile.Of, null, EditMod.Folder, game.Spots[tile.Of.Layout], 256); }
        catch (Exception ex) when (Unreadable(ex)) { return; }
        if (Tile != tile || tile.Change?.File != null) return;
        _colours.Children.Clear();
        for (int i = 0; i < 3; i++)
            if (used[i]) _colours.Children.Add(ColourButton(tile, i));
        _colours.IsVisible = _colours.Children.Count > 0;
    }

    private Button ColourButton(StickerTile tile, int i)
    {
        var now = (tile.Change?.Colours ?? tile.Of.Look.Colours)[i].ToUpperInvariant();
        var swatch = new Border { Width = 34, Height = 22, CornerRadius = new CornerRadius(3), Background = Brush.Parse("#" + now) };
        var box = new ColourBox(false) { Width = 240 };
        box.Show(now);
        box.Changed += (hex, _) => { swatch.Background = Brush.Parse("#" + hex); SetColour(tile, i, hex); };
        var button = new Button { Padding = new Thickness(5), Content = swatch, Flyout = new Flyout { Content = box } };
        ToolTip.SetTip(button, "Change this colour");
        return button;
    }

    internal void SetColour(StickerTile tile, int i, string hex)
    {
        var colours = (tile.Change?.Colours ?? tile.Of.Look.Colours).ToArray();
        if (colours[i].Equals(hex, StringComparison.OrdinalIgnoreCase)) return;
        colours[i] = hex;
        Take(tile, (tile.Change ?? new StickerChange { Part = $"{tile.Of.Part:X8}" }) with { Colours = colours.SequenceEqual(tile.Of.Look.Colours, StringComparer.OrdinalIgnoreCase) ? null : colours });
    }

    /// <summary>The sticker of a tile is now this; it is drawn again a moment after the last change.</summary>
    private void Take(StickerTile tile, StickerChange change)
    {
        _stickers!.Set(change);
        tile.Change = change.Nothing ? null : change;
        tile.Raise();
        _stickersDirty = true;
        _restore.IsEnabled = tile.Change != null;
        UpdateButtons();
        _repaint?.Cancel();
        var cancel = _repaint = new CancellationTokenSource();
        _ = Later();
        async Task Later()
        {
            try { await Task.Delay(120, cancel.Token); } catch (TaskCanceledException) { return; }
            await DrawTileAsync(tile);
            if (Tile == tile) await PaintGlassAsync();
        }
    }

    /// <summary>An own picture on a sticker, the game's or an added one.</summary>
    internal async Task UsePictureAsync(StickerTile tile, string file)
    {
        await Pictures.SizeAsync(file);   // says what is wrong with one that can't be read
        var was = tile.Change ?? new StickerChange { Part = $"{tile.Of.Part:X8}" };
        Take(tile, Roomed(was with { File = file, Title = Path.GetFileNameWithoutExtension(file), Colours = null }, tile.Of));
        await FillStickerCardAsync();
    }

    /// <summary>The change with a texture for its picture.</summary>
    private StickerChange Roomed(StickerChange change, WindowSticker of) => StickerProject.WithRoom(change, _game!.Spots[of.Layout].Aspect);

    private async Task AddStickerAsync(string file)
    {
        await Pictures.SizeAsync(file);
        if (_game is not { } game || _stickers is not { } own || _vehicle is not { } vehicle || game.ListFor(vehicle.Name, Window, own.More) is not { } list) return;
        // the place most of them have, of those on the car
        var of = Places(Window).OrderByDescending(Fits).ThenByDescending(p => game.Of(vehicle.Name, Window, own.More).Count(s => s.Layout == p.Layout)).First();
        var change = Roomed(new StickerChange { Id = Guid.NewGuid().ToString("N")[..10], Part = $"{of.Part:X8}", List = $"{list:X8}", File = file, Title = Path.GetFileNameWithoutExtension(file) }, of);
        own.Set(change);
        _stickersDirty = true;
        await FillTilesAsync(change.Key);
    }

    private async Task PlaceAsync()
    {
        if (Tile is not { Change: { Id: not null } change } || _place.At < 0) return;
        var of = Places(Window)[_place.At];
        if (of.Part == change.Of) return;
        var roomed = Roomed(change with { Part = $"{of.Part:X8}" }, of);
        _stickers!.Set(roomed);
        _stickersDirty = true;
        await FillTilesAsync(roomed.Key);
    }

    internal async Task RestoreAsync()
    {
        if (Tile is not { } tile) return;
        Take(tile, new StickerChange { Part = $"{tile.Of.Part:X8}" });
        await FillStickerCardAsync();
    }

    internal async Task DeleteStickerAsync()
    {
        if (Tile is not { Change: { Id: not null } change } || _stickers == null) return;
        _stickers.Stickers.RemoveAll(c => c.Key == change.Key);
        _stickersDirty = true;
        await FillTilesAsync(null);
    }

    private async Task SaveStickersAsync()
    {
        if (!_stickersDirty || _stickers == null || _game == null || _vehicle == null) return;
        await _stickers.SaveAsync(EditMod.Folder, _game, _vehicle.Name);
        _stickersDirty = false;
        // the pictures are the mod's copies now
        foreach (var tile in Tiles)
            if (tile.Change is { } c) tile.Change = _stickers.Stickers.FirstOrDefault(x => x.Key == c.Key);
    }
}
