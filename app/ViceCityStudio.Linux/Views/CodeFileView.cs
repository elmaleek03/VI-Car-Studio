using System.Text;
using System.Xml;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using AvaloniaEdit;
using AvaloniaEdit.Highlighting;
using GTA6TechStudio.Services;

namespace GTA6TechStudio.Views;

/// <summary>XML and plain text of a game file, in a code editor.</summary>
public sealed class CodeFileView : UserControl, IFileView
{
    public GameFile File { get; }
    public bool Changed { get; private set; }
    public event Action? StateChanged;

    private readonly TextEditor _code = new() { ShowLineNumbers = true, FontFamily = "Cascadia Code,JetBrains Mono,DejaVu Sans Mono,monospace", FontSize = 13 };
    private readonly TextBox _find = new() { Watermark = "Find", Width = 200 }, _put = new() { Watermark = "Replace with", Width = 200 };
    private readonly TextBlock _found = Ui.Text(size: 12, muted: true);
    private readonly bool _xml;
    private string? _revision;

    public CodeFileView(GameFile file)
    {
        File = file;
        var type = System.IO.Path.GetExtension(file.Entry).ToLowerInvariant();
        _xml = file.Form == ".xml" || type is ".xml" or ".meta";
        _code.SyntaxHighlighting = _xml ? Dark("XML") : type == ".json" ? Dark("Json") : null;
        _code.Document.UndoStack.PropertyChanged += (_, _) => State();
        _find.TextChanged += (_, _) => { if (string.IsNullOrEmpty(_find.Text)) _found.Text = ""; else Seek(false, _code.SelectionStart); };
        _find.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; Seek(e.KeyModifiers == KeyModifiers.Shift, After(e.KeyModifiers == KeyModifiers.Shift)); } };
        Content = Ui.Rows("Auto,*", Ui.Wrap(_find, Ui.Button("Previous", () => { Seek(true, After(true)); }), Ui.Button("Next", () => { Seek(false, After(false)); }), _put, Ui.Button("Replace", ReplaceOne),
            Ui.Button("Replace all", () => { _found.Text = $"{ReplaceAll(_find.Text ?? "", _put.Text ?? ""):N0} replaced"; }), _found).With(w => w.Margin = new Thickness(0, 10, 0, 0)), _code);
    }

    /// <summary>The colours of a language for a dark page; the editor's own are for a light one.</summary>
    private static IHighlightingDefinition? Dark(string language)
    {
        var d = HighlightingManager.Instance.GetDefinition(language);
        if (d == null) return null;
        foreach (var c in d.NamedHighlightingColors.Where(c => !c.IsFrozen))
            c.Foreground = new SimpleHighlightingBrush(Color.Parse(c.Name switch
            {
                "Comment" => "#7FA36B", "XmlTag" or "FieldName" => "#F5A08C", "AttributeName" => "#9CC9F0", "AttributeValue" or "String" => "#D9B77E", "Number" or "Bool" or "Null" => "#B5CEA8", _ => "#B4B4B4"
            }));
        return d;
    }

    public async Task LoadAsync()
    {
        var mine = File.In(EditMod.Folder);
        _revision = GameFile.Revision(mine);
        _code.Document.Text = await System.IO.File.ReadAllTextAsync(System.IO.File.Exists(mine) ? mine : File.Stock);
        _code.Document.UndoStack.ClearAll();
        _code.Document.UndoStack.MarkAsOriginalFile();
        State();
    }

    private void State()
    {
        Changed = !_code.Document.UndoStack.IsOriginalFile;
        StateChanged?.Invoke();
    }

    public string Text { get => _code.Document.Text; set => _code.Document.Text = value; }

    public async Task SaveAsync()
    {
        var text = Text;
        if (_xml && Check(text) is { } bad) throw new ToolException(bad);
        var at = File.In(EditMod.Folder);
        GameFile.CheckRevision(at, _revision);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(at)!);
        await System.IO.File.WriteAllTextAsync(at, text, new UTF8Encoding(false));
        _revision = GameFile.Revision(at);
        // typed on while it was written: that isn't saved
        if (Text == text) _code.Document.UndoStack.MarkAsOriginalFile();
        State();
    }

    /// <summary>What is wrong with the XML, after going to the place. Null when it is well formed.</summary>
    private string? Check(string text)
    {
        try
        {
            using var r = XmlReader.Create(new StringReader(text), new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, ConformanceLevel = ConformanceLevel.Document });
            while (r.Read()) { }
            return null;
        }
        catch (XmlException ex)
        {
            int line = Math.Clamp(ex.LineNumber, 1, _code.Document.LineCount);
            _code.CaretOffset = _code.Document.GetLineByNumber(line).Offset;
            _code.ScrollToLine(line);
            return ex.Message;
        }
    }

    public void Undo() => _code.Undo();
    public void Redo() => _code.Redo();
    public bool CanUndo => _code.CanUndo;
    public bool CanRedo => _code.CanRedo;

    public void Find() { _find.Focus(); _find.SelectAll(); }

    private int After(bool back) => back ? _code.SelectionStart : _code.SelectionStart + _code.SelectionLength;

    /// <summary>Looks for the words from a position on (or back from it), around the end of the text.</summary>
    private bool Seek(bool back, int from)
    {
        var what = _find.Text ?? "";
        if (what.Length == 0) return false;
        var text = Text;
        int at = back ? text[..from].LastIndexOf(what, StringComparison.OrdinalIgnoreCase) : text.IndexOf(what, from, StringComparison.OrdinalIgnoreCase);
        if (at < 0) at = back ? text.LastIndexOf(what, StringComparison.OrdinalIgnoreCase) : text.IndexOf(what, StringComparison.OrdinalIgnoreCase);
        if (at < 0) { _found.Text = "Not found"; return false; }
        _code.Select(at, what.Length);
        var place = _code.Document.GetLocation(at);
        _code.ScrollTo(place.Line, place.Column);
        _found.Text = $"Line {place.Line:N0}";
        return true;
    }

    private void ReplaceOne()
    {
        if (_find.Text is { Length: > 0 } what && _code.SelectedText.Equals(what, StringComparison.OrdinalIgnoreCase)) _code.Document.Replace(_code.SelectionStart, _code.SelectionLength, _put.Text ?? "");
        Seek(false, After(false));
    }

    public int ReplaceAll(string what, string by)
    {
        if (what.Length == 0) return 0;
        var text = Text;
        var made = new StringBuilder();
        int n = 0, from = 0;
        for (int at; (at = text.IndexOf(what, from, StringComparison.OrdinalIgnoreCase)) >= 0; from = at + what.Length, n++) made.Append(text, from, at - from).Append(by);
        // one step to undo
        if (n > 0) Text = made.Append(text, from, text.Length - from).ToString();
        return n;
    }
}
