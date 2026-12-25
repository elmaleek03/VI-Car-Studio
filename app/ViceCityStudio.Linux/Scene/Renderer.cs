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

    public Matrix4x4 View(float aspect) => Matrix4x4.CreateLookAt(Eye, Target, Vector3.UnitY)
        * Matrix4x4.CreatePerspectiveFieldOfView(Angle, aspect, MathF.Max(Distance - Radius * 4, Distance * 0.01f), Distance + Radius * 12);
}

/// <summary>Draws a scene with OpenGL. All of it on the thread that has the GL context; only pictures are read elsewhere.</summary>
public sealed class Renderer : IDisposable
{
    private readonly Gl _gl;
    private readonly int _model, _ground, _copy, _nothing, _maxTexture, _maxSamples;
    private readonly List<(int Vao, int Vbo, int Ibo, Mesh3D Mesh)> _meshes = new();
    private readonly Dictionary<int, (int Id, bool Cut, bool Bumps)> _textures = new();
    private Scene3D? _scene;
    private int _fbo, _colour, _depth, _flat, _picture, _width, _height;

    private sealed record Decoded(int Image, int Width, int Height, byte[] Pixels, bool Cut, bool Bumps);
    private ConcurrentQueue<Decoded> _ready = new();
    private CancellationTokenSource _reading = new();
    private int _waiting;

    /// <summary>Pictures that are not on the model yet.</summary>
    public int Waiting => _waiting;
    public string Driver => $"{_gl.Renderer}, {_gl.VersionText}";
    /// <summary>A picture was read, and the scene should be drawn again. Any thread.</summary>
    public event Action? Changed;

    public Renderer(Gl gl)
    {
        _gl = gl;
        _model = gl.Program(ModelVertex, ModelFragment, "place", "normal", "tangent", "uv", "colour");
        _ground = gl.Program(GroundVertex, GroundFragment);
        _copy = gl.Program(CopyVertex, CopyFragment);
        _nothing = gl.GenVertexArray();
        _maxTexture = Math.Min(gl.Get(Gl.MaxTextureSize), 4096);
        _maxSamples = Math.Min(gl.Get(Gl.MaxSamples), 4);
    }

    /// <summary>Puts a scene on the graphics card, in place of the one before. Its pictures follow as they are read.</summary>
    public void Show(Scene3D? scene)
    {
        if (scene == _scene) return;
        Clear();
        _scene = scene;
        if (scene == null) return;
        foreach (var m in scene.Meshes)
        {
            int vao = _gl.GenVertexArray(), vbo = _gl.GenBuffer(), ibo = _gl.GenBuffer();
            _gl.BindVertexArray(vao);
            _gl.BindBuffer(Gl.ArrayBuffer, vbo);
            _gl.BufferData(Gl.ArrayBuffer, m.Vertices);
            _gl.BindBuffer(Gl.ElementArrayBuffer, ibo);
            _gl.BufferData(Gl.ElementArrayBuffer, m.Indices);
            int at = 0, n = 0;
            foreach (int size in new[] { 3, 3, 4, 2, 4 }) { _gl.Attribute(n++, size, Mesh3D.Stride * 4, at * 4); at += size; }
            _meshes.Add((vao, vbo, ibo, m));
        }
        _gl.BindVertexArray(0);

        var (queue, stop, images) = (_ready = new(), (_reading = new()).Token, scene.Images.ToList());
        _waiting = images.Count;
        // a few at a time: each is large while it is read
        _ = Task.Run(() => Parallel.ForEach(images, new ParallelOptions { MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount / 2, 1, 4) }, (image, state) =>
        {
            // not many of them wait for the card at once
            while (queue.Count > 6 && !stop.IsCancellationRequested) Thread.Sleep(5);
            if (stop.IsCancellationRequested) { state.Stop(); return; }
            queue.Enqueue(Read(image.Key, image.Value));
            Changed?.Invoke();
        }));
    }

    private Decoded Read(int image, byte[] file)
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
                        return new(image, (small ?? map).Width, (small ?? map).Height, px, cut, IsBumps(px));
                    }
            }
        }
        catch (Exception ex) { App.Log($"3D view: picture {image}: {ex.Message}"); }
        return new(image, 0, 0, Array.Empty<byte>(), false, false);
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
            _gl.TexImage(_scene!.Colours.Contains(d.Image) ? Gl.Srgb8Alpha8 : Gl.Rgba8, d.Width, d.Height, d.Pixels);
            _gl.GenerateMipmap();
            _gl.TexParameter(Gl.MinFilter, Gl.LinearMipmapLinear);
            _gl.TexParameter(Gl.MagFilter, Gl.Linear);
            _gl.TexParameter(Gl.WrapS, Gl.Repeat);
            _gl.TexParameter(Gl.WrapT, Gl.Repeat);
            _textures[d.Image] = (id, d.Cut, d.Bumps);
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
        _gl.ClearColor(0.125f, 0.125f, 0.13f, 1);
        _gl.Clear(Gl.ColorBit | Gl.DepthBit);
        if (_scene != null)
        {
            var view = camera.View(width / (float)height);
            _gl.UseProgram(_model);
            _gl.Set(_model, "view", view);
            _gl.Set(_model, "eye", new Vector4(camera.Eye, 0));
            for (int i = 0; i < 3; i++) _gl.Set(_model, new[] { "baseMap", "normalMap", "roughMap" }[i], i);
            foreach (var m in _meshes) if (_scene.Materials[m.Mesh.Material].Alpha != "BLEND") Draw(m);

            _gl.Enable(Gl.Blend);
            _gl.BlendFunc(Gl.One, Gl.OneMinusSrcAlpha);
            _gl.DepthMask(false);
            _gl.UseProgram(_ground);
            _gl.Set(_ground, "view", view);
            _gl.Set(_ground, "at", new Vector4(camera.Target.X, _scene.Min.Y - camera.Radius * 0.002f, camera.Target.Z, camera.Radius * 5));
            _gl.BindVertexArray(_nothing);
            _gl.DrawArrays(6);

            _gl.UseProgram(_model);
            var eye = camera.Eye;
            foreach (var m in _meshes.Where(m => _scene.Materials[m.Mesh.Material].Alpha == "BLEND").OrderByDescending(m => Vector3.DistanceSquared(m.Mesh.Centre, eye))) Draw(m);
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

    private void Draw((int Vao, int Vbo, int Ibo, Mesh3D Mesh) m)
    {
        var material = _scene!.Materials[m.Mesh.Material];
        var has = Vector4.Zero;
        bool cut = false;
        int unit = 0;
        foreach (int image in new[] { material.Base, material.Normal, material.Rough })
        {
            _gl.ActiveTexture(unit);
            bool there = _textures.TryGetValue(image, out var t);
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
        _gl.BindVertexArray(m.Vao);
        _gl.DrawElements(m.Mesh.Indices.Length);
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

    private void Clear()
    {
        _reading.Cancel();
        // what is still being read is of the scene before
        (_ready, _waiting) = (new(), 0);
        foreach (var m in _meshes) { _gl.DeleteVertexArray(m.Vao); _gl.DeleteBuffer(m.Vbo); _gl.DeleteBuffer(m.Ibo); }
        foreach (var t in _textures.Values) _gl.DeleteTexture(t.Id);
        _meshes.Clear();
        _textures.Clear();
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
        foreach (int p in new[] { _model, _ground, _copy }) _gl.DeleteProgram(p);
    }

    // ---- shaders ----

    private const string ModelVertex = @"
in vec3 place; in vec3 normal; in vec4 tangent; in vec2 uv; in vec4 colour;
uniform mat4 view;
out vec3 P; out vec3 N; out vec4 T; out vec2 U; out vec4 C;
void main() { P = place; N = normal; T = tangent; U = uv; C = colour; gl_Position = view * vec4(place, 1.0); }";

    private const string ModelFragment = @"
in vec3 P; in vec3 N; in vec4 T; in vec2 U; in vec4 C;
uniform vec4 eye; uniform vec4 factor; uniform vec4 has;
uniform vec4 surface; // roughness, metal, blended, cut below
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
    vec4 c = factor * C;
    if (has.x > 0.5) c *= texture(baseMap, U);
    else if (has.w > 0.5) c.a *= texture(baseMap, U).a;
    if (surface.w > 0.0 && c.a < surface.w) discard;
    vec3 n = normalize(N);
    vec3 v = normalize(eye.xyz - P);
    if (has.y > 0.5) {
        vec2 xy = texture(normalMap, U).xy * 2.0 - 1.0;
        vec3 t = normalize(T.xyz - n * dot(n, T.xyz));
        vec3 b = cross(n, t) * T.w;
        n = normalize(t * xy.x + b * xy.y + n * sqrt(max(1.0 - dot(xy, xy), 0.01)));
    }
    if (dot(n, v) < 0.0) n = gl_FrontFacing ? normalize(n - v * dot(n, v) * 1.02) : -n;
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
    // light that shines off glass is seen however clear the glass is
    float alpha = surface.z > 0.5 ? c.a : 1.0;
    vec3 o = body * alpha + shine;
    if (surface.z > 0.5) alpha = clamp(alpha + max(shine.r, max(shine.g, shine.b)) * 0.5, 0.0, 1.0);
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
