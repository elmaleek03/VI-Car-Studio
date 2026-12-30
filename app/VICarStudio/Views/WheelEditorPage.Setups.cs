using GTA6TechStudio.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace GTA6TechStudio.Views;

/// <summary>Setups: the wheels as they are here under a name, which the spawner's menu in the game lists.</summary>
public sealed partial class WheelEditorPage
{
    private void Setups_Opening(object? sender, object e) => FillSetups();

    private void FillSetups()
    {
        SetupList.Children.Clear();
        SetupError.Text = "";
        if (_mod is not { } mod || _at is not { } at) return;
        SetupTitle.Text = $"Setups of the {at.Info.Title}";
        foreach (var s in mod.SetupsOf(at.Info.Name))
        {
            var row = new Grid { ColumnSpacing = 4, ColumnDefinitions = { new() { Width = new GridLength(1, GridUnitType.Star) }, new() { Width = GridLength.Auto } } };
            var put = new Button { Content = new TextBlock { Text = s.Name, TextTrimming = TextTrimming.CharacterEllipsis }, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left };
            ToolTipService.SetToolTip(put, "Put these wheels on the car here");
            put.Click += (_, _) => PutSetup(s);
            var delete = new Button { Content = new FontIcon { Glyph = "\uE74D", FontSize = 14 } };
            ToolTipService.SetToolTip(delete, "Delete this setup");
            NameIt(delete, $"Delete {s.Name}");
            delete.Click += async (_, _) => await DeleteSetupAsync(s);
            Place(row, put, 0);
            Place(row, delete, 1);
            SetupList.Children.Add(row);
        }
    }

    private async void SaveSetup_Click(object sender, RoutedEventArgs e) => await SaveSetupAsync(SetupBox.Text);
    private async void SetupBox_KeyDown(object sender, Microsoft.UI.Xaml.Input.KeyRoutedEventArgs e)
    {
        if (e.Key != Windows.System.VirtualKey.Enter) return;
        e.Handled = true;
        await SaveSetupAsync(SetupBox.Text);
    }

    /// <summary>Says what went wrong, or null.</summary>
    internal async Task<string?> SaveSetupAsync(string name)
    {
        if (_mod is not { } mod || _at is not { } at) return "no vehicle";
        SaveSetupButton.IsEnabled = false;
        try
        {
            WheelSetup? made = null;
            await EditMod.RunAsync(async () => made = await mod.SaveSetupAsync(at.Info.Name, name));
            SetupBox.Text = "";
            FillSetups();
            EditMod.Raise();
            // a new car made of this vehicle is in a mod of its own: this setup is the game car's
            var (own, addOn) = PartProject.CarOf(EditMod.Folder);
            var other = addOn != null && own == at.Info.Name ? null : await Task.Run(() => SavedPartsMods.All().FirstOrDefault(m => m.AddOn != null && m.Vehicle == at.Info.Name && !CarWheels.SameFolder(m.Folder, EditMod.Folder)));
            if (other != null) Mod.Show(InfoBarSeverity.Warning, $"{made!.Name} is a setup of the game's {at.Info.Title}", $"Your new car {other.AddOn} is in the mod \"{other.Name}\". For a setup of that car, open it in the Part Editor and save the setup on its Wheels tab.");
            else Mod.Show(InfoBarSeverity.Success, $"{made!.Name} is a setup", "Install in game, then press F2 there and choose My wheel setups.");
            return null;
        }
        catch (Exception ex)
        {
            App.Log($"wheel setup: {ex}");
            SetupError.Text = ex.Message;
            return ex.Message;
        }
        finally { SaveSetupButton.IsEnabled = true; }
    }

    internal bool PutSetup(WheelSetup setup)
    {
        if (_mod?.LookOf(setup) is not { } look) { SetupError.Text = "This setup isn't in the mod's data any more. Delete it and save it again."; return false; }
        Change(_ => look);
        MarkModel();
        return true;
    }

    private async Task DeleteSetupAsync(WheelSetup setup)
    {
        try
        {
            await EditMod.RunAsync(() => _mod!.DeleteSetupAsync(setup));
            FillSetups();
            EditMod.Raise();
        }
        catch (Exception ex)
        {
            App.Log($"wheel setup: {ex}");
            SetupError.Text = ex.Message;
        }
    }
}
