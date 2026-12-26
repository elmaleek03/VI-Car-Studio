using GTA6TechStudio;
using GTA6TechStudio.Scene;
using GTA6TechStudio.Services;
using GTA6TechStudio.Views;
using SkiaSharp;

/// <summary>The Livery Editor: pictures on a car, the template, built into a mod, in a shop livery's place, and window stickers; saved and read back.</summary>
internal sealed class LiveryCheck(string output, Action<string, bool, string> check, Func<Func<bool>, string, int, Task> until, Func<string, Task> shot)
{
    private readonly Gl _gl = OffScreen.Make(false);
    private Renderer _draw = null!;
    private LiveryEditorPage _page = null!;

    private byte[] Keep(string name)
    {
        var png = OffScreen.Draw(_draw, _gl, _page.View.Scene!, _page.View.Camera);
        File.WriteAllBytes(Path.Combine(output, "shots", $"3d-livery-{name}.png"), png);
        check($"{name}: drawn without a GL error", _draw.Error() == 0 && OffScreen.Seen(png).Part > 0.02, $"{OffScreen.Seen(png).Part:P0}");
        return png;
    }

    /// <summary>How much of a picture is of a loud colour, in percent.</summary>
    private static double Loud(byte[] png, Func<SKColor, bool> which)
    {
        using var map = SKBitmap.Decode(png);
        var px = map.Pixels;
        return 100.0 * px.Count(which) / px.Length;
    }
    private static bool Magenta(SKColor c) => c.Alpha > 100 && c.Red > c.Green + 70 && c.Blue > c.Green + 70;
    private static bool Green(SKColor c) => c.Alpha > 100 && c.Green > c.Red + 60 && c.Green > c.Blue + 60;

    private static double Apart(byte[] a, byte[] b)
    {
        using var x = SKBitmap.Decode(a); using var y = SKBitmap.Decode(b);
        var (p, q) = (x.Pixels, y.Pixels);
        return 100.0 * p.Zip(q).Count(z => Math.Abs(z.First.Red - z.Second.Red) + Math.Abs(z.First.Green - z.Second.Green) + Math.Abs(z.First.Blue - z.Second.Blue) > 12) / p.Length;
    }

    private string Paint(string name, int w, int h, Action<SKCanvas> draw)
    {
        using var map = new SKBitmap(new SKImageInfo(w, h, SKColorType.Rgba8888, SKAlphaType.Premul));
        using (var on = new SKCanvas(map)) { on.Clear(SKColors.Transparent); draw(on); }
        var file = Path.Combine(output, name);
        using var data = map.Encode(SKEncodedImageFormat.Png, 100);
        File.WriteAllBytes(file, data.ToArray());
        return file;
    }

    private Task Settled() => until(() => _page.Idle, "the drawing", 90);

    private async Task OpenAsync(Func<GTA6TechStudio.Models.VehicleInfo, bool> which)
    {
        var car = _page.Cars.All.First(which);
        _page.Cars.List.SelectedItem = car;
        await until(() => _page.Opened == car.Name, $"{car.Title} in the Livery Editor", 150);
        await Settled();
    }

    public async Task RunAsync()
    {
        _draw = new Renderer(_gl);
        using var pink = new SKPaint { Color = new SKColor(255, 0, 255) };
        using var lime = new SKPaint { Color = new SKColor(0, 230, 0) };
        var stripe = Paint("stripe.png", 600, 200, c => c.DrawRect(0, 60, 600, 80, pink));
        var full = Paint("full.png", 64, 64, c => c.DrawRect(0, 0, 64, 64, lime));

        _page = (LiveryEditorPage)App.MainWindow.Navigate("Livery Editor");
        await until(() => _page.Cars.All.Count > 0, "the cars", 60);
        await OpenAsync(v => v.Title.Contains("Akane"));
        check("the car's layout is drawn", _page.GuideNow is { Views.Count: 5 } && _page.Hint == "", $"{_page.GuideNow?.Width} x {_page.GuideNow?.Height}: {string.Join(", ", _page.GuideNow?.Views.Select(v => v.Name) ?? Array.Empty<string>())} {_page.Hint}");

        // pictures
        await _page.AddAsync(stripe);
        await Settled();
        check("a picture is added on both sides", _page.Project!.Layers.Count == 1 && _page.Selected?.View == "sides" && _page.Mod.Unsaved, _page.Selected?.Where ?? "none");
        double before = Loud(_page.Picture!, Magenta);
        _page.Sliders.Size.Value = 300;
        await Settled();
        double after = Loud(_page.Picture!, Magenta);
        check("the slider makes it larger", before > 0 && after > before * 4, $"{before:0.00} % of the picture, then {after:0.00} %; {_page.Selected?.Where}");
        await shot("livery");
        _page.ShowAs(1);
        await until(() => _page.View.Scene != null && _page.Idle, "the car in 3D", 60);
        double seen = Loud(Keep("stripe"), Magenta);
        // where the picture is clear, the car is as it is without it
        _page.Sliders.Strength.Value = 0;
        await Settled();
        var clear = Keep("clear");
        _page.Project.Layers[0] = _page.Project.Layers[0] with { Enabled = false };
        _page.ShowAs(0); _page.ShowAs(1);
        await Settled();
        var bare = Keep("bare");
        check("a clear picture changes nothing on the car", Apart(clear, bare) < 0.05, $"{Apart(clear, bare):0.00} % differ");
        _page.Project.Layers[0] = _page.Project.Layers[0] with { Enabled = true };
        _page.ShowAs(0); _page.ShowAs(1);
        _page.Sliders.Strength.Value = 100;
        await Settled();
        check("it is on the car in 3D", seen > 1 && _page.LiveryScene.SkinTriangles > 1000, $"{seen:0.0} % of the view; {_page.LiveryScene.SkinTriangles} triangles");
        await _page.AddAsync(full);
        _page.OnBox.At = Array.FindIndex(LiveryLayer.Views, v => v.Key == "top");
        await Settled();
        check("another is over it, on top", _page.Project.Layers[1].View == "top" && Loud(_page.Picture!, Green) > 0.05, $"{Loud(_page.Picture!, Green):0.00} %");
        _page.Move(-1);
        check("it moves under the first", _page.Project.Layers[0].View == "top" && _page.Selected?.View == "top", "");
        _page.DeleteLayer();
        await Settled();
        check("it is deleted", _page.Project.Layers.Count == 1 && Loud(_page.Picture!, Green) == 0, "");
        _page.WindowsBox.IsChecked = true;
        await Settled();
        check("the windows take it too", _page.Project.Windows, $"{_page.LiveryScene.SkinTriangles} triangles");
        _page.WindowsBox.IsChecked = false;
        await Settled();

        // built
        check("it is built", await _page.BuildAsync(), $"{_page.Mod.Said}; {_page.BuiltText}");
        var files = EditMod.Files();
        check("the mod holds the car's models and the picture", _page.Project.Built.Count >= 2 && _page.Project.Built.All(f => File.Exists(Path.Combine(EditMod.Folder, f))), string.Join(", ", _page.Project.Built));
        check("the game would take it", await ModInstaller.PackageAsync(EditMod.Folder, EditMod.Name) == null, $"{files.Count} files");
        check("nothing is left to save", !_page.Mod.Unsaved, _page.Mod.Said);

        // the template, painted
        var sheet = Path.Combine(output, "template.png");
        await _page.SaveTemplateAsync(sheet);
        var (tw, th) = Pictures.Size(sheet);
        var painted = Paint("painted.png", (int)tw, (int)th, c => c.DrawRect(0, 0, tw, th, lime));
        await OpenAsync(v => v.Title.Contains("Cheetah"));
        await OpenAsync(v => v.Title.Contains("Akane"));
        check("the livery is read again", _page.Project!.Layers.Count == 1 && _page.Project.Built.Count >= 2, _page.Selected?.Where ?? "");
        await _page.AddAsync(painted);
        await Settled();
        check("a painted template is for the whole car", _page.Selected?.View == LiveryLayer.Whole && _page.Selected.Sheet?.Length == 5, $"{tw} x {th}");
        double whole = Loud(Keep("template"), Green);
        check("all of the paint has it", whole > 5, $"{whole:0.0} % of the view");
        _page.DeleteLayer();
        await _page.TakeOutAsync();
        await Settled();
        check("it is taken out of the mod", _page.Project.Layers.Count == 0 && files.Where(f => f.Contains("akane", StringComparison.OrdinalIgnoreCase)).All(f => !File.Exists(Path.Combine(EditMod.Folder, f))), string.Join(", ", EditMod.Files()));

        // in the place of a shop livery
        GTA6TechStudio.Models.VehicleInfo? with = null;
        foreach (var v in _page.Cars.All.Take(40)) if ((await ShopLiveries.OfAsync(v.Name)).Count > 0) { with = v; break; }
        check("a car has liveries of the shops", with != null, with?.Title ?? "none of 40");
        if (with != null)
        {
            await OpenAsync(v => v == with);
            check("they are listed", _page.ForBox.IsVisible && _page.ForBox.Box.ItemCount > 1, $"{_page.ForBox.Box.ItemCount - 1}");
            _page.ForBox.At = 1;
            await until(() => _page.Project?.Look != null && _page.Opened == with.Name, "the shop livery", 60);
            await _page.AddAsync(stripe);
            await Settled();
            check("it is built in a shop livery's place", await _page.BuildAsync(), $"{_page.Mod.Said}; {_page.BuiltText}");
            check("the car's models stay as they are", _page.Project!.Built.Count == 2 && EditMod.Files().Any(f => f.EndsWith(".json") || f.Contains("shopui") || f.Contains(with.Name)), string.Join(", ", EditMod.Files()));
        }

        // window stickers
        _page.ShowAs(2);
        await until(() => _page.Tiles.Count > 0 && _page.Tiles.All(t => t.Picture != null) && _page.Idle && _page.OnGlass > 0, "the stickers", 120);
        check("the shop's stickers are listed", _page.Tiles.Count > 3, $"{string.Join(", ", _page.WindowIds)}; {_page.Tiles.Count} for {_page.Window}; {_page.StickerText}");
        await shot("stickers");
        var glass = Keep("sticker");
        var tile = _page.Tiles.FirstOrDefault(t => t.Of.Look.Tint) ?? _page.Tiles[0];
        _page.Pick(tile);
        await Task.Delay(400);
        var was = _page.GlassPicture;
        for (int i = 0; i < 3; i++) _page.SetColour(tile, i, "FF00FF");
        await until(() => _page.GlassPicture != was, "the new colour", 20);
        double coloured = Loud(Keep("sticker-colour"), Magenta);
        check("its colour is changed on the glass", coloured > 0.05 && tile.Note == "Changed", $"{coloured:0.00} % of the view; {_page.Colours} colours");
        int count = _page.Tiles.Count;
        await _page.AddAsync(full);
        await until(() => _page.Tile?.Picture != null, "the added sticker", 20);
        double own = Loud(Keep("sticker-own"), Green);
        check("one of one's own is added", _page.Tiles.Count == count + 1 && _page.Tile?.Note == "Added" && own > 0.05, $"{own:0.00} % of the view; {_page.StickerText}");
        if (_page.OfferIds.FirstOrDefault() is { } offer)
        {
            await _page.OfferAsync(offer, true);
            await until(() => _page.Tiles.Count > 0 && _page.Tiles.All(t => t.Of.Window == offer), $"the stickers for {offer}", 20);
            check("stickers are offered for another window, and listed", _page.WindowIds.Contains(offer) && _page.Window == offer, $"{offer}: {_page.Tiles.Count}");
            _page.ShowWindow("rear");
            await until(() => _page.Tiles.All(t => t.Of.Window == "rear") && _page.Idle, "the rear window's stickers", 20);
            Keep("sticker-rear");
        }
        check("the stickers are saved", await _page.Mod.SaveAsync(), _page.Mod.Said);
        var read = StickerProject.Load(EditMod.Folder);
        check("the mod has them", read.Stickers.Count == 2 && read.Stickers.Any(s => s.Id != null) && !_page.Mod.Unsaved, $"{read.Stickers.Count} changed, {read.Offered.Count} offered; {string.Join(", ", EditMod.Files())}");
        await shot("stickers-own");
        _page.ShowAs(1);
        await Settled();
        check("the car alone is shown again", _page.OnGlass == 0 && _page.View.IsVisible && _page.View.Scene!.Materials.All(m => m.Name != "sticker"), "");
        _page.ShowAs(0);
        check("the layout is shown again", !_page.View.IsVisible, "");
    }
}
