using System.Numerics;

namespace GTA6TechStudio.Services;

public enum LampShapeKind { Round, Strip, Row }

/// <summary>A thing in a converted car's lamps that a light can shine from: a projector or bulb, a strip as thin as a line, or a row of LEDs.</summary>
/// <param name="Path">along its middle; one place of a round one. In the view's space, the car's front at -z</param>
/// <param name="Of">what it is made of: pieces (<see cref="LoosePieces"/>) of parts</param>
/// <param name="Lamp">the lamp whose shape it is part of now, or null</param>
public sealed record LampShape(LampShapeKind Kind, IReadOnlyList<Vector3> Path, float Length, float Width, IReadOnlyList<(int Part, int Piece)> Of, string? Lamp)
{
    /// <summary>The place half way along it, or of a round one.</summary>
    public Vector3 Middle => Along(0.5f);
    public bool IsLong => Kind != LampShapeKind.Round;
    public bool Front => Path[0].Z < 0;

    private Vector3 Along(float share)
    {
        float left = Walk(Path) * share;
        for (int i = 0; i + 1 < Path.Count; i++)
        {
            float step = Vector3.Distance(Path[i], Path[i + 1]);
            if (step >= left && step > 0) return Vector3.Lerp(Path[i], Path[i + 1], left / step);
            left -= step;
        }
        return Path[^1];
    }

    internal static float Walk(IReadOnlyList<Vector3> path) => Enumerable.Range(0, Math.Max(path.Count - 1, 0)).Sum(i => Vector3.Distance(path[i], path[i + 1]));

    public float DistanceTo(Vector3 at) => Vector3.Distance(at, Nearest(at));

    public Vector3 Nearest(Vector3 at)
    {
        var best = Path[0];
        for (int i = 0; i + 1 < Path.Count; i++)
        {
            var (a, d) = (Path[i], Path[i + 1] - Path[i]);
            var q = a + d * (d.LengthSquared() < 1e-12f ? 0 : Math.Clamp(Vector3.Dot(at - a, d) / d.LengthSquared(), 0, 1));
            if (Vector3.DistanceSquared(q, at) < Vector3.DistanceSquared(best, at)) best = q;
        }
        return best;
    }

    /// <summary>Its line, or the ring round it, to draw over the car.</summary>
    public IEnumerable<(Vector3 A, Vector3 B)> Lines()
    {
        const int steps = 28;
        if (IsLong) return Enumerable.Range(0, Path.Count - 1).Select(i => (Path[i], Path[i + 1]));
        Vector3 On(int i) => Path[0] + new Vector3(MathF.Cos(i * MathF.Tau / steps), MathF.Sin(i * MathF.Tau / steps), 0) * Width / 2;
        return Enumerable.Range(0, steps).Select(i => (On(i), On(i + 1)));
    }
}

/// <summary>
/// Finds the shapes in a converted car's lamps and draws a lamp that is moved near one to it. A maker's headlight is one part with the projector,
/// the strips and the housing in it: only their forms tell them apart.
/// </summary>
public static class LampShapes
{
    /// <summary>One loose piece: its corners (three a triangle) in the view's space.</summary>
    public sealed record Loose(int Part, int Piece, string? Lamp, IReadOnlyList<Vector3> Corners);

    /// <summary>A strip is that long at least and that wide at most (m), and as many times as long as wide. A sheet seen edge-on is none.</summary>
    private const float LeastStrip = 0.06f, WidestStrip = 0.045f, Slim = 4;
    private const float LeastSeen = 0.004f, LeastRound = 0.03f, WidestRound = 0.16f, WidestLed = 0.05f;
    private const int MostTriangles = 20_000;

    public static List<LampShape> Find(IEnumerable<Loose> pieces)
    {
        var (found, small) = (new List<LampShape>(), new List<(Loose Of, Vector3 Middle, float Size)>());
        foreach (var p in pieces)
        {
            if (p.Corners.Count < 6 || p.Corners.Count > 3 * MostTriangles) continue;
            var (min, max) = (p.Corners.Aggregate(Vector3.Min), p.Corners.Aggregate(Vector3.Max));
            var size = max - min;
            float most = MathF.Max(size.X, MathF.Max(size.Y, size.Z));
            var of = new[] { (p.Part, p.Piece) };
            if (Round(p.Corners, min, max) is { } ring && ring >= LeastRound) found.Add(new(LampShapeKind.Round, new[] { (min + max) / 2 }, ring, ring, of, p.Lamp));
            else if (most is >= 0.003f and <= WidestLed) small.Add((p, (min + max) / 2, most));
            else if (most >= LeastStrip / 1.8f && Strip(p.Corners) is { } strip) found.Add(new(LampShapeKind.Strip, strip.Path, strip.Length, strip.Width, of, p.Lamp));
        }
        found.AddRange(Rows(small));
        return Merge(found);
    }

    /// <summary>How wide a piece is that is a circle from ahead or behind, or null.</summary>
    private static float? Round(IReadOnlyList<Vector3> corners, Vector3 min, Vector3 max)
    {
        var (size, middle) = (max - min, (min + max) / 2);
        float wide = MathF.Max(size.X, size.Y), low = MathF.Min(size.X, size.Y);
        if (wide > WidestRound || low < wide / 1.3f || size.Z > 1.2f * wide) return null;
        // nothing in the corners of its box, and something all round
        var sides = new bool[8];
        foreach (var c in corners)
        {
            var (x, y) = ((c.X - middle.X) / size.X * 2, (c.Y - middle.Y) / size.Y * 2);
            float far = MathF.Sqrt(x * x + y * y);
            if (far > 1.15f) return null;
            if (far > 0.8f) sides[(int)((MathF.Atan2(y, x) / MathF.Tau + 1) * 8) % 8] = true;
        }
        return sides.All(s => s) ? (wide + low) / 2 : null;
    }

    /// <summary>The line through the middle of a piece that is long and thin, however it bends, or null.</summary>
    private static (List<Vector3> Path, float Length, float Width)? Strip(IReadOnlyList<Vector3> corners)
    {
        var number = new Dictionary<(int, int, int), int>();
        var at = new List<Vector3>();
        var idx = new int[corners.Count];
        for (int i = 0; i < idx.Length; i++)
        {
            var c = corners[i];
            var key = ((int)MathF.Round(c.X * 1e4f), (int)MathF.Round(c.Y * 1e4f), (int)MathF.Round(c.Z * 1e4f));
            if (!number.TryGetValue(key, out idx[i])) { number[key] = idx[i] = at.Count; at.Add(c); }
        }
        var beside = Enumerable.Range(0, at.Count).Select(_ => new List<int>()).ToArray();
        for (int i = 0; i < idx.Length; i++)
        {
            int a = idx[i], b = idx[i % 3 == 2 ? i - 2 : i + 1];
            if (a != b) { beside[a].Add(b); beside[b].Add(a); }
        }
        // from one end to the other along the piece itself: a hook's ends are near each other in the air
        float[] From(int start)
        {
            var far = Enumerable.Repeat(float.MaxValue, at.Count).ToArray();
            var next = new PriorityQueue<int, float>();
            far[start] = 0;
            next.Enqueue(start, 0);
            while (next.TryDequeue(out var v, out var d))
            {
                if (d > far[v]) continue;
                foreach (var n in beside[v])
                    if (d + Vector3.Distance(at[v], at[n]) is var to && to < far[n]) { far[n] = to; next.Enqueue(n, to); }
            }
            return far;
        }
        static int End(float[] far) => Enumerable.Range(0, far.Length).Where(i => far[i] < float.MaxValue).MaxBy(i => far[i]);
        var along = From(End(From(0)));
        float whole = along[End(along)];
        if (whole < LeastStrip) return null;

        int count = Math.Clamp((int)(whole / 0.015f), 5, 80);
        var slices = Enumerable.Range(0, count).Select(_ => new List<Vector3>()).ToArray();
        for (int t = 0; t + 2 < idx.Length; t += 3)
        {
            var (a, b, c) = (idx[t], idx[t + 1], idx[t + 2]);
            float most = MathF.Max(Vector3.Distance(at[a], at[b]), MathF.Max(Vector3.Distance(at[b], at[c]), Vector3.Distance(at[c], at[a])));
            int steps = Math.Clamp((int)MathF.Ceiling(most / 0.006f), 1, 120);
            for (int i = 0; i <= steps; i++)
                for (int j = 0; j <= steps - i; j++)
                {
                    float u = (float)i / steps, v = (float)j / steps, w = 1 - u - v;
                    float d = along[a] * w + along[b] * u + along[c] * v;
                    if (float.IsFinite(d)) slices[Math.Clamp((int)(d / whole * count), 0, count - 1)].Add(at[a] * w + at[b] * u + at[c] * v);
                }
        }
        var full = slices.Where(s => s.Count > 0).ToList();
        var path = full.Select(s => s.Aggregate(Vector3.Add) / s.Count).ToList();
        if (path.Count < 4) return null;
        var widths = new List<float>();
        for (int i = 0; i < path.Count; i++)
        {
            var way = path[Math.Min(i + 1, path.Count - 1)] - path[Math.Max(i - 1, 0)];
            way = way.LengthSquared() < 1e-12f ? Vector3.UnitX : Vector3.Normalize(way);
            // as it is seen from ahead or from the side: a strip that looks thin is often a deep one behind the glass
            float Seen(Vector3 to)
            {
                var up = Vector3.Cross(way, to);
                if (up.Length() < 0.3f) return float.MaxValue;
                up = Vector3.Normalize(up);
                var over = full[i].Select(p => Vector3.Dot(p, up)).ToList();
                return over.Max() - over.Min();
            }
            widths.Add(MathF.Min(Seen(Vector3.UnitZ), Seen(Vector3.UnitX)));
        }
        widths.Sort();
        // the slices' middles jump a little from side to side
        var smooth = path.Select((p, i) => i == 0 || i == path.Count - 1 ? p : (path[i - 1] + 2 * p + path[i + 1]) / 4).ToList();
        float length = LampShape.Walk(smooth), width = widths[widths.Count / 2];
        return length >= LeastStrip && width is >= LeastSeen and <= WidestStrip && length >= Slim * width ? (smooth, length, width) : null;
    }

    /// <summary>Three and more small things alike beside each other.</summary>
    private static IEnumerable<LampShape> Rows(List<(Loose Of, Vector3 Middle, float Size)> small)
    {
        if (small.Count > 3000) yield break;
        var left = small.ToList();
        while (left.Count > 0)
        {
            var row = new List<(Loose Of, Vector3 Middle, float Size)> { left[^1] };
            left.RemoveAt(left.Count - 1);
            for (int i = 0; i < row.Count; i++)
            {
                var one = row[i];
                bool Near((Loose Of, Vector3 Middle, float Size) o) => o.Of.Lamp == one.Of.Lamp && MathF.Max(o.Size, one.Size) < 1.4f * MathF.Min(o.Size, one.Size)
                    && Vector3.Distance(o.Middle, one.Middle) < MathF.Max(2.5f * one.Size, 0.02f);
                row.AddRange(left.Where(Near));
                left.RemoveAll(o => Near(o));
            }
            // several pieces in one place are one light
            var places = new List<Vector3>();
            foreach (var o in row) if (places.All(p => Vector3.Distance(p, o.Middle) > o.Size / 2)) places.Add(o.Middle);
            if (places.Count < 3) continue;
            var end = places.MaxBy(p => Vector3.Distance(p, places[0]));
            var path = new List<Vector3> { end };
            places.Remove(end);
            while (places.Count > 0)
            {
                var next = places.MinBy(p => Vector3.Distance(p, path[^1]));
                path.Add(next);
                places.Remove(next);
            }
            float length = LampShape.Walk(path);
            // a heap of bolts is no row
            if (length >= 0.05f && length < 2.5f * path.Max(p => Vector3.Distance(p, path[0])))
                yield return new(LampShapeKind.Row, path, length, row.Average(o => o.Size), row.Select(o => (o.Of.Part, o.Of.Piece)).ToList(), row[0].Of.Lamp);
        }
    }

    /// <summary>A strip's cover and what lies in it are one, and so are a projector's rings and its lens.</summary>
    private static List<LampShape> Merge(List<LampShape> found)
    {
        // side by side from ahead: a strip has layers one behind the other
        static float Seen(Vector3 v) => new Vector2(v.X, v.Y).Length();
        var made = new List<LampShape>();
        foreach (var s in found.OrderByDescending(s => s.Kind == LampShapeKind.Round ? -s.Width : s.Length))
        {
            int same = made.FindIndex(m => m.IsLong == s.IsLong && m.Lamp == s.Lamp && m.Front == s.Front && (s.IsLong
                ? s.Length > 0.5f * m.Length && s.Path.Average(p => Seen(m.Nearest(p) - p)) < 0.01f && s.Path.Average(m.DistanceTo) < 0.05f
                : Seen(m.Middle - s.Middle) < 0.02f && MathF.Abs(m.Middle.Z - s.Middle.Z) < 0.1f));
            if (same < 0) made.Add(s);
            else made[same] = made[same] with { Of = made[same].Of.Concat(s.Of).ToList(), Width = s.IsLong ? made[same].Width : MathF.Max(made[same].Width, s.Width) };
        }
        return made;
    }

    // ---- for a lamp ----

    private static readonly string[] Beams = { "highbeam", "headlight", "foglight" };

    /// <summary>Whether a lamp can take a strip as its own shape: a headlight and a fog light have a bulb and a beam.</summary>
    public static bool TakesStrips(string bone) => VehicleLamps.KindOf(bone) is { Outside: true, IsPlace: false } k && k.Id is not ("platelight" or "extra") && !Beams.Contains(k.Id);

    /// <summary>The shapes at a lamp's own corner of the car, those that suit it best first.</summary>
    /// <param name="home">where the game's car has it</param>
    public static List<LampShape> For(string bone, Vector3 home, IEnumerable<LampShape> all)
    {
        bool beam = !TakesStrips(bone);
        return all.Where(s => s.Front == home.Z < 0 && (MathF.Abs(home.X) < 0.1f || MathF.Abs(s.Middle.X) < 0.1f || s.Middle.X < 0 == home.X < 0))
            .OrderBy(s => s.IsLong == beam ? 2 : s.Lamp?.Equals(bone, StringComparison.OrdinalIgnoreCase) == true ? 0 : 1).ThenByDescending(s => s.IsLong ? s.Length / s.Width : s.Width).Take(6).ToList();
    }

    /// <summary>The one across from it, or null.</summary>
    public static LampShape? Across(LampShape s, IEnumerable<LampShape> all) => all.Where(o => o.IsLong == s.IsLong && o != s)
        .Select(o => (Of: o, Off: Vector3.Distance(o.Middle, s.Middle * new Vector3(-1, 1, 1)))).Where(o => o.Off < 0.05f).OrderBy(o => o.Off).Select(o => o.Of).FirstOrDefault();

    public static string NameOf(LampShape s, IReadOnlyList<LampShape> among)
    {
        var name = s.Kind switch
        {
            LampShapeKind.Strip => $"Strip, {s.Length * 100:0} cm",
            LampShapeKind.Row => $"Row of {s.Path.Count}, {s.Length * 100:0} cm",
            _ => $"Round, {s.Width * 100:0} cm"
        };
        var others = among.Where(o => o != s && o.IsLong == s.IsLong).ToList();
        if (others.Count == 0) return name;
        return others.All(o => o.Middle.Y < s.Middle.Y - 0.01f) ? $"{name}, top" : others.All(o => o.Middle.Y > s.Middle.Y + 0.01f) ? $"{name}, bottom" : name;
    }

    /// <summary>How near a lamp is on the screen when it is drawn to a shape (pixels).</summary>
    private const float Pull = 20;
    /// <summary>A light stands that far before what it shines from.</summary>
    private const float Before = 0.01f;

    /// <summary>Where a lamp's light stands on a shape at this place of it.</summary>
    public static Vector3 PlaceOn(LampShape s, Vector3 at) => at + new Vector3(0, 0, s.Front ? -Before : Before);

    /// <summary>The shape a lamp at <paramref name="at"/> is drawn to, and where on it. It counts what is seen: how deep it lies is what is hard to hit by hand.</summary>
    public static (LampShape Shape, Vector3 Place)? Draw(Vector3 at, IEnumerable<LampShape> shapes, IViewCamera camera)
    {
        if (camera.Project(at) is not { } here) return null;
        (LampShape, Vector3)? best = null;
        float near = Pull;
        foreach (var s in shapes)
            for (int i = 0; i < Math.Max(s.Path.Count - 1, 1); i++)
            {
                var (a, b) = (s.Path[i], s.Path[Math.Min(i + 1, s.Path.Count - 1)]);
                if (camera.Project(a) is not { } p || camera.Project(b) is not { } q) continue;
                var d = q - p;
                float share = d.LengthSquared() < 1e-6f ? 0 : Math.Clamp(Vector2.Dot(here - p, d) / d.LengthSquared(), 0, 1);
                float off = Vector2.Distance(here, p + d * share);
                if (off >= near) continue;
                near = off;
                best = (s, PlaceOn(s, Vector3.Lerp(a, b, share)));
            }
        return best;
    }
}
