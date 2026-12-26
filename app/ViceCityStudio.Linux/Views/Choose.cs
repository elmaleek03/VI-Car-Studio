using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using GTA6TechStudio.Models;
using GTA6TechStudio.Services;

namespace GTA6TechStudio.Views;

/// <summary>Questions with a list to choose from, over the page.</summary>
public static class Choose
{
    private sealed record Item<T>(T Value, string Title, string Detail);

    /// <summary>One of a list that can be searched; null when the user doesn't choose.</summary>
    /// <param name="more">something else to set for the chosen one, under the list</param>
    public static async Task<T?> FromAsync<T>(string title, IEnumerable<T> from, Func<T, (string Title, string Detail)> look, string yes = "Choose", T? first = null, Func<T, Control?>? more = null) where T : class
    {
        var all = from.Select(v => (Item: v, Look: look(v))).Select(v => new Item<T>(v.Item, v.Look.Title, v.Look.Detail)).ToList();
        return await App.MainWindow.OverlayAsync<T>(done =>
        {
            var search = new TextBox { Watermark = "Search", IsVisible = all.Count > 8 };
            var list = Ui.List<Item<T>>(i => Ui.Column(0, Ui.Text(i.Title, 13, wrap: false), Ui.Text(i.Detail, 11, muted: true, wrap: false)));
            list.Height = Math.Min(400, all.Count * 46 + 12);
            var under = new ContentControl();
            var take = Ui.Button(yes, () => { if (list.SelectedItem is Item<T> i) done(i.Value); }, accent: true);
            void Fill()
            {
                var words = (search.Text ?? "").Trim();
                var found = all.Where(i => i.Title.Contains(words, StringComparison.OrdinalIgnoreCase) || i.Detail.Contains(words, StringComparison.OrdinalIgnoreCase)).ToList();
                list.ItemsSource = found;
                list.SelectedItem = found.FirstOrDefault(i => i.Value.Equals(first)) ?? found.FirstOrDefault();
                if (list.SelectedItem is { } at) list.ScrollIntoView(at);
            }
            list.SelectionChanged += (_, _) => { take.IsEnabled = list.SelectedItem != null; under.Content = list.SelectedItem is Item<T> i ? more?.Invoke(i.Value) : null; };
            list.DoubleTapped += (_, _) => { if (list.SelectedItem is Item<T> i) done(i.Value); };
            search.TextChanged += (_, _) => Fill();
            search.KeyDown += (_, e) => { if (e.Key == Key.Enter && list.SelectedItem is Item<T> i) { e.Handled = true; done(i.Value); } };
            Fill();
            (search.IsVisible ? (Control)search : list).AttachedToVisualTree += (s, _) => Ui.Post(() => ((Control)s!).Focus());
            var buttons = Ui.Row(take, Ui.Button("Cancel", () => done(null))).With(b => b.HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right);
            return Ui.Column(12, Ui.Text(title, 18, bold: true), search, list, under, buttons).With(c => c.Width = 480);
        });
    }

    /// <summary>A line of text; null when the user doesn't give one. An empty one is one too.</summary>
    public static Task<string?> TextAsync(string title, string now, string hint, string yes) => App.MainWindow.OverlayAsync<string>(done =>
    {
        var box = new TextBox { Text = now, MaxLength = 80 };
        box.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; done(box.Text ?? ""); } };
        box.AttachedToVisualTree += (_, _) => Ui.Post(() => { box.Focus(); box.SelectAll(); });
        var buttons = Ui.Row(Ui.Button(yes, () => done(box.Text ?? ""), accent: true), Ui.Button("Cancel", () => done(null))).With(b => b.HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right);
        return Ui.Column(12, Ui.Text(title, 18, bold: true), box, Ui.Text(hint, 12, muted: true), buttons).With(c => c.Width = 420);
    });

    public static async Task<VehicleInfo?> VehicleAsync(string title, VehicleInfo? first = null) =>
        await FromAsync(title, (await Vehicles.AllAsync()).Where(v => v.High != null), v => (v.Title, v.Subtitle), first: first);

    public static Task<SavedPartsMod?> SavedAsync(string title, IReadOnlyList<SavedPartsMod> mods) => FromAsync(title, mods, m => (m.Name, m.Detail), "Open");

    /// <summary>A car of the user's own Forza Horizon 6. Asks for its folder when it isn't found.</summary>
    /// <param name="wheels">a rim of the game, or the car whose rims are wanted</param>
    public static async Task<string?> ForzaAsync(bool wheels = false)
    {
        var cars = Forza.CarsFolder(App.Settings.ForzaFolder) ?? await Task.Run(Forza.FindCars);
        if (cars == null)
        {
            if (!await App.ConfirmAsync("Forza Horizon 6 was not found", "Choose the folder it is installed in, or its folder media/Cars.", "Choose…") || await Ui.PickFolderAsync("Forza Horizon 6") is not { } picked) return null;
            cars = Forza.CarsFolder(picked) ?? throw new ToolException($"There are no Forza cars in {picked}.");
            App.Settings.ForzaFolder = picked;
            App.Settings.Save();
        }
        var all = await Task.Run(() => wheels ? Forza.Wheels(cars) : Forza.Cars(cars));
        return (await FromAsync(wheels ? "A rim of Forza Horizon 6" : "A car of Forza Horizon 6", all, c => (c.Title, wheels ? c.Detail : Path.GetFileName(c.Path))))?.Path;
    }
}
