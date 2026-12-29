using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using GTA6TechStudio.Services;

namespace GTA6TechStudio.Views;

/// <summary>Looks for a new version when asked to, and downloads and installs it.</summary>
internal static class UpdateView
{
    private static string? _made;
    private static bool _open;

    /// <summary>The unpacked new version that takes this one's place when the app closes; null: there is none.</summary>
    public static string? Ready => _made;

    public static async Task CheckAsync()
    {
        if (_open) return;
        _open = true;
        try
        {
            if (_made == null) _made = await App.MainWindow.OverlayAsync<string>(Make);
            if (_made != null) App.MainWindow.Close();   // asks first when something isn't saved
        }
        finally { _open = false; }
    }

    private static Control Make(Action<string?> done)
    {
        var stop = new CancellationTokenSource();
        var title = Ui.Text("Check for updates", 18, bold: true);
        var text = Ui.Text("Looking for a newer version…");
        var bar = new ProgressBar { IsIndeterminate = true, Maximum = 1 };
        var notes = new SelectableTextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 13, Opacity = 0.85 };
        var scroll = new ScrollViewer { Content = notes, MaxHeight = 320, IsVisible = false };
        Release? found = null;
        bool page = false;
        var close = Ui.Button("Cancel", () => { stop.Cancel(); done(null); });
        Button go = null!;
        go = Ui.Button("Download and install", async () =>
        {
            if (page) { Updates.Open(Updates.ReleasesPage); done(null); return; }
            go.IsVisible = scroll.IsVisible = false;
            (bar.IsVisible, bar.IsIndeterminate, bar.Value) = (true, false, 0);
            close.Content = "Cancel";
            try
            {
                var file = await Updates.DownloadAsync(found!, new Progress<double>(p => { bar.Value = p; text.Text = $"Downloading… {p:P0}"; }), stop.Token);
                stop.Token.ThrowIfCancellationRequested();
                // from here on it is a matter of seconds
                (close.IsEnabled, bar.IsIndeterminate) = (false, true);
                await Task.Yield();
                text.Text = "Unpacking… VICS closes and opens again.";
                done(await Task.Run(() => Updates.Unpack(file)));
            }
            catch (Exception ex) { Failed("Can't install the update", ex); }
        }, accent: true);
        go.IsVisible = false;

        void Tell(string head, string more)
        {
            (title.Text, text.Text, bar.IsVisible, close.Content, close.IsEnabled) = (head, more, false, "Close", true);
        }
        void Page(string label) => (page, go.Content, go.IsVisible) = (true, label, true);
        void Failed(string head, Exception ex)
        {
            if (stop.IsCancellationRequested) return;
            App.Log($"update: {ex}");
            scroll.IsVisible = false;
            Tell(head, ex is HttpRequestException or OperationCanceledException or TimeoutException ? "GitHub can't be reached. Check your connection and try again." : ex.Message);
            Page("Open the download page");
        }
        async Task LookAsync()
        {
            try
            {
                var r = await Updates.LatestAsync(stop.Token);
                if (r.Version <= Updates.Current) { Tell("You have the newest version", $"Version {Updates.Current}."); return; }
                found = r;
                notes.Text = Updates.Plain(r.Notes);
                scroll.IsVisible = notes.Text.Length > 0;
                var cant = Updates.Hindrance();
                Tell($"Version {r.Version} is out", $"You have {Updates.Current}. " + (cant ?? $"The download is {r.Size / 1048576} MB. VICS closes to install it and opens again."));
                if (cant != null) Page("Open the download page");
                else { go.IsVisible = true; close.Content = "Not now"; }
            }
            catch (Exception ex) { Failed("Can't look for updates", ex); }
        }

        var all = Ui.Column(14, title, text, bar, scroll, Ui.Row(go, close).With(b => b.HorizontalAlignment = HorizontalAlignment.Right)).With(c => c.Width = 520);
        all.DetachedFromVisualTree += (_, _) => stop.Cancel();   // Escape
        _ = LookAsync();
        return all;
    }
}
