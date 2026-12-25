namespace GTA6TechStudio.Scene;

/// <summary>The part of OpenGL (3.0 and newer, or ES 3.0) that the renderer uses.</summary>
public sealed unsafe class Gl
{
    public const int
        ArrayBuffer = 0x8892, ElementArrayBuffer = 0x8893, StaticDraw = 0x88E4, Float = 0x1406, UnsignedInt = 0x1405, UnsignedByte = 0x1401, Triangles = 4,
        VertexShader = 0x8B31, FragmentShader = 0x8B30, CompileStatus = 0x8B81, LinkStatus = 0x8B82, Texture2D = 0x0DE1, Texture0 = 0x84C0,
        Rgba = 0x1908, Rgba8 = 0x8058, Srgb8Alpha8 = 0x8C43, Depth24 = 0x81A6, MinFilter = 0x2801, MagFilter = 0x2800, WrapS = 0x2802, WrapT = 0x2803, Repeat = 0x2901, ClampToEdge = 0x812F,
        Linear = 0x2601, LinearMipmapLinear = 0x2703, Framebuffer = 0x8D40, ReadFramebuffer = 0x8CA8, DrawFramebuffer = 0x8CA9, Renderbuffer = 0x8D41,
        ColorAttachment0 = 0x8CE0, DepthAttachment = 0x8D00, FramebufferComplete = 0x8CD5, ColorBit = 0x4000, DepthBit = 0x100, DepthTest = 0x0B71, Blend = 0x0BE2, CullFace = 0x0B44,
        ScissorTest = 0x0C11, StencilTest = 0x0B90, FramebufferSrgb = 0x8DB9, One = 1, OneMinusSrcAlpha = 0x0303, LessEqual = 0x0203, MaxSamples = 0x8D57, MaxTextureSize = 0x0D33, Version = 0x1F02, RendererName = 0x1F01, UnpackAlignment = 0x0CF5;

    private readonly Func<string, IntPtr> _find;
    private readonly Dictionary<string, IntPtr> _known = new();

    public string VersionText { get; }
    public string Renderer { get; }
    public bool Es { get; }
    /// <summary>What a shader starts with.</summary>
    public string Header { get; }

    public Gl(Func<string, IntPtr> find)
    {
        _find = find;
        (VersionText, Renderer) = (Text(Version), Text(RendererName));
        Es = VersionText.StartsWith("OpenGL ES");
        var number = VersionText.Split(' ').FirstOrDefault(w => w.Length > 2 && char.IsDigit(w[0]) && w[1] == '.') ?? "0.0";
        int version = (number[0] - '0') * 10 + (number[2] - '0');
        if (version < 30) throw new NotSupportedException($"OpenGL 3.0 is needed; this is {VersionText}.");
        Header = Es ? "#version 300 es\nprecision highp float;\nprecision highp int;\n" : version >= 32 ? "#version 150\n" : "#version 130\n";
    }

    private void* F(string name)
    {
        if (!_known.TryGetValue(name, out var at))
        {
            at = _find(name);
            if (at == IntPtr.Zero) throw new NotSupportedException($"The graphics driver has no {name}.");
            _known[name] = at;
        }
        return (void*)at;
    }

    private string Text(int what) => System.Runtime.InteropServices.Marshal.PtrToStringUTF8(((delegate* unmanaged<int, IntPtr>)F("glGetString"))(what)) ?? "";
    public int Get(int what) { int v = 0; ((delegate* unmanaged<int, int*, void>)F("glGetIntegerv"))(what, &v); return v; }
    public int Error() => ((delegate* unmanaged<int>)F("glGetError"))();

    private int Make(string name) { int id = 0; ((delegate* unmanaged<int, int*, void>)F(name))(1, &id); return id; }
    private void Drop(string name, int id) { if (id != 0) ((delegate* unmanaged<int, int*, void>)F(name))(1, &id); }
    public int GenBuffer() => Make("glGenBuffers");
    public int GenVertexArray() => Make("glGenVertexArrays");
    public int GenTexture() => Make("glGenTextures");
    public int GenFramebuffer() => Make("glGenFramebuffers");
    public int GenRenderbuffer() => Make("glGenRenderbuffers");
    public void DeleteBuffer(int id) => Drop("glDeleteBuffers", id);
    public void DeleteVertexArray(int id) => Drop("glDeleteVertexArrays", id);
    public void DeleteTexture(int id) => Drop("glDeleteTextures", id);
    public void DeleteFramebuffer(int id) => Drop("glDeleteFramebuffers", id);
    public void DeleteRenderbuffer(int id) => Drop("glDeleteRenderbuffers", id);
    public void DeleteProgram(int id) => ((delegate* unmanaged<int, void>)F("glDeleteProgram"))(id);

    private void Two(string name, int a, int b) => ((delegate* unmanaged<int, int, void>)F(name))(a, b);
    private void One_(string name, int a) => ((delegate* unmanaged<int, void>)F(name))(a);
    public void BindBuffer(int target, int id) => Two("glBindBuffer", target, id);
    public void BindVertexArray(int id) => One_("glBindVertexArray", id);
    public void BindTexture(int id) => Two("glBindTexture", Texture2D, id);
    public void BindFramebuffer(int target, int id) => Two("glBindFramebuffer", target, id);
    public void BindRenderbuffer(int id) => Two("glBindRenderbuffer", Renderbuffer, id);
    public void ActiveTexture(int unit) => One_("glActiveTexture", Texture0 + unit);
    public void Enable(int what) => One_("glEnable", what);
    public void Disable(int what) => One_("glDisable", what);
    public void UseProgram(int id) => One_("glUseProgram", id);
    public void GenerateMipmap() => One_("glGenerateMipmap", Texture2D);
    public void DepthFunc(int f) => One_("glDepthFunc", f);
    public void DepthMask(bool on) => ((delegate* unmanaged<byte, void>)F("glDepthMask"))(on ? (byte)1 : (byte)0);
    public void ColorMask() => ((delegate* unmanaged<byte, byte, byte, byte, void>)F("glColorMask"))(1, 1, 1, 1);
    public void BlendFunc(int a, int b) => Two("glBlendFunc", a, b);
    public void TexParameter(int what, int value) => ((delegate* unmanaged<int, int, int, void>)F("glTexParameteri"))(Texture2D, what, value);
    public void PixelStore(int what, int value) => Two("glPixelStorei", what, value);
    public void Clear(int bits) => One_("glClear", bits);
    public void ClearColor(float r, float g, float b, float a) => ((delegate* unmanaged<float, float, float, float, void>)F("glClearColor"))(r, g, b, a);
    public void Viewport(int w, int h) => ((delegate* unmanaged<int, int, int, int, void>)F("glViewport"))(0, 0, w, h);

    public void BufferData<T>(int target, T[] data) where T : unmanaged
    {
        fixed (T* p = data) ((delegate* unmanaged<int, nint, void*, int, void>)F("glBufferData"))(target, (nint)data.Length * sizeof(T), p, StaticDraw);
    }

    public void TexImage(int format, int w, int h, byte[]? rgba)
    {
        fixed (byte* p = rgba) ((delegate* unmanaged<int, int, int, int, int, int, int, int, void*, void>)F("glTexImage2D"))(Texture2D, 0, format, w, h, 0, Rgba, UnsignedByte, p);
    }

    public void Attribute(int at, int size, int stride, int offset)
    {
        One_("glEnableVertexAttribArray", at);
        ((delegate* unmanaged<int, int, int, byte, int, nint, void>)F("glVertexAttribPointer"))(at, size, Float, 0, stride, offset);
    }

    public void DrawElements(int count) => ((delegate* unmanaged<int, int, int, nint, void>)F("glDrawElements"))(Triangles, count, UnsignedInt, 0);
    public void DrawArrays(int count) => ((delegate* unmanaged<int, int, int, void>)F("glDrawArrays"))(Triangles, 0, count);

    public void RenderbufferStorage(int samples, int format, int w, int h) => ((delegate* unmanaged<int, int, int, int, int, void>)F("glRenderbufferStorageMultisample"))(Renderbuffer, samples, format, w, h);
    public void AttachRenderbuffer(int at, int id) => ((delegate* unmanaged<int, int, int, int, void>)F("glFramebufferRenderbuffer"))(Framebuffer, at, Renderbuffer, id);
    public void AttachTexture(int id) => ((delegate* unmanaged<int, int, int, int, int, void>)F("glFramebufferTexture2D"))(Framebuffer, ColorAttachment0, Texture2D, id, 0);
    public int CheckFramebuffer() => ((delegate* unmanaged<int, int>)F("glCheckFramebufferStatus"))(Framebuffer);
    public void Resolve(int w, int h) => ((delegate* unmanaged<int, int, int, int, int, int, int, int, int, int, void>)F("glBlitFramebuffer"))(0, 0, w, h, 0, 0, w, h, ColorBit, 0x2600);

    public byte[] ReadPixels(int w, int h)
    {
        var px = new byte[w * h * 4];
        fixed (byte* p = px) ((delegate* unmanaged<int, int, int, int, int, int, void*, void>)F("glReadPixels"))(0, 0, w, h, Rgba, UnsignedByte, p);
        return px;
    }

    public int Program(string vertex, string fragment, params string[] attributes)
    {
        int program = ((delegate* unmanaged<int>)F("glCreateProgram"))();
        foreach (var (kind, source) in new[] { (VertexShader, vertex), (FragmentShader, fragment) })
        {
            int shader = ((delegate* unmanaged<int, int>)F("glCreateShader"))(kind);
            var bytes = System.Text.Encoding.ASCII.GetBytes(Header + source);
            int length = bytes.Length, ok = 0;
            fixed (byte* p = bytes) { byte* at = p; ((delegate* unmanaged<int, int, byte**, int*, void>)F("glShaderSource"))(shader, 1, &at, &length); }
            One_("glCompileShader", shader);
            ((delegate* unmanaged<int, int, int*, void>)F("glGetShaderiv"))(shader, CompileStatus, &ok);
            if (ok == 0) throw new InvalidOperationException($"A shader was not taken by {Renderer} ({VersionText}): {Log("glGetShaderInfoLog", shader)}");
            Two("glAttachShader", program, shader);
            One_("glDeleteShader", shader);
        }
        for (int i = 0; i < attributes.Length; i++)
            fixed (byte* p = System.Text.Encoding.ASCII.GetBytes(attributes[i] + "\0")) ((delegate* unmanaged<int, int, byte*, void>)F("glBindAttribLocation"))(program, i, p);
        One_("glLinkProgram", program);
        int linked = 0;
        ((delegate* unmanaged<int, int, int*, void>)F("glGetProgramiv"))(program, LinkStatus, &linked);
        if (linked == 0) throw new InvalidOperationException($"The shaders don't link on {Renderer} ({VersionText}): {Log("glGetProgramInfoLog", program)}");
        return program;
    }

    private string Log(string name, int id)
    {
        var text = new byte[4096];
        int length = 0;
        fixed (byte* p = text) ((delegate* unmanaged<int, int, int*, byte*, void>)F(name))(id, text.Length, &length, p);
        return System.Text.Encoding.UTF8.GetString(text, 0, length);
    }

    private readonly Dictionary<(int, string), int> _places = new();

    private int Place(int program, string name)
    {
        if (_places.TryGetValue((program, name), out int at)) return at;
        fixed (byte* p = System.Text.Encoding.ASCII.GetBytes(name + "\0")) at = ((delegate* unmanaged<int, byte*, int>)F("glGetUniformLocation"))(program, p);
        return _places[(program, name)] = at;
    }

    public void Set(int program, string name, int v) => Two("glUniform1i", Place(program, name), v);
    public void Set(int program, string name, System.Numerics.Vector4 v) => ((delegate* unmanaged<int, float, float, float, float, void>)F("glUniform4f"))(Place(program, name), v.X, v.Y, v.Z, v.W);
    // row vectors in rows are the same numbers in a row as GL's column vectors in columns
    public void Set(int program, string name, System.Numerics.Matrix4x4 m) => ((delegate* unmanaged<int, int, byte, float*, void>)F("glUniformMatrix4fv"))(Place(program, name), 1, 0, (float*)&m);
}
