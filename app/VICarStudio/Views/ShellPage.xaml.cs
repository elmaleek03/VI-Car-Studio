using GTA6TechStudio.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;

namespace GTA6TechStudio.Views;

/// <summary>A page the shell leads to. <paramref name="Words"/>: what else the search finds it by.</summary>
internal sealed record Tool(string Tag, string Name, string Glyph, string Section, string Words = "", string? Tab = null);

/// <summary>The rail of sections at the left, the tools of the section over the page, and the car that is open.</summary>
public sealed partial class ShellPage : Page
{
    public static ShellPage Current { get; private set; } = null!;

    internal static readonly Dictionary<string, Type> Pages = new()
    {
        ["Home"] = typeof(HomePage),
        ["Library"] = typeof(LibraryPage),
        ["Viewer"] = typeof(ViewportPage),
        ["Archives"] = typeof(ArchiveBrowserPage),
        ["Vehicles"] = typeof(VehiclesPage),
        ["Parts"] = typeof(PartsPage),
        ["ModelSwap"] = typeof(ModelSwapPage),
        ["Cars"] = typeof(CarConverterPage),
        ["Liveries"] = typeof(LiveryEditorPage),
        ["Tuning"] = typeof(CarTuningPage),
        ["Sounds"] = typeof(SoundsPage),
        ["Files"] = typeof(FileEditorPage),
        ["Textures"] = typeof(TextureEditorPage),
        ["Scripts"] = typeof(ScriptsPage),
        ["Lights"] = typeof(CarLightsPage),
        // the Wheel Editor is the Part Editor's Wheels tab now
        ["Wheels"] = typeof(PartsPage),
        ["Uvs"] = typeof(UvEditorPage),
        ["Mods"] = typeof(ModManagerPage),
        ["Plugins"] = typeof(PluginsPage),
        ["Docs"] = typeof(DocsPage),
        ["Settings"] = typeof(SetupPage)
    };

    private const string Workshop = "Workshop";

    /// <summary>All pages of the menu, in its order. Those of one section are its tabs.</summary>
    internal static readonly Tool[] Tools =
    {
        new("Home", "Garage", "\uE80F", "Garage", "home start cars projects"),
        new("Vehicles", "Vehicle Browser", "\uEC47", Workshop, "cars browse open", "Cars"),
        new("Parts", "Part Editor", "\uE70F", Workshop, "body bumper spoiler upgrades plates animations", "Parts"),
        new("Wheels", "Wheel Editor", "\uE958", Workshop, "rims tyres stance camber", "Wheels"),
        new("Liveries", "Livery Editor", "\uE790", Workshop, "paint wrap stickers", "Livery"),
        new("Tuning", "Car Tuning Shop", "\uE7EE", Workshop, "performance power dyno gears turbo backfire", "Tuning"),
        new("Lights", "Car Lights", "\uE706", Workshop, "headlights lamps neon", "Lights"),
        new("Sounds", "Sound Editor (beta)", "\uE767", Workshop, "engine audio", "Sound"),
        new("Cars", "Car Converter", "\uE8AB", "Convert", "import forza fivem nfs glb"),
        new("Library", "Asset Library", "\uE719", "Library", "download share"),
        new("Mods", "Mod Manager", "\uE74C", "Mods", "install remove loader"),
        new("Viewer", "3D Viewer", "\uF158", "Advanced", "model"),
        new("Archives", "Archive Browser", "\uF012", "Advanced", "rpf files"),
        new("Files", "File Editor", "\uE943", "Advanced", "xml text data"),
        new("Textures", "Texture Editor", "\uE91B", "Advanced", "pictures"),
        new("Uvs", "UV Editor", "\uF0E2", "Advanced", "unwrap"),
        new("ModelSwap", "Model Swap", "\uE8EE", "Advanced", "replace"),
        new("Scripts", "Scripts", "\uE756", "Advanced", "lua"),
        new("Plugins", "Plugins", "\uEA86", "Advanced", "python extensions"),
        new("Docs", "Documentation", "\uE82D", "Docs", "help how"),
        new("Settings", "Game Setup", "\uE713", "Setup", "settings folder accent colour")
    };

    private static readonly (string Name, string Glyph)[] Sections =
    {
        ("Garage", "\uE80F"), (Workshop, "\uEC47"), ("Convert", "\uE8AB"), ("Library", "\uE719"), ("Mods", "\uE74C"), ("Advanced", "\uE90F"),
        ("Docs", "\uE82D"), ("Setup", "\uE713")
    };

    /// <summary>A plugin's tab has this and its id as its tag.</summary>
    private const string PluginTag = "plugin:";

    private bool _syncing;
    private readonly Dictionary<string, RadioButton> _rail = new();
    /// <summary>The tool last open in each section: its button leads back there.</summary>
    private readonly Dictionary<string, string> _last = new();
    private string _tag = "Home", _section = "";

    /// <summary>Another page is shown.</summary>
    internal static event Action? PlaceChanged;

    public ShellPage()
    {
        InitializeComponent();
        Current = this;
        NavigationCacheMode = NavigationCacheMode.Required;
        VersionText.Text = $"v{typeof(App).Assembly.GetName().Version?.ToString(3)}";
        foreach (var (name, glyph) in Sections)
        {
            var button = new RadioButton { Content = name, Tag = glyph, GroupName = "Rail", Style = (Style)Resources["RailStyle"] };
            AutomationProperties.SetName(button, name);
            button.Checked += (_, _) => { if (!_syncing) OpenSection(name); };
            _rail[name] = button;
            (name is "Docs" or "Setup" ? RailEnd : Rail).Children.Add(button);
        }
        ContentFrame.Navigated += (_, e) =>
        {
            _pluginTag = e.Parameter is PluginTarget plugin ? PluginTag + plugin.Id : e.SourcePageType == typeof(PluginPage) ? _pluginTag : null;
            ShowPlace();
            RefreshSetupBanner();
        };
        Loaded += ShellPage_Loaded;
    }

    private string? _pluginTag;

    private void ShellPage_Loaded(object sender, RoutedEventArgs e)
    {
        Plugins.Changed += () => ShowTabs(true);
        ConvertedCars.VehicleChanged += () => DispatcherQueue.TryEnqueue(ShowCar);
        if (ContentFrame.Content == null)
        {
            // Model files given on the command line ("Open with") go straight to the viewer.
            var files = Environment.GetCommandLineArgs().Skip(1)
                .Where(a => Path.GetExtension(a).ToLowerInvariant() is ".glb" or ".gltf" or ".zip" && File.Exists(a))
                .ToList();
            App.Log($"start: args=[{string.Join(" | ", Environment.GetCommandLineArgs())}] models={files.Count}");
            if (files.Count > 0)
            {
                foreach (var f in files) ViewportPage.Queue(f, Path.GetFileNameWithoutExtension(f));
                Navigate(typeof(ViewportPage));
            }
            else
            {
                ContentFrame.Navigate(typeof(HomePage));
            }
        }
        RefreshSetupBanner();
#if DEBUG
        if (Environment.GetEnvironmentVariable("VCS_TEST") is { Length: > 0 } test) _ = PartsPage.RunTestAsync(test);
#endif
    }

#if DEBUG
    public object TestPage => ContentFrame.Content;

    public async Task<string> TestNavigateAsync(string tag)
    {
        if (Tools.All(t => t.Tag != tag)) throw new ArgumentException($"No menu item for {tag}");
        Go(tag);
        await Task.Delay(1100);
        if (TestPage.GetType() != Pages[tag]) throw new InvalidOperationException($"Expected {tag}, got {TestPage.GetType().Name}");
        if (_tag != tag || _rail[_section].IsChecked != true) throw new InvalidOperationException($"The menu shows {_section}, {_tag}");
        return $"{TestPage.GetType().Name}, {_section}: {string.Join(" ", TabRow.Children.OfType<RadioButton>().Select(b => b.IsChecked == true ? $"[{b.Content}]" : b.Content))}";
    }

    public void TestBack() => ContentFrame.GoBack();
#endif

    // the garage has these steps itself, Game Setup is where they lead
    public void RefreshSetupBanner() => SetupInfoBar.IsOpen = !App.Settings.GameFolderValid && ContentFrame.Content is not (HomePage or SetupPage or DocsPage or LibraryPage);

    /// <summary>Navigates to <paramref name="page"/> (with an optional parameter) and selects its menu item.</summary>
    public void Navigate(Type page, object? parameter = null)
    {
        if (page == typeof(WheelEditorPage)) OpenWheels();
        else ContentFrame.Navigate(page, parameter);
    }

    /// <summary>The Wheel Editor: the Part Editor's Wheels tab.</summary>
    public void OpenWheels()
    {
        if (ContentFrame.Content is PartsPage parts) _ = parts.ShowWheelsTabAsync();
        else ContentFrame.Navigate(typeof(PartsPage), new PartsPage.Wheels());
    }

    /// <summary>Opens a tool by its tag, as its tab does.</summary>
    internal void Go(string tag)
    {
        if (tag == "Wheels") OpenWheels();
        else if (tag == "Parts") _ = OpenPartsAsync();
        else if (tag.StartsWith(PluginTag))
        {
            if ((ContentFrame.Content as PluginPage)?.Id != tag[PluginTag.Length..]) PluginPage.Open(tag[PluginTag.Length..]);
        }
        else if (Pages.TryGetValue(tag, out var page) && ContentFrame.CurrentSourcePageType != page) ContentFrame.Navigate(page);
    }

    /// <summary>The page is kept as it was left, which may be on the wheels.</summary>
    private async Task OpenPartsAsync()
    {
        if (ContentFrame.Content is not PartsPage) ContentFrame.Navigate(typeof(PartsPage));
        if (ContentFrame.Content is PartsPage parts) await parts.ShowPartsTabAsync();
    }

    private void OpenSection(string name) =>
        Go(_last.GetValueOrDefault(name) ?? (name == Workshop && ConvertedCars.Vehicle != null ? "Parts" : Tools.First(t => t.Section == name).Tag));

    internal bool CanGoBack => ContentFrame.CanGoBack;

    internal void GoBack() { if (ContentFrame.CanGoBack) ContentFrame.GoBack(); }

    // ---- where one is ----

    /// <summary>Marks the section and the tool that are open. The Part Editor calls it too: its wheels are a tool of their own here.</summary>
    internal void ShowPlace()
    {
        var tag = _pluginTag ?? (ContentFrame.Content is PartsPage parts ? parts.ShowsWheels ? "Wheels" : "Parts" : Pages.FirstOrDefault(p => p.Value == ContentFrame.CurrentSourcePageType).Key);
        if (tag == null) return;
        _tag = tag;
        var section = Tools.FirstOrDefault(t => t.Tag == tag)?.Section ?? "Advanced";
        _last[section] = tag;
        bool other = section != _section;
        _section = section;
        _syncing = true;
        _rail[section].IsChecked = true;
        _syncing = false;
        ShowTabs(other);
        PlaceChanged?.Invoke();
    }

    private void ShowTabs(bool again)
    {
        _syncing = true;
        if (again)
        {
            TabRow.Children.Clear();
            var tabs = Tools.Where(t => t.Section == _section).Select(t => (t.Tag, Text: t.Tab ?? t.Name, Tip: t.Name)).ToList();
            if (_section == "Advanced") tabs.AddRange(Plugins.Enabled.Select(p => (PluginTag + p.Id, p.Name, p.Name)));
            foreach (var (tag, text, tip) in tabs)
            {
                var tab = new RadioButton { Content = text, Tag = tag, GroupName = "Tabs", Style = (Style)Resources["TabStyle"] };
                AutomationProperties.SetName(tab, tip);
                if (tip != text) ToolTipService.SetToolTip(tab, tip);
                tab.Checked += (_, _) => { if (!_syncing) Go(tag); };
                TabRow.Children.Add(tab);
            }
            // one page is no choice
            Strip.Visibility = tabs.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
            CarChip.Visibility = _section == Workshop ? Visibility.Visible : Visibility.Collapsed;
            ShowCar();
        }
        foreach (var tab in TabRow.Children.OfType<RadioButton>()) tab.IsChecked = tab.Tag as string == _tag;
        _syncing = false;
    }

    /// <summary>The car the tools share.</summary>
    private async void ShowCar()
    {
        var name = ConvertedCars.Vehicle;
        CarDot.Opacity = name == null ? 0.25 : 1;
        CarText.Opacity = name == null ? 0.55 : 1;
        CarText.Text = name ?? "No car open";
        if (name == null) return;
        try
        {
            var title = (await Vehicles.AllAsync()).FirstOrDefault(v => v.Name == name)?.Title;
            if (title != null && ConvertedCars.Vehicle == name) CarText.Text = title;
        }
        catch (Exception ex) { App.Log($"open car {name}: {ex.Message}"); }
    }

    private void OpenSetup_Click(object sender, RoutedEventArgs e) => Navigate(typeof(SetupPage));
}
