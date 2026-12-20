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

/// <summary>
/// radius-pill. WPF scales an oversized corner radius separately along each side, which turns a "999" pill into
/// an ellipse, so a pill border instead keeps its radius at half its height (or width, if narrower) as it resizes.
/// Set <c>Pill.IsPill="True"</c> on a Border in XAML, or <see cref="SetIsPill"/> in code.
/// </summary>
public static class Pill
{
    public static readonly DependencyProperty IsPillProperty = DependencyProperty.RegisterAttached(
        "IsPill", typeof(bool), typeof(Pill), new PropertyMetadata(false, OnIsPillChanged));

    public static bool GetIsPill(DependencyObject o) => (bool)o.GetValue(IsPillProperty);
    public static void SetIsPill(DependencyObject o, bool value) => o.SetValue(IsPillProperty, value);

    private static void OnIsPillChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not System.Windows.Controls.Border b) return;
        b.SizeChanged -= OnSizeChanged;
        if (e.NewValue is true)
        {
            b.SizeChanged += OnSizeChanged;
            Apply(b);
        }
    }

    private static void OnSizeChanged(object sender, SizeChangedEventArgs e) => Apply((System.Windows.Controls.Border)sender);

    private static void Apply(System.Windows.Controls.Border b)
    {
        double w = !double.IsNaN(b.Width) ? b.Width : b.ActualWidth;
        double h = !double.IsNaN(b.Height) ? b.Height : b.ActualHeight;
        if (w <= 0 || h <= 0) return;
        b.CornerRadius = new CornerRadius(Math.Min(w, h) / 2);
    }
}
