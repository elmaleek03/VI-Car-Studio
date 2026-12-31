using System.Numerics;
using GTA6TechStudio.Services;

/// <summary>The forms lamps are made of, as makers model them, and what the app finds them to be. It needs no game.</summary>
static class LampShapeCheck
{
    private static List<Vector3> Box(Vector3 at, float x, float y, float z)
    {
        var c = Enumerable.Range(0, 8).Select(i => at + new Vector3((i & 1) == 0 ? -x : x, (i & 2) == 0 ? -y : y, (i & 4) == 0 ? -z : z) / 2).ToArray();
        return new[] { 0, 1, 3, 0, 3, 2, 4, 6, 7, 4, 7, 5, 0, 4, 5, 0, 5, 1, 2, 3, 7, 2, 7, 6, 0, 2, 6, 0, 6, 4, 1, 5, 7, 1, 7, 3 }.Select(i => c[i]).ToList();
    }

    private static List<Vector3> Led(Vector3 at) => Box(at, 0.005f, 0.005f, 0.003f);

    /// <summary>A body round an axis, through (place along it, radius).</summary>
    private static List<Vector3> Turned(Vector3 at, Vector3 axis, params (float Z, float R)[] line)
    {
        axis = Vector3.Normalize(axis);
        var x = Vector3.Normalize(Vector3.Cross(axis, MathF.Abs(axis.Y) < 0.8f ? Vector3.UnitY : Vector3.UnitX));
        var y = Vector3.Cross(axis, x);
        Vector3 On(int k, int i) => at + axis * line[k].Z + (x * MathF.Cos(i * MathF.Tau / 20) + y * MathF.Sin(i * MathF.Tau / 20)) * line[k].R;
        var to = new List<Vector3>();
        for (int k = 0; k + 1 < line.Length; k++)
            for (int i = 0; i < 20; i++) to.AddRange(new[] { On(k, i), On(k, i + 1), On(k + 1, i + 1), On(k, i), On(k + 1, i + 1), On(k + 1, i) });
        return to;
    }

    private static List<Vector3> Glass(Vector3 at, Vector3 axis, float wide, float length) =>
        Turned(at, axis, (-length / 2, 0), (-length / 2, 0.35f * wide), (-0.3f * length, wide / 2), (0.3f * length, wide / 2), (length / 2, 0.2f * wide), (length / 2, 0));

    private static List<LampShape> Find(IEnumerable<List<Vector3>> pieces) => LampShapes.Find(pieces.Select((p, i) => new LampShapes.Loose(1, i, "taillight_l", p)));

    public static void Run(Action<string, bool, string> check)
    {
        var home = new Vector3(-0.6f, 0.7f, -2);
        var ahead = Vector3.UnitZ;
        void One(string what, IEnumerable<List<Vector3>> pieces, LampShapeKind kind, int places, string name)
        {
            var found = Find(pieces);
            check($"{what} is found", found.Count == 1 && found[0].Kind == kind && (places == 0 || found[0].Places == places && found[0].Of.Count == places) && LampShapes.NameOf(found[0], found).StartsWith(name),
                string.Join("; ", found.Select(s => $"{LampShapes.NameOf(s, found)} ({s.Kind}, {s.Places})")));
        }
        void None(string what, IEnumerable<List<Vector3>> pieces) { var found = Find(pieces); check($"{what} is no lamp", found.Count == 0, string.Join("; ", found.Select(s => LampShapes.NameOf(s, found)))); }
        IEnumerable<List<Vector3>> Leds(int n, float radius, float share, float lean = 0) =>
            Enumerable.Range(0, n).Select(i => i * MathF.Tau * share / n).Select(a => Led(home + new Vector3(radius * MathF.Cos(a), radius * MathF.Sin(a), lean * MathF.Cos(a))));

        One("a circle of LEDs", Leds(48, 0.075f, 1), LampShapeKind.Ring, 48, "Circle of 48, 47 cm");
        One("a circle that leans back with the glass", Leds(30, 0.06f, 1, 0.03f), LampShapeKind.Ring, 30, "Circle of 30");
        One("three quarters of a circle", Leds(30, 0.06f, 0.75f), LampShapeKind.Ring, 30, "Circle of 30");
        One("a small circle", Leds(8, 0.015f, 1), LampShapeKind.Ring, 8, "Circle of 8");
        One("a half circle", Leds(16, 0.06f, 0.5f), LampShapeKind.Row, 16, "Row of 16");
        One("a row", Enumerable.Range(0, 12).Select(i => Led(home + new Vector3(0.012f * i, 0, 0.004f * i))), LampShapeKind.Row, 12, "Row of 12, 14 cm");
        One("a block", Enumerable.Range(0, 20).Select(i => Led(home + new Vector3(0.014f * (i % 5), 0.014f * (i / 5), 0))), LampShapeKind.Block, 20, "Block of 20, 7 cm");
        One("two lines", Enumerable.Range(0, 16).Select(i => Led(home + new Vector3(0.012f * (i / 2), 0.012f * (i % 2), 0))), LampShapeKind.Block, 16, "Block of 16");
        One("a ring that glows", new[] { Turned(home, ahead, (0, 0.045f), (0, 0.05f), (0.004f, 0.05f), (0.004f, 0.045f), (0, 0.045f)) }, LampShapeKind.Ring, 0, "Ring, 10 cm");
        One("a projector's lens", new[] { Turned(home, ahead, (0, 0.035f), (-0.01f, 0.025f), (-0.015f, 0)) }, LampShapeKind.Round, 0, "Round, 7 cm");
        foreach (var (wide, length) in new[] { (0.012f, 0.04f), (0.02f, 0.05f), (0.035f, 0.07f), (0.02f, 0.026f) })
            foreach (var way in new[] { ahead, Vector3.UnitX, new Vector3(0.3f, 0.2f, 1) })
                One($"a bulb of {wide * 100:0.#} by {length * 100:0.#} cm along {way}", new[] { Glass(home, way, wide, length) }, LampShapeKind.Bulb, 0, "Bulb");
        // turned at random, but always the same
        var chance = new Random(6);
        float Off() => (float)chance.NextDouble() * 0.05f;
        None("a heap of bolts", Enumerable.Range(0, 14).Select(_ => Led(home + new Vector3(Off(), Off(), Off()))));
        None("a box", new[] { Box(home, 0.03f, 0.03f, 0.05f) });
        None("a bolt", new[] { Glass(home, ahead, 0.006f, 0.02f) });

        var all = Find(new[] { Glass(home, ahead, 0.02f, 0.05f), Turned(home + new Vector3(0.1f, 0, 0), ahead, (0, 0.035f), (-0.01f, 0.025f), (-0.015f, 0)) }.Concat(Leds(30, 0.04f, 1).Select(l => l.Select(v => v + new Vector3(0.1f, 0, 0)).ToList())));
        string Kinds(string lamp) => string.Join(" ", LampShapes.For(lamp, home, all).Select(s => s.Kind));
        check("a headlight is offered the projector, then the bulb", Kinds("headlight_l") == "Round Bulb Ring", Kinds("headlight_l"));
        check("a tail light is offered the circle, then the bulb", Kinds("taillight_l") == "Ring Bulb Round", Kinds("taillight_l"));

        var two = Find(Leds(30, 0.06f, 0.75f).Concat(Leds(30, 0.06f, 0.75f).Select(l => l.Select(v => v * new Vector3(-1, 1, 1)).ToList())));
        check("the circle across from one is found", two.Count == 2 && LampShapes.Across(two[0], two) == two[1], $"{two.Count}");
        check("a lamp on a circle and on a block stands on an LED", two.All(s => s.DistanceTo(s.Middle) < 0.001f), "");
    }
}
