using Avalonia.Controls;
using Avalonia.Platform.Storage;
using GTA6TechStudio.Services;

namespace GTA6TechStudio.Views;

// pictures of the user's on parts: a head unit's screen, a badge (PartPictures.cs)
public sealed partial class PartsPage
{
    private readonly CheckBox _pictureLit = new() { Content = "It shines, like a screen" }, _pictureFlat = new() { Content = "All of it flat across the part" };
    private readonly TextBlock _pictureText = Ui.Text(size: 12, muted: true);
    private Button? _pictureTurn;

    private StackPanel PicturePanel()
    {
        _pictureLit.IsCheckedChanged += (_, _) => { if (!_syncing) _ = LayAsync(p => p with { Lit = _pictureLit.IsChecked == true }); };
        _pictureFlat.IsCheckedChanged += (_, _) => { if (!_syncing) _ = LayAsync(p => p with { Flat = _pictureFlat.IsChecked == true }); };
        ToolTip.SetTip(_pictureFlat, "Off: it lies as the model's own texture did");
        _pictureTurn = Ui.Button("Turn it 90°", () => LayAsync(p => p with { Turn = (p.Turn + 1) % 4 }));
        var buttons = new WrapPanel();
        foreach (var b in new[] { _pictureTurn, Ui.Button("Mirror it", () => LayAsync(p => p with { Mirror = !p.Mirror })), Ui.Button("Another picture…", () => PutPictureAsync()) })
        {
            b.Margin = new(0, 0, 6, 6);
            buttons.Children.Add(b);
        }
        return Ui.Column(6, _pictureText, _pictureLit, _pictureFlat, buttons);
    }

    private void ShowPicture(PartPicture? picture)
    {
        _picturePanel.IsVisible = picture != null;
        if (picture == null) return;
        _pictureText.Text = picture.Name;
        (_pictureLit.IsChecked, _pictureFlat.IsChecked) = (picture.Lit, picture.Flat);
        // it can only lie flat on a part without UVs, and a panel is turned itself
        (_pictureFlat.IsVisible, _pictureFlat.IsEnabled, _pictureTurn!.IsVisible) = (picture.Of != null, picture.HasUvs, picture.Of != null);
    }

    private static async Task<string?> PickPictureAsync()
    {
        var found = await App.MainWindow.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "A picture", FileTypeFilter = new[] { new FilePickerFileType("Pictures") { Patterns = PartPictures.Types.SelectMany(t => new[] { "*" + t, "*" + t.ToUpperInvariant() }).ToList() } }
        });
        return found.Count > 0 ? found[0].TryGetLocalPath() : null;
    }

    private async Task AddPictureAsync()
    {
        if (_desk == null || _busy || await PickPictureAsync() is not { } file) return;
        await PlacePictureAsync(file);
    }

    /// <summary>Has the next click on the car say where a picture goes, as a flat part of its own.</summary>
    internal Task PlacePictureAsync(string file) => WhileAsync("Reading the picture…", "Could not open the picture", () =>
    {
        _desk!.Placed = (spot, plain) => _ = WhileAsync("Putting the picture on…", "The picture could not be put on", () => _desk!.PlaceOnAsync(spot, plain));
        return _desk.PlaceAsync(file);
    });

    internal async Task PutPictureAsync(string? file = null)
    {
        if (_desk == null || _busy) return;
        if ((file ?? await PickPictureAsync()) is { } from) await WhileAsync("Putting the picture on…", "The picture could not be put on", () => _desk!.PutPictureAsync(from));
        else Sync();   // the box shows the old finish again
    }

    internal Task LayAsync(Func<PartPicture, PartPicture> how) => WhileAsync("Putting the picture on…", "The picture could not be put on", () => _desk!.LayAsync(how));

    private Task FinishAsync(string? finish)
    {
        if (_desk is not { } d) return Task.CompletedTask;
        if (finish == PartPictures.Look) return PutPictureAsync();
        if (d.Selected.Any(p => p.Picture != null)) return WhileAsync("Taking the picture off…", "The picture could not be taken off", () => d.TakePictureOffAsync(finish));
        d.SetFinish(finish);
        return Task.CompletedTask;
    }
}
