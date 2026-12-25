using System.Runtime.InteropServices;
using GTA6TechStudio.Scene;
using SkiaSharp;

/// <summary>An OpenGL context without a window, to draw models where there is no display.</summary>
internal static class OffScreen
{
    [DllImport("libEGL.so.1")] private static extern IntPtr eglGetProcAddress(string name);
    [DllImport("libEGL.so.1")] private static extern bool eglInitialize(IntPtr display, out int major, out int minor);
    [DllImport("libEGL.so.1")] private static extern bool eglBindAPI(int api);
    [DllImport("libEGL.so.1")] private static extern bool eglChooseConfig(IntPtr display, int[] want, IntPtr[] found, int size, out int count);
    [DllImport("libEGL.so.1")] private static extern IntPtr eglCreateContext(IntPtr display, IntPtr config, IntPtr share, int[] want);
    [DllImport("libEGL.so.1")] private static extern bool eglMakeCurrent(IntPtr display, IntPtr draw, IntPtr read, IntPtr context);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate IntPtr GetDisplay(int platform, IntPtr native, IntPtr attributes);

    public static Gl Make(bool es)
    {
        var display = Marshal.GetDelegateForFunctionPointer<GetDisplay>(eglGetProcAddress("eglGetPlatformDisplayEXT"))(0x31DD /* surfaceless */, IntPtr.Zero, IntPtr.Zero);
        if (!eglInitialize(display, out _, out _)) throw new InvalidOperationException("no EGL");
        eglBindAPI(es ? 0x30A0 : 0x30A2);
        var configs = new IntPtr[1];
        eglChooseConfig(display, new[] { 0x3033, 0, 0x3040, es ? 0x40 : 8, 0x3038 }, configs, 1, out int n);
        var context = eglCreateContext(display, n > 0 ? configs[0] : IntPtr.Zero, IntPtr.Zero, es ? new[] { 0x3098, 3, 0x3038 } : new[] { 0x3098, 3, 0x30FB, 3, 0x30FD, 1, 0x3038 });
        if (context == IntPtr.Zero || !eglMakeCurrent(display, IntPtr.Zero, IntPtr.Zero, context)) throw new InvalidOperationException("no GL context");
        return new Gl(eglGetProcAddress);
    }

    /// <summary>Draws a scene with all its pictures.</summary>
    public static byte[] Draw(Renderer r, Gl gl, Scene3D scene, Camera camera, int w = 1100, int h = 650)
    {
        int target = gl.GenFramebuffer(), texture = gl.GenTexture();
        gl.BindTexture(texture); gl.TexImage(Gl.Rgba8, w, h, null);
        gl.BindFramebuffer(Gl.Framebuffer, target); gl.AttachTexture(texture);
        r.Show(scene);
        do { r.Draw(camera, target, w, h); if (r.Waiting > 0) Thread.Sleep(2); } while (r.Waiting > 0);
        r.Draw(camera, target, w, h);
        var png = r.Png();
        gl.DeleteFramebuffer(target); gl.DeleteTexture(texture);
        return png;
    }

    /// <summary>How much of a picture isn't its background, 0 to 1, and the middle colour of that.</summary>
    public static (double Part, SKColor Mean) Seen(byte[] png)
    {
        using var map = SKBitmap.Decode(png);
        var back = map.GetPixel(2, 2);
        long n = 0, r = 0, g = 0, b = 0;
        foreach (var c in map.Pixels)
            if (Math.Abs(c.Red - back.Red) + Math.Abs(c.Green - back.Green) + Math.Abs(c.Blue - back.Blue) > 24) { n++; r += c.Red; g += c.Green; b += c.Blue; }
        return ((double)n / (map.Width * map.Height), n == 0 ? back : new((byte)(r / n), (byte)(g / n), (byte)(b / n)));
    }
}
