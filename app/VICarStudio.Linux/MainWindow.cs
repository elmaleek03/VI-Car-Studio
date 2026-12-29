using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using GTA6TechStudio.Views;

namespace GTA6TechStudio;

public sealed class MainWindow : Window
{
    /// <summary>A page, or the heading of the pages after it (without <paramref name="Make"/>).</summary>
    private sealed record Place(string Name, string Icon, Func<PageBase>? Make, bool Under = false);

    private static readonly Place[] Places =
    {
        new("Home", "home", () => new HomePage()),
        new("Archive Browser", "archive", () => new ArchiveBrowserPage()),
        new("3D Viewer", "model", () => new ViewerPage()),
        new("Vehicle Tools", "car", null),
        new("Vehicle Browser", "search", () => new VehiclesPage(), true),
        new("Car Converter", "car", () => new CarConverterPage(), true),
        new("Part Editor", "parts", () => new PartsPage(), true),
        new("Livery Editor", "brush", () => new LiveryEditorPage(), true),
        new("Car Tuning Shop", "gauge", () => new CarTuningPage(), true),
        new("Mod Tools", "tool", null),
        new("File Editor", "edit", () => new FileEditorPage(), true),
        new("Mod Manager", "mods", () => new ModManagerPage(), true),
        new("Game Setup", "setup", () => new SetupPage()),
    };

    public UiQueue DispatcherQueue { get; } = new();

    private readonly Dictionary<string, PageBase> _pages = new();
    private readonly ContentControl _page = new() { HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch };
    private readonly Panel _over = new() { IsVisible = false, Background = Brush.Parse("#A0000000") };
    private readonly ListBox _nav;
    private bool _leaving, _asking;

    public MainWindow()
    {
        Title = "VICS - VI Car Studio";
        (Width, Height, MinWidth, MinHeight) = (1280, 800, 900, 560);
        var logo = new Bitmap(AssetLoader.Open(new Uri("avares://vi-car-studio/Assets/logo.png")));
        Icon = new WindowIcon(logo);
        _nav = Ui.List<Place>(p => Ui.Row(Ui.Icon(p.Icon), Ui.Text(p.Name, muted: p.Make == null)).With(r => { r.Spacing = 14; r.Margin = new Thickness(p.Under ? 18 : 0, 0, 0, 0); }), "nav");
        _nav.ContainerPrepared += (_, e) => e.Container.IsEnabled = Places[e.Index].Make != null;
        _nav.ItemsSource = Places;
        _nav.SelectionChanged += (_, _) => { if (_nav.SelectedItem is Place p) Show(p); };
        var head = Ui.Row(new Image { Source = logo, Width = 28, Height = 28 }, Ui.Text("VICS - VI Car Studio", 15, bold: true)).With(r => r.Margin = new Thickness(16, 16, 0, 14));
        var version = Ui.Text("v" + System.Reflection.CustomAttributeExtensions.GetCustomAttribute<System.Reflection.AssemblyInformationalVersionAttribute>(typeof(App).Assembly)?.InformationalVersion, 11, muted: true).With(t => t.VerticalAlignment = VerticalAlignment.Center);
        var foot = Ui.Row(Ui.Button("Check for updates", UpdateView.CheckAsync).With(b => { b.FontSize = 12; b.Padding = new Thickness(8, 4); }), version).With(r => r.Margin = new Thickness(12, 8, 0, 12));
        var side = new Border { Background = Brush.Parse("#202020"), Child = Ui.Rows("Auto,*,Auto", head, _nav.With(n => n.Margin = new Thickness(6, 0)), foot) };
        Content = new Panel { Children = { Ui.Columns("230,*", side, _page), _over } };
        Closing += async (_, e) =>
        {
            if (_leaving || App.Closing() is not { } ask) return;
            e.Cancel = true;
            if (_asking) return;
            _asking = true;
            bool leave = await AskAsync(ask.Title, ask.Text, "Close anyway", true);
            _asking = false;
            if (!leave) return;
            _leaving = true;
            Close();
        };
        // without a game there is one thing to do
        Navigate(App.Settings.GameFolderValid ? "Home" : "Game Setup");
    }

    public PageBase Navigate(string name)
    {
        _nav.SelectedItem = Places.First(p => p.Name == name);
        return _pages[name];
    }

    /// <summary>The page in view.</summary>
    internal PageBase? Page => _page.Content as PageBase;
    internal IEnumerable<string> Unsaved() => _pages.Values.Select(p => p.Unsaved).OfType<string>();

    private void Show(Place place)
    {
        // pages stay as they were left
        if (!_pages.TryGetValue(place.Name, out var page)) _pages[place.Name] = page = place.Make!();
        _page.Content = page;
        _ = Ui.Try(place.Name, page.ShownAsync);
    }

    // ---- questions, over the page and one at a time ----

    private readonly SemaphoreSlim _one = new(1);

    /// <summary>Shows a message, or a question when <paramref name="yes"/> names its button.</summary>
    /// <param name="careful">Enter answers no</param>
    public Task<bool> AskAsync(string title, string message, string? yes, bool careful) => OverlayAsync<bool>(done =>
    {
        var no = Ui.Button(yes == null ? "OK" : "Cancel", () => done(false), accent: yes == null || careful);
        var buttons = Ui.Row(no).With(b => b.HorizontalAlignment = HorizontalAlignment.Right);
        if (yes != null) buttons.Children.Insert(0, Ui.Button(yes, () => done(true), accent: !careful));
        var focus = yes == null || careful ? no : (Button)buttons.Children[0];
        focus.AttachedToVisualTree += (_, _) => Ui.Post(() => focus.Focus());
        var text = new ScrollViewer { MaxHeight = 420, Content = new SelectableTextBlock { Text = message, TextWrapping = TextWrapping.Wrap } };
        return Ui.Column(16, Ui.Text(title, 18, bold: true), text, buttons).With(c => c.Width = 480);
    });

    /// <summary>Shows something over the page until it is answered; Escape answers with nothing.</summary>
    public async Task<T?> OverlayAsync<T>(Func<Action<T?>, Control> make)
    {
        await _one.WaitAsync();
        try
        {
            var answer = new TaskCompletionSource<T?>(TaskCreationOptions.RunContinuationsAsynchronously);
            var card = new Border
            {
                Child = make(a => answer.TrySetResult(a)), Background = Brush.Parse("#2B2B2B"), BorderBrush = Brush.Parse("#454545"), BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8), Padding = new Thickness(24), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
            };
            // Tab stays inside
            KeyboardNavigation.SetTabNavigation(card, KeyboardNavigationMode.Cycle);
            void Pressed(object? s, KeyEventArgs e) { if (e.Key == Key.Escape) { e.Handled = true; answer.TrySetResult(default); } }
            _over.KeyDown += Pressed;
            _over.Children.Add(card);
            _over.IsVisible = true;
            var result = await answer.Task;
            _over.KeyDown -= Pressed;
            _over.Children.Clear();
            _over.IsVisible = false;
            return result;
        }
        finally { _one.Release(); }
    }

    internal bool Asking => _over.IsVisible;
    internal Panel Over => _over;
}
