using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using GTA6TechStudio.Models;
using GTA6TechStudio.Services;

namespace GTA6TechStudio.Views;

public sealed record ArchiveFileRow(string Id, ulong Size);

/// <summary>A row of the entry list: a folder inside the archive (with its full path), or an entry.</summary>
public sealed record EntryRow(string Name, string Type, string Size, string Icon, string? FolderPath, ArchiveItem? Item);

/// <summary>Looks into the game's archives, and takes files out of them.</summary>
public sealed class ArchiveBrowserPage : PageBase
{
    // listings of archives already read, kept while the app runs
    private readonly Dictionary<string, List<ArchiveItem>> _listings = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>The archive (or one in it) being shown, and the folder inside it, by their full paths.</summary>
    private string? _archive, _folder;
    /// <summary>The game folder the list is of.</summary>
    private string? _listed;
    private CancellationTokenSource? _cancel;

    private readonly ListBox _archives, _entries;
    private readonly TextBox _filter = new() { Watermark = "Search this archive", Width = 260 };
    private readonly TextBlock _path = Ui.Text(wrap: false), _status = Ui.Text(size: 12, muted: true), _empty = Ui.Text("Choose an archive", muted: true);
    private readonly ProgressBar _busy = new() { IsIndeterminate = true, IsVisible = false, Height = 3 };
    private readonly Button _up, _edit, _view, _convert, _extract, _copy;

    public ArchiveBrowserPage()
    {
        _archives = Ui.List<ArchiveFileRow>(a => Ui.Columns("*,Auto", Ui.Text(a.Id, 13, wrap: false), Ui.Text(ArchiveItem.FormatSize(a.Size), 12, muted: true)));
        _archives.SelectionChanged += async (_, _) => { if (_archives.SelectedItem is ArchiveFileRow a) { _filter.Text = ""; await Ui.Try("Could not open the archive", () => OpenArchiveAsync(a.Id)); } };
        _entries = Ui.List<EntryRow>(r => Ui.Columns("30,*,170,90", Ui.Icon(r.Icon, 16), Ui.Text(r.Name, 13, wrap: false), Ui.Text(r.Type, 12, muted: true), Ui.Text(r.Size, 12, muted: true)));
        _entries.SelectionChanged += (_, _) => Selection();
        _entries.DoubleTapped += async (_, _) => await Ui.Try("Could not open this", OpenSelectedAsync);
        _entries.KeyDown += async (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; await Ui.Try("Could not open this", OpenSelectedAsync); } };
        _filter.TextChanged += (_, _) => { if (_folder != null) ShowFolder(_folder); };
        _up = Ui.Button("Up", UpAsync);
        _edit = Ui.Button("Edit", () => Selected?.Item is { } i ? EditAsync(i) : Task.CompletedTask, accent: true);
        _view = Ui.Button("View in 3D", () => Selected?.Item is { } i ? ViewAsync(i) : Task.CompletedTask);
        _convert = Ui.Button("Convert…", () => TakeOutAsync("Converting", "Converted", "Conversion failed", (p, f) => Vicerpf.ConvertAsync(p, f)));
        _extract = Ui.Button("Extract…", () => TakeOutAsync("Extracting", "Extracted", "Extraction failed", (p, f) => Vicerpf.ExtractAsync(p, f)));
        _copy = Ui.Button("Copy path", async () => { if ((Selected?.Item?.Path ?? Selected?.FolderPath) is { } p && TopLevel.GetTopLevel(this)?.Clipboard is { } c) await c.SetTextAsync(p); });
        ToolTip.SetTip(_convert, "Models to glTF, textures to PNG, data to XML, sounds to Ogg");
        _empty.HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center;
        var bar = Ui.Columns("Auto,*,Auto", _up, _path.With(p => p.Margin = new Thickness(12, 0)), _filter);
        var right = Ui.Rows("Auto,Auto,Auto,*,Auto", bar, Ui.Wrap(_edit, _view, _convert, _extract, _copy).With(w => w.Margin = new Thickness(0, 10, 0, 2)), _busy, new Panel { Children = { _entries, _empty } }, _status.With(s => s.Margin = new Thickness(4, 8, 0, 0)));
        Content = Ui.Rows("Auto,*", Ui.Title("Archive Browser").With(t => t.Margin = new Thickness(0, 0, 0, 14)),
            Ui.Columns("300,16,*", Ui.Card(_archives).With(c => c.Padding = new Thickness(6)), new Panel(), right)).With(g => g.Margin = new Thickness(28, 22));
        Selection();
    }

    private EntryRow? Selected => _entries.SelectedItem as EntryRow;
    internal IReadOnlyList<EntryRow> Entries => _entries.ItemsSource as IReadOnlyList<EntryRow> ?? Array.Empty<EntryRow>();
    internal void Search(string words) => _filter.Text = words;

    public override async Task ShownAsync()
    {
        if (_listed == App.Settings.GameFolder) return;
        if (!App.Settings.GameFolderValid) { _status.Text = "Set up the game first (Game Setup)."; return; }
        _listings.Clear();
        (_archive, _folder, _entries.ItemsSource) = (null, null, null);
        var node = await Backend.ArchivesAsync();
        var rows = (node["archives"] as JsonArray ?? new()).Select(a => new ArchiveFileRow(a!["id"]!.GetValue<string>(), a["size"]?.GetValue<ulong>() ?? 0)).ToList();
        _archives.ItemsSource = rows;
        _listed = App.Settings.GameFolder;
        _status.Text = $"{rows.Count} archives in {_listed}";
    }

    internal async Task OpenArchiveAsync(string path)
    {
        _cancel?.Cancel();
        var cancel = _cancel = new CancellationTokenSource();
        if (!_listings.ContainsKey(path))
        {
            _busy.IsVisible = true;
            _status.Text = $"Reading {path}…";
            try { _listings[path] = await Vicerpf.ListAsync(path, false, cancel.Token); }
            catch (OperationCanceledException) { return; }
            finally { if (_cancel == cancel) _busy.IsVisible = false; }
        }
        // another one was chosen meanwhile
        if (cancel.IsCancellationRequested) return;
        _archive = path;
        ShowFolder(path);
    }

    private static EntryRow RowOf(ArchiveItem i) => new(i.FileName, i.TypeName, i.SizeText, i.IsArchive ? "archive" : i.IsModel ? "model" : i.IsTexture ? "picture" : "file", null, i);

    private void ShowFolder(string folder)
    {
        if (_archive == null || !_listings.TryGetValue(_archive, out var items)) return;
        _folder = folder;
        var words = _filter.Text?.Trim() ?? "";
        List<EntryRow> rows;
        // a search is of the whole archive
        if (words.Length > 0) rows = items.Where(i => i.Path.Contains(words, StringComparison.OrdinalIgnoreCase)).Take(20000).Select(RowOf).ToList();
        else
        {
            var inside = folder + "/";
            rows = items.Where(i => i.Path.StartsWith(inside, StringComparison.OrdinalIgnoreCase)).Select(i => i.Path[inside.Length..]).Where(r => r.Contains('/'))
                .Select(r => r[..r.IndexOf('/')]).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase)
                .Select(f => new EntryRow(f, "Folder", "", "folder", inside + f, null)).ToList();
            rows.AddRange(items.Where(i => i.Folder.Equals(folder, StringComparison.OrdinalIgnoreCase)).OrderBy(i => i.IsArchive ? 0 : 1).ThenBy(i => i.TypeName).ThenBy(i => i.FileName).Select(RowOf));
        }
        _entries.ItemsSource = rows;
        if (rows.Count > 0) _entries.ScrollIntoView(0);
        _empty.IsVisible = rows.Count == 0;
        _empty.Text = words.Length > 0 ? "Nothing matches" : "Nothing in here";
        _path.Text = folder.Replace("/", "  ›  ");
        int unnamed = items.Count(i => i.Name == null);
        _status.Text = $"{items.Count:N0} entries in {_archive}" + (unnamed > 0 ? $" ({unnamed:N0} without a name)" : "");
        Selection();
    }

    private void Selection()
    {
        var item = Selected?.Item;
        _edit.IsEnabled = item != null && GameFiles.CanEdit(item.Path);
        _view.IsEnabled = item is { IsModel: true };
        _convert.IsEnabled = item is { IsArchive: false };
        _extract.IsEnabled = item != null;
        _copy.IsEnabled = Selected != null;
        _up.IsEnabled = _folder?.Contains('/') == true;
        if (item != null) _status.Text = $"{item.Path}  ·  {item.SizeText} ({ArchiveItem.FormatSize(item.Stored)} stored)  ·  hash {item.Hash}" + (item.Encrypted ? "  ·  encrypted" : "");
    }

    private async Task OpenSelectedAsync()
    {
        if (Selected is not { } row) return;
        if (row.FolderPath != null) ShowFolder(row.FolderPath);
        else if (row.Item is { IsArchive: true } inner) { _filter.Text = ""; await OpenArchiveAsync(inner.Path); }
        else if (row.Item is { } item && GameFiles.CanEdit(item.Path)) await EditAsync(item);
        else if (row.Item is { IsModel: true } model) await ViewAsync(model);
    }

    private static Task ViewAsync(ArchiveItem item) => ((ViewerPage)App.MainWindow.Navigate("3D Viewer")).OpenEntryAsync(item.Path.Replace('\\', '/'));

    private static Task EditAsync(ArchiveItem item) => ((FileEditorPage)App.MainWindow.Navigate("File Editor")).OpenAsync(item.Path.Replace('\\', '/'));

    private async Task UpAsync()
    {
        if (_folder?.Contains('/') != true) return;
        var parent = _folder[.._folder.LastIndexOf('/')];
        _filter.Text = "";
        if (_archive != null && _folder.Length > _archive.Length) { ShowFolder(parent); return; }
        // out of this archive: into the one that holds it, at the folder it is in
        var parts = parent.Split('/');
        for (int n = parts.Length; n > 0; n--)
        {
            var archive = string.Join('/', parts.Take(n));
            if (!archive.EndsWith(".rpf", StringComparison.OrdinalIgnoreCase)) continue;
            await OpenArchiveAsync(archive);
            if (_archive == archive && parent.Length > archive.Length) ShowFolder(parent);
            return;
        }
    }

    private async Task TakeOutAsync(string doing, string done, string failed, Func<string, string, Task<ToolResult>> work)
    {
        if (Selected?.Item is not { } item || await Ui.PickFolderAsync("Where to put it") is not { } folder) return;
        _busy.IsVisible = true;
        _status.Text = $"{doing} {item.FileName}…";
        ToolResult result;
        try { result = await work(item.Path, folder); }
        finally { _busy.IsVisible = false; Selection(); }
        await App.ShowMessageAsync(result.Ok ? done : failed, string.IsNullOrWhiteSpace(result.Combined) ? folder : result.Combined);
    }
}
