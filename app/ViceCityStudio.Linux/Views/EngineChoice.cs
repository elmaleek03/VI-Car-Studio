using System.Text.RegularExpressions;
using Avalonia.Controls;
using Avalonia.Layout;
using GTA6TechStudio.Services;

namespace GTA6TechStudio.Views;

/// <summary>Picks an engine of the user's Forza Horizon 6, of a sound mod's or of the game's own sounds.</summary>
public sealed partial class EngineChoice
{
    private sealed record Kind(string? Code, string Title) { public override string ToString() => Title; }
    private sealed record Pack(string Title, EnginePack Of) { public override string ToString() => Title; }

    private readonly PickBox _source = new("Sounds"), _kind = new("Kind"), _engine = new("Engine"), _exhaust = new("Exhaust");
    private readonly CheckBox _onCar = new() { Content = "Put it on the car", IsChecked = true };
    private readonly TextBlock _hint = Ui.Text(muted: true);
    private readonly EngineSound? _now;
    private readonly string? _zip;
    private readonly bool _both = Forza.HasModdedSounds;
    private Button? _ok;
    private ForzaEngine _found = new();
    private List<Kind> _kinds = new();
    private List<Pack> _engines = new(), _exhausts = new();
    /// <summary>What the car itself is heard with in Forza.</summary>
    private EngineSound? _own;
    private string? _ownPops;
    private bool _vanilla;
    private int _asked;

    /// <param name="folder">the converted car's mod, to put it on; null when there is none</param>
    public EngineChoice(string? folder)
    {
        _now = folder == null ? null : EngineSounds.Of(folder);
        _zip = folder == null ? null : EngineSounds.CarOf(folder);
        if (folder == null) (_onCar.IsVisible, _onCar.IsChecked) = (false, false);
        _vanilla = !_both || _now?.Vanilla == true;
        _source.IsVisible = _both;
        _source.Fill(new[] { "Your sound mod's", "The game's own" }, _vanilla ? 1 : 0);
        _source.Picked += () => { if (_vanilla != (_source.At == 1)) { _vanilla = _source.At == 1; _ = ReadAsync(); } };
        _kind.Picked += KindPicked;
        _engine.Picked += EnginePicked;
    }

    /// <summary>The backfire of the car itself, when that is what was picked.</summary>
    public string? Pops => KindNow is { Code: null } ? _ownPops : null;
    /// <summary>Whether it is for the car's mod as well.</summary>
    public bool OnCar => _onCar.IsChecked == true;

    private Kind? KindNow => _kinds.ElementAtOrDefault(_kind.At);
    private Pack? EngineNow => _engines.ElementAtOrDefault(_engine.At);
    private Pack? ExhaustNow => _exhausts.ElementAtOrDefault(_exhaust.At);

    // the car's own keeps its exhaust upgrades
    public EngineSound? Chosen => KindNow is { Code: null } ? _own : EngineNow?.Of is not { } engine ? null
        : _now is { Engine: { } had } now && Same(had, engine) && now.Exhaust is { } pipe && Same(pipe, ExhaustNow?.Of) ? now with { Vanilla = _vanilla }
        : new(engine.File, ExhaustNow?.Of.File, null, EngineSounds.IntakeOf(engine.File, _found.Packs), null, null, _vanilla);

    private static bool Same(string file, EnginePack? pack) => Path.GetFileNameWithoutExtension(file).Equals(pack?.Name, StringComparison.OrdinalIgnoreCase);

    public async Task<bool> AskAsync()
    {
        var asked = App.MainWindow.OverlayAsync<bool>(done =>
        {
            _ok = Ui.Button("Take it", () => done(true), accent: true);
            _ = ReadAsync();
            return Ui.Column(12, Ui.Text("An engine of Forza Horizon 6", 18, bold: true), _source, _kind, _engine, _exhaust, _onCar, _hint,
                Ui.Row(_ok, Ui.Button("Cancel", () => done(false))).With(r => r.HorizontalAlignment = HorizontalAlignment.Right)).With(c => c.Width = 420);
        });
        bool took = await asked;
        _asked++;
        return took;
    }

    private void Ready(bool ready) { if (_ok != null) _ok.IsEnabled = ready; }

    private async Task ReadAsync()
    {
        int asked = ++_asked;
        Ready(false);
        _hint.Text = "Reading Forza's engines…";
        try
        {
            var found = await EngineSounds.PacksAsync(_vanilla);
            var look = _zip == null ? null : await EngineSounds.LookAsync(_zip, _vanilla);
            var own = look?.Whole(_vanilla);
            if (asked != _asked) return;
            bool first = _kinds.Count == 0, wasOwn = KindNow is { Code: null };
            var had = EngineNow?.Of.Name ?? Path.GetFileNameWithoutExtension(_now?.Engine);
            (_found, _own, _ownPops) = (found, own, look?.Backfire);
            _hint.Text = found.Packs.Count == 0 ? "Forza Horizon 6 wasn't found on this computer." : "";
            _kinds = found.Packs.Where(p => p.Name.EndsWith("_Eng", StringComparison.OrdinalIgnoreCase)).Select(p => Code(p.Name)).Distinct().Select(c => new Kind(c, KindName(c))).OrderBy(k => k.Title, StringComparer.CurrentCultureIgnoreCase).ToList();
            if (own != null) _kinds.Insert(0, new(null, "This car's own in Forza"));
            _kind.Fill(_kinds, _kinds.Count == 0 ? -1 : own != null && (first || wasOwn) ? 0 : Math.Max(0, _kinds.FindIndex(k => had != null && k.Code == Code(had))));
            KindPicked();
            if (had != null && _engines.FindIndex(p => p.Of.Name.Equals(had, StringComparison.OrdinalIgnoreCase)) is >= 0 and var same) _engine.At = same;
        }
        catch (Exception ex)
        {
            App.Log($"Forza engines: {ex}");
            if (asked == _asked) _hint.Text = ex.Message;
        }
    }

    private void KindPicked()
    {
        _engine.IsVisible = _exhaust.IsVisible = KindNow is { Code: not null };
        if (KindNow is not { } kind) { Ready(false); return; }
        if (kind.Code == null) { Ready(true); return; }
        List<Pack> Of(string end) => _found.Packs.Where(p => p.Name.EndsWith(end, StringComparison.OrdinalIgnoreCase) && Code(p.Name) == kind.Code)
            .Select(p => new Pack(PackName(p.Name), p)).OrderBy(p => p.Title, StringComparer.CurrentCultureIgnoreCase).ToList();
        (_engines, _exhausts) = (Of("_Eng"), Of("_Exh"));
        _exhaust.Fill(_exhausts, _exhausts.Count > 0 ? 0 : -1);
        _engine.Fill(_engines, _engines.Count > 0 ? 0 : -1);
        EnginePicked();
    }

    private void EnginePicked()
    {
        Ready(EngineNow != null);
        if (EngineNow is not { } engine || _exhausts.Count == 0) return;
        if (_now is { Engine: { } had, Exhaust: { } pipe } && Same(had, engine.Of) && _exhausts.FindIndex(p => Same(pipe, p.Of)) is >= 0 and var own) { _exhaust.At = own; return; }
        // the exhaust most like it
        var words = engine.Of.Name[..^4].Split('_');
        _exhaust.At = _exhausts.IndexOf(_exhausts.MaxBy(p => p.Of.Name[..^4].Split('_').Zip(words).TakeWhile(w => w.First.Equals(w.Second, StringComparison.OrdinalIgnoreCase)).Count())!);
    }

    /// <summary><c>G_V6TTM_Asian_Sport_1_Eng</c>: V6TT, the cylinders and what feeds them. The last letter (classic, modern, vintage) isn't told apart.</summary>
    private static string Code(string name)
    {
        var word = name.Split('_').ElementAtOrDefault(1) ?? "";
        return word.Length > 2 ? word[..^1] : word;
    }

    [GeneratedRegex(@"^([A-Z]+)(\d+)([A-Z]*)$")]
    private static partial Regex Parts();

    private static string KindName(string code)
    {
        if (Parts().Match(code) is not { Success: true } m) return code;
        var (shape, n, feed) = (m.Groups[1].Value, m.Groups[2].Value, m.Groups[3].Value);
        var engine = shape switch { "E" => "Electric", "R" => $"Rotary, {n} rotors", "F" => $"Flat {n}", _ => $"{shape}{n}" };
        return engine + (feed.StartsWith("TT") ? ", twin turbo" : feed.StartsWith('T') ? ", turbo" : feed.StartsWith("SC") ? ", supercharged" : "");
    }

    /// <summary><c>G_V6TTM_Asian_Sport_1_Eng</c> as "Asian Sport 1 (modern)".</summary>
    private static string PackName(string name)
    {
        var words = name.Split('_');
        var age = words.ElementAtOrDefault(1)?.LastOrDefault() switch { 'M' => " (modern)", 'C' => " (classic)", 'V' => " (vintage)", _ => "" };
        return string.Join(" ", words.Skip(2).SkipLast(1)) + age;
    }
}
