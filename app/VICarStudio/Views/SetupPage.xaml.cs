using System.Diagnostics;
using System.Text.Json.Nodes;
using GTA6TechStudio.Models;
using GTA6TechStudio.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using Windows.Storage.Pickers;

namespace GTA6TechStudio.Views;

public sealed partial class SetupPage : Page
{
    private bool _loading;

    public SetupPage()
    {
        InitializeComponent();
        HostChoice.ItemsSource = Launchers.Windows.Select(l => l.Name).ToList();
        UpdateButton.Visibility = Updates.Available ? Visibility.Visible : Visibility.Collapsed;
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        _loading = true;
        var s = App.Settings;
        GameFolderBox.Text = s.GameFolder;
        CustomModsBox.Text = s.CustomModsFolder;
        WorkFolderBox.Text = s.WorkFolder;
        ProjectsFolderBox.Text = s.ProjectsFolder;
        FullCopiesBox.IsChecked = s.FullCopies;
        ShowHost();
        _loading = false;
        VersionText.Text = $"Version {Updates.Current}";
        ShowSwatches();
        Refresh();
        if (Vicerpf.BuildingNames) BuildNames_Click(this, null!);
        _ = RefreshArchivesAsync();
    }

    /// <summary>The chosen launcher, and the folder picked for it.</summary>
    private void ShowHost()
    {
        var (was, s) = (_loading, App.Settings);
        _loading = true;
        HostChoice.SelectedIndex = Array.FindIndex(Launchers.Windows, l => l.Host == s.Host);
        var launcher = Launchers.Of(s.Host);
        if (launcher.Beside)
        {
            LauncherFolderBox.Header = $"{launcher.Name} folder (contains {launcher.Programs[0]})";
            // an empty box uses the vodka.exe AmericasLauncher built, when there is one
            LauncherFolderBox.PlaceholderText = s.Host == RuntimeHost.Vodka && AppSettings.LauncherVodka() is { } built ? $"{built} (built by AmericasLauncher)" : $"{launcher.Name} loads the mods folder beside its program";
            LauncherFolderBox.Text = s.LauncherFolder;
        }
        _loading = was;
    }

    private void Save()
    {
        if (_loading) return;
        App.Settings.Save();
        Refresh();
        ShellPage.Current.RefreshSetupBanner();
    }

    private async void Quick_Click(object sender, RoutedEventArgs e)
    {
        if (!App.Settings.GameFolderValid && await Task.Run(GameDetection.FindInstall) is { } found) GameFolderBox.Text = found;
        if (App.Settings.GameFolderValid) InstallLoader_Click(sender, e);
        else await App.ShowMessageAsync("Game not found", "Choose your game folder below, then press Set up again.");
    }

    private void Refresh()
    {
        var s = App.Settings;
        bool loaderReady = Vicerpf.LoaderInstalled;
        QuickCard.Visibility = s.GameFolderValid && loaderReady ? Visibility.Collapsed : Visibility.Visible;
        if (s.GameFolderValid)
        {
            GameStatus.Severity = InfoBarSeverity.Success;
            GameStatus.Title = "Game found";
            var host = GameDetection.DetectHost(s.GameFolder);
            GameStatus.Message = host == null ? "game_scarlett_master.exe and packs.rpf are here." : $"game_scarlett_master.exe and packs.rpf are here; {Launchers.NameOf(host.Value)} is beside them.";
        }
        else
        {
            GameStatus.Severity = InfoBarSeverity.Warning;
            GameStatus.Title = "Not a game folder";
            GameStatus.Message = "Pick the folder that holds game_scarlett_master.exe and the .rpf archives.";
        }

        CustomModsRow.Visibility = s.Host == RuntimeHost.Custom ? Visibility.Visible : Visibility.Collapsed;
        LauncherFolderRow.Visibility = Launchers.Of(s.Host).Beside ? Visibility.Visible : Visibility.Collapsed;
        ModsFolderText.Text = $"Mods folder: {s.ModsFolder}\nRebuilt archives: {Path.Combine(s.ModsFolder, "rpf")}"
            + (Vicerpf.Room is { } room ? $"\nRoom they really take: {ArchiveItem.FormatSize(room)}" : "");
        if (loaderReady && Launchers.Blocked(s) is { } blocked)
        {
            LoaderStatus.Severity = InfoBarSeverity.Warning;
            LoaderStatus.Title = "One more step";
            LoaderStatus.Message = blocked;
        }
        else if (loaderReady)
        {
            LoaderStatus.Severity = InfoBarSeverity.Success;
            LoaderStatus.Title = "Mod loader installed";
            LoaderStatus.Message = "Installed mods load when the game starts under " + Launchers.NameOf(s.Host) + ".";
        }
        else if (s.ModsFolderError != null)
        {
            LoaderStatus.Severity = InfoBarSeverity.Warning;
            LoaderStatus.Title = "Folder needed";
            LoaderStatus.Message = s.Host == RuntimeHost.Custom ? "Choose the mods folder of your launcher above."
                : $"Choose the folder with {Launchers.Of(s.Host).Programs[0]} above. {Launchers.NameOf(s.Host)} loads the mods folder beside it.";
        }
        else
        {
            LoaderStatus.Severity = InfoBarSeverity.Informational;
            LoaderStatus.Title = "Mod loader not installed";
            LoaderStatus.Message = "Mods need it.";
        }

        static string State(string exe) => ToolRunner.Exists(exe) ? "found" : "MISSING";
        ToolsText.Text =
            $"gta6ts-core.exe   {State("gta6ts-core.exe")}   characters, textures, GLB export (OpenVI / SixNG, GPL-3.0)\n" +
            $"vicerpf.exe       {State("vicerpf.exe")}   archives by name, glTF convert, mods (vicerpf, MIT)\n" +
            $"vicerpf_mods.dll  {State("vicerpf_mods.dll")}   mod loader for all launchers (vicerpf + MinHook, MIT/BSD)\n" +
            $"Tools folder: {ToolRunner.ToolsFolder}";
    }

    private async Task RefreshArchivesAsync()
    {
        if (!App.Settings.GameFolderValid || !ToolRunner.Exists("gta6ts-core.exe"))
        {
            ArchiveSummary.Text = "";
            return;
        }
        try
        {
            var node = await Backend.ArchivesAsync();
            var archives = node["archives"] as JsonArray ?? new JsonArray();
            ulong total = 0;
            foreach (var a in archives) total += a?["size"]?.GetValue<ulong>() ?? 0;
            ArchiveSummary.Text = $"{archives.Count} archives, {ArchiveItem.FormatSize(total)} in all.";
        }
        catch (Exception ex)
        {
            ArchiveSummary.Text = ex.Message;
        }
    }

    // ---------- game folder ----------

    private void GameFolderBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_loading) return;
        App.Settings.GameFolder = GameFolderBox.Text.Trim().Trim('"');
        if (App.Settings.Host == RuntimeHost.Darner && (GameDetection.DetectHost(App.Settings.GameFolder) ?? (App.Settings.GameFolderValid ? Launchers.Used() : null)) is { } host)
        {
            App.Settings.Host = host;
            ShowHost();
        }
        Save();
        _ = RefreshArchivesAsync();
    }

    private async void BrowseGame_Click(object sender, RoutedEventArgs e)
    {
        var folder = await PickFolderAsync();
        if (folder != null) GameFolderBox.Text = folder;
    }

    private async void Detect_Click(object sender, RoutedEventArgs e)
    {
        var found = await Task.Run(GameDetection.FindInstall);
        if (found != null) GameFolderBox.Text = found;
        else await App.ShowMessageAsync("Not found", "No GTA VI folder was found in the usual places. Browse to it instead.");
    }

    // ---------- host ----------

    private void HostChoice_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || HostChoice.SelectedIndex < 0) return;
        App.Settings.Host = Launchers.Windows[HostChoice.SelectedIndex].Host;
        ShowHost();
        Save();
    }

    private void FullCopies_Click(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        App.Settings.FullCopies = FullCopiesBox.IsChecked == true;
        Save();
    }

    private void CustomModsBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_loading) return;
        App.Settings.CustomModsFolder = CustomModsBox.Text.Trim().Trim('"');
        Save();
    }

    private void LauncherFolderBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_loading) return;
        App.Settings.LauncherFolder = LauncherFolderBox.Text.Trim().Trim('"');
        Save();
    }

    private async void BrowseMods_Click(object sender, RoutedEventArgs e)
    {
        var folder = await PickFolderAsync();
        if (folder != null) CustomModsBox.Text = folder;
    }

    private async void BrowseLauncher_Click(object sender, RoutedEventArgs e)
    {
        var folder = await PickFolderAsync();
        if (folder != null) LauncherFolderBox.Text = Launchers.ProgramFolder(folder, Launchers.Of(App.Settings.Host));
    }

    private async void InstallLoader_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var path = Vicerpf.InstallLoader();
            Refresh();
            await App.ShowMessageAsync("Mod loader installed",
                $"{path}\n\n{(Launchers.Blocked(App.Settings) is { } blocked ? blocked + "\n\n" : "")}Use mods in the offline story mode only.");
        }
        catch (Exception ex)
        {
            await App.ShowMessageAsync("Could not install the mod loader", ex.Message);
        }
    }

    private async void OpenMods_Click(object sender, RoutedEventArgs e)
    {
        if (App.Settings.ModsFolderError is { } problem) { await App.ShowMessageAsync("Choose the mods folder", problem); return; }
        Directory.CreateDirectory(App.Settings.ModsFolder);
        Process.Start(new ProcessStartInfo("explorer.exe", App.Settings.ModsFolder) { UseShellExecute = true });
    }

    private async void OpenLog_Click(object sender, RoutedEventArgs e)
    {
        if (File.Exists(Vicerpf.LoaderLog)) Process.Start(new ProcessStartInfo(Vicerpf.LoaderLog) { UseShellExecute = true });
        else await App.ShowMessageAsync("No log yet", "The loader writes vicerpf_mods.log beside itself when the game starts.");
    }

    // ---------- the app ----------

    private static readonly (string Name, string Color)[] Colors =
    {
        ("VICS orange", Accent.Signature), ("Vice pink", "#FF4F9A"), ("Red", "#E5484D"), ("Yellow", "#F5C518"), ("Green", "#30A46C"),
        ("Teal", "#12A594"), ("Blue", "#0090FF"), ("Purple", "#8E4EC6"), ("Grey", "#8B8D98")
    };

    private void ShowSwatches()
    {
        Swatches.Children.Clear();
        foreach (var (name, color) in Colors.Append(("Your colour", App.Settings.AccentColor)).DistinctBy(c => c.Item2))
        {
            if (Accent.Parse(color) is not { } c) continue;
            bool on = Accent.Own == c;
            var b = new Button
            {
                Width = 32, Height = 32, Padding = new Thickness(0), CornerRadius = new CornerRadius(16), BorderThickness = new Thickness(0), Background = new SolidColorBrush(c),
                Content = on ? new FontIcon { Glyph = "\uE73E", FontSize = 14, Foreground = new SolidColorBrush(Accent.Over(c)) } : null
            };
            // the pointer over it doesn't take its colour away
            foreach (var k in new[] { "ButtonBackgroundPointerOver", "ButtonBackgroundPressed" }) b.Resources[k] = new SolidColorBrush(c) { Opacity = 0.8 };
            ToolTipService.SetToolTip(b, name);
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(b, name);
            b.Click += (_, _) => Use(c);
            Swatches.Children.Add(b);
        }
        WindowsButton.IsEnabled = Accent.Own != null;
    }

    private void Use(Windows.UI.Color? c)
    {
        Accent.Set(c);
        ShowSwatches();
    }

    private void Custom_Opening(object sender, object e) => Picker.Color = Accent.Now;

    private void Custom_Click(object sender, RoutedEventArgs e) => Use(Picker.Color);

    private void Windows_Click(object sender, RoutedEventArgs e) => Use(null);

    private async void Update_Click(object sender, RoutedEventArgs e) => await UpdateDialog.CheckAsync(XamlRoot);


#if DEBUG
    public string TestLauncher(string host, string? folder)
    {
        HostChoice.SelectedIndex = Array.FindIndex(Launchers.Windows, l => $"{l.Host}" == host);
        if (folder != null) (host == "Custom" ? CustomModsBox : LauncherFolderBox).Text = folder;
        var s = App.Settings;
        return $"{s.Host}, mods in {s.ModsFolder}, folder row {LauncherFolderRow.Visibility}, wrong: {s.ModsFolderError ?? "-"}, loader {Vicerpf.LoaderInstalled}, says {LoaderStatus.Title}: {LoaderStatus.Message}";
    }

    public void TestAccent(string color) => Use(Accent.Parse(color));
#endif

    // ---------- names ----------

    private async void BuildNames_Click(object sender, RoutedEventArgs e)
    {
        if (!App.Settings.GameFolderValid) return;
        NamesButton.IsEnabled = false;
        NamesBusy.IsActive = true;
        NamesLog.Visibility = Visibility.Visible;
        NamesLog.Text = "";
        void Log(string line) => DispatcherQueue.TryEnqueue(() =>
        {
            NamesLog.Text += line + "\n";
            NamesLog.SelectionStart = NamesLog.Text.Length;
        });
        var result = await Vicerpf.BuildNamesAsync(Log);
        NamesBusy.IsActive = false;
        NamesButton.IsEnabled = true;
        if (!result.Ok) Log($"Failed (exit {result.ExitCode}).");
        else Log("Done.");
    }

    // ---------- folders ----------

    private void WorkFolderBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_loading || string.IsNullOrWhiteSpace(WorkFolderBox.Text)) return;
        App.Settings.WorkFolder = WorkFolderBox.Text.Trim().Trim('"');
        Save();
    }

    private void ProjectsFolderBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_loading || string.IsNullOrWhiteSpace(ProjectsFolderBox.Text)) return;
        App.Settings.ProjectsFolder = ProjectsFolderBox.Text.Trim().Trim('"');
        Save();
    }

    private async void BrowseWork_Click(object sender, RoutedEventArgs e)
    {
        var folder = await PickFolderAsync();
        if (folder != null) WorkFolderBox.Text = folder;
    }

    private async void BrowseProjects_Click(object sender, RoutedEventArgs e)
    {
        var folder = await PickFolderAsync();
        if (folder != null) ProjectsFolderBox.Text = folder;
    }

    public static async Task<string?> PickFolderAsync()
    {
        var picker = new FolderPicker();
        WinRT.Interop.InitializeWithWindow.Initialize(picker, App.MainWindowHandle);
        picker.FileTypeFilter.Add("*");
        var folder = await picker.PickSingleFolderAsync();
        return folder?.Path;
    }
}
