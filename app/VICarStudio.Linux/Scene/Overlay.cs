using System.Numerics;
using GTA6TechStudio.Services;

namespace GTA6TechStudio.Scene;

/// <summary>The camera as the handles and the picking need it: points of the view, from its upper left corner.</summary>
public sealed class ViewCamera : IViewCamera
{
    private readonly Matrix4x4 _view;
    private readonly Vector3 _right, _up;
    private readonly float _width, _height;

    public ViewCamera(Camera camera, double width, double height)
    {
        (_width, _height) = ((float)Math.Max(width, 1), (float)Math.Max(height, 1));
        _view = camera.View(_width / _height);
        (Position, Forward) = (camera.Eye, -camera.Back);
        _right = Vector3.Normalize(Vector3.Cross(Vector3.UnitY, camera.Back));
        _up = Vector3.Cross(camera.Back, _right);
    }

    public Vector3 Position { get; }
    public Vector3 Forward { get; }
    private static readonly float Tan = MathF.Tan(Camera.Angle / 2);
    public float Narrowness => Tan / MathF.Tan(MathF.PI / 8);

    public ViewRay Ray(Vector2 pixel) => new(Position, Vector3.Normalize(Forward
        + _right * ((2 * pixel.X / _width - 1) * Tan * _width / _height) + _up * ((1 - 2 * pixel.Y / _height) * Tan)));

    public Vector2? Project(Vector3 point)
    {
        var p = Vector4.Transform(new Vector4(point, 1), _view);
        return p.W <= 1e-4f ? null : new((p.X / p.W + 1) / 2 * _width, (1 - p.Y / p.W) / 2 * _height);
    }

    /// <summary>How large a point of the view is where something stands.</summary>
    public float PixelAt(Vector3 point) => MathF.Max(Vector3.Dot(point - Position, Forward), 1e-3f) * 2 * Tan / _height;
}

/// <summary>Plain coloured triangles over the scene: <see cref="Within"/> the car can hide, <see cref="Above"/> are always seen. Colours are of the screen.</summary>
public sealed class Overlay
{
    public const int Stride = 7;
    public List<float> Within { get; } = new();
    public List<float> Above { get; } = new();
    public ViewCamera Camera { get; }

    public Overlay(ViewCamera camera) => Camera = camera;

    private static void Put(List<float> to, Vector3 p, Vector4 c) { to.Add(p.X); to.Add(p.Y); to.Add(p.Z); to.Add(c.X); to.Add(c.Y); to.Add(c.Z); to.Add(c.W); }

    public void Triangle(List<float> to, Vector3 a, Vector3 b, Vector3 c, Vector4 colour) { Put(to, a, colour); Put(to, b, colour); Put(to, c, colour); }

    /// <summary>A line as thick as so many points of the view, wherever it is.</summary>
    public void Line(List<float> to, Vector3 a, Vector3 b, Vector4 colour, float width)
    {
        var side = Vector3.Cross(b - a, (a + b) / 2 - Camera.Position);
        if (side.LengthSquared() < 1e-14f) return;
        side = Vector3.Normalize(side);
        var (sa, sb) = (side * Camera.PixelAt(a) * width / 2, side * Camera.PixelAt(b) * width / 2);
        Triangle(to, a - sa, a + sa, b + sb, colour);
        Triangle(to, a - sa, b + sb, b - sb, colour);
    }

    /// <summary>A cone about -z in the space of <paramref name="place"/>, from its tip to its foot; lighter where it looks to the camera.</summary>
    public void Cone(List<float> to, Matrix4x4 place, Vector3 tip, Vector3 foot, float radius, Vector4 colour, int sides = 14, bool shaded = true)
    {
        var top = Vector3.Transform(tip, place);
        Vector3 At(int i) => Vector3.Transform(foot + new Vector3(MathF.Cos(i * 2 * MathF.PI / sides), MathF.Sin(i * 2 * MathF.PI / sides), 0) * radius, place);
        for (int i = 0; i < sides; i++)
        {
            var (a, b) = (At(i), At(i + 1));
            float light = 1;
            if (shaded && Vector3.Cross(a - top, b - top) is var n && n.LengthSquared() > 1e-14f) light = 0.6f + 0.4f * MathF.Abs(Vector3.Dot(Vector3.Normalize(n), Camera.Forward));
            Triangle(to, top, a, b, colour with { X = colour.X * light, Y = colour.Y * light, Z = colour.Z * light });
        }
    }

    /// <summary>A round spot that always looks at the camera.</summary>
    public void Dot(List<float> to, Vector3 at, float radius, Vector4 colour)
    {
        var back = Vector3.Normalize(Camera.Position - at);
        var right = Vector3.Normalize(Vector3.Cross(MathF.Abs(back.Y) > 0.98f ? Vector3.UnitX : Vector3.UnitY, back));
        var up = Vector3.Cross(back, right);
        Vector3 At(int i) => at + (right * MathF.Cos(i * MathF.PI / 10) + up * MathF.Sin(i * MathF.PI / 10)) * radius;
        for (int i = 0; i < 20; i++) Triangle(to, at, At(i), At(i + 1), colour);
    }

    /// <summary>What the handles are made of.</summary>
    public void Add(Services.World.GizmoPaint paint)
    {
        static Vector4 Of(Windows.UI.Color c) => new(c.R / 255f, c.G / 255f, c.B / 255f, c.A / 255f);
        foreach (var (a, b, colour, width) in paint.Lines) Line(Above, a, b, Of(colour), width + 0.6f);
        foreach (var (a, b, c, colour) in paint.Triangles) Triangle(Above, a, b, c, Of(colour));
    }
}
