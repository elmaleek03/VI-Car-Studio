using System.Diagnostics;
using System.Runtime.InteropServices.WindowsRuntime;
using GTA6TechStudio.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Navigation;
using Windows.UI;

namespace GTA6TechStudio.Views;

/// <summary>A place in the garage: a saved car, or a way to get one.</summary>
public sealed record Bay(string Title, string Detail, string Glyph, SolidColorBrush? Paint, Action Open)
{
    public Visibility IsCar => Paint != null ? Visibility.Visible : Visibility.Collapsed;
    public Visibility IsAction => Paint == null ? Visibility.Visible : Visibility.Collapsed;
}

/// <summary>The garage: the cars saved in the Part Editor, and the first steps while they aren't done.</summary>
public sealed partial class HomePage : Page
{
    private const int StreetWidth = 1600, StreetHeight = 900;

    /// <summary>The street, painted once: it takes a moment.</summary>
    private static Task<byte[]>? _street;
    private Action _main = () => { };

    public HomePage()
    {
        InitializeComponent();
        UpdateButton.Visibility = Updates.Available ? Visibility.Visible : Visibility.Collapsed;
        _ = ShowStreetAsync();
    }

    private async Task ShowStreetAsync()
    {
        try
        {
            // a wide picture with its own dark side at the left, under the text
            if (Path.Combine(AppContext.BaseDirectory, "Assets", "banner.png") is var banner && File.Exists(banner))
            {
                Grid.SetColumn(Street, 0);
                Grid.SetColumnSpan(Street, 2);
                Street.HorizontalAlignment = HorizontalAlignment.Right;
                StreetFade.Visibility = Visibility.Collapsed;
                Street.Source = new BitmapImage(new Uri(banner));
                return;
            }
            var pixels = await (_street ??= Task.Run(() => CarPicture.Paint(StreetWidth, StreetHeight, "", _ => LampLook.Stock)));
            var picture = new WriteableBitmap(StreetWidth, StreetHeight);
            using (var stream = picture.PixelBuffer.AsStream()) stream.Write(pixels);
            picture.Invalidate();
            Street.Source = picture;
        }
        catch (Exception ex) { App.Log($"garage street: {ex}"); }
    }

    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        try
        {
            var cars = await Task.Run(SavedPartsMods.All);
            ShowCars(cars);
            await ShowStepsAsync(cars.Count > 0);
        }
        catch (Exception ex) { App.Log($"garage: {ex}"); }
    }

    private void ShowCars(List<SavedPartsMod> cars)
    {
        var s = App.Settings;
        StatusText.Text = s.GameFolderValid
            ? $"{(cars.Count == 0 ? "No cars yet" : cars.Count == 1 ? "1 car" : $"{cars.Count} cars")} · {(s.Host == RuntimeHost.Custom ? "own mods folder" : Launchers.NameOf(s.Host))} · {(Vicerpf.LoaderInstalled ? "mod loader installed" : "mod loader not installed")}"
            : "Point VICS at your copy of GTA VI, then pick a car and make it yours.";
        (MainButton.Content, _main) = !s.GameFolderValid ? ("Set up the game", () => ShellPage.Current.Go("Settings"))
            : cars.Count > 0 ? ($"Continue with {cars[0].Name}", () => PartsPage.OpenSaved(cars[0].Folder))
            : ((string, Action))("Pick a car", () => ShellPage.Current.Go("Vehicles"));

        var bays = cars.Select(c => new Bay(c.Name, c.Detail, "", new SolidColorBrush(PaintOf(c.Paint)), () => PartsPage.OpenSaved(c.Folder))).ToList();
        bays.Add(new Bay("Modify a game car", "Parts, wheels, livery, tuning", "\uE710", null, () => ShellPage.Current.Go("Vehicles")));
        bays.Add(new Bay("Convert a car", "From Forza, Need for Speed, Assetto Corsa, FiveM or a 3D model", "\uE8AB", null, () => ShellPage.Current.Go("Cars")));
        bays.Add(new Bay("Get one from the library", "Made and shared by others", "\uE719", null, () => ShellPage.Current.Go("Library")));
        Bays.ItemsSource = bays;
    }

    /// <summary>A mod's paint (linear RRGGBB) as the screen shows it; a plain silver when it has none.</summary>
    private static Color PaintOf(string? linear)
    {
        if (Accent.Parse(linear == null ? null : "#" + linear.TrimStart('#')) is not { } c) return Color.FromArgb(255, 176, 182, 191);
        // black paint would be lost on the black garage
        static byte Screen(byte v) => (byte)Math.Max(38, Math.Round(255 * Math.Pow(v / 255.0, 1 / 2.2)));
        return Color.FromArgb(255, Screen(c.R), Screen(c.G), Screen(c.B));
    }

    // ---- the first steps ----

    private async Task ShowStepsAsync(bool hasCar)
    {
        bool game = App.Settings.GameFolderValid, loader = game && Vicerpf.LoaderInstalled;
        bool mod = loader && (ModActions.AllInstalled().Count > 0 || ToolRunner.ParseJsonLines((await Vicerpf.ModListAsync()).StdOut).Any(o => o["name"] != null));
        var steps = new (string Title, string Text, bool Done, string Tag)[]
        {
            ("Find the game", "Choose the folder GTA VI is in", game, "Settings"),
            ("Install the mod loader", "It puts your mods into the game", loader, "Settings"),
            ("Save your first car", "Open one, change it, save it", hasCar, "Vehicles"),
            ("Install it in the game", "Then start the game and drive it", mod, "Mods")
        };
        int done = steps.Count(s => s.Done);
        StepsCard.Visibility = done < steps.Length ? Visibility.Visible : Visibility.Collapsed;
        StepsBar.Value = done;
        Steps.Children.Clear();
        bool next = true;
        for (int i = 0; i < steps.Length; i++)
        {
            var (title, text, ticked, tag) = steps[i];
            bool now = !ticked && next;
            if (now) next = false;
            var mark = new Border { Style = (Style)Application.Current.Resources["StepNumberStyle"], Opacity = ticked || now ? 1 : 0.35 };
            mark.Child = ticked ? new FontIcon { Glyph = "\uE73E", FontSize = 13, Foreground = new SolidColorBrush(Accent.Over(Accent.Now)) }
                : new TextBlock { Text = $"{i + 1}", Style = (Style)Application.Current.Resources["StepNumberTextStyle"] };
            var words = new StackPanel { Spacing = 2 };
            words.Children.Add(new TextBlock { Text = title, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
            words.Children.Add(new TextBlock { Text = text, FontSize = 12, Opacity = 0.65, TextWrapping = TextWrapping.Wrap });
            var row = new Grid { ColumnSpacing = 12 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition());
            Grid.SetColumn(words, 1);
            row.Children.Add(mark);
            row.Children.Add(words);
            var button = new Button
            {
                Content = row, Width = 285, Padding = new Thickness(12), CornerRadius = new CornerRadius(8), HorizontalContentAlignment = HorizontalAlignment.Left,
                Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent), BorderThickness = new Thickness(0), Opacity = ticked ? 0.6 : 1
            };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(button, ticked ? $"{title}, done" : title);
            button.Click += (_, _) => ShellPage.Current.Go(tag);
            Steps.Children.Add(button);
        }
    }

    private void Main_Click(object sender, RoutedEventArgs e) => _main();

    private void Bay_Click(object sender, RoutedEventArgs e) => ((sender as FrameworkElement)?.Tag as Bay)?.Open();

    private void Go_Click(object sender, RoutedEventArgs e) => ShellPage.Current.Go((string)((FrameworkElement)sender).Tag);

    private void WorkFolder_Click(object sender, RoutedEventArgs e)
    {
        Directory.CreateDirectory(App.Settings.WorkFolder);
        Process.Start(new ProcessStartInfo("explorer.exe", App.Settings.WorkFolder) { UseShellExecute = true });
    }

    private async void Update_Click(object sender, RoutedEventArgs e) => await UpdateDialog.CheckAsync(XamlRoot);
}
