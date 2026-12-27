using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;

namespace GTA6TechStudio;

public enum Severity { Info, Success, Warning, Error }

/// <summary>The few controls the pages are built of.</summary>
public static class Ui
{
    public static readonly IBrush Accent = Brush.Parse("#F58268");

    public static TextBlock Text(string text = "", double size = 14, bool bold = false, bool muted = false, bool wrap = true)
    {
        var t = new TextBlock { Text = text, FontSize = size, TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap, VerticalAlignment = VerticalAlignment.Center };
        if (!wrap) t.TextTrimming = TextTrimming.CharacterEllipsis;
        if (bold) t.FontWeight = FontWeight.SemiBold;
        if (muted) t.Classes.Add("muted");
        return t;
    }

    public static TextBlock Title(string text) => Text(text, 28, bold: true);

    public static Button Button(string text, Func<Task> click, bool accent = false)
    {
        var b = new Button { Content = text };
        if (accent) b.Classes.Add("accent");
        b.Click += async (_, _) => await Try(text, click);
        return b;
    }

    public static Button Button(string text, Action click, bool accent = false) => Button(text, () => { click(); return Task.CompletedTask; }, accent);

    /// <summary>Runs what a click starts. An error is shown and logged: nothing else would catch it.</summary>
    public static async Task Try(string what, Func<Task> work)
    {
        try { await work(); }
        catch (Exception ex)
        {
            App.Log($"{what}: {ex}");
            await App.ShowMessageAsync(what, ex.Message);
        }
    }

    public static StackPanel Row(params Control[] items) => Stack(Orientation.Horizontal, 8, items);
    public static StackPanel Column(double spacing, params Control[] items) => Stack(Orientation.Vertical, spacing, items);

    private static StackPanel Stack(Orientation way, double spacing, Control[] items)
    {
        var p = new StackPanel { Orientation = way, Spacing = spacing };
        p.Children.AddRange(items);
        return p;
    }

    /// <summary>Buttons that go on in the next line when there is no room.</summary>
    public static WrapPanel Wrap(params Control[] items)
    {
        var p = new WrapPanel();
        foreach (var i in items) { i.Margin = new Thickness(0, 0, 8, 8); p.Children.Add(i); }
        return p;
    }

    public static Border Card(Control child) => new() { Child = child, Classes = { "card" } };

    /// <summary>Rows over each other: "Auto,*" and so on, one for each item.</summary>
    public static Grid Rows(string rows, params Control[] items)
    {
        var g = new Grid { RowDefinitions = RowDefinitions.Parse(rows) };
        for (int i = 0; i < items.Length; i++) { Grid.SetRow(items[i], i); g.Children.Add(items[i]); }
        return g;
    }

    public static Grid Columns(string columns, params Control[] items)
    {
        var g = new Grid { ColumnDefinitions = ColumnDefinitions.Parse(columns) };
        for (int i = 0; i < items.Length; i++) { Grid.SetColumn(items[i], i); g.Children.Add(items[i]); }
        return g;
    }

    public static T With<T>(this T control, Action<T> set) where T : Control { set(control); return control; }

    public static ListBox List<T>(Func<T, Control> row, string kind = "plain") where T : class
    {
        var list = new ListBox { ItemTemplate = new FuncDataTemplate<T>((item, _) => item == null ? new Panel() : row(item)) };
        list.Classes.Add(kind);
        return list;
    }

    public static Control Icon(string name, double size = 18, IBrush? brush = null) => new Viewbox
    {
        Width = size, Height = size,
        Child = new Canvas
        {
            Width = 24, Height = 24,
            Children = { new Avalonia.Controls.Shapes.Path { Data = Geometry.Parse(Icons[name]), Stroke = brush ?? Brushes.White, StrokeThickness = 1.7, StrokeLineCap = PenLineCap.Round, StrokeJoin = PenLineJoin.Round } }
        }
    };

    private static readonly Dictionary<string, string> Icons = new()
    {
        ["home"] = "M3,11 L12,3 L21,11 M5,9.5 V21 H10 V15 H14 V21 H19 V9.5",
        ["archive"] = "M3,6 A1,1 0 0 1 4,5 H9 L11,7.5 H20 A1,1 0 0 1 21,8.5 V18 A1,1 0 0 1 20,19 H4 A1,1 0 0 1 3,18 Z M15,7.5 V11 M15,13 V15",
        ["folder"] = "M3,6 A1,1 0 0 1 4,5 H9 L11,7.5 H20 A1,1 0 0 1 21,8.5 V18 A1,1 0 0 1 20,19 H4 A1,1 0 0 1 3,18 Z",
        ["edit"] = "M9,4 C6,4 7.5,9.5 6.5,11 Q6,12 4.5,12 Q6,12 6.5,13 C7.5,14.5 6,20 9,20 M15,4 C18,4 16.5,9.5 17.5,11 Q18,12 19.5,12 Q18,12 17.5,13 C16.5,14.5 18,20 15,20",
        ["mods"] = "M12,3 L20.5,7.5 V16.5 L12,21 L3.5,16.5 V7.5 Z M3.5,7.5 L12,12 L20.5,7.5 M12,12 V21",
        ["setup"] = "M4,7 H13 M17,7 H20 M15,5 A2,2 0 1 1 15,9 A2,2 0 1 1 15,5 M4,17 H7 M11,17 H20 M9,15 A2,2 0 1 1 9,19 A2,2 0 1 1 9,15",
        ["file"] = "M6,3 H14 L19,8 V20 A1,1 0 0 1 18,21 H6 A1,1 0 0 1 5,20 V4 A1,1 0 0 1 6,3 Z M14,3 V8 H19",
        ["model"] = "M12,3 L20.5,7.5 V16.5 L12,21 L3.5,16.5 V7.5 Z M3.5,7.5 L12,12 L20.5,7.5 M12,12 V21",
        ["car"] = "M4,16 V12.5 L6,7 H18 L20,12.5 V16 Z M4,12.5 H20 M6,16 V18.5 M18,16 V18.5 M7,14.3 H8 M16,14.3 H17",
        ["search"] = "M10.5,4 A6.5,6.5 0 1 1 10.5,17 A6.5,6.5 0 1 1 10.5,4 M15.2,15.2 L20,20",
        ["tool"] = "M20,7 A5,5 0 0 1 13.5,12 L7,19.5 A1.8,1.8 0 0 1 4.5,17 L12,10.5 A5,5 0 0 1 17,4 L14.5,6.5 L17.5,9.5 Z",
        ["picture"] = "M4,5 H20 V19 H4 Z M4,16 L9,11 L13,15 L16,12.5 L20,16 M15.5,8 A1,1 0 1 1 15.5,10 A1,1 0 1 1 15.5,8",
        ["eye"] = "M2,12 C5,7 8.5,5 12,5 C15.5,5 19,7 22,12 C19,17 15.5,19 12,19 C8.5,19 5,17 2,12 Z M12,9 A3,3 0 1 1 12,15 A3,3 0 1 1 12,9",
        ["parts"] = "M4,4 H11 V11 H4 Z M13,13 H20 V20 H13 Z M16.5,3.5 V10.5 M13,7 H20 M4,16.5 H11",
        ["brush"] = "M20,4 L11,13 M9,12 A3.5,3.5 0 0 1 12,15 C12,19 8,20.5 4,20 C6,18.5 5,12 9,12 Z M20,4 C17,4.5 12,8.5 10,11.8 M20,4 C19.5,7 15.5,12 12.2,14",
        ["gauge"] = "M4.5,18.5 A9.5,9.5 0 1 1 19.5,18.5 M12,13 L16.5,8.5 M12,3.5 V6 M2.8,12.5 H5 M19,12.5 H21.2",
        ["words"] = "M5,6 H19 M5,10.5 H19 M5,15 H15 M5,19.5 H11",
    };

    // ---- pickers ----

    public static async Task<string?> PickFolderAsync(string title)
    {
        var found = await App.MainWindow.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = title });
        return found.Count == 0 ? null : found[0].TryGetLocalPath();
    }

    public static async Task<string?> PickPictureAsync()
    {
        var type = new FilePickerFileType("Pictures") { Patterns = Services.Pictures.Types.Select(t => "*" + t).ToList() };
        var found = await App.MainWindow.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = "Choose a picture", FileTypeFilter = new[] { type } });
        return found.Count == 0 ? null : found[0].TryGetLocalPath();
    }

    public static async Task<string?> PickModelAsync(string title)
    {
        var found = await App.MainWindow.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = title, FileTypeFilter = new[] { new FilePickerFileType("glTF binary (.glb)") { Patterns = new[] { "*.glb", "*.GLB" } } } });
        return found.Count == 0 ? null : found[0].TryGetLocalPath();
    }

    public static async Task<string?> SaveAsAsync(string name, string extension)
    {
        var to = await App.MainWindow.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions { SuggestedFileName = name, DefaultExtension = extension });
        return to?.TryGetLocalPath();
    }

    public static async Task OpenFolderAsync(string folder)
    {
        Directory.CreateDirectory(folder);
        if (!await App.MainWindow.Launcher.LaunchDirectoryInfoAsync(new DirectoryInfo(folder))) await App.ShowMessageAsync("Folder", folder);
    }

    public static void Post(Action work) => Dispatcher.UIThread.Post(work);
}

/// <summary>A line that says how something stands or went.</summary>
public sealed class Bar : Border
{
    private readonly TextBlock _title = Ui.Text(bold: true), _message = Ui.Text(muted: true);
    private readonly Border _mark = new() { Width = 4, CornerRadius = new CornerRadius(2) };

    public Bar(params Control[] actions)
    {
        Classes.Add("card");
        Padding = new Thickness(12, 10);
        var buttons = Ui.Row(actions);
        buttons.VerticalAlignment = VerticalAlignment.Center;
        Child = Ui.Columns("Auto,*,Auto", _mark, Ui.Column(2, _title, _message).With(c => { c.Margin = new Thickness(12, 0); c.VerticalAlignment = VerticalAlignment.Center; }), buttons);
        IsVisible = false;
    }

    public string Title => _title.Text ?? "";
    public string Message => _message.Text ?? "";

    public void Show(Severity severity, string title, string message = "")
    {
        _mark.Background = Brush.Parse(severity switch { Severity.Success => "#6CCB5F", Severity.Warning => "#FCE100", Severity.Error => "#FF7A7A", _ => "#7AB8FF" });
        (_title.Text, _message.Text) = (title, message);
        _message.IsVisible = message.Length > 0;
        IsVisible = true;
    }
}

/// <summary>A page of the window.</summary>
public abstract class PageBase : UserControl
{
    /// <summary>Called each time the page comes into view.</summary>
    public virtual Task ShownAsync() => Task.CompletedTask;
    /// <summary>What of it closing the window would lose, or null.</summary>
    public virtual string? Unsaved => null;
}
