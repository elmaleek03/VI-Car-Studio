using System.Numerics;
using GTA6TechStudio.Services;

namespace GTA6TechStudio;

// the parts the game's tuning shops fit, and a converted car's own upgrades
public sealed partial class PartsDesk
{
    /// <summary>What each slot has on in the view: an option's model, or an upgrade that is in none.</summary>
    private readonly Dictionary<uint, string> _worn = new();
    private uint? _slot;
    private readonly HashSet<string> _fitted = new(), _covered = new();   // the models that are on, and the car's bones that aren't drawn for them
    private readonly HashSet<string> _replaced = new();   // the kinds of the car's own parts that aren't drawn for an upgrade beside the car
    private readonly HashSet<string> _unread = new();   // shapes that could not be read
    /// <summary>A converted car's upgrades that are in none of the game's options.</summary>
    private const uint SpareSlot = 1;
    private const string OwnSet = "car.";

    /// <summary>The one picked.</summary>
    public string? Upgrade { get; private set; }
    public IReadOnlyCollection<string> Worn => _worn.Values;

    public CarOption? OptionOf(string? model) => model == null ? null : Bench.Options.FirstOrDefault(o => o.Has(model));

    /// <summary>The option or upgrade a part is in.</summary>
    private string? KeyOf(PartState p) => OptionOf(p.Option)?.Key ?? p.Option;

    public List<PartState> In(string? key)
    {
        if (key == null) return new();
        var option = OptionOf(key);
        return Project.Parts.Where(p => p.Option != null && (p.Option == key || option?.Has(p.Option) == true)).ToList();
    }

    /// <summary>Works out what is on and which of the car's parts that hides.</summary>
    private void Dress()
    {
        _fitted.Clear();
        _covered.Clear();
        _replaced.Clear();
        // an upgrade that went into an option, or back
        foreach (var gone in _worn.Where(w => OptionOf(w.Value) == null && In(w.Value).Count == 0).Select(w => w.Key).ToList()) _worn.Remove(gone);
        if (Upgrade != null && OptionOf(Upgrade) == null && In(Upgrade).Count == 0) Upgrade = null;
        foreach (var key in _worn.Values)
        {
            if (OptionOf(key) is { } option) foreach (var m in option.Models) _fitted.Add(m.Name);
            else
            {
                // beside the car: no option of the game that could only hide whole bones
                _fitted.Add(key);
                _replaced.UnionWith(Project.TakesOf(key) ?? Array.Empty<string>());
            }
            _covered.UnionWith(HiddenFor(key));
        }
    }

    /// <summary>The car's bones that aren't drawn while this is fitted. Those the game can't name are 0x….</summary>
    public IReadOnlyList<string> HiddenFor(string key)
    {
        if (OptionOf(key) is not { } option) return Project.TakesOf(key) is { } kinds ? Project.BonesOf(kinds) : Array.Empty<string>();
        return Project.HidesOf(option) ?? option.Models.SelectMany(m => m.Hides).Distinct().Select(BoneName).ToList();
    }

    private Dictionary<uint, string>? _boneNames;

    private string BoneName(uint bone)
    {
        _boneNames ??= Bench.Scene.Bones.Concat(Project.Parts.Where(p => p.OnCar).Select(p => p.Bone)).Distinct().GroupBy(Vehicles.Joaat).ToDictionary(g => g.Key, g => g.First());
        return _boneNames.GetValueOrDefault(bone) ?? $"0x{bone:X8}";
    }

    /// <summary>Why a part of the car isn't drawn, or null.</summary>
    public string? CoveredBy(PartState p) => p.OnCar && !p.Hidden && _covered.Contains(p.Bone) ? NameOfWorn(_worn.Values.First(k => HiddenFor(k).Contains(p.Bone))) : null;

    /// <summary>Reads the models that are on and haven't been drawn yet. Tells what could not be read; null: there was nothing to read.</summary>
    public async Task<IReadOnlyList<string>?> ReadFittedAsync()
    {
        var todo = Project.Parts.Where(p => p.Option != null && _fitted.Contains(p.Option) && !p.Hidden && Bench.ShapeOf(p) == null && !_unread.Contains(CarBench.ShapeKey(p))).ToList();
        if (todo.Count == 0) return null;
        var wrong = new List<string>();
        foreach (var (p, ex) in await Bench.ReadAsync(todo))
        {
            App.Log($"upgrades: {p.Label}: {ex}");
            _unread.Add(CarBench.ShapeKey(p));
            wrong.Add($"{p.Label}: {ex.Message}");
        }
        return wrong;
    }

    // ---- the list ----

    public List<(string Name, List<UpgradeRow> Rows)> UpgradeGroups(string text, string? only)
    {
        text = text.Trim();
        var groups = new List<(string, List<UpgradeRow>)>();
        void Add(string name, uint slot, IEnumerable<(string? Key, string Name)> rows)
        {
            if (only is not (null or AllUpgrades) && only != name) return;
            var made = rows.Select(r => RowOf(slot, r.Key, r.Name)).Where(r => text.Length == 0 || $"{name} {r.Name} {r.Detail} {r.Key}".Contains(text, StringComparison.OrdinalIgnoreCase)).ToList();
            if (made.Any(r => r.Key != null)) groups.Add((name, made));
        }
        foreach (var slot in Bench.Options.GroupBy(o => o.Slot))
            Add(CarOptions.SlotOf(slot.Key).Name, slot.Key, slot.Select(o => ((string?)o.Key, o.Label)).Prepend((null, "On the car")));
        var spares = SparesNow();
        if (spares.Count > 0) Add(Spares, SpareSlot, spares.Select(s => ((string?)s.Key, s.Name)).Prepend((null, "None")));
        return groups;
    }

    /// <summary>A converted car's upgrades that found no place in an option.</summary>
    public List<(string Key, string Name)> SparesNow() => Project.Parts.Where(p => p.IsSpare).Select(p => p.Option!).Distinct().Select(s => (s, NameOfWorn(s))).ToList();

    private UpgradeRow RowOf(uint slot, string? key, string name)
    {
        bool worn = key != null ? _worn.GetValueOrDefault(slot) == key : !_worn.ContainsKey(slot);
        var detail = key == null ? "" : slot == SpareSlot ? "Not in the game yet" : Holds(key);
        return new(slot, key, name, worn && key != null ? detail.Length > 0 ? $"Fitted  ·  {detail}" : "Fitted" : detail, worn, key != null && slot != SpareSlot && In(key).Any(p => p.IsChanged));
    }

    /// <summary>What an option has in it, in words: "" for the game's own.</summary>
    public string Holds(string key)
    {
        var all = In(key).Where(p => !p.Hidden).ToList();
        if (all.Count == 0) return "Empty";
        var added = all.Where(p => !p.IsStock).Select(p => p.Set != null ? SetName(p.Set) : p.Label).Distinct().ToList();
        if (added.Count == 0) return all.Any(p => p.IsChanged) ? "Changed" : "";
        return string.Join(", ", added.Take(2)) + (added.Count > 2 ? $" and {added.Count - 2} more" : "");
    }

    /// <summary>The name of a converted car's upgrade, or of the part a set was on it.</summary>
    private string SetName(string set)
    {
        if (set.StartsWith(OwnSet)) return $"{(Project.Upgrades.Any(u => u.Original && u.Takes.Contains(set[OwnSet.Length..])) ? "The mod's" : "The car's own")} {CarOptions.KindName(set[OwnSet.Length..]).ToLowerInvariant()}";
        return Project.Upgrades.FirstOrDefault(u => u.N.ToString() == set) is { } upgrade ? CarOptions.NameOf(upgrade) : set;
    }

    public string NameOfWorn(string key) => OptionOf(key)?.Label ?? SetName(key.StartsWith(PartState.Spare) ? key[PartState.Spare.Length..] : key);

    /// <summary>Fits an option, or an upgrade, to the car in the view, and picks it; with null the slot is as the car has it.</summary>
    public void Wear(uint slot, string? key)
    {
        (_slot, Upgrade) = (slot, key);
        _unread.Clear();
        if (key == null) _worn.Remove(slot);
        else
        {
            // another that stands in for the same part comes off
            var kinds = KindsOf(slot, key);
            foreach (var other in _worn.Where(w => w.Key != slot && KindsOf(w.Key, w.Value).Intersect(kinds).Any()).Select(w => w.Key).ToList()) _worn.Remove(other);
            _worn[slot] = key;
        }
        Selection.Clear();
        Selection.AddRange(In(key).Where(p => !p.Hidden).Select(p => p.Id));
        Project.Seal();
        Tell();
    }

    private IReadOnlyCollection<string> KindsOf(uint slot, string key) => Project.TakesOf(key) ?? (CarOptions.SlotOf(slot).Kind is { } kind ? new[] { kind } : Array.Empty<string>());

    // ---- changing what is in one ----

    private IReadOnlyList<string>? OwnHides(CarOption option) => Project.Parts.First(p => p.IsStock && p.Option == option.Key).Hides;
    public bool HidesChosen => OptionOf(Upgrade) is { } option && OwnHides(option) != null;

    /// <summary>The bones that aren't drawn while the picked option is fitted; null: as the app picks them.</summary>
    public void SetHides(IReadOnlyList<string>? bones)
    {
        if (OptionOf(Upgrade) is not { } option) return;
        Change(new[] { Project.Parts.First(p => p.IsStock && p.Option == option.Key).Id }, p => p with { Hides = bones }, $"hides {option.Key}");
    }

    /// <summary>Where a new part of an option goes: what is in it now, the game's own, or what it stands for on the car.</summary>
    private async Task<(Vector3 Min, Vector3 Max)?> PlaceInAsync(CarOption option)
    {
        var now = In(option.Key).Where(p => !p.Hidden && Bench.ShapeOf(p) != null).ToList();
        if (now.Count > 0) return BoxOf(now);
        if (Project.IsConverted && CarOptions.SlotOf(option.Slot).Kind is { } kind
            && Project.Parts.Where(p => p.OnCar && p.Unit == kind && !p.Hidden && Bench.ShapeOf(p) != null).ToList() is { Count: > 0 } there) return BoxOf(there);
        var own = In(option.Key).Where(p => p.IsStock).ToList();
        foreach (var (p, ex) in await Bench.ReadAsync(own)) App.Log($"upgrades: place of {option.Key}: {ex.Message}");
        return own.Any(p => Bench.ShapeOf(p) != null) ? BoxOf(own) : null;
    }

    /// <summary>Whether a file's model lies where the part it goes for does, at about its size: it was made for this car, and stays where it is.</summary>
    private static bool Fits(Shape shape, (Vector3 Min, Vector3 Max) box)
    {
        var (size, to) = ((shape.Max - shape.Min).Length(), (box.Max - box.Min).Length());
        return size > to * 0.5f && size < to * 2 && Vector3.Distance((shape.Min + shape.Max) / 2, (box.Min + box.Max) / 2) < to * 0.25f;
    }

    /// <summary>What the picker of vehicles' parts looks for first.</summary>
    public string? Wanted() => Tab != PartTab.Upgrades ? Primary?.Bone : OptionOf(Upgrade) is not { } option ? null : CarOptions.SlotOf(option.Slot) is var slot && slot == CarOptions.Other ? option.Key : slot.Name.ToLowerInvariant();

    /// <summary>Gives an upgrade that is in no option the place of one.</summary>
    public void PutInto(string spare, CarOption option)
    {
        Project.Fit(spare, option);
        Saved = false;
        Wear(option.Slot, option.Key);
    }

    public bool CanSwap => Upgrade is { } key && In(key).Any(p => !p.Hidden) && Project.TakesOf(key) != null;

    /// <summary>Puts the picked upgrade on the car for good; what it replaces becomes the upgrade.</summary>
    public void Swap()
    {
        if (Upgrade is not { } key) return;
        Project.Swap(key, Bench.BodyBone());
        // the car has it on now: seen without what went into the option
        _worn.Remove(_slot!.Value);
        Upgrade = null;
        Selection.Clear();
        Edited();
    }

    public bool CanResetUpgrade => Upgrade is { } key && In(key).Any(p => OptionOf(key) != null ? p.IsChanged : !p.Pose.IsNone);

    private void ResetUpgrade()
    {
        if (Upgrade is not { } key) return;
        if (OptionOf(key) is { } option) Project.Restock(option);
        else Project.Change(In(key).Select(p => p.Id).ToList(), p => p with { Pose = PartPose.None });
        Saved = false;
        Wear(_slot!.Value, key);
    }
}
