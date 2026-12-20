using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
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
    public static TextBlock Label(string text, double top = 12, bool optional = false)
    {
        var t = Text(text, "FK.Font.LabelSize", weight: FontWeights.SemiBold);
        if (optional)
        {
            var hint = new System.Windows.Documents.Run(" (optional)") { FontWeight = FontWeights.Normal };
            hint.SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty, "FK.Brush.Ink3");
            t.Inlines.Add(hint);
        }
        t.Margin = new Thickness(0, top, 0, 8);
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
        r.SetResourceReference(FrameworkElement.StyleProperty, "FK.Segment");
        AutomationProperties.SetName(r, text);
        return r;
    }

    /// <summary>
    /// A Breakaway segmented control: a pill track holding <paramref name="options"/> as radio segments. With
    /// <paramref name="fill"/> the segments share the full width equally.
    /// </summary>
    public static (Border track, RadioButton[] segments) Segmented(string name, bool fill, params string[] options)
    {
        string group = "fk-seg-" + (++_groups);
        var segments = new RadioButton[options.Length];
        // Filling: equal shares of the width, but never narrower than a segment's own label.
        Panel panel = fill ? new Grid() : new StackPanel { Orientation = Orientation.Horizontal };
        for (int i = 0; i < options.Length; i++)
        {
            segments[i] = Segment(options[i], group);
            if (panel is Grid grid)
            {
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                Grid.SetColumn(segments[i], i);
            }
            panel.Children.Add(segments[i]);
        }
        if (panel is Grid g)
        {
            g.Loaded += (_, _) =>
            {
                for (int i = 0; i < segments.Length; i++)
                {
                    segments[i].Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                    g.ColumnDefinitions[i].MinWidth = segments[i].DesiredSize.Width;
                }
            };
        }
        var track = new Border { Child = panel };
        track.SetResourceReference(FrameworkElement.StyleProperty, "FK.SegmentedTrack");
        if (!fill) track.HorizontalAlignment = HorizontalAlignment.Left;
        AutomationProperties.SetName(track, name);
        return (track, segments);
    }

    private static int _groups;

    public static CheckBox Switch(string text)
    {
        var c = new CheckBox { Content = Text(text) };
        c.SetResourceReference(FrameworkElement.StyleProperty, "FK.Switch");
        return c;
    }

    /// <summary>A bare on/off toggle for a row whose label is elsewhere; <paramref name="name"/> is read out.</summary>
    public static CheckBox Toggle(string name)
    {
        var c = new CheckBox();
        c.SetResourceReference(FrameworkElement.StyleProperty, "FK.Switch");
        AutomationProperties.SetName(c, name);
        return c;
    }

    /// <summary>
    /// A card (radius-md, surface-raised, hairline border, shadow-1) holding <paramref name="child"/>. The shadow
    /// is drawn by a plain shape behind the card so the text inside isn't rendered through the effect.
    /// </summary>
    public static FrameworkElement Card(UIElement child, Thickness? padding = null)
    {
        var shadow = new Border();
        shadow.SetResourceReference(Border.CornerRadiusProperty, "FK.Radius.Md");
        shadow.SetResourceReference(Border.BackgroundProperty, "FK.Brush.SurfaceRaised");
        shadow.SetResourceReference(UIElement.EffectProperty, "FK.Effect.CardShadow");
        var card = new Border { BorderThickness = new Thickness(1), Padding = padding ?? new Thickness(0), Child = child };
        card.SetResourceReference(Border.CornerRadiusProperty, "FK.Radius.Md"); // radius-md: cards
        card.SetResourceReference(Border.BackgroundProperty, "FK.Brush.SurfaceRaised");
        card.SetResourceReference(Border.BorderBrushProperty, "FK.Brush.Border");
        var g = new Grid();
        g.Children.Add(shadow);
        g.Children.Add(card);
        return g;
    }

    /// <summary>A hairline between rows of a card, inset 16 on each side.</summary>
    public static Border Divider()
    {
        var d = new Border { Height = 1, Margin = new Thickness(16, 0, 16, 0) };
        d.SetResourceReference(Border.BackgroundProperty, "FK.Brush.Border");
        return d;
    }

    /// <summary>Row heading ("title" style: 18 / 600).</summary>
    public static TextBlock Title(string text)
    {
        var t = Text(text, "FK.Font.TitleSize", weight: FontWeights.SemiBold);
        t.TextWrapping = TextWrapping.NoWrap;
        t.TextTrimming = TextTrimming.CharacterEllipsis;
        return t;
    }

    /// <summary>Small supporting line under a row heading.</summary>
    public static TextBlock Note(string text, string brushKey = "FK.Brush.Ink2") => Text(text, "FK.Font.SmallSize", brushKey);

    /// <summary>Group title above a card ("label" style, ink-2).</summary>
    public static TextBlock GroupTitle(string text, bool first)
    {
        var t = Text(text, "FK.Font.LabelSize", "FK.Brush.Ink2", FontWeights.SemiBold);
        t.Margin = new Thickness(4, first ? 0 : 12, 0, 6);
        return t;
    }

    /// <summary>
    /// A card row: heading (and optional note) on the left, <paramref name="control"/> on the right.
    /// At least 56 high; rows with a note get 12 above and below.
    /// </summary>
    public static Grid SettingRow(string title, string? note, FrameworkElement control, out TextBlock? noteText)
    {
        var g = new Grid { MinHeight = 56 };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, note != null ? 12 : 0, 16, note != null ? 12 : 0) };
        var heading = Title(title);
        heading.TextWrapping = TextWrapping.Wrap;
        text.Children.Add(heading);
        noteText = null;
        if (note != null)
        {
            noteText = Note(note);
            text.Children.Add(noteText);
        }
        g.Children.Add(text);
        control.VerticalAlignment = VerticalAlignment.Center;
        control.Margin = new Thickness(0, 0, 16, 0);
        Grid.SetColumn(control, 1);
        g.Children.Add(control);
        return g;
    }

    /// <summary>
    /// A pill stepper (44 high): minus, the value, plus. Returns the value text so the caller can update it.
    /// </summary>
    public static Border Stepper(string name, Action minus, Action plus, out TextBlock value)
    {
        var down = IconButton("FK.Icon.Minus", "Decrease " + name, (_, _) => minus());
        var up = IconButton("FK.Icon.PlusSmall", "Increase " + name, (_, _) => plus());
        foreach (var b in new[] { down, up }) b.SetResourceReference(Control.ForegroundProperty, "FK.Brush.Ink");
        value = Text("", "FK.Font.ButtonSize", weight: FontWeights.SemiBold);
        value.MinWidth = 68;
        value.TextAlignment = TextAlignment.Center;
        value.VerticalAlignment = VerticalAlignment.Center;
        value.Padding = new Thickness(4, 0, 4, 0);
        value.TextWrapping = TextWrapping.NoWrap;
        Typography.SetNumeralAlignment(value, FontNumeralAlignment.Tabular);
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(down);
        row.Children.Add(value);
        row.Children.Add(up);
        var pill = new Border { Child = row, Height = 44, ClipToBounds = true };
        Pill.SetIsPill(pill, true);
        pill.SetResourceReference(Border.BorderThicknessProperty, "FK.Border.Input");
        pill.SetResourceReference(Border.BorderBrushProperty, "FK.Brush.BorderInput");
        pill.SetResourceReference(Border.BackgroundProperty, "FK.Brush.SurfaceRaised");
        AutomationProperties.SetName(pill, name);
        return pill;
    }

    /// <summary>
    /// What an action sends, as key caps (one Breakaway badge per key: "Win" "Tab"). Text, programs and the
    /// keyboard toggle show as one cap.
    /// </summary>
    public static StackPanel Keys(ActionConfig? action)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        SetKeys(panel, action);
        return panel;
    }

    public static void SetKeys(StackPanel panel, ActionConfig? action)
    {
        panel.Children.Clear();
        if (action == null) return;
        bool keys = string.Equals(action.Type?.Trim(), "keys", StringComparison.OrdinalIgnoreCase);
        var caps = keys
            ? (action.Keys ?? "").Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            : new[] { action.HintText() };
        for (int i = 0; i < caps.Length; i++)
        {
            if (caps[i].Length == 0) continue;
            var t = Text(caps[i], "FK.Font.BadgeSize", "FK.Brush.Ink2", FontWeights.Medium);
            t.TextWrapping = TextWrapping.NoWrap;
            t.TextTrimming = TextTrimming.CharacterEllipsis;
            t.MaxWidth = 160;
            t.VerticalAlignment = VerticalAlignment.Center;
            var cap = new Border { Height = 24, Padding = new Thickness(8, 0, 8, 0), Child = t, Margin = new Thickness(i == 0 ? 0 : 4, 0, 0, 0) };
            cap.SetResourceReference(Border.CornerRadiusProperty, "FK.Radius.Xs");
            cap.SetResourceReference(Border.BackgroundProperty, "FK.Brush.HoverTint");
            panel.Children.Add(cap);
        }
    }

    /// <summary>A rounded square (36, surface-alt) holding a 24 DIP icon: the glyph at the start of a gesture row.</summary>
    public static Border Glyph(string iconKey, out System.Windows.Shapes.Path icon)
    {
        icon = Theme.Icon(iconKey, "FK.Brush.Ink", 24);
        icon.HorizontalAlignment = HorizontalAlignment.Center;
        icon.VerticalAlignment = VerticalAlignment.Center;
        var box = new Border { Width = 36, Height = 36, Child = icon };
        box.SetResourceReference(Border.CornerRadiusProperty, "FK.Radius.Sm");
        box.SetResourceReference(Border.BackgroundProperty, "FK.Brush.SurfaceAlt");
        return box;
    }

    /// <summary>The 44 DIP open/close chevron at the end of an expandable row.</summary>
    public static Button Chevron(string name, RoutedEventHandler onClick) => IconButton("FK.Icon.ChevronDown", "Edit " + name, onClick);

    public static void SetChevron(Button chevron, bool open, string name)
    {
        if (chevron.Content is System.Windows.Shapes.Path p)
            p.SetResourceReference(System.Windows.Shapes.Path.DataProperty, open ? "FK.Icon.ChevronUp" : "FK.Icon.ChevronDown");
        AutomationProperties.SetName(chevron, (open ? "Close " : "Edit ") + name);
        chevron.ToolTip = (open ? "Close " : "Edit ") + name;
    }
}

/// <summary>A Breakaway danger banner: alert icon, a bold first line and the detail under it.</summary>
internal sealed class Banner : Border
{
    private readonly TextBlock _title, _body;

    public Banner()
    {
        Padding = new Thickness(16, 14, 16, 14);
        Margin = new Thickness(0, 0, 0, 12);
        Visibility = Visibility.Collapsed;
        SetResourceReference(CornerRadiusProperty, "FK.Radius.Sm");
        SetResourceReference(BackgroundProperty, "FK.Brush.DangerTint");
        var icon = Theme.Icon("FK.Icon.Alert", "FK.Brush.Danger", 20);
        icon.VerticalAlignment = VerticalAlignment.Top;
        icon.Margin = new Thickness(0, 1, 12, 0);
        _title = Ui.Text("", "FK.Font.SmallSize", "FK.Brush.Danger", FontWeights.SemiBold);
        _body = Ui.Text("", "FK.Font.SmallSize");
        var text = new StackPanel();
        text.Children.Add(_title);
        text.Children.Add(_body);
        var dock = new DockPanel();
        DockPanel.SetDock(icon, Dock.Left);
        dock.Children.Add(icon);
        dock.Children.Add(text);
        Child = dock;
    }

    /// <summary>Shows the message (title before the first ": ", the rest under it), or hides the banner when null.</summary>
    public void Show(string? message)
    {
        Visibility = message == null ? Visibility.Collapsed : Visibility.Visible;
        if (message == null) return;
        var (title, body) = ToastWindow.SplitError(message);
        _title.Text = title;
        _body.Text = body ?? "";
        _body.Visibility = body == null ? Visibility.Collapsed : Visibility.Visible;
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
