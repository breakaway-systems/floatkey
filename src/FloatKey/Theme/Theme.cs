using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace FloatKey;

/// <summary>Typed access to the active Breakaway theme resources, plus the keyboard glyph drawing built from them.</summary>
internal static class Theme
{
    public const string DarkUri = "pack://application:,,,/FloatKey;component/Theme/Breakaway.Dark.xaml";
    public const string LightUri = "pack://application:,,,/FloatKey;component/Theme/Breakaway.Light.xaml";

    private static ResourceDictionary Res => Application.Current.Resources;

    public static T Get<T>(string key) => (T)Res[key];

    /// <summary>Motion duration, collapsed to zero when Windows animations are turned off (reduced motion).</summary>
    public static Duration Motion(string key) =>
        SystemParameters.ClientAreaAnimation ? Get<Duration>(key) : new Duration(TimeSpan.Zero);

    public static IEasingFunction? Ease => Res["FK.Motion.Ease"] as IEasingFunction;

    /// <summary>A 24px stroke icon (2px, round caps and joins) from an FK.Icon.* geometry, drawn in <paramref name="brushKey"/>.</summary>
    public static System.Windows.Shapes.Path Icon(Geometry geometry, string brushKey, double size = 24, double stroke = 2)
    {
        var path = new System.Windows.Shapes.Path
        {
            Data = geometry,
            StrokeThickness = stroke,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round,
            Width = 24,
            Height = 24,
            Stretch = Stretch.None,
            IsHitTestVisible = false,
            SnapsToDevicePixels = true,
        };
        if (size != 24) path.LayoutTransform = new ScaleTransform(size / 24, size / 24);
        path.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, brushKey);
        return path;
    }

    public static System.Windows.Shapes.Path Icon(string geometryKey, string brushKey, double size = 24, double stroke = 2) =>
        Icon(Get<Geometry>(geometryKey), brushKey, size, stroke);

    /// <summary>The keyboard glyph as a drawing in its 24x24 design box, filled with the given body/accent brushes.</summary>
    public static DrawingGroup GlyphDrawing(string bodyBrushKey, string accentBrushKey)
    {
        var group = new DrawingGroup();
        group.Children.Add(new GeometryDrawing(Brushes.Transparent, null, Get<Geometry>("FK.Geometry.GlyphFrame")));
        group.Children.Add(new GeometryDrawing(Get<Brush>(bodyBrushKey), null, Get<Geometry>("FK.Geometry.GlyphBody")));
        group.Children.Add(new GeometryDrawing(Get<Brush>(accentBrushKey), null, Get<Geometry>("FK.Geometry.GlyphAccent")));
        group.Freeze();
        return group;
    }
}
