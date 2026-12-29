using System.Numerics;

namespace GTA6TechStudio.Services.World;

public readonly record struct ToolLine(Vector3 From, float Width, Vector3 To, uint Colour);

public readonly record struct ToolCorner(Vector3 At, uint Colour);

/// <summary>The lines and triangles the tools draw over a scene.</summary>
public sealed class GizmoPaint
{
    public List<ToolLine> Lines { get; } = new();
    public List<ToolCorner> Corners { get; } = new();

    public void Clear()
    {
        Lines.Clear();
        Corners.Clear();
    }

    public static uint Pack(Windows.UI.Color c) => (uint)(c.R | c.G << 8 | c.B << 16 | c.A << 24);

    public void Line(Vector3 a, Vector3 b, Windows.UI.Color colour, double width) => Lines.Add(new(a, (float)width, b, Pack(colour)));

    public void Triangle(Vector3 a, Vector3 b, Vector3 c, Windows.UI.Color colour)
    {
        foreach (var p in new[] { a, b, c }) Corners.Add(new(p, Pack(colour)));
    }

    /// <summary>A box in the space of <paramref name="place"/>.</summary>
    public void Box(Vector3 lo, Vector3 hi, Matrix4x4 place, Windows.UI.Color colour)
    {
        var at = Enumerable.Range(0, 8).Select(i => Vector3.Transform(new Vector3((i & 1) != 0 ? hi.X : lo.X, (i & 2) != 0 ? hi.Y : lo.Y, (i & 4) != 0 ? hi.Z : lo.Z), place)).ToArray();
        for (int i = 0; i < 8; i++)
            foreach (int bit in new[] { 1, 2, 4 })
                if ((i & bit) == 0) Line(at[i], at[i | bit], colour, 1.4);
    }
}
