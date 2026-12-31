using System.Numerics;
using GTA6TechStudio.Services;
using HelixToolkit.SharpDX.Core;
using HelixToolkit.WinUI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace GTA6TechStudio.Views;

/// <summary>The spots a converted car's lamps can shine from: drawn over the car, listed for the selected lamp, and what a dragged lamp is drawn to.</summary>
public sealed partial class PartsPage : ILampCar
{
    private LampSpots? _spotsMade;
    private LampSpots Spots => _spotsMade ??= new LampSpots(this);
    private readonly List<LineGeometryModel3D> _spotViews = new();
    private string _spotsShown = "", _spotsListed = "";
    private Vector2 _grabbed;
    private bool _dragged;

    PartProject ILampCar.Project => _project!;
    Vector3 ILampCar.Pivot(PartState part) => Pivot(part);
    List<LampPart> ILampCar.LampParts() => _project!.Parts.Where(p => HasPieces(p) && p.OnCar && !p.Hidden && ShapeOf(p) != null)
        .Select(p => ShapeOf(p)! is var s ? new LampPart(p, s.Scene, s.Meshes, Place(p)) : null!).ToList();
    PartState? ILampCar.Partner(PartState lamp) => OtherSides(new[] { lamp }).Select(o => o.Other).FirstOrDefault();
    PartPose ILampCar.MirroredPose(PartState lamp, PartState other) => MirroredPose(lamp, other);
    async Task<PartState> ILampCar.PosedAsync(PartState of, PartState cut)
    {
        var shape = await ShapeAsync(cut.Source!);
        if (cut.Pose.IsNone) return cut;
        var centre = Vector3.Transform((shape.Min + shape.Max) / 2, cut.Fit);
        return cut with { Pose = cut.Pose with { Move = Vector3.Transform(centre, cut.Pose.Matrix(Pivot(of))) - centre } };
    }
    void ILampCar.Edited() => Edited();

    private async void DropLamp()
    {
        await SpotAsync(() => Spots.DropAsync());
        _project?.Seal();
    }

    private async Task SpotAsync(Func<Task> change)
    {
        try { await change(); }
        catch (Exception ex)
        {
            App.Log($"parts: spots: {ex}");
            Result(InfoBarSeverity.Error, "The lamp could not take this shape", ex.Message);
        }
    }

    private void Snap_Click(object sender, RoutedEventArgs e) => Spots.Snap = SnapCheck.IsChecked == true;

    private async void Strip_Click(object sender, RoutedEventArgs e)
    {
        if (!Held && Primary is { Light: true } p) await SpotAsync(() => Spots.ShineAsync(p, StripCheck.IsChecked == true));
        ShowSpots();
    }

    /// <summary>The spots for the selected lamp, in the view and in the panel. Called at the end of each <see cref="Sync"/>.</summary>
    private async void SyncSpots()
    {
        ShowSpots();
        if (!OnLights || _project == null || _viewport == null) return;
        await SpotAsync(async () => { if (await Spots.FindAsync()) ShowSpots(); });
    }

    private void ShowSpots()
    {
        var lamp = OnLights && !_night && _project != null && _selection.Count > 0 && Primary is { Light: true } l ? l : null;
        var spots = Spots.For(lamp);
        var on = lamp == null ? null : Spots.Held ?? Spots.Under(lamp);
        SpotPanel.Visibility = spots.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        StripCheck.Visibility = lamp != null && spots.Count > 0 && Spots.CanShine(lamp) ? Visibility.Visible : Visibility.Collapsed;
        StripCheck.IsChecked = lamp != null && Spots.Shines(lamp);

        var listed = $"{lamp?.Id} {string.Join("|", spots.Select(s => $"{s.Middle} {s.Length} {s == on}"))}";
        if (listed != _spotsListed)
        {
            _spotsListed = listed;
            SpotButtons.Children.Clear();
            foreach (var s in spots)
            {
                var button = new Button { Content = LampShapes.NameOf(s, spots), HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left };
                if (s == on) button.Style = (Style)Application.Current.Resources["AccentButtonStyle"];
                button.Click += async (_, _) => { if (!Held && Primary is { Light: true } p) await SpotAsync(() => Spots.PutAsync(p, s)); };
                // it is shown on the car before it is chosen
                button.PointerEntered += (_, _) => DrawSpots(spots, s);
                button.PointerExited += (_, _) => ShowSpots();
                SpotButtons.Children.Add(button);
            }
        }
        DrawSpots(spots, on);
    }

    private void DrawSpots(IReadOnlyList<LampShape> spots, LampShape? on)
    {
        var shown = _viewport == null ? "" : string.Join("|", spots.Select(s => $"{s.Middle} {s.Length} {s == on}"));
        if (shown == _spotsShown) return;
        _spotsShown = shown;
        foreach (var v in _spotViews) _viewport?.Items.Remove(v);
        _spotViews.Clear();
        foreach (var some in spots.GroupBy(s => s == on))
        {
            var lines = new LineBuilder();
            foreach (var (a, b) in some.SelectMany(s => s.Lines())) lines.AddLine(Sharp(a), Sharp(b));
            var view = new LineGeometryModel3D
            {
                Geometry = lines.ToLineGeometry3D(), Color = some.Key ? Windows.UI.Color.FromArgb(255, 255, 214, 64) : Windows.UI.Color.FromArgb(255, 64, 224, 255),
                Thickness = some.Key ? 5 : 2.5, IsHitTestVisible = false, DepthBias = -90_000
            };
            _spotViews.Add(view);
            _viewport!.Items.Add(view);
        }
    }
}
