using D2D = SharpDX.Direct2D1;
using DW = SharpDX.DirectWrite;
using SDX = SharpDX;
using WIC = SharpDX.WIC;

namespace GTA6TechStudio.Services;

// how a plate is drawn on Windows; the Linux app has its own (Compat.cs says where)
public static partial class Plates
{
    private static SDX.Mathematics.Interop.RawColor4 Colour(string hex) => new(Convert.ToByte(hex[..2], 16) / 255f, Convert.ToByte(hex.Substring(2, 2), 16) / 255f, Convert.ToByte(hex.Substring(4, 2), 16) / 255f, 1);

    private static byte[] Draw(PlateDesign design, string text, int w, int h, string? over, bool png)
    {
        using var wic = new WIC.ImagingFactory();
        using var d2d = new D2D.Factory();
        using var dw = new DW.Factory();
        using var bitmap = new WIC.Bitmap(wic, w, h, WIC.PixelFormat.Format32bppPBGRA, WIC.BitmapCreateCacheOption.CacheOnLoad);
        using (var target = new D2D.WicRenderTarget(d2d, bitmap, new D2D.RenderTargetProperties()))
        {
            target.BeginDraw();
            target.TextAntialiasMode = D2D.TextAntialiasMode.Grayscale;
            target.Clear(Colour(design.Paper));
            float k = h / 256f;
            using var ink = new D2D.SolidColorBrush(target, Colour(design.Ink));
            using var small = new D2D.SolidColorBrush(target, Colour(design.LineInk));
            if (over != null)
            {
                using var decoder = new WIC.BitmapDecoder(wic, over, WIC.DecodeOptions.CacheOnLoad);
                using var page = decoder.GetFrame(0);
                using var converted = new WIC.FormatConverter(wic);
                converted.Initialize(page, WIC.PixelFormat.Format32bppPBGRA);
                using var picture = D2D.Bitmap.FromWicBitmap(target, converted);
                target.DrawBitmap(picture, new SDX.Mathematics.Interop.RawRectangleF(0, 0, w, h), 1, D2D.BitmapInterpolationMode.Linear);
                design = design with { Band = null, Mark = null, Line = "" };
            }
            var line = design.Line;
            // one that is all words has them where the text is, which the game puts under them
            bool words = design.Ink == design.Paper;
            var strip = new SDX.Mathematics.Interop.RawRectangleF(0, words ? 0 : h - 56 * k, w, h);
            if (design.Band != null)
            {
                using var band = new D2D.SolidColorBrush(target, Colour(design.Band));
                target.FillRectangle(strip, band);
            }
            if (design.Mark != null)
            {
                using var mark = new D2D.SolidColorBrush(target, Colour(design.Mark));
                target.FillEllipse(new D2D.Ellipse(new(w / 2f, 122 * k), 40 * k, 40 * k), mark);
            }
            if (line.Length > 0)
            {
                using var format = new DW.TextFormat(dw, "Bahnschrift", DW.FontWeight.SemiBold, DW.FontStyle.Normal, words ? 480f / Math.Max(line.Length, 6) * 1.6f * k : Math.Clamp(34 * 20f / Math.Max(line.Length, 1), 15, 34) * k)
                {
                    TextAlignment = DW.TextAlignment.Center, ParagraphAlignment = DW.ParagraphAlignment.Center, WordWrapping = DW.WordWrapping.NoWrap
                };
                target.DrawText(line, format, strip, small);
            }
            // a place each, as in the game
            using var letters = new DW.TextFormat(dw, "Bahnschrift", DW.FontWeight.Normal, DW.FontStyle.Normal, 138 * k)
            {
                TextAlignment = DW.TextAlignment.Center, ParagraphAlignment = DW.ParagraphAlignment.Center, WordWrapping = DW.WordWrapping.NoWrap
            };
            float left = 0.073f * w, step = (0.927f - 0.073f) * w / Length, middle = (0.288f + 0.696f) / 2 * h;
            for (int i = 0; i < Math.Min(text.Length, Length); i++)
            {
                if (text[i] == ' ') continue;
                target.Transform = new SDX.Mathematics.Interop.RawMatrix3x2(0.72f, 0, 0, 1, left + step * (i + 0.5f), middle);
                target.DrawText(text[i].ToString(), letters, new(-step, -90 * k, step, 90 * k), ink);
            }
            target.Transform = new SDX.Mathematics.Interop.RawMatrix3x2(1, 0, 0, 1, 0, 0);
            target.DrawRoundedRectangle(new D2D.RoundedRectangle { Rect = new(3 * k, 3 * k, w - 3 * k, h - 3 * k), RadiusX = 14 * k, RadiusY = 14 * k }, ink, 2 * k);
            target.EndDraw();
        }
        if (!png)
        {
            var px = new byte[4 * w * h];
            bitmap.CopyPixels(px, 4 * w);
            return px;
        }
        using var mem = new MemoryStream();
        using (var stream = new WIC.WICStream(wic, mem))
        using (var encoder = new WIC.PngBitmapEncoder(wic, stream))
        using (var frame = new WIC.BitmapFrameEncode(encoder))
        {
            frame.Initialize();
            frame.SetSize(w, h);
            var format = WIC.PixelFormat.Format32bppBGRA;
            frame.SetPixelFormat(ref format);
            frame.WriteSource(bitmap);
            frame.Commit();
            encoder.Commit();
        }
        return mem.ToArray();
    }
}
