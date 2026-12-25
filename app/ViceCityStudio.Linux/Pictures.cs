using SkiaSharp;

namespace GTA6TechStudio.Services;

/// <summary>Pictures for the game's textures: a texture keeps its size, so a new picture is scaled to it.</summary>
public static class Pictures
{
    public static readonly string[] Types = { ".png", ".jpg", ".jpeg", ".bmp", ".webp", ".gif" };

    public static (uint Width, uint Height) Size(string file)
    {
        using var codec = SKCodec.Create(file) ?? throw new IOException($"{Path.GetFileName(file)} can't be read as a picture");
        return ((uint)codec.Info.Width, (uint)codec.Info.Height);
    }

    /// <summary>Writes any picture as a PNG of the given size.</summary>
    public static void Fit(string from, string to, uint width, uint height)
    {
        using var codec = SKCodec.Create(from) ?? throw new IOException($"{Path.GetFileName(from)} can't be read as a picture");
        // straight alpha: the colour under clear spots means something in some of the game's textures
        var info = new SKImageInfo(codec.Info.Width, codec.Info.Height, SKColorType.Rgba8888, SKAlphaType.Unpremul, SKColorSpace.CreateSrgb());
        using var whole = SKBitmap.Decode(codec, info) ?? throw new IOException($"{Path.GetFileName(from)} can't be read as a picture");
        var picture = whole;
        if (whole.Width != width || whole.Height != height)
            picture = whole.Resize(info.WithSize((int)width, (int)height), SKFilterQuality.High) ?? throw new IOException("The picture can't be scaled");
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            using var pixels = picture.PeekPixels();
            using var png = pixels.Encode(SKPngEncoderOptions.Default) ?? throw new IOException("The picture can't be written");
            using var file = File.Create(to);
            png.SaveTo(file);
        }
        finally { if (picture != whole) picture.Dispose(); }
    }

    // ---- as the shared services call them ----

    public static Task<(uint Width, uint Height)> SizeAsync(string file) => Task.Run(() => Size(file));
    public static Task FitAsync(string from, string to, uint width, uint height) => Task.Run(() => Fit(from, to, width, height));
    public static Task<string?> PickAsync() => Ui.PickPictureAsync();

    /// <summary>The viewport here takes a solid material's alpha for no more than what it cuts out: nothing has to be taken off.</summary>
    public static byte[] Solid(byte[] png) => png;

    private static (int Width, int Height, byte[] Px) Read(SKCodec? codec, string what, Func<int, int, (int Width, int Height)> size)
    {
        if (codec == null) throw new IOException($"{what} can't be read as a picture");
        var info = new SKImageInfo(codec.Info.Width, codec.Info.Height, SKColorType.Bgra8888, SKAlphaType.Unpremul);
        using var whole = SKBitmap.Decode(codec, info) ?? throw new IOException($"{what} can't be read as a picture");
        var (w, h) = size(info.Width, info.Height);
        if (w == info.Width && h == info.Height) return (w, h, whole.Bytes);
        using var scaled = whole.Resize(info.WithSize(w, h), SKFilterQuality.High) ?? throw new IOException("The picture can't be scaled");
        return (w, h, scaled.Bytes);
    }

    /// <summary>A picture's pixels (BGRA, straight alpha), neither side longer than <paramref name="most"/>.</summary>
    public static (int Width, int Height, byte[] Px) Read(string file, int most)
    {
        using var codec = SKCodec.Create(file);
        return Read(codec, Path.GetFileName(file), (w, h) => Math.Min(1, (double)most / Math.Max(w, h)) is var k ? (Math.Max(1, (int)Math.Round(w * k)), Math.Max(1, (int)Math.Round(h * k))) : default);
    }

    public static (int Width, int Height, byte[] Px) Read(string file, int width, int height)
    {
        using var codec = SKCodec.Create(file);
        return Read(codec, Path.GetFileName(file), (_, _) => (width, height));
    }

    /// <summary>A picture file's pixels: BGRA, straight alpha.</summary>
    public static Task<(int Width, int Height, byte[] Px)> PixelsAsync(byte[] file) => Task.Run(() =>
    {
        using var codec = SKCodec.Create(new SKMemoryStream(file));
        return Read(codec, "It", (w, h) => (w, h));
    });

    /// <summary>BGRA pixels with straight alpha as a PNG.</summary>
    public static Task<byte[]> PngAsync(int width, int height, byte[] px) => Task.Run(() => Png(width, height, px, SKAlphaType.Unpremul));

    internal static byte[] Png(int width, int height, byte[] px, SKAlphaType alpha)
    {
        var info = new SKImageInfo(width, height, SKColorType.Bgra8888, alpha);
        using var data = SKData.CreateCopy(px);
        using var image = SKImage.FromPixels(info, data, width * 4);
        using var png = image.Encode(SKEncodedImageFormat.Png, 100);
        return png.ToArray();
    }
}
