using System.Collections.Concurrent;
using System.Numerics;
using SkiaSharp;

namespace GTA6TechStudio.Scene;

/// <summary>Where the view looks from: around a point, at a distance.</summary>
public sealed class Camera
{
    public Vector3 Target;
    /// <summary>Radians. 0: from the front, which looks to -z.</summary>
    public float Yaw = -0.65f, Pitch = 0.22f;
    public float Distance = 5;
    /// <summary>Half the size of what is shown.</summary>
    public float Radius { get; private set; } = 1;
    public const float Angle = 0.6f;

    public Vector3 Back => new(MathF.Sin(Yaw) * MathF.Cos(Pitch), MathF.Sin(Pitch), -MathF.Cos(Yaw) * MathF.Cos(Pitch));
    public Vector3 Eye => Target + Back * Distance;

    /// <summary>All of it in sight.</summary>
    public void Fit(Vector3 min, Vector3 max, bool turn = true)
    {
        Target = (min + max) / 2;
        Radius = MathF.Max((max - min).Length() / 2, 0.001f);
        if (turn) (Yaw, Pitch) = (-0.65f, 0.22f);
        // as near as every corner of its box is still in sight
        var (back, right, half) = (Back, Vector3.Normalize(Vector3.Cross(Vector3.UnitY, Back)), (max - min) / 2);
        var (up, tan) = (Vector3.Cross(back, right), MathF.Tan(Angle / 2));
        Distance = Radius * 0.1f;
        for (int i = 0; i < 8; i++)
        {
            var c = half * new Vector3((i & 1) * 2 - 1, (i & 2) - 1, (i & 4) / 2 - 1);
            Distance = MathF.Max(Distance, Vector3.Dot(c, back) + MathF.Max(MathF.Abs(Vector3.Dot(c, up)), MathF.Abs(Vector3.Dot(c, right)) / 1.3f) / tan * 0.9f);
        }
    }

    public void Orbit(float dx, float dy) => (Yaw, Pitch) = (Yaw + dx, Math.Clamp(Pitch + dy, -1.5f, 1.5f));
    public void Zoom(float steps) => Distance = Math.Clamp(Distance * MathF.Pow(0.88f, steps), Radius * 0.02f, Radius * 30);

    /// <summary>Moves with the pointer: parts of the view's height.</summary>
    public void Pan(float dx, float dy)
    {
        var right = Vector3.Normalize(Vector3.Cross(Vector3.UnitY, Back));
        float size = 2 * Distance * MathF.Tan(Angle / 2);
        Target += (-right * dx + Vector3.Cross(Back, right) * dy) * size;
    }

    /// <summary>As near as it takes to see this, without turning.</summary>
    public void GoTo(Vector3 min, Vector3 max)
    {
        float radius = Radius;
        Fit(min, max, turn: false);
        // the way out again is as long as before
        Radius = radius;
        Distance = MathF.Max(Distance * 1.6f, radius * 0.03f);
    }

    public Matrix4x4 View(float aspect) => Matrix4x4.CreateLookAt(Eye, Target, Vector3.UnitY)
        * Matrix4x4.CreatePerspectiveFieldOfView(Angle, aspect, MathF.Max(Distance - Radius * 4, Distance * 0.01f), Distance + Radius * 12);
}

/// <summary>Draws a scene with OpenGL. All of it on the thread that has the GL context; only pictures are read elsewhere.</summary>
public sealed class Renderer : IDisposable
{
    private readonly Gl _gl;
    private readonly int _model, _ground, _copy, _plain, _nothing, _maxTexture, _maxSamples, _overVao, _overVbo;
    // by what they are made of: scenes of one family share it
    private readonly Dictionary<float[], int> _points = new();
    private readonly Dictionary<(float[], int[]), (int Vao, int Ibo)> _shapes = new();
    private readonly Dictionary<byte[], (int Id, bool Cut, bool Bumps)> _textures = new();
    private readonly HashSet<byte[]> _asked = new();
    private Scene3D? _scene;
    private int _fbo, _colour, _depth, _flat, _picture, _width, _height;

    private sealed record Decoded(byte[] File, bool Colour, int Width, int Height, byte[] Pixels, bool Cut, bool Bumps);
    private ConcurrentQueue<Decoded> _ready = new();
    private CancellationTokenSource _reading = new();
    private int _waiting;

    /// <summary>Pictures that are not on the model yet.</summary>
    public int Waiting => _waiting;
    public string Driver => $"{_gl.Renderer}, {_gl.VersionText}";
    /// <summary>What is drawn over the scene next: handles, lamps and beams.</summary>
    public Overlay? Over { get; set; }
    /// <summary>A picture was read, and the scene should be drawn again. Any thread.</summary>
    public event Action? Changed;

    public Renderer(Gl gl)
    {
        _gl = gl;
        _model = gl.Program(ModelVertex, ModelFragment, "place", "normal", "tangent", "uv", "colour");
        _ground = gl.Program(GroundVertex, GroundFragment);
        _copy = gl.Program(CopyVertex, CopyFragment);
        _plain = gl.Program(PlainVertex, PlainFragment, "place", "colour");
        _nothing = gl.GenVertexArray();
        (_overVao, _overVbo) = (gl.GenVertexArray(), gl.GenBuffer());
        gl.BindVertexArray(_overVao);
        gl.BindBuffer(Gl.ArrayBuffer, _overVbo);
        gl.Attribute(0, 3, Overlay.Stride * 4, 0);
        gl.Attribute(1, 4, Overlay.Stride * 4, 12);
        gl.BindVertexArray(0);
        _maxTexture = Math.Min(gl.Get(Gl.MaxTextureSize), 4096);
        _maxSamples = Math.Min(gl.Get(Gl.MaxSamples), 4);
    }

    /// <summary>Puts a scene on the graphics card, in place of the one before. Its pictures follow as they are read.</summary>
    public void Show(Scene3D? scene)
    {
        if (scene == _scene) return;
        // of the same family only what is new is given to the card
        if (scene?.Family == null || scene.Family != _scene?.Family) Clear();
        _scene = scene;
        if (scene == null) return;
        foreach (var m in scene.Meshes)
        {
            if (_shapes.ContainsKey((m.Vertices, m.Indices))) continue;
            int vao = _gl.GenVertexArray(), ibo = _gl.GenBuffer();
            _gl.BindVertexArray(vao);
            if (_points.TryGetValue(m.Vertices, out int vbo)) _gl.BindBuffer(Gl.ArrayBuffer, vbo);
            else
            {
                _gl.BindBuffer(Gl.ArrayBuffer, _points[m.Vertices] = vbo = _gl.GenBuffer());
                _gl.BufferData(Gl.ArrayBuffer, m.Vertices);
            }
            _gl.BindBuffer(Gl.ElementArrayBuffer, ibo);
            _gl.BufferData(Gl.ElementArrayBuffer, m.Indices);
            int at = 0, n = 0;
            foreach (int size in new[] { 3, 3, 4, 2, 4 }) { _gl.Attribute(n++, size, Mesh3D.Stride * 4, at * 4); at += size; }
            _shapes[(m.Vertices, m.Indices)] = (vao, ibo);
        }
        _gl.BindVertexArray(0);
        Spare(scene);

        var (queue, stop) = (_ready, _reading.Token);
        var images = scene.Images.Where(i => _asked.Add(i.Value)).Select(i => (File: i.Value, Colour: scene.Colours.Contains(i.Key))).ToList();
        if (images.Count == 0) return;
        _waiting += images.Count;
        // a few at a time: each is large while it is read
        _ = Task.Run(() => Parallel.ForEach(images, new ParallelOptions { MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount / 2, 1, 4) }, (image, state) =>
        {
            // not many of them wait for the card at once
            while (queue.Count > 6 && !stop.IsCancellationRequested) Thread.Sleep(5);
            if (stop.IsCancellationRequested) { state.Stop(); return; }
            queue.Enqueue(Read(image.File, image.Colour));
            Changed?.Invoke();
        }));
    }

    private Decoded Read(byte[] file, bool colour)
    {
        try
        {
            using var codec = SKCodec.Create(new SKMemoryStream(file));
            if (codec != null)
            {
                var info = new SKImageInfo(codec.Info.Width, codec.Info.Height, SKColorType.Rgba8888, SKAlphaType.Unpremul);
                var map = SKBitmap.Decode(codec, info);
                if (map != null)
                    using (map)
                    {
                        float large = Math.Max(info.Width, info.Height) / (float)_maxTexture;
                        using var small = large > 1 ? map.Resize(info.WithSize((int)(info.Width / large), (int)(info.Height / large)), SKFilterQuality.Medium) : null;
                        var px = (small ?? map).Bytes;
                        bool cut = false;
                        for (int i = 3; i < px.Length && !cut; i += 4) cut = px[i] == 0;
                        return new(file, colour, (small ?? map).Width, (small ?? map).Height, px, cut, IsBumps(px));
                    }
            }
        }
        catch (Exception ex) { App.Log($"3D view: a picture: {ex.Message}"); }
        return new(file, colour, 0, 0, Array.Empty<byte>(), false, false);
    }

    /// <summary>Some of the game's materials have only a bump map, and vicerpf's glTF gives it as their picture: red and green around the middle, no blue.</summary>
    private static bool IsBumps(byte[] px)
    {
        long r = 0, g = 0, b = 0, n = 0;
        for (int i = 0; i + 3 < px.Length; i += 4 * 61) { r += px[i]; g += px[i + 1]; b += px[i + 2]; n++; }
        return n > 0 && Math.Abs(r / n - 128) < 24 && Math.Abs(g / n - 128) < 24 && b / n < 24;
    }

    private void Upload()
    {
        // two a frame keep the view moving
        for (int i = 0; i < 2 && _ready.TryDequeue(out var d); i++)
        {
            _waiting--;
            if (d.Width == 0) continue;
            int id = _gl.GenTexture();
            _gl.ActiveTexture(0);
            _gl.BindTexture(id);
            _gl.PixelStore(Gl.UnpackAlignment, 4);
            _gl.TexImage(d.Colour ? Gl.Srgb8Alpha8 : Gl.Rgba8, d.Width, d.Height, d.Pixels);
            _gl.GenerateMipmap();
            _gl.TexParameter(Gl.MinFilter, Gl.LinearMipmapLinear);
            _gl.TexParameter(Gl.MagFilter, Gl.Linear);
            _gl.TexParameter(Gl.WrapS, Gl.Repeat);
            _gl.TexParameter(Gl.WrapT, Gl.Repeat);
            _textures[d.File] = (id, d.Cut, d.Bumps);
        }
    }

    /// <summary>The picture is drawn into buffers of its own first: those of the window have no smooth edges.</summary>
    private void Size(int w, int h)
    {
        if (w == _width && h == _height) return;
        DropBuffers();
        (_width, _height) = (w, h);
        _picture = _gl.GenTexture();
        _gl.ActiveTexture(0);
        _gl.BindTexture(_picture);
        _gl.TexImage(Gl.Rgba8, w, h, null);
        foreach (var (what, value) in new[] { (Gl.MinFilter, Gl.Linear), (Gl.MagFilter, Gl.Linear), (Gl.WrapS, Gl.ClampToEdge), (Gl.WrapT, Gl.ClampToEdge) }) _gl.TexParameter(what, value);
        _flat = _gl.GenFramebuffer();
        _gl.BindFramebuffer(Gl.Framebuffer, _flat);
        _gl.AttachTexture(_picture);
        _fbo = _gl.GenFramebuffer();
        _gl.BindFramebuffer(Gl.Framebuffer, _fbo);
        foreach (var (format, at) in new[] { (Gl.Rgba8, Gl.ColorAttachment0), (Gl.Depth24, Gl.DepthAttachment) })
        {
            int buffer = _gl.GenRenderbuffer();
            if (at == Gl.ColorAttachment0) _colour = buffer; else _depth = buffer;
            _gl.BindRenderbuffer(buffer);
            _gl.RenderbufferStorage(_maxSamples, format, w, h);
            _gl.AttachRenderbuffer(at, buffer);
        }
        if (_gl.CheckFramebuffer() is var state && state != Gl.FramebufferComplete) throw new InvalidOperationException($"The 3D view's buffers were not made ({state:X}) on {Driver}.");
    }

    public void Draw(Camera camera, int target, int width, int height)
    {
        Size(width, height);
        Upload();
        _gl.BindFramebuffer(Gl.Framebuffer, _fbo);
        _gl.Viewport(width, height);
        _gl.Disable(Gl.ScissorTest); _gl.Disable(Gl.StencilTest); _gl.Disable(Gl.CullFace); _gl.Disable(Gl.Blend);
        // colours are made ready for the screen in the shaders
        if (!_gl.Es) _gl.Disable(Gl.FramebufferSrgb);
        _gl.ColorMask();
        _gl.Enable(Gl.DepthTest);
        _gl.DepthFunc(Gl.LessEqual);
        _gl.DepthMask(true);
        if (_scene?.Night != null) _gl.ClearColor(0.027f, 0.031f, 0.043f, 1); else _gl.ClearColor(0.125f, 0.125f, 0.13f, 1);
        _gl.Clear(Gl.ColorBit | Gl.DepthBit);
        if (_scene != null)
        {
            var view = camera.View(width / (float)height);
            _gl.UseProgram(_model);
            _gl.Set(_model, "view", view);
            _gl.Set(_model, "eye", new Vector4(camera.Eye, 0));
            for (int i = 0; i < 3; i++) _gl.Set(_model, new[] { "baseMap", "normalMap", "roughMap" }[i], i);
            SetNight(_scene.Night);
            _gl.Set(_model, "flashAt", new Vector4(_scene.Flash.At, _scene.Flash.Reach));
            _gl.Set(_model, "flashColour", new Vector4(_scene.Flash.Colour, 0));
            foreach (var m in _scene.Meshes) if (_scene.Materials[m.Material].Alpha != "BLEND") Draw(m);

            _gl.Enable(Gl.Blend);
            _gl.BlendFunc(Gl.One, Gl.OneMinusSrcAlpha);
            _gl.DepthMask(false);
            if (_scene.Night == null && !_scene.Room)
            {
                _gl.UseProgram(_ground);
                _gl.Set(_ground, "view", view);
                _gl.Set(_ground, "at", new Vector4(camera.Target.X, _scene.Min.Y - camera.Radius * 0.002f, camera.Target.Z, camera.Radius * 5));
                _gl.BindVertexArray(_nothing);
                _gl.DrawArrays(6);
            }

            _gl.UseProgram(_model);
            var eye = camera.Eye;
            foreach (var m in _scene.Meshes.Where(m => _scene.Materials[m.Material].Alpha == "BLEND").OrderBy(m => _scene.Materials[m.Material].Once).ThenByDescending(m => Vector3.DistanceSquared(m.Centre, eye))) Draw(m);
            foreach (var s in _scene.Sprites) if (s.Pixels != null) Draw(s);
            if (Over is { } over)
            {
                _gl.UseProgram(_plain);
                _gl.Set(_plain, "view", view);
                _gl.BindVertexArray(_overVao);
                _gl.BindBuffer(Gl.ArrayBuffer, _overVbo);
                foreach (var (points, within) in new[] { (over.Within, true), (over.Above, false) })
                {
                    if (points.Count == 0) continue;
                    if (!within) _gl.Disable(Gl.DepthTest);
                    _gl.BufferData(Gl.ArrayBuffer, points.ToArray());
                    _gl.DrawArrays(points.Count / Overlay.Stride);
                }
                _gl.Enable(Gl.DepthTest);
            }
            _gl.DepthMask(true);
            _gl.Disable(Gl.Blend);
        }
        _gl.BindFramebuffer(Gl.ReadFramebuffer, _fbo);
        _gl.BindFramebuffer(Gl.DrawFramebuffer, _flat);
        _gl.Resolve(width, height);
        _gl.BindFramebuffer(Gl.Framebuffer, target);
        _gl.Viewport(width, height);
        _gl.Disable(Gl.DepthTest);
        _gl.UseProgram(_copy);
        _gl.Set(_copy, "picture", 0);
        _gl.ActiveTexture(0);
        _gl.BindTexture(_picture);
        _gl.BindVertexArray(_nothing);
        _gl.DrawArrays(3);
        _gl.BindVertexArray(0);
        _gl.BindTexture(0);
        _gl.UseProgram(0);
    }

    private const int MostSpots = 8;

    private void SetNight(IReadOnlyList<Spot3D>? spots)
    {
        _gl.Set(_model, "night", new Vector4(spots != null ? 1 : 0, Math.Min(spots?.Count ?? 0, MostSpots), 0, 0));
        for (int i = 0; i < Math.Min(spots?.Count ?? 0, MostSpots); i++)
        {
            var s = spots![i];
            _gl.Set(_model, $"spotAt[{i}]", new Vector4(s.At, s.Reach));
            _gl.Set(_model, $"spotWay[{i}]", new Vector4(s.Way, MathF.Cos(MathF.Min(s.Outer, 89) * MathF.PI / 180)));
            _gl.Set(_model, $"spotColour[{i}]", new Vector4(s.Colour, s.Power));
        }
    }

    /// <summary>The last picture of each thing that shines by itself: it stays until the next one is read.</summary>
    private readonly Dictionary<string, byte[]> _shown = new();

    private void Draw(Mesh3D m)
    {
        var material = _scene!.Materials[m.Material];
        byte[]? instead = null;
        if (material.Alpha == "BLEND" && (material.Unlit || material.Above > 0) && _scene.Images.TryGetValue(material.Base, out var its))
        {
            if (_textures.ContainsKey(its)) _shown[material.Name] = its;
            else if (!_shown.TryGetValue(material.Name, out instead) || !_textures.ContainsKey(instead)) return;
        }
        var has = Vector4.Zero;
        bool cut = false;
        int unit = 0;
        foreach (int image in new[] { material.Base, material.Normal, material.Rough })
        {
            _gl.ActiveTexture(unit);
            (int Id, bool Cut, bool Bumps) t = default;
            bool there = (_scene.Images.TryGetValue(image, out var file) && (file = instead ?? file) != null) && _textures.TryGetValue(file, out t);
            _gl.BindTexture(there ? t.Id : 0);
            if (there) has[unit] = 1;
            // an opaque material's picture with fully clear spots cuts out a grille or a badge
            if (there && unit == 0) cut = t.Cut;
            // no colours in it: only what it cuts out counts
            if (there && unit == 0 && t.Bumps) (has.X, has.W) = (0, 1);
            unit++;
        }
        bool blend = material.Alpha == "BLEND";
        _gl.Set(_model, "factor", has.W > 0 && material.Colour == Vector4.One ? new Vector4(0.25f, 0.25f, 0.26f, 1) : material.Colour);
        _gl.Set(_model, "has", has);
        _gl.Set(_model, "surface", new Vector4(material.Roughness, material.Metal, blend ? 1 : 0, material.Alpha == "MASK" ? material.Cutoff : !blend && cut ? 0.01f : 0));
        if (!Matrix4x4.Invert(m.Place, out var back)) back = Matrix4x4.Identity;
        _gl.Set(_model, "stand", m.Place);
        _gl.Set(_model, "turn", Matrix4x4.Transpose(back));
        _gl.Set(_model, "mark", m.Mark);
        // mirrored, front is back
        _gl.Set(_model, "look", new Vector4(material.Unlit ? 1 : 0, m.Place.GetDeterminant() < 0 ? -1 : 1, material.Once ? 2 : material.OneSided ? 1 : 0, material.Above));
        _gl.BindVertexArray(_shapes[(m.Vertices, m.Indices)].Vao);
        if (m.Waves)
        {
            _gl.BindBuffer(Gl.ArrayBuffer, _points[m.Vertices]);
            _gl.BufferData(Gl.ArrayBuffer, m.Vertices);
        }
        _gl.DrawElements(m.Indices.Length);
    }

    /// <summary>The square sprites are on, and each one's texture with the pixels it has.</summary>
    private (int Vao, int Vbo) _square;
    private readonly Dictionary<Sprite3D, (int Id, byte[]? Has)> _sprites = new();

    private void Draw(Sprite3D s)
    {
        if (_square.Vao == 0)
        {
            _square = (_gl.GenVertexArray(), _gl.GenBuffer());
            var points = new float[6 * Mesh3D.Stride];
            foreach (var (corner, i) in new[] { (-1, -1), (1, -1), (1, 1), (-1, -1), (1, 1), (-1, 1) }.Select((c, i) => (c, i)))
                new float[] { corner.Item1, corner.Item2, 0, 0, 0, 1, 1, 0, 0, 1, (corner.Item1 + 1) / 2f, (1 - corner.Item2) / 2f, 1, 1, 1, 1 }.CopyTo(points, i * Mesh3D.Stride);
            _gl.BindVertexArray(_square.Vao);
            _gl.BindBuffer(Gl.ArrayBuffer, _square.Vbo);
            _gl.BufferData(Gl.ArrayBuffer, points);
            int at = 0, n = 0;
            foreach (int size in new[] { 3, 3, 4, 2, 4 }) { _gl.Attribute(n++, size, Mesh3D.Stride * 4, at * 4); at += size; }
        }
        _gl.ActiveTexture(0);
        if (!_sprites.TryGetValue(s, out var t)) t = (_gl.GenTexture(), null);
        _gl.BindTexture(t.Id);
        if (t.Has != s.Pixels)
        {
            _gl.PixelStore(Gl.UnpackAlignment, 4);
            _gl.TexImage(Gl.Srgb8Alpha8, s.Width, s.Height, s.Pixels);
            foreach (var (what, value) in new[] { (Gl.MinFilter, Gl.Linear), (Gl.MagFilter, Gl.Linear), (Gl.WrapS, Gl.ClampToEdge), (Gl.WrapT, Gl.ClampToEdge) }) _gl.TexParameter(what, value);
            _sprites[s] = (t.Id, s.Pixels);
        }
        _gl.Set(_model, "factor", Vector4.One);
        _gl.Set(_model, "has", new Vector4(1, 0, 0, 0));
        _gl.Set(_model, "surface", new Vector4(1, 0, 1, 0));
        _gl.Set(_model, "stand", s.Place);
        _gl.Set(_model, "turn", Matrix4x4.Identity);
        _gl.Set(_model, "mark", Vector4.Zero);
        _gl.Set(_model, "look", new Vector4(1, 1, 0, 0));
        _gl.BindVertexArray(_square.Vao);
        _gl.DrawArrays(6);
    }

    /// <summary>What was drawn last, as a PNG.</summary>
    public byte[] Png()
    {
        _gl.BindFramebuffer(Gl.Framebuffer, _flat);
        var px = _gl.ReadPixels(_width, _height);
        using var map = new SKBitmap(new SKImageInfo(_width, _height, SKColorType.Rgba8888, SKAlphaType.Opaque));
        // GL has the lowest row first
        for (int y = 0; y < _height; y++) System.Runtime.InteropServices.Marshal.Copy(px, (_height - 1 - y) * _width * 4, map.GetPixels() + y * map.RowBytes, _width * 4);
        using var data = map.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    public int Error() => _gl.Error();

    /// <summary>How many shapes and pictures the graphics card holds.</summary>
    internal (int Shapes, int Pictures) Held => (_shapes.Count, _textures.Count);

    /// <summary>What earlier scenes of the family had and this one hasn't is kept for a while, as a part that was taken off may be put back; but not all of it for ever.</summary>
    private void Spare(Scene3D scene)
    {
        if (_shapes.Count > scene.Meshes.Count + 400)
        {
            var now = scene.Meshes.Select(m => (m.Vertices, m.Indices)).ToHashSet();
            foreach (var (key, s) in _shapes.Where(s => !now.Contains(s.Key)).ToList()) { _gl.DeleteVertexArray(s.Vao); _gl.DeleteBuffer(s.Ibo); _shapes.Remove(key); }
            var points = _shapes.Keys.Select(k => k.Item1).ToHashSet();
            foreach (var (key, id) in _points.Where(p => !points.Contains(p.Key)).ToList()) { _gl.DeleteBuffer(id); _points.Remove(key); }
        }
        if (_textures.Count > scene.Images.Count + 12)
        {
            var now = scene.Images.Values.ToHashSet();
            foreach (var (key, t) in _textures.Where(t => !now.Contains(t.Key)).ToList()) { _gl.DeleteTexture(t.Id); _textures.Remove(key); _asked.Remove(key); }
        }
    }

    private void Clear()
    {
        _reading.Cancel();
        // what is still being read is of the scene before
        (_ready, _waiting, _reading) = (new(), 0, new());
        foreach (var s in _shapes.Values) { _gl.DeleteVertexArray(s.Vao); _gl.DeleteBuffer(s.Ibo); }
        foreach (int p in _points.Values) _gl.DeleteBuffer(p);
        foreach (var t in _textures.Values) _gl.DeleteTexture(t.Id);
        foreach (var s in _sprites.Values) _gl.DeleteTexture(s.Id);
        _sprites.Clear();
        _shapes.Clear();
        _points.Clear();
        _asked.Clear();
        _textures.Clear();
        _shown.Clear();
    }

    private void DropBuffers()
    {
        _gl.DeleteFramebuffer(_fbo); _gl.DeleteFramebuffer(_flat); _gl.DeleteRenderbuffer(_colour); _gl.DeleteRenderbuffer(_depth); _gl.DeleteTexture(_picture);
        _fbo = _flat = _colour = _depth = _picture = 0;
    }

    public void Dispose()
    {
        Clear();
        DropBuffers();
        _gl.DeleteVertexArray(_nothing);
        _gl.DeleteVertexArray(_overVao);
        _gl.DeleteBuffer(_overVbo);
        _gl.DeleteVertexArray(_square.Vao);
        _gl.DeleteBuffer(_square.Vbo);
        foreach (int p in new[] { _model, _ground, _copy, _plain }) _gl.DeleteProgram(p);
    }

    // ---- shaders ----

    private const string ModelVertex = @"
in vec3 place; in vec3 normal; in vec4 tangent; in vec2 uv; in vec4 colour;
uniform mat4 view; uniform mat4 stand; uniform mat4 turn; uniform vec4 look;
out vec3 P; out vec3 N; out vec4 T; out vec2 U; out vec4 C;
void main() {
    vec4 at = stand * vec4(place, 1.0);
    P = at.xyz; N = normalize(mat3(turn) * normal); T = vec4(mat3(stand) * tangent.xyz, tangent.w * look.y); U = uv; C = colour;
    gl_Position = view * at;
    gl_Position.z -= look.w * 0.00006 * gl_Position.w;
}";

    private const string PlainVertex = @"
in vec3 place; in vec4 colour;
uniform mat4 view;
out vec4 C;
void main() { C = colour; gl_Position = view * vec4(place, 1.0); }";

    private const string PlainFragment = @"
in vec4 C;
out vec4 result;
void main() { result = vec4(C.rgb * C.a, C.a); }";

    private const string ModelFragment = @"
in vec3 P; in vec3 N; in vec4 T; in vec2 U; in vec4 C;
uniform vec4 eye; uniform vec4 factor; uniform vec4 has;
uniform vec4 surface; // roughness, metal, blended, cut below
uniform vec4 mark; // a colour over it, and how much
uniform vec4 look; // unlit, which side is the front, 1: seen from the front only, 2: its picture is there once, layers over another surface
uniform vec4 flashAt; uniform vec4 flashColour; // a light at a point, and how far it reaches
uniform vec4 night; // it is, how many lamps shine on the car
uniform vec4 spotAt[8]; uniform vec4 spotWay[8]; uniform vec4 spotColour[8];
uniform sampler2D baseMap; uniform sampler2D normalMap; uniform sampler2D roughMap;
out vec4 result;

// a studio: bright above, a softbox on each side, a dark floor
vec3 room(vec3 d, float rough) {
    float up = smoothstep(-0.25 - rough * 0.6, 0.25 + rough * 0.6, d.y);
    vec3 c = mix(vec3(0.05, 0.05, 0.055), vec3(0.42, 0.45, 0.5), up);
    float soft = 0.06 + rough * 0.5;
    c += vec3(1.5, 1.45, 1.4) * (smoothstep(0.72 - soft, 0.72 + soft, d.y)) * (1.0 - rough * 0.6);
    c += vec3(0.5) * smoothstep(0.8 - soft, 0.8 + soft, abs(d.x)) * smoothstep(-0.1, 0.3, d.y) * (1.0 - rough * 0.7);
    return c;
}

vec3 lit(vec3 L, vec3 light, vec3 n, vec3 v, vec3 diffuse, vec3 F0, float a) {
    vec3 h = normalize(L + v);
    float nl = max(dot(n, L), 0.0), nh = max(dot(n, h), 0.0), nv = max(dot(n, v), 0.001), vh = max(dot(v, h), 0.0);
    float a2 = a * a, d = nh * nh * (a2 - 1.0) + 1.0;
    float k = (a + 1.0) * (a + 1.0) / 8.0;
    vec3 F = F0 + (1.0 - F0) * pow(1.0 - vh, 5.0);
    vec3 spec = F * (a2 / (3.14159 * d * d)) / (4.0 * (nl * (1.0 - k) + k) * (nv * (1.0 - k) + k));
    return (diffuse * (1.0 - F) / 3.14159 + min(spec, vec3(8.0))) * light * nl;
}

void main() {
    if (look.z > 1.5) { if (U.x < 0.0 || U.y < 0.0 || U.x > 1.0 || U.y > 1.0) discard; }
    else if (look.z > 0.5 && gl_FrontFacing != (look.y > 0.0)) discard;
    vec4 c = factor * C;
    if (has.x > 0.5) c *= texture(baseMap, U);
    else if (has.w > 0.5) c.a *= texture(baseMap, U).a;
    if (surface.w > 0.0 && c.a < surface.w) discard;
    if (look.x > 0.5) { float a = surface.z > 0.5 ? c.a : 1.0; result = vec4(pow(clamp(c.rgb, 0.0, 1.0), vec3(1.0 / 2.2)) * a, a); return; }
    if (look.w > 0.5 && c.a < 0.004) discard;
    vec3 n = normalize(N);
    vec3 v = normalize(eye.xyz - P);
    if (has.y > 0.5) {
        vec2 xy = texture(normalMap, U).xy * 2.0 - 1.0;
        vec3 t = normalize(T.xyz - n * dot(n, T.xyz));
        vec3 b = cross(n, t) * T.w;
        n = normalize(t * xy.x + b * xy.y + n * sqrt(max(1.0 - dot(xy, xy), 0.01)));
    }
    if (dot(n, v) < 0.0) n = gl_FrontFacing == (look.y > 0.0) ? normalize(n - v * dot(n, v) * 1.02) : -n;
    float rough = surface.x, metal = surface.y;
    if (has.z > 0.5) { vec4 r = texture(roughMap, U); rough *= r.g; metal *= r.b; }
    rough = clamp(rough, 0.06, 1.0); metal = clamp(metal, 0.0, 1.0);
    vec3 F0 = mix(vec3(0.04), c.rgb, metal);
    vec3 diffuse = c.rgb * (1.0 - metal);
    float a = rough * rough;
    vec3 shine = lit(normalize(vec3(-0.5, 0.8, -0.6)), vec3(3.0, 2.95, 2.85), n, v, vec3(0.0), F0, a) + lit(normalize(vec3(0.8, 0.45, 0.3)), vec3(1.2, 1.25, 1.35), n, v, vec3(0.0), F0, a);
    vec3 body = diffuse * (max(dot(n, normalize(vec3(-0.5, 0.8, -0.6))), 0.0) * 0.75 + max(dot(n, normalize(vec3(0.8, 0.45, 0.3))), 0.0) * 0.22 + mix(0.1, 0.3, n.y * 0.5 + 0.5));
    float nv = max(dot(n, v), 0.0);
    vec3 F = F0 + (max(vec3(1.0 - rough), F0) - F0) * pow(1.0 - nv, 5.0);
    shine += room(reflect(-v, n), rough) * F;
    if (night.x > 0.5) {
        body *= vec3(0.10, 0.11, 0.14); shine *= vec3(0.05, 0.055, 0.07);
        for (int i = 0; i < 8; i++) {
            if (float(i) >= night.y) break;
            vec3 to = spotAt[i].xyz - P;
            float far = length(to);
            to /= max(far, 0.001);
            float cone = smoothstep(spotWay[i].w - 0.12, spotWay[i].w + 0.05, dot(-to, spotWay[i].xyz));
            body += diffuse * spotColour[i].rgb * max(dot(n, to), 0.0) * cone * max(1.0 - far / max(spotAt[i].w, 0.01), 0.0) / (0.6 + far * far / max(spotColour[i].w, 0.001));
        }
    }
    if (flashAt.w > 0.0) {
        vec3 to = flashAt.xyz - P;
        float far = length(to);
        body += diffuse * flashColour.rgb * max(dot(n, to / max(far, 0.001)), 0.0) * max(1.0 - far / flashAt.w, 0.0) * 3.0 / (1.0 + 4.0 * far * far);
    }
    // light that shines off glass is seen however clear the glass is; a print is only where it is printed
    float alpha = surface.z > 0.5 ? c.a : 1.0;
    if (look.w > 0.5) shine *= c.a;
    vec3 o = body * alpha + shine;
    if (surface.z > 0.5) alpha = clamp(alpha + max(shine.r, max(shine.g, shine.b)) * 0.5, 0.0, 1.0);
    if (mark.a > 0.0) { o = mix(o, mark.rgb * (0.35 + 0.65 * max(dot(n, v), 0.0)), mark.a); alpha = max(alpha, mark.a); }
    o = o / (1.0 + max(max(o.r, max(o.g, o.b)) - 0.8, 0.0));
    result = vec4(pow(clamp(o, 0.0, 1.0), vec3(1.0 / 2.2)), alpha);
}";

    private const string GroundVertex = @"
uniform mat4 view; uniform vec4 at;
out vec2 G; out vec2 D;
void main() {
    vec2 q = vec2(gl_VertexID == 1 || gl_VertexID == 2 || gl_VertexID == 4 ? 1.0 : -1.0, gl_VertexID == 2 || gl_VertexID == 4 || gl_VertexID == 5 ? 1.0 : -1.0);
    D = q; G = at.xz + q * at.w;
    gl_Position = view * vec4(G.x, at.y, G.y, 1.0);
}";

    // a line each metre
    private const string GroundFragment = @"
in vec2 G; in vec2 D;
out vec4 result;
void main() {
    vec2 w = fwidth(G);
    vec2 l = 1.0 - smoothstep(vec2(0.5), vec2(1.5), abs(fract(G - 0.5) - 0.5) / max(w, vec2(0.00001)));
    float a = max(l.x, l.y) * 0.22 * (1.0 - smoothstep(0.2, 1.0, length(D))) * (1.0 - smoothstep(0.15, 0.5, max(w.x, w.y)));
    result = vec4(vec3(0.7) * a, a);
}";

    private const string CopyVertex = @"
out vec2 U;
void main() { U = vec2(gl_VertexID == 1 ? 2.0 : 0.0, gl_VertexID == 2 ? 2.0 : 0.0); gl_Position = vec4(U * 2.0 - 1.0, 0.0, 1.0); }";

    private const string CopyFragment = @"
in vec2 U; uniform sampler2D picture;
out vec4 result;
void main() { result = vec4(texture(picture, U).rgb, 1.0); }";
}
