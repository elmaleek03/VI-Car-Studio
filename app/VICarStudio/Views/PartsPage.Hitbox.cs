using System.Linq;
using GTA6TechStudio.Services;
using HelixToolkit.SharpDX.Core;
using HelixToolkit.WinUI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace GTA6TechStudio.Views;

/// <summary>"Hitbox": what a car is hit by, as lines over it, until something on the car changes.</summary>
public sealed partial class PartsPage
{
    private LineGeometryModel3D? _hitbox;

    private void HideHitbox()
    {
        if (_hitbox != null) _viewport?.Items.Remove(_hitbox);
        _hitbox = null;
        if (HitboxButton != null) HitboxButton.IsChecked = false;
    }

    private async void Hitbox_Click(object sender, RoutedEventArgs e)
    {
        if (HitboxButton.IsChecked != true || _busy || _working || _project is not { } project || _vehicle is not { } vehicle) { HideHitbox(); return; }
        int edits = _edits;
        Working(project.IsConverted ? "Fitting the hitbox to the new body…" : "Reading the hitbox…");
        try
        {
            var plan = project.IsConverted ? project.Plan(Pivot, vehicle.Parts.Concat(vehicle.Loose), _options) : null;
            var seen = await Vehicles.HitboxAsync(vehicle, plan);
            // something else was opened or changed meanwhile
            if (_viewport is not { } viewport || _project != project || _edits != edits) { HideHitbox(); return; }
            HideHitbox();
            var lines = new LineBuilder();
            for (int i = 0; i + 1 < seen.Lines.Count; i += 2) lines.AddLine(Sharp(seen.Lines[i]), Sharp(seen.Lines[i + 1]));
            _hitbox = new LineGeometryModel3D { Geometry = lines.ToLineGeometry3D(), Color = Windows.UI.Color.FromArgb(255, 64, 224, 255), Thickness = 1.2, IsHitTestVisible = false, DepthBias = -100 };
            viewport.Items.Add(_hitbox);
            HitboxButton.IsChecked = true;
            Result(InfoBarSeverity.Informational, "Hitbox", seen.Fit);
        }
        catch (Exception ex)
        {
            App.Log($"parts: hitbox: {ex}");
            HideHitbox();
            Result(InfoBarSeverity.Error, "The hitbox can't be shown", ex.Message);
        }
        finally { Working(null); }
    }
}
