using GTA6TechStudio.Views;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

namespace GTA6TechStudio;

public sealed partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        Title = "VICS - VI Car Studio";
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);

        var icon = Path.Combine(AppContext.BaseDirectory, "Assets", "app.ico");
        if (File.Exists(icon)) AppWindow.SetIcon(icon);
        AppWindow.TitleBar.PreferredTheme = TitleBarTheme.Dark;
        AppWindow.Resize(new Windows.Graphics.SizeInt32(1600, 980));
        if (AppWindow.Presenter is OverlappedPresenter presenter) presenter.Maximize();

        ShellPage.PlaceChanged += () => AppTitleBar.IsBackButtonEnabled = ShellPage.Current.CanGoBack;
        RootFrame.Navigate(typeof(ShellPage));
    }

    private void Back_Requested(TitleBar sender, object args) => ShellPage.Current.GoBack();

    // ---- the search: every tool, saved car and vehicle ----

    private int _round;

    private void Search_Invoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        SearchBox.Focus(FocusState.Keyboard);
    }

    private async void Search_GotFocus(object sender, RoutedEventArgs e)
    {
        await SuggestAsync();
        SearchBox.IsSuggestionListOpen = true;
    }

    private async void Search_TextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
    {
        if (args.Reason == AutoSuggestionBoxTextChangeReason.UserInput) await SuggestAsync();
    }

    private async Task SuggestAsync()
    {
        int round = ++_round;
        try
        {
            var found = await Finder.FindAsync(SearchBox.Text);
            if (round == _round) SearchBox.ItemsSource = found;
        }
        catch (Exception ex) { App.Log($"search: {ex}"); }
    }

    private async void Search_QuerySubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args)
    {
        try
        {
            var found = args.ChosenSuggestion as Found ?? (args.QueryText.Trim().Length == 0 ? null : (await Finder.FindAsync(args.QueryText)).FirstOrDefault());
            if (found == null) return;
            _round++;
            SearchBox.Text = "";
            SearchBox.IsSuggestionListOpen = false;
            found.Go();
        }
        catch (Exception ex) { App.Log($"search: {ex}"); }
    }
}
