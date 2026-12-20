using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace FloatKey.Settings;

/// <summary>Small factory helpers so every settings control picks up the Breakaway styles and roles.</summary>
internal static class Ui
{
    public static TextBlock Text(string text, string sizeKey = "FK.Font.BodySize", string brushKey = "FK.Brush.Ink",
                                 FontWeight? weight = null, string familyKey = "FK.Font.Family")
    {
        var t = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, FontWeight = weight ?? FontWeights.Normal };
        t.SetResourceReference(TextBlock.FontFamilyProperty, familyKey);
        t.SetResourceReference(TextBlock.FontSizeProperty, sizeKey);
        t.SetResourceReference(TextBlock.ForegroundProperty, brushKey);
        return t;
    }

    public static TextBlock H2(string text) => Text(text, "FK.Font.H2Size", weight: FontWeights.Bold, familyKey: "FK.Font.Display");

    public static TextBlock H3(string text)
    {
        var t = Text(text, "FK.Font.H3Size", weight: FontWeights.Bold, familyKey: "FK.Font.Display");
        t.Margin = new Thickness(0, 32, 0, 4);
        return t;
    }

    /// <summary>Supporting line under a heading (small, ink-2).</summary>
    public static TextBlock Lede(string text)
    {
        var t = Text(text, "FK.Font.SmallSize", "FK.Brush.Ink2");
        t.Margin = new Thickness(0, 0, 0, 12);
        return t;
    }

    /// <summary>Field label ("label" style: 14 / 600).</summary>
    public static TextBlock Label(string text)
    {
        var t = Text(text, "FK.Font.SmallSize", weight: FontWeights.SemiBold);
        t.Margin = new Thickness(0, 12, 0, 6);
        return t;
    }

    public static Button Button(string text, string styleKey, RoutedEventHandler onClick)
    {
        var b = new Button { Content = text };
        b.SetResourceReference(FrameworkElement.StyleProperty, styleKey);
        b.Click += onClick;
        return b;
    }

    public static Button IconButton(string iconKey, string name, RoutedEventHandler onClick)
    {
        var b = new Button { ToolTip = name };
        b.SetResourceReference(FrameworkElement.StyleProperty, "FK.Button.Icon");
        AutomationProperties.SetName(b, name);
        var icon = Theme.Icon(iconKey, "FK.Brush.Ink2");
        // Follow the button's foreground (ink-2, ink on hover, muted when disabled).
        icon.SetBinding(System.Windows.Shapes.Shape.StrokeProperty,
            new System.Windows.Data.Binding(nameof(Control.Foreground)) { Source = b });
        b.Content = icon;
        b.Click += onClick;
        return b;
    }

    public static TextBox TextBox(string? text = null)
    {
        var t = new TextBox { Text = text ?? "" };
        t.SetResourceReference(FrameworkElement.StyleProperty, "FK.TextBox");
        return t;
    }

    public static ToggleButton Chip(string text)
    {
        var c = new ToggleButton { Content = text };
        c.SetResourceReference(FrameworkElement.StyleProperty, "FK.Chip");
        return c;
    }

    public static RadioButton Segment(string text, string group)
    {
        var r = new RadioButton { Content = text, GroupName = group };
        r.SetResourceReference(FrameworkElement.StyleProperty, "FK.Chip");
        return r;
    }

    public static CheckBox Switch(string text)
    {
        var c = new CheckBox { Content = Text(text) };
        c.SetResourceReference(FrameworkElement.StyleProperty, "FK.Switch");
        return c;
    }

    /// <summary>A card (radius-md, surface-raised, hairline border) holding <paramref name="child"/>.</summary>
    public static Border Card(UIElement child)
    {
        var b = new Border
        {
            BorderThickness = new Thickness(1),
            Padding = new Thickness(20, 12, 20, 20),
            Margin = new Thickness(0, 0, 0, 12),
            Child = child,
        };
        b.SetResourceReference(Border.CornerRadiusProperty, "FK.Radius.Md"); // radius-md: cards
        b.SetResourceReference(Border.BackgroundProperty, "FK.Brush.SurfaceRaised");
        b.SetResourceReference(Border.BorderBrushProperty, "FK.Brush.Border");
        return b;
    }
}

/// <summary>Inline error in the system's error style: danger text with the alert icon, naming the fix.</summary>
internal sealed class ErrorText : StackPanel
{
    private readonly TextBlock _text;

    public ErrorText()
    {
        Orientation = Orientation.Horizontal;
        Margin = new Thickness(0, 8, 0, 0);
        Visibility = Visibility.Collapsed;
        var icon = Theme.Icon("FK.Icon.Alert", "FK.Brush.Danger", 18);
        icon.Margin = new Thickness(0, 1, 8, 0);
        icon.VerticalAlignment = VerticalAlignment.Top;
        Children.Add(icon);
        _text = Ui.Text("", "FK.Font.SmallSize", "FK.Brush.Danger");
        _text.MaxWidth = 460;
        Children.Add(_text);
    }

    /// <summary>Shows the message, or hides the row when it is null.</summary>
    public void Show(string? message)
    {
        _text.Text = message ?? "";
        Visibility = message == null ? Visibility.Collapsed : Visibility.Visible;
    }
}
