namespace GTA6TechStudio.Services;

// Several parts combined into one. Each keeps its model, finish and place, so nothing of them is lost and they can be taken apart again;
// for everything the editor does they are one part, and in the game they are on one bone. One of them leads: the part goes by its name and its pose.
public sealed partial class PartProject
{
    private static bool CanJoin(PartState? p) => p is { OnCar: true, Hidden: false };

    /// <summary>The parts that are one with this one, itself too, the leading one last.</summary>
    public IReadOnlyList<PartState> Together(PartState p)
    {
        if (p.Joined == null || !p.OnCar) return new[] { p };
        var all = Parts.Where(x => x.Joined == p.Joined && x.OnCar).ToList();
        var lead = all.Find(x => x.JoinedFrom == null) ?? all[0];
        return all.Where(x => x.Id != lead.Id).Append(lead).ToList();
    }

    public PartState LeadOf(PartState p) => Together(p)[^1];

    public bool IsJoined(PartState p) => Together(p).Count > 1;

    /// <summary>How many parts these are, a combined one counted once.</summary>
    public int Units(IEnumerable<PartState> parts) => parts.Select(p => LeadOf(p).Id).Distinct().Count();

    /// <summary>What the list shows: a combined part once, and no piece of the game's that is in one.</summary>
    public IEnumerable<PartState> Leads(IEnumerable<PartState> parts)
    {
        var inside = Parts.Where(p => p.Twin).SelectMany(p => p.Replaces).ToHashSet();
        return parts.Where(p => !(p is { IsStock: true, OnCar: true, Hidden: true } && inside.Contains(p.Bone))).Select(LeadOf).DistinctBy(p => p.Id);
    }

    public string NameOf(PartState p)
    {
        var all = Together(p);
        var lead = all[^1];
        return all.Count == 1 || lead.Was != null ? lead.Label : all.Count == 2 ? $"{lead.Label} + {all[0].Label}" : $"{lead.Label} + {all.Count - 1} more";
    }

    /// <summary>Takes all of a combined part into a selection that has some of it. The last one's leading part comes last.</summary>
    public void Complete(List<int> selection)
    {
        if (!selection.Any(id => this[id]?.Joined != null)) return;
        var units = selection.Select(id => this[id]).OfType<PartState>().Select(p => Together(p).Select(x => x.Id).ToList()).Reverse().DistinctBy(u => u[^1]).Reverse().ToList();
        selection.Clear();
        selection.AddRange(units.SelectMany(u => u));
    }

    /// <summary>Makes one part of several, where they are. It hangs where the leading one does: the body, else a piece of the game's, else the first.</summary>
    /// <param name="hanging">what is on a piece of the game's and comes along with it (a door's window)</param>
    /// <param name="asAdded">a piece of the game's as an added part: it leaves its own bone</param>
    /// <returns>the leading part, or 0 when there are not two parts to combine</returns>
    public int Join(IEnumerable<int> ids, Func<PartState, IEnumerable<int>> hanging, Func<PartState, PartState> asAdded)
    {
        var picked = ids.Select(id => this[id]).Where(CanJoin).OfType<PartState>().DistinctBy(p => p.Id).ToList();
        if (Units(picked) < 2) return 0;
        var on = picked.Where(p => p.IsStock).ToDictionary(p => p.Id, p => hanging(p).ToHashSet());
        var stock = picked.Where(p => p.IsStock).ToList();
        // the body never goes with a door that opens
        var lead = new[] { "bodyshell", "chassis", "body" }.Select(b => stock.Find(p => p.Bone == b)).FirstOrDefault(p => p != null)
            ?? stock.Find(p => !on.Any(o => o.Key != p.Id && o.Value.Contains(p.Id))) ?? stock.FirstOrDefault() ?? LeadOf(picked[0]);
        var all = picked.Concat(on.Where(o => o.Key != lead.Id).SelectMany(o => o.Value).Select(id => this[id]).OfType<PartState>().SelectMany(Together))
            .Where(CanJoin).Select(p => p.Id).Where(id => id != lead.Id).ToHashSet();
        int number = Parts.Max(p => p.Joined ?? 0) + 1;
        Set(Parts.SelectMany(p =>
        {
            if (p.Id == lead.Id) return new[] { p with { Joined = number, JoinedFrom = null } };
            if (!all.Contains(p.Id)) return new[] { p };
            var one = p.IsStock ? asAdded(p) with { Id = _nextId++, Twin = true, Replaces = new[] { p.Bone } } : p;
            // what is made to look like the piece it hangs on keeps that look
            if (one is { Finish: null, Source.FromGame: false } && one.Bone != lead.Bone) one = one with { Finish = one.Bone };
            one = one with { Joined = number, JoinedFrom = one.JoinedFrom ?? one.Bone, Bone = lead.Bone };
            return p.IsStock ? new[] { p with { Hidden = true, Joined = null, JoinedFrom = null }, one } : new[] { one };
        }).ToArray(), "");
        return lead.Id;
    }

    /// <summary>Makes the parts of a combined one parts of their own again, where they are now and each on the bone it was on.</summary>
    /// <returns>those parts</returns>
    public List<int> TakeApart(int id)
    {
        if (this[id] is not { } of || !IsJoined(of)) return new();
        var all = Together(of).ToDictionary(p => p.Id);
        // the game's own pieces are themselves again, unless they were given another finish
        var back = all.Values.Where(p => p is { Twin: true, Finish: null }).ToDictionary(p => p.Replaces[0]);
        var ids = new List<int>();
        Set(Parts.SelectMany(p =>
        {
            if (p is { IsStock: true, OnCar: true } && back.TryGetValue(p.Bone, out var twin))
            {
                ids.Add(p.Id);
                return new[] { p with { Hidden = twin.Hidden, Pose = twin.Pose } };
            }
            if (!all.ContainsKey(p.Id)) return new[] { p };
            if (p is { Twin: true, Finish: null }) return Array.Empty<PartState>();
            ids.Add(p.Id);
            var bone = p.JoinedFrom ?? p.Bone;
            return new[] { Alone(p) with { Bone = bone, Finish = p.Finish == p.JoinedFrom ? null : p.Finish } };
        }).ToArray(), "");
        return ids;
    }

    private static PartState Alone(PartState p) => p with { Joined = null, JoinedFrom = null, Twin = false };

    /// <summary>Adds copies of parts in one step. Those of a combined part are combined too.</summary>
    /// <returns>the new parts</returns>
    public List<int> AddCopies(IReadOnlyList<PartState> parts)
    {
        int next = Parts.Max(p => p.Joined ?? 0) + 1;
        var numbers = parts.Where(p => p.Joined != null).Select(p => p.Joined!.Value).Distinct().ToDictionary(n => n, _ => next++);
        var add = parts.Select(p => p with { Id = _nextId++, Twin = false, Replaces = Array.Empty<string>(), Joined = p.Joined is { } n ? numbers[n] : null }).ToList();
        Set(Parts.Concat(add).ToArray(), "");
        return add.Select(p => p.Id).ToList();
    }
}
