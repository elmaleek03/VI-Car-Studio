using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using GTA6TechStudio.Services;

namespace GTA6TechStudio;

/// <summary>The app as the shared services know it: the same names as in the Windows app's App.</summary>
public sealed class App : Application
{
    public static MainWindow MainWindow { get; private set; } = null!;
    public static AppSettings Settings { get; private set; } = new();

    public static string LogPath => Path.Combine(AppSettings.DataFolder, "app.log");
    private static readonly object LogLock = new();

    /// <summary>Appends a time-stamped line to the diagnostic log; never throws.</summary>
    public static void Log(string message)
    {
        try
        {
            Directory.CreateDirectory(AppSettings.DataFolder);
            lock (LogLock) File.AppendAllText(LogPath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {message}{Environment.NewLine}");
        }
        catch { }
    }

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        Dispatcher.UIThread.UnhandledException += (_, e) =>
        {
            Log($"UI error: {e.Exception}");
            e.Handled = true;
            _ = ShowMessageAsync("Something went wrong", $"{e.Exception.Message}\n\nDetails are in {LogPath}");
        };
        Settings = AppSettings.Load();
        // the only port there is on Linux
        Settings.Host = RuntimeHost.PengVIn;
        // the tools read the names that came with the app
        var names = Path.Combine(AppContext.BaseDirectory, "data", "names.txt");
        if (Environment.GetEnvironmentVariable("VICERPF_NAMES") == null && File.Exists(names)) Environment.SetEnvironmentVariable("VICERPF_NAMES", names);
        if (Settings.GameFolder.Length == 0 && GameDetection.FindInstall() is { } found)
        {
            Settings.GameFolder = found;
            Settings.Save();
        }
        Vicerpf.RefreshLoader();
        MainWindow = new MainWindow();
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.MainWindow = MainWindow;
            desktop.Exit += (_, _) =>
            {
                if (Views.UpdateView.Ready is not { } made) return;
                try { Updates.Finish(made); } catch (Exception ex) { Log($"update: {ex}"); }
            };
            // the script that put this version in place waits for its window (Updating.cs)
            var args = desktop.Args ?? Array.Empty<string>();
            MainWindow.Opened += (_, _) =>
            {
                if (args is ["--updated", { } started]) try { File.WriteAllText(started, ""); } catch (Exception ex) { Log($"update: {ex}"); }
                if (args is ["--update-failed"]) _ = ShowMessageAsync("The update didn't work", $"You still have version {Updates.Current}. What happened is in {Path.Combine(AppSettings.DataFolder, "updates", "update.log")}");
            };
        }
        base.OnFrameworkInitializationCompleted();
    }

    /// <summary>What closing the window now would lose; null: nothing.</summary>
    internal static (string Title, string Text)? Closing()
    {
        if (Vicerpf.Installing) return ("A mod is being installed", "Closing now leaves the install unfinished.");
        var open = EditMod.Open.Values.Select(o => o()).OfType<string>().Concat(MainWindow.Unsaved()).ToList();
        return open.Count == 0 ? null : ("Close without saving?", $"These changes are not saved:\n{string.Join("\n", open)}");
    }

    public static Task ShowMessageAsync(string title, string message) => MainWindow.AskAsync(title, message, null, false);

    public static Task<bool> ConfirmAsync(string title, string message, string primary, bool careful = false) => MainWindow.AskAsync(title, message, primary, careful);
}

/// <summary>What the shared services use of WinUI's DispatcherQueue.</summary>
public sealed class UiQueue
{
    public bool HasThreadAccess => Dispatcher.UIThread.CheckAccess();
    public bool TryEnqueue(Action work) { Dispatcher.UIThread.Post(work); return true; }
}
