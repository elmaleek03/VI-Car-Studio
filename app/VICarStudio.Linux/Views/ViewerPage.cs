using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using GTA6TechStudio.Scene;
using GTA6TechStudio.Services;

namespace GTA6TechStudio.Views;

/// <summary>Any 3D model: a file, or a model of the game from the Archive Browser.</summary>
public sealed class ViewerPage : PageBase
{
    private readonly TextBlock _title = Ui.Text("", 14, muted: true, wrap: false);

    internal ModelView View { get; } = new();

    public ViewerPage()
    {
        View.Say("Open a .glb or .gltf file, or choose a model in the Archive Browser");
        var bar = Ui.Row(Ui.Button("Open file…", PickAsync, accent: true), Ui.Button("Archive Browser", () => { App.MainWindow.Navigate("Archive Browser"); }), Ui.Button("Whole model", View.Reset), _title);
        Content = Ui.Rows("Auto,Auto,*", Ui.Title("3D Viewer"), bar.With(b => b.Margin = new Thickness(0, 14)), View).With(g => g.Margin = new Thickness(28, 22));
    }

    private async Task PickAsync()
    {
        var found = await App.MainWindow.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = "Open a model", FileTypeFilter = new[] { new FilePickerFileType("glTF models") { Patterns = new[] { "*.glb", "*.gltf" } } } });
        if (found.Count > 0 && found[0].TryGetLocalPath() is { } file) await OpenAsync(Path.GetFileName(file), () => Task.FromResult(file));
    }

    /// <summary>A model of the game, by its path in the archives.</summary>
    public Task OpenEntryAsync(string entry) => OpenAsync(Path.GetFileName(entry), () => Vehicles.ConvertAsync(entry));

    private async Task OpenAsync(string name, Func<Task<string>> get)
    {
        _title.Text = name;
        View.Clear();
        View.Say($"Opening {name}…", busy: true);
        try { await View.ShowAsync(await get()); }
        catch (Exception ex)
        {
            App.Log($"3D viewer: {name}: {ex}");
            View.Say($"{name} can't be shown: {ex.Message.Split('\n')[0]}");
        }
    }
}
