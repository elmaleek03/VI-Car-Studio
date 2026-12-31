using System.Numerics;
using System.Runtime.InteropServices;
using SharpDX.D3DCompiler;
using SharpDX.Direct3D;
using SharpDX.Direct3D11;
using SharpDX.DXGI;
using SharpDX.Mathematics.Interop;
using Device = SharpDX.Direct3D11.Device;

namespace GTA6TechStudio.Services.World;

/// <summary>What "Render car" (<see cref="Render.CarRenderer"/>) shares with the Map Editor of Vice City Studio, whose renderer this is a part of
/// (WorldRenderer.cs and WorldRenderer.Finish.cs there).</summary>
internal static class WorldRenderer
{
    [ComImport, Guid("63aad0b8-7c24-40ff-85a8-640d944cc325"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface ISwapChainPanelNative { [PreserveSig] int SetSwapChain(IntPtr swapChain); }

    [StructLayout(LayoutKind.Sequential)]
    internal struct FrameData
    {
        public Matrix4x4 View; public Vector3 Eye; public float Fog; public Vector2 Pixel; public float PerPixel, Time;
        public Matrix4x4 Back;
        public Vector3 Sun; public float Night;
        public Vector3 SunLight; public float Exposure;
        public Vector3 Zenith; public float Lamps;
        public Vector3 Horizon; public float Indoors;
        public Vector3 SkyFill; public float LampCount;
        public Vector3 GroundFill; public float Turn;
        public Matrix4x4 SunAt0, SunAt1, SunAt2, SunAt3; public Vector4 SunTexel, SunInfo;
        public Matrix4x4 SkyAt; public Vector3 SkyWay; public float SkyOn;
        public Vector3 RoomFill; public float SkyTexel;
        public Matrix4x4 Before; public float Mirrors; public Vector3 Spare;
    }

    /// <summary>Something that is drawn into and read.</summary>
    internal sealed class Sheet : IDisposable
    {
        public readonly Texture2D Texture;
        public readonly RenderTargetView Into;
        public readonly ShaderResourceView? View;
        public readonly int Width, Height;

        public Sheet(Device device, int width, int height, Format format, int samples = 1, bool read = true)
        {
            (Width, Height) = (Math.Max(1, width), Math.Max(1, height));
            Texture = new Texture2D(device, new Texture2DDescription
            {
                Width = Width, Height = Height, MipLevels = 1, ArraySize = 1, Format = format, SampleDescription = new(samples, 0), Usage = ResourceUsage.Default,
                BindFlags = BindFlags.RenderTarget | (read ? BindFlags.ShaderResource : 0)
            });
            Into = new RenderTargetView(device, Texture);
            if (read) View = new ShaderResourceView(device, Texture);
        }

        public void Dispose()
        {
            View?.Dispose();
            Into.Dispose();
            Texture.Dispose();
        }
    }

    /// <summary>All that a view of one size is drawn into.</summary>
    internal sealed class Stage : IDisposable
    {
        private const Format Bright = Format.R11G11B10_Float;

        public readonly int Width, Height, Samples;
        public readonly Sheet Light, More, Moved;
        /// <summary>Only of the view itself: the picture of a resting camera, the corners at half the size, the bright light, and the tools.</summary>
        public readonly Sheet? Still, Mean, Away, Faced, Corners, Between, OverDrawn, Over;
        public readonly Sheet[] Down = Array.Empty<Sheet>();
        private readonly Texture2D _deep;
        public readonly DepthStencilView Depth;
        public readonly ShaderResourceView Deep;

        public Stage(Device device, int width, int height, int samples, bool whole)
        {
            (Width, Height, Samples) = (width, height, samples);
            Light = new(device, width, height, Bright, samples);
            More = new(device, width, height, Format.R8G8B8A8_UNorm, samples);
            Moved = new(device, width, height, Format.R16G16B16A16_Float);
            _deep = new Texture2D(device, new Texture2DDescription
            {
                Width = width, Height = height, MipLevels = 1, ArraySize = 1, Format = Format.R32_Typeless, SampleDescription = new(samples, 0), Usage = ResourceUsage.Default,
                BindFlags = BindFlags.DepthStencil | BindFlags.ShaderResource
            });
            Depth = new DepthStencilView(device, _deep, new DepthStencilViewDescription { Format = Format.D32_Float, Dimension = DepthStencilViewDimension.Texture2DMultisampled });
            Deep = new ShaderResourceView(device, _deep, new ShaderResourceViewDescription { Format = Format.R32_Float, Dimension = ShaderResourceViewDimension.Texture2DMultisampled });
            if (!whole) return;
            Still = new(device, width, height, Format.R16G16B16A16_Float);
            Mean = new(device, width, height, Format.R16G16B16A16_Float);
            int w = (width + 1) / 2, h = (height + 1) / 2;
            Away = new(device, w, h, Format.R32_Float);
            Faced = new(device, w, h, Format.R8G8B8A8_UNorm);
            Corners = new(device, w, h, Format.R8_UNorm);
            Between = new(device, w, h, Format.R8_UNorm);
            Down = Enumerable.Range(1, 5).Select(k => new Sheet(device, width >> k, height >> k, Bright)).ToArray();
            OverDrawn = new(device, width, height, Format.B8G8R8A8_UNorm_SRgb, samples, false);
            Over = new(device, width, height, Format.B8G8R8A8_UNorm_SRgb);
        }

        public void Start(DeviceContext gpu)
        {
            for (int k = 0; k < 14; k++) gpu.PixelShader.SetShaderResource(k, null);
            gpu.OutputMerger.SetTargets(Depth, Light.Into, More.Into);
            gpu.Rasterizer.SetViewport(0, 0, Width, Height);
            gpu.ClearRenderTargetView(Light.Into, new RawColor4(0, 0, 0, 0));
            gpu.ClearRenderTargetView(More.Into, new RawColor4(0.5f, 0.5f, 0, 0));
            gpu.ClearDepthStencilView(Depth, DepthStencilClearFlags.Depth, 0, 0);
        }

        public void StartOver(DeviceContext gpu)
        {
            for (int k = 0; k < 10; k++) gpu.PixelShader.SetShaderResource(k, null);
            gpu.OutputMerger.SetTargets(Depth, OverDrawn!.Into);
            gpu.Rasterizer.SetViewport(0, 0, Width, Height);
            gpu.ClearRenderTargetView(OverDrawn.Into, new RawColor4(0, 0, 0, 0));
        }

        public void JoinOver(DeviceContext gpu)
        {
            gpu.OutputMerger.ResetTargets();
            gpu.ResolveSubresource(OverDrawn!.Texture, 0, Over!.Texture, 0, Format.B8G8R8A8_UNorm_SRgb);
        }

        public void Dispose()
        {
            foreach (var x in new IDisposable?[] { Light, More, Moved, Still, Mean, Away, Faced, Corners, Between, OverDrawn, Over, Depth, Deep, _deep }.Concat(Down)) x?.Dispose();
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct StepData { public Vector2 Texel; public float Amount, Mix; public Vector4 Plain; }

    internal static CompilationResult Compile(string source, string entry, string profile, int samples = 4)
    {
        var made = ShaderBytecode.Compile(source, entry, profile, ShaderFlags.OptimizationLevel3 | ShaderFlags.PackMatrixRowMajor, EffectFlags.None,
            new[] { new SharpDX.Direct3D.ShaderMacro("SAMPLES", samples) }, null, "world");
        if (made.Bytecode == null) throw new InvalidOperationException(made.Message);
        return made;
    }

    internal static void Save(Device Device, DeviceContext _gpu, Texture2D back, string file)
    {
        var d = back.Description;
        d.Usage = ResourceUsage.Staging;
        d.BindFlags = BindFlags.None;
        d.CpuAccessFlags = CpuAccessFlags.Read;
        d.OptionFlags = ResourceOptionFlags.None;
        using var copy = new Texture2D(Device, d);
        _gpu.CopyResource(back, copy);
        var box = _gpu.MapSubresource(copy, 0, MapMode.Read, SharpDX.Direct3D11.MapFlags.None);
        var pixels = new byte[d.Width * d.Height * 4];
        for (int y = 0; y < d.Height; y++) Marshal.Copy(box.DataPointer + y * box.RowPitch, pixels, y * d.Width * 4, d.Width * 4);
        _gpu.UnmapSubresource(copy, 0);
        for (int i = 3; i < pixels.Length; i += 4) pixels[i] = 255;
#if DEBUG
        // many frames for a test: the size, then the pixels
        if (file.EndsWith(".raw")) { File.WriteAllBytes(file, BitConverter.GetBytes(d.Width).Concat(BitConverter.GetBytes(d.Height)).Concat(pixels).ToArray()); return; }
#endif
        using var s = new FileStream(file, FileMode.Create, FileAccess.ReadWrite);
        using var ras = s.AsRandomAccessStream();
        var encoder = Windows.Graphics.Imaging.BitmapEncoder.CreateAsync(Windows.Graphics.Imaging.BitmapEncoder.PngEncoderId, ras).AsTask().GetAwaiter().GetResult();
        encoder.SetPixelData(Windows.Graphics.Imaging.BitmapPixelFormat.Bgra8, Windows.Graphics.Imaging.BitmapAlphaMode.Ignore, (uint)d.Width, (uint)d.Height, 96, 96, pixels);
        encoder.FlushAsync().AsTask().GetAwaiter().GetResult();
    }
}
