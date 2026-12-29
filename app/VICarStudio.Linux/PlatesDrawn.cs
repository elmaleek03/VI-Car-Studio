using SkiaSharp;

namespace GTA6TechStudio.Services;

// how a plate is drawn here: as PlatesDrawn.cs of the Windows app does
public static partial class Plates
{
    private static byte[] Draw(PlateDesign design, string text, int w, int h, string? over, bool png)
    {
        using var map = new SKBitmap(new SKImageInfo(w, h, SKColorType.Bgra8888, SKAlphaType.Premul));
        using var on = new SKCanvas(map);
        float k = h / 256f;
        SKPaint Of(string hex) => new() { Color = SKColor.Parse(hex), IsAntialias = true };
        on.Clear(SKColor.Parse(design.Paper));
        using var ink = Of(design.Ink);
        if (over != null)
        {
            using var picture = SKBitmap.Decode(over);
            if (picture != null) on.DrawBitmap(picture, new SKRect(0, 0, w, h));
            design = design with { Band = null, Mark = null, Line = "" };
        }
        using var face = SKTypeface.FromFamilyName(null, SKFontStyleWeight.SemiBold, SKFontStyleWidth.Condensed, SKFontStyleSlant.Upright);
        void Words(string said, float size, float x, float y, SKPaint paint)
        {
            using var font = new SKFont(face, size);
            using var measure = new SKPaint(font);
            float wide = measure.MeasureText(said);
            font.GetFontMetrics(out var m);
            on.DrawText(said, x - wide / 2, y - (m.Ascent + m.Descent) / 2, font, paint);
        }
        // one that is all words has them where the text is, which the game puts under them
        bool words = design.Ink == design.Paper;
        float top = words ? 0 : h - 56 * k;
        if (design.Band != null) { using var band = Of(design.Band); on.DrawRect(new SKRect(0, top, w, h), band); }
        if (design.Mark != null) { using var mark = Of(design.Mark); on.DrawCircle(w / 2f, 122 * k, 40 * k, mark); }
        if (design.Line is { Length: > 0 } line)
        {
            using var small = Of(design.LineInk);
            Words(line, words ? 480f / Math.Max(line.Length, 6) * 1.6f * k : Math.Clamp(34 * 20f / line.Length, 15, 34) * k, w / 2f, (top + h) / 2, small);
        }
        // a place each, as in the game
        float left = 0.073f * w, step = (0.927f - 0.073f) * w / Length, middle = (0.288f + 0.696f) / 2 * h;
        for (int i = 0; i < Math.Min(text.Length, Length); i++)
        {
            if (text[i] == ' ') continue;
            on.Save();
            on.Translate(left + step * (i + 0.5f), middle);
            on.Scale(0.72f, 1);
            Words(text[i].ToString(), 138 * k, 0, 0, ink);
            on.Restore();
        }
        (ink.Style, ink.StrokeWidth) = (SKPaintStyle.Stroke, 2 * k);
        on.DrawRoundRect(new SKRect(3 * k, 3 * k, w - 3 * k, h - 3 * k), 14 * k, 14 * k, ink);
        on.Flush();
        return png ? Pictures.Png(w, h, map.Bytes, SKAlphaType.Premul) : map.Bytes;
    }
}
