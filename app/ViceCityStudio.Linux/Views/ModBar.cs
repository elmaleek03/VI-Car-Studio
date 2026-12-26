using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using GTA6TechStudio.Services;

namespace GTA6TechStudio.Views;

/// <summary>The mod an editor saves into: its name, save, install, export.</summary>
public sealed class ModBar : UserControl
{
    private readonly TextBox _name = new() { Width = 200 };
    private readonly Button _save, _install, _export, _exportDll, _new;
    private readonly Bar _result = new();
    private readonly TextBlock _doing = Ui.Text(size: 12, muted: true, wrap: false);
    private readonly ProgressBar _work = new() { IsIndeterminate = true, IsVisible = false, Height = 3 };
    private readonly Func<Task> _saveAll;
    private bool _busy, _unsaved;
    /// <summary>The mod that was open when the bar said what it says.</summary>
    private string? _about;

    public ModBar(Type owner, string page, Func<Task> save, Func<Task> reload)
    {
        _saveAll = save;
        EditMod.Open[owner] = () => Unsaved ? $"{EditMod.Name}: {page}" : null;
        EditMod.Register(owner, async () => { if (!Unsaved) return false; await save(); return true; }, reload);
        _new = Ui.Button("New", async () => { if (!_busy && await OpenAsync(EditMod.FreeName())) Say(Severity.Success, "New, empty mod"); });
        _save = Ui.Button("Save", () => SaveAsync());
        _install = Ui.Button("Install", InstallAsync, accent: true);
        _export = Ui.Button("Export for PengVIn…", () => ExportAsync(".so"));
        ToolTip.SetTip(_export, "Makes one .so file of this mod to share: it loads on its own in PengVIn, without Vice City Studio.");
        _exportDll = Ui.Button("Export for VODKA…", () => ExportAsync(".dll"));
        ToolTip.SetTip(_exportDll, "Makes one .dll file of this mod to share: it loads on its own in VODKA on Windows, and in its relatives with a mods folder, without Vice City Studio.");
        _name.LostFocus += async (_, _) => await TakeNameAsync();
        _name.KeyDown += async (_, e) => { if (e.Key == Key.Enter) await TakeNameAsync(); };
        ToolTip.SetTip(_name, "A new name makes a copy of this mod. The name of another mod opens that one.");
        Content = Ui.Column(8, Ui.Columns("Auto,*", Ui.Row(Ui.Text("Mod", muted: true), _name, _new, _save, _install, _export, _exportDll), _doing.With(d => d.Margin = new Thickness(12, 0))), _work, _result);
        EditMod.Changed += () => Ui.Post(Refresh);
        Refresh();
    }

    /// <summary>Whether something on the page isn't saved yet.</summary>
    public bool Unsaved { get => _unsaved; set { _unsaved = value; Buttons(); } }

    internal string Said => $"{_result.Title} {_result.Message}".Trim();

    public void Say(Severity severity, string title, string message = "")
    {
        _about = EditMod.Name;
        _result.Show(severity, title, message);
    }

    private void Refresh()
    {
        if (!_name.IsKeyboardFocusWithin) _name.Text = EditMod.Name;
        if (_about != EditMod.Name) _result.IsVisible = false;
        Buttons();
    }

    private void Buttons()
    {
        _save.IsEnabled = _unsaved && !_busy;
        _exportDll.IsEnabled = _export.IsEnabled = _install.IsEnabled = !_busy && (_unsaved || EditMod.HasContent);
        _new.IsEnabled = _name.IsEnabled = !_busy;
    }

    private void Busy(string? text)
    {
        _busy = _work.IsVisible = text != null;
        _doing.Text = text ?? "";
        Buttons();
    }

    /// <summary>A new name takes along what the mod holds; the name of another mod opens that one.</summary>
    internal async Task<bool> TakeNameAsync(string? typed = null)
    {
        var name = ModInstaller.NameOf((typed ?? _name.Text ?? "").Trim());
        var old = EditMod.Name;
        if (_busy || EditMod.Busy) { _name.Text = old; return false; }
        if (name == old || !ModInstaller.IsValidName(name)) { _name.Text = old; return true; }
        if (EditMod.Exists(name))
        {
            if (!await OpenAsync(name)) return false;
            Say(Severity.Info, $"Opened \"{name}\"");
            return true;
        }
        Busy("Copying…");
        try { if (await EditMod.CopyToAsync(name)) Say(Severity.Info, $"Copied from \"{old}\""); return true; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ToolException) { Say(Severity.Error, "Not copied", ex.Message); return false; }
        finally { _name.Text = EditMod.Name; Busy(null); }
    }

    /// <summary>Opens the mod a converted car is in; false when it can't be now.</summary>
    internal async Task<bool> SwitchToAsync(string name)
    {
        if (name.Equals(EditMod.Name, StringComparison.OrdinalIgnoreCase)) return true;
        // another page may still be saving the mod that is open
        for (int i = 0; i < 1200 && (_busy || EditMod.Busy); i++) await Task.Delay(100);
        if (_busy || EditMod.Busy || !await OpenAsync(name)) return false;
        Say(Severity.Info, $"Opened \"{name}\"");
        return true;
    }

    private async Task<bool> OpenAsync(string name)
    {
        Busy("Opening…");
        try { await EditMod.OpenAsync(name); return true; }
        catch (Exception ex)
        {
            App.Log($"open mod {name}: {ex}");
            Say(Severity.Error, "Not opened", ex.Message);
            return false;
        }
        finally { _name.Text = EditMod.Name; Busy(null); }
    }

    public async Task<bool> SaveAsync(bool allEditors = false)
    {
        if (_busy || !await TakeNameAsync()) return false;
        _result.IsVisible = false;
        Busy("Saving…");
        try
        {
            string? wrong = null;
            await EditMod.RunAsync(async () =>
            {
                if (allEditors) await EditMod.SaveEditorsAsync(); else await _saveAll();
                if (EditMod.HasContent) wrong = await ModInstaller.PackageAsync(EditMod.Folder, EditMod.Name);
            });
            if (wrong != null) { Say(Severity.Error, "The game would not take this", Short(wrong)); return false; }
            EditMod.Raise();
            Say(Severity.Success, "Saved");
            return true;
        }
        catch (Exception ex)
        {
            App.Log($"save {EditMod.Name}: {ex}");
            Say(Severity.Error, "Not saved", ex.Message);
            return false;
        }
        finally { Busy(null); }
    }

    internal async Task InstallAsync()
    {
        if (!await SaveAsync(allEditors: true)) return;
        if (!EditMod.HasContent) { Say(Severity.Info, "Nothing is changed yet"); return; }
        _result.IsVisible = false;
        Busy("Installing…");
        try
        {
            string? wrong = null;
            await EditMod.RunAsync(async () => { wrong = await ModInstaller.InstallAsync(EditMod.Folder, line => Ui.Post(() => { if (_busy) _doing.Text = line; })); });
            if (wrong != null) Say(Severity.Error, "Not installed", Short(wrong));
            else if (PengVin.SwitchedOff) Say(Severity.Warning, "Installed, but the mod loader is switched off", "Turn on Vice City Studio on PengVIn's Mods page.");
            else Say(Severity.Success, "Installed", "Start the game in PengVIn to see it.");
        }
        catch (Exception ex)
        {
            App.Log($"install {EditMod.Name}: {ex}");
            Say(Severity.Error, "Not installed", ex.Message);
        }
        finally { Busy(null); }
    }

    /// <summary>Packs the mod for people without Vice City Studio; asks where to, unless <paramref name="to"/> says it.</summary>
    /// <param name="kind">.so for PengVIn, .dll for VODKA</param>
    internal async Task ExportAsync(string kind, string? to = null)
    {
        if (!await SaveAsync(allEditors: true)) return;
        if (!EditMod.HasContent) { Say(Severity.Info, "Nothing is changed yet"); return; }
        if ((to ?? await Ui.SaveAsAsync(ModExport.IdOf(EditMod.Name) + kind, kind[1..])) is not { } file) return;
        _result.IsVisible = false;
        Busy("Exporting…");
        try
        {
            string? wrong = null;
            await EditMod.RunAsync(async () => { wrong = await ModExport.WriteAsync(EditMod.Folder, file, line => Ui.Post(() => { if (_busy) _doing.Text = line; })); });
            if (wrong != null) Say(Severity.Error, "Not exported", Short(wrong));
            else Say(Severity.Success, "Exported", ModExport.HowTo(file));
        }
        catch (Exception ex)
        {
            App.Log($"export {EditMod.Name}: {ex}");
            Say(Severity.Error, "Not exported", ex.Message);
        }
        finally { Busy(null); }
    }

    /// <summary>The lines of a tool's output that say what is wrong.</summary>
    private static string Short(string said)
    {
        App.Log(said);
        var lines = said.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
        var bad = lines.Where(l => l.Contains("error", StringComparison.OrdinalIgnoreCase) || l.Contains("problem", StringComparison.OrdinalIgnoreCase)).ToList();
        return string.Join("\n", (bad.Count > 0 ? bad : lines).Take(4));
    }
}
