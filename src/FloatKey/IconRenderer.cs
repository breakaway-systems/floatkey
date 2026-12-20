using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace FloatKey;

/// <summary>
/// Renders the app icon (the keyboard glyph on a graphite tile with radius-icon corners) from the
/// theme resources into raw pixels, for the tray icon and window icons.
/// </summary>
internal static class IconRenderer
{
    public static BitmapSource RenderIcon(int size)
    {
        var tile = Theme.Get<Brush>("FK.Brush.IconTile");
        double radius = size * Theme.Get<double>("FK.Icon.TileRadiusFraction");
        double glyphBox = size * Theme.Get<double>("FK.Icon.GlyphFraction");
        var glyph = Theme.GlyphDrawing("FK.Brush.IconGlyph", "FK.Brush.IconGlyphAccent");

        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRoundedRectangle(tile, null, new Rect(0, 0, size, size), radius, radius);
            double offset = (size - glyphBox) / 2;
            dc.PushTransform(new TranslateTransform(offset, offset));
            dc.PushTransform(new ScaleTransform(glyphBox / 24.0, glyphBox / 24.0));
            dc.DrawDrawing(glyph);
            dc.Pop();
            dc.Pop();
        }

        var rtb = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(visual);
        rtb.Freeze();
        return rtb;
    }

    /// <summary>Straight-alpha BGRA32 pixels of <see cref="RenderIcon"/>.</summary>
    public static byte[] RenderBgra(int size)
    {
        var straight = new FormatConvertedBitmap(RenderIcon(size), PixelFormats.Bgra32, null, 0);
        var pixels = new byte[size * size * 4];
        straight.CopyPixels(pixels, size * 4, 0);
        return pixels;
    }
}