using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using CommunityToolkit.Mvvm.ComponentModel;
using GTA6TechStudio.Services;

namespace GTA6TechStudio.Views;

/// <summary>One text of the game: its label and the words shown for it.</summary>
public sealed class TextRow : ObservableObject
{
    private string _words = "";
    public string Label { get; init; } = "";
    /// <summary>the game's own words</summary>
    public string Stock { get; init; } = "";
    public string Words { get => _words; set { if (SetProperty(ref _words, value)) { OnPropertyChanged(nameof(Line)); OnPropertyChanged(nameof(Changed)); } } }
    public string Line => Words.ReplaceLineEndings(" ");
    public bool Changed => Words != Stock;
}

/// <summary>A text table of the game: search it, change the words.</summary>
public sealed class TableFileView : UserControl, IFileView
{
    public GameFile File { get; }
    public bool Changed { get; private set; }
    public event Action? StateChanged;

    private List<TextRow> _rows = new();
    private TextRow? _row;
    private bool _filling;
    private string? _revision;
    private readonly Stack<(TextRow Row, string Was)> _undo = new(), _redo = new();
    private readonly TextBox _search = new() { Watermark = "Search words or labels", Width = 300 }, _words = new() { AcceptsReturn = true, TextWrapping = Avalonia.Media.TextWrapping.Wrap, Height = 110 };
    private readonly CheckBox _changedOnly = new() { Content = "Only changed" };
    private readonly TextBlock _count = Ui.Text(size: 12, muted: true), _label = Ui.Text(size: 12, muted: true);
    private readonly ListBox _list;
    private readonly Button _reset;
    private readonly Border _pane;

    public TableFileView(GameFile file)
    {
        File = file;
        _list = Ui.List<TextRow>(r =>
        {
            var dot = Ui.Text("●", 10).With(t => { t.Foreground = Ui.Accent; t.Bind(IsVisibleProperty, new Binding(nameof(TextRow.Changed))); });
            return Ui.Columns("18,260,*", dot, Ui.Text(r.Label, 12, muted: true, wrap: false), Ui.Text(size: 13, wrap: false).With(t => t.Bind(TextBlock.TextProperty, new Binding(nameof(TextRow.Line)))));
        });
        _list.SelectionChanged += (_, _) => { _row = _list.SelectedItem as TextRow; Show(); };
        _search.TextChanged += (_, _) => Filter();
        _changedOnly.IsCheckedChanged += (_, _) => Filter();
        _words.TextChanged += (_, _) => { if (_row != null && !_filling) { Set(_row, (_words.Text ?? "").ReplaceLineEndings("\n")); _reset!.IsEnabled = _row.Changed; } };
        _reset = Ui.Button("The game's own words", () => { if (_row != null) { Set(_row, _row.Stock); Show(); } });
        _pane = Ui.Card(Ui.Column(8, Ui.Columns("*,Auto", _label, _reset), _words)).With(p => { p.IsVisible = false; p.Margin = new Thickness(0, 10, 0, 0); });
        Content = Ui.Rows("Auto,*,Auto", Ui.Row(_search, _changedOnly, _count).With(r => r.Margin = new Thickness(0, 10)), _list, _pane);
    }

    public async Task LoadAsync()
    {
        var stock = await GameFiles.ReadTableAsync(File.Stock);
        var mine = File.In(EditMod.Folder);
        _revision = GameFile.Revision(mine);
        var edits = System.IO.File.Exists(mine) ? await GameFiles.ReadTableAsync(mine) : new();
        _rows = stock.Select(t => new TextRow { Label = t.Key, Stock = t.Value, Words = edits.GetValueOrDefault(t.Key, t.Value) }).ToList();
        Filter();
    }

    private void Filter()
    {
        var words = (_search.Text ?? "").Trim();
        var rows = _rows.Where(r => (_changedOnly.IsChecked != true || r.Changed) && (words.Length == 0 || r.Words.Contains(words, StringComparison.CurrentCultureIgnoreCase) || r.Label.Contains(words, StringComparison.OrdinalIgnoreCase))).ToList();
        _list.ItemsSource = rows;
        _count.Text = $"{rows.Count:N0} of {_rows.Count:N0}";
    }

    private void Show()
    {
        _pane.IsVisible = _row != null;
        if (_row == null) return;
        _filling = true;
        _words.Text = _row.Words;
        _label.Text = _row.Label;
        _reset.IsEnabled = _row.Changed;
        _filling = false;
    }

    private void Set(TextRow row, string words)
    {
        if (row.Words == words) return;
        // typing on in one text is one step back
        if (_undo.Count == 0 || _undo.Peek().Row != row || _redo.Count > 0) _undo.Push((row, row.Words));
        _redo.Clear();
        row.Words = words;
        Changed = true;
        StateChanged?.Invoke();
    }

    /// <summary>Changes one text, found by its label.</summary>
    public bool Set(string label, string words)
    {
        if (_rows.FirstOrDefault(r => r.Label.Equals(label, StringComparison.OrdinalIgnoreCase)) is not { } row) return false;
        Set(row, words);
        _list.SelectedItem = row;
        Show();
        return true;
    }

    internal IReadOnlyList<TextRow> Texts => _rows;

    public async Task SaveAsync()
    {
        var changed = _rows.Where(r => r.Changed).Select(r => KeyValuePair.Create(r.Label, r.Words)).ToList();
        var path = File.In(EditMod.Folder);
        GameFile.CheckRevision(path, _revision);
        if (changed.Count == 0) EditMod.Revert(File);
        else await GameFiles.WriteTableAsync(path, changed);
        _revision = GameFile.Revision(path);
        // typed on while it was written: that isn't saved
        Changed = !changed.SequenceEqual(_rows.Where(r => r.Changed).Select(r => KeyValuePair.Create(r.Label, r.Words)));
        StateChanged?.Invoke();
    }

    private void Step(Stack<(TextRow Row, string Was)> from, Stack<(TextRow Row, string Was)> to)
    {
        if (!from.TryPop(out var s)) return;
        to.Push((s.Row, s.Row.Words));
        s.Row.Words = s.Was;
        Changed = true;
        if (_list.ItemsSource is List<TextRow> rows && rows.Contains(s.Row)) { _list.SelectedItem = s.Row; _list.ScrollIntoView(s.Row); }
        Show();
        StateChanged?.Invoke();
    }

    public void Undo() => Step(_undo, _redo);
    public void Redo() => Step(_redo, _undo);
    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;
    public void Find() { _search.Focus(); _search.SelectAll(); }
}
