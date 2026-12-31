using System.Numerics;
using GTA6TechStudio.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Storage.Pickers;

namespace GTA6TechStudio.Views;

/// <summary>Pictures of the user's on parts: a head unit's screen, a badge (<see cref="PartPictures"/>).</summary>
public sealed partial class PartsPage
{
    /// <summary>A picture that goes where the next click is, or null.</summary>
    private PartPicture? _placing;

    private static async Task<string?> PickPictureAsync()
    {
        var picker = new FileOpenPicker();
        WinRT.Interop.InitializeWithWindow.Initialize(picker, App.MainWindowHandle);
        foreach (var t in PartPictures.Types) picker.FileTypeFilter.Add(t);
        return (await picker.PickSingleFileAsync())?.Path;
    }

    private async void AddPicture_Click(object sender, RoutedEventArgs e)
    {
        if (_project != null && !Held && await PickPictureAsync() is { } file) await PlaceAsync(file);
    }

    /// <summary>Has the next click say where a picture goes, as a flat part of its own.</summary>
    private async Task PlaceAsync(string file)
    {
        var project = _project;
        PartPicture picture;
        try { picture = await PartPictures.OpenAsync(file); }
        catch (Exception ex)
        {
            await App.ShowMessageAsync("Could not open the picture", ex.Message);
            return;
        }
        if (_project != project) return;
        ViewBar.SelectedItem = PartsItem;
        if (_pieces) SetPieces(false);
        _selection.Clear();
        _placing = picture;
        Sync();
    }

    private void StopPlacing()
    {
        _placing = null;
        Sync();
    }

    private async Task PlaceAtAsync(Vector2 at, bool plain = false)
    {
        if (_project is not { } project || _placing is not { } picture) return;
        var parts = project.Parts.Where(p => p.OnCar && InView(p) && ShapeOf(p) != null).Select(p => (p, ShapeOf(p)!.Scene, ShapeOf(p)!.Meshes, Shown(p)));
        if (PartPictures.Under(_orbit.Ray(at), parts) is not { } hit) return;   // beside the car
        _placing = null;
        // on a door that stands open it is where that is when shut
        Matrix4x4.Invert(OpenOf(hit.Part), out var shut);
        PartState? made = null;
        await WithPictureAsync(async () =>
        {
            made = await PartPictures.PutAsync(picture, hit, shut, plain);
            await ShapeAsync(made.Source!);
        });
        if (made == null || _project != project) return;
        int id = project.Add(made, Array.Empty<int>());
        _selection.Clear();
        _selection.Add(id);
        if (_gizmo.Mode == GizmoMode.None) SetMode(GizmoMode.Move);
        FillBones();
        Edited();
    }

    private async Task WithPictureAsync(Func<Task> work)
    {
        SetBusy("Putting the picture on…");
        try { await work(); }
        catch (Exception ex)
        {
            App.Log($"parts: picture: {ex}");
            await App.ShowMessageAsync("The picture could not be put on", ex.Message);
        }
        finally { SetBusy(null); }
    }

    /// <summary>Changes the selected new parts one by one, each with its model read before it is shown.</summary>
    private async Task RemakeAsync(Func<PartState, Task<PartState>> change)
    {
        if (_project is not { } project || Held) return;
        var parts = Selected.Where(p => !p.IsStock).ToList();
        var now = new Dictionary<int, PartState>();
        await WithPictureAsync(async () =>
        {
            foreach (var p in parts)
            {
                var n = await change(p);
                await ShapeAsync(n.Source!);
                now[p.Id] = n;
            }
        });
        if (_project != project) return;
        if (now.Count == parts.Count)
        {
            project.Change(now.Keys.ToList(), p => now[p.Id]);
            FillBones();
            Edited();
        }
        else Sync();   // the boxes show what it still is
    }

    private async Task PutPictureAsync(string? file = null)
    {
        if (_project == null || Held) return;
        if ((file ?? await PickPictureAsync()) is not { } from)
        {
            Sync();
            return;
        }
        await RemakeAsync(async p => await PartPictures.OnAsync(p, await PartPictures.OpenAsync(from, p.Picture), Place(p)));
    }

    /// <summary>Lays the pictures of the selected parts another way.</summary>
    private Task LayAsync(Func<PartPicture, PartPicture> how) => RemakeAsync(async p => p.Picture is { } picture ? await PartPictures.OnAsync(p, how(picture), Place(p)) : p);

    private async void OtherPicture_Click(object sender, RoutedEventArgs e) => await PutPictureAsync();
    private async void PictureLit_Click(object sender, RoutedEventArgs e) => await LayAsync(p => p with { Lit = PictureLit.IsChecked == true });
    private async void PictureFlat_Click(object sender, RoutedEventArgs e) => await LayAsync(p => p with { Flat = PictureFlat.IsChecked == true });
    private async void PictureTurn_Click(object sender, RoutedEventArgs e) => await LayAsync(p => p with { Turn = (p.Turn + 1) % 4 });
    private async void PictureMirror_Click(object sender, RoutedEventArgs e) => await LayAsync(p => p with { Mirror = !p.Mirror });

    /// <summary>What can be done to the picture of the selected part.</summary>
    private void ShowPicture(PartPicture? picture)
    {
        PicturePanel.Visibility = picture != null ? Visibility.Visible : Visibility.Collapsed;
        if (picture == null) return;
        PictureText.Text = picture.Name;
        (PictureLit.IsChecked, PictureFlat.IsChecked) = (picture.Lit, picture.Flat);
        PictureFlat.Visibility = picture.Of != null ? Visibility.Visible : Visibility.Collapsed;
        PictureFlat.IsEnabled = picture.HasUvs;   // it can only lie flat on a part without
        PictureTurn.Visibility = PictureFlat.Visibility;   // a panel is turned itself
        Grid.SetColumn(PictureMirror, picture.Of != null ? 1 : 0);
        Grid.SetColumnSpan(PictureMirror, picture.Of != null ? 1 : 2);
    }
}
