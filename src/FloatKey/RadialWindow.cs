using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using static FloatKey.NativeMethods;

namespace FloatKey;

/// <summary>
/// The menu ring: a half ring of segments around the button, opening away from the docked edge, in the same
/// style as the arrow pad. From one end: Arrows, Numbers, Keyboard, the menu buttons in order, then the optional
/// Settings target. It stays open after the hold that revealed it, and each segment is chosen with its own tap.
/// The window never activates. Only the segments are drawn: the gaps and the rest of the window are fully
/// transparent, so a tap there falls through to the backdrop underneath, which closes the menu.
/// </summary>
internal sealed class RadialWindow : Window
{
    /// <summary>Radial thickness of a segment (finger-sized; must stay >= 56).</summary>
    public const double ThicknessDip = 64;
    /// <summary>Gap between neighbouring segments.</summary>
    public const double GapDip = 8;
    /// <summary>Arc length per segment along the middle of the ring, used to size the ring.</summary>
    public const double ArcPerSegmentDip = 72;
    /// <summary>Smallest ring radius (button centre to the middle of the ring).</summary>
    public const double MinRadiusDip = 120;
    /// <summary>Room around the ring for the segment shadow (shadow-2).</summary>
    private const double MarginDip = 16;
    /// <summary>Clear space between the button face and the inner edge of the ring.</summary>
    private const double ButtonClearDip = 8;

    public enum TargetKind { Arrows, Numbers, Keyboard, Slot, Settings }

    private sealed class Segment
    {
        public required TargetKind Kind;
        public int SlotIndex = -1;
        public required Path Edge;
        public required Path Fill;
        public required TextBlock Label;
        public Path? Icon;
        public required TranslateTransform Offset;
        public double Mid;
    }

    private readonly Canvas _canvas = new();
    private readonly List<Segment> _segments = new();
    private readonly IntPtr _hwnd;

    private double _radius, _half, _a0, _dir, _step;

    // The press in progress on a segment: which one, and whether the pointer is still over it.
    private int _pressed = -1;
    private int? _touchId;
    private bool _mouseActive;

    /// <summary>A configured menu button was tapped (its index in the config's slot list).</summary>
    public event Action<int>? SlotTapped;
    public event Action? SettingsTapped;
    public event Action? ArrowsTapped;
    public event Action? NumbersTapped;
    public event Action? KeyboardTapped;

    public bool IsOpen { get; private set; }

    public RadialWindow()
    {
        Title = "FloatKey menu";
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        Focusable = false;
        Content = _canvas;
        Width = Height = 10;
        Stylus.SetIsPressAndHoldEnabled(this, false);
        Stylus.SetIsFlicksEnabled(this, false);
        Stylus.SetIsTapFeedbackEnabled(this, false);
        Stylus.SetIsTouchFeedbackEnabled(this, false);

        TouchDown += OnTouchDown;
        TouchMove += OnTouchMove;
        TouchUp += OnTouchUp;
        LostTouchCapture += OnLostTouchCapture;
        MouseLeftButtonDown += OnMouseDown;
        MouseMove += OnMouseMove;
        MouseLeftButtonUp += OnMouseUp;
        LostMouseCapture += OnLostMouseCapture;

        _hwnd = new WindowInteropHelper(this).EnsureHandle();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var hwnd = new WindowInteropHelper(this).Handle;
        ApplyOverlayStyles(hwnd, clickThrough: false);
        DisableTouchFeedback(hwnd);
        HwndSource.FromHwnd(hwnd)?.AddHook(NoActivateHook);
    }

    /// <summary>Ring radius (button centre to the middle of the ring) for <paramref name="n"/> segments.</summary>
    public static double RadiusFor(int n, double buttonDip) =>
        Math.Max(Math.Max(MinRadiusDip, Math.Round(ArcPerSegmentDip * n / Math.PI)),
                 buttonDip / 2 + ButtonClearDip + ThicknessDip / 2);

    /// <summary>Angle (radians, screen coordinates) where the ring starts, and the direction it sweeps (+1 or -1).</summary>
    public static (double start, double dir) Sweep(DockEdge edge) => edge switch
    {
        DockEdge.Left => (1.5 * Math.PI, 1),     // from the top, through the right, to the bottom
        DockEdge.Top => (Math.PI, -1),           // from the left, through the bottom, to the right
        DockEdge.Bottom => (Math.PI, 1),         // from the left, through the top, to the right
        _ => (1.5 * Math.PI, -1),                // right: from the top, through the left, to the bottom
    };

    /// <summary>Opens the ring around the button, away from <paramref name="edge"/>.</summary>
    public void Open(IReadOnlyList<SlotConfig?> slots, bool showSettings, Point buttonCenterPx, DockEdge edge,
                     RECT work, double scale, double buttonDip)
    {
        EndPress();
        var items = new List<(TargetKind kind, int slot, string label)>
        {
            (TargetKind.Arrows, -1, "Arrows"), (TargetKind.Numbers, -1, "Numbers"), (TargetKind.Keyboard, -1, "Keyboard"),
        };
        for (int i = 0; i < slots.Count; i++) items.Add((TargetKind.Slot, i, slots[i]?.Label ?? ""));
        if (showSettings) items.Add((TargetKind.Settings, -1, "Settings"));
        int n = items.Count;

        _radius = RadiusFor(n, buttonDip);
        double outer = _radius + ThicknessDip / 2;
        _half = outer + MarginDip;
        (_a0, _dir) = Sweep(edge);
        _step = Math.PI / n;

        // Keep the whole ring inside the work area: slide its centre along each axis if needed
        // (near a corner the ring shifts away from the button rather than spilling off-screen).
        var (minX, maxX, minY, maxY) = Extent(_radius, _a0, _dir);
        double pad = 4 * scale;
        double cx = ClampAxis(buttonCenterPx.X, minX * scale - pad, maxX * scale + pad, work.Left, work.Right);
        double cy = ClampAxis(buttonCenterPx.Y, minY * scale - pad, maxY * scale + pad, work.Top, work.Bottom);

        Build(items);

        double halfPx = _half * scale;
        int sizePx = (int)Math.Ceiling(2 * halfPx);
        int left = (int)Math.Round(cx - halfPx);
        int top = (int)Math.Round(cy - halfPx);
        SetWindowPos(_hwnd, HWND_TOPMOST, left, top, sizePx, sizePx, SWP_NOACTIVATE);
        Width = Height = 2 * _half;

        if (!IsVisible) Show();
        // WPF may have adjusted the window for its DPI on show; re-assert pixel bounds.
        SetWindowPos(_hwnd, HWND_TOPMOST, left, top, sizePx, sizePx, SWP_NOACTIVATE);
        IsOpen = true;
        AnimateIn();
    }

    /// <summary>The half ring's extent around its centre, in DIP.</summary>
    public static (double minX, double maxX, double minY, double maxY) Extent(double radius, double a0, double dir)
    {
        double minX = 0, maxX = 0, minY = 0, maxY = 0;
        for (int k = 0; k <= 48; k++)
        {
            double a = a0 + dir * Math.PI * k / 48;
            foreach (double r in new[] { radius - ThicknessDip / 2, radius + ThicknessDip / 2 })
            {
                minX = Math.Min(minX, r * Math.Cos(a)); maxX = Math.Max(maxX, r * Math.Cos(a));
                minY = Math.Min(minY, r * Math.Sin(a)); maxY = Math.Max(maxY, r * Math.Sin(a));
            }
        }
        return (minX, maxX, minY, maxY);
    }

    /// <summary>Clamps a centre coordinate so [c + lo, c + hi] stays inside [min, max] when it can.</summary>
    public static double ClampAxis(double c, double lo, double hi, double min, double max)
    {
        if (hi - lo > max - min) return c; // can't fit; leave it centred on the button
        if (c + lo < min) c = min - lo;
        if (c + hi > max) c = max - hi;
        return c;
    }

    /// <summary>
    /// The outline of segment <paramref name="i"/>, inset by the corner radius so that stroking it with twice that
    /// width (round joins) gives rounded corners: outer arc, inner arc, straight ends parallel to the gap.
    /// </summary>
    public static Geometry SegmentGeometry(Point c, double radius, double a0, double dir, double step, int i, double cornerRadius)
    {
        double e0 = a0 + dir * step * i, e1 = a0 + dir * step * (i + 1);
        double lo = Math.Min(e0, e1), hi = Math.Max(e0, e1);
        double ri = radius - ThicknessDip / 2 + cornerRadius, ro = radius + ThicknessDip / 2 - cornerRadius;
        double d = GapDip / 2 + cornerRadius;
        double so = Math.Asin(d / ro), si = Math.Asin(d / ri);
        Point P(double r, double a) => new(c.X + r * Math.Cos(a), c.Y + r * Math.Sin(a));
        var fig = new PathFigure { StartPoint = P(ro, lo + so), IsClosed = true, IsFilled = true };
        fig.Segments.Add(new ArcSegment(P(ro, hi - so), new Size(ro, ro), 0, false, SweepDirection.Clockwise, true));
        fig.Segments.Add(new LineSegment(P(ri, hi - si), true));
        fig.Segments.Add(new ArcSegment(P(ri, lo + si), new Size(ri, ri), 0, false, SweepDirection.Counterclockwise, true));
        var g = new PathGeometry(new[] { fig });
        g.Freeze();
        return g;
    }

    private void Build(List<(TargetKind kind, int slot, string label)> items)
    {
        _canvas.Children.Clear();
        _segments.Clear();
        _canvas.Width = _canvas.Height = 2 * _half;
        var c = new Point(_half, _half);
        double rr = Theme.Get<double>("FK.Radius.XsValue");

        for (int i = 0; i < items.Count; i++)
        {
            var (kind, slot, label) = items[i];
            var geometry = SegmentGeometry(c, _radius, _a0, _dir, _step, i, rr);
            // Edge underneath (1px wider on each side), fill on top: a 1px border around rounded corners.
            var edge = new Path { Data = geometry, StrokeThickness = 2 * rr + 2, StrokeLineJoin = PenLineJoin.Round };
            var fill = new Path { Data = geometry, StrokeThickness = 2 * rr, StrokeLineJoin = PenLineJoin.Round };

            double e0 = _a0 + _dir * _step * i, e1 = _a0 + _dir * _step * (i + 1), mid = (e0 + e1) / 2;
            var content = new StackPanel { Width = 64, Height = 44, IsHitTestVisible = false };
            Path? icon = null;
            TextBlock text;
            if (kind == TargetKind.Slot)
            {
                text = MakeLabel(label, "FK.Font.LabelSize");
                text.MaxWidth = 52;
                text.Margin = new Thickness(0, 12, 0, 0);
                content.Children.Add(text);
            }
            else
            {
                string iconKey = kind switch
                {
                    TargetKind.Arrows => "FK.Icon.Move",
                    TargetKind.Numbers => "FK.Icon.Numbers",
                    TargetKind.Keyboard => "FK.Icon.Keyboard",
                    _ => "FK.Icon.Gear",
                };
                icon = Theme.Icon(iconKey, "FK.Brush.SlotText", 20);
                icon.HorizontalAlignment = HorizontalAlignment.Center;
                icon.Margin = new Thickness(0, 3, 0, 0);
                text = MakeLabel(label, "FK.Font.CaptionSize");
                text.Margin = new Thickness(0, 2, 0, 0);
                content.Children.Add(icon);
                content.Children.Add(text);
            }
            Canvas.SetLeft(content, c.X + _radius * Math.Cos(mid) - 32);
            Canvas.SetTop(content, c.Y + _radius * Math.Sin(mid) - 22);

            // One drop shadow per segment shape (shadow-2's first layer), not on the text.
            var shape = new Grid();
            shape.SetResourceReference(EffectProperty, "FK.Effect.SlotShadow");
            shape.Children.Add(edge);
            shape.Children.Add(fill);
            var offset = new TranslateTransform();
            var layer = new Canvas { Width = 2 * _half, Height = 2 * _half, RenderTransform = offset };
            layer.Children.Add(shape);
            layer.Children.Add(content);
            System.Windows.Automation.AutomationProperties.SetName(layer, label);
            _canvas.Children.Add(layer);

            var seg = new Segment
            {
                Kind = kind, SlotIndex = slot, Edge = edge, Fill = fill, Label = text, Icon = icon, Offset = offset, Mid = mid,
            };
            _segments.Add(seg);
            Paint(seg, false);
        }
    }

    private static TextBlock MakeLabel(string text, string sizeKey)
    {
        var label = new TextBlock
        {
            Text = text,
            TextAlignment = TextAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
            TextWrapping = TextWrapping.NoWrap,
            HorizontalAlignment = HorizontalAlignment.Center,
            IsHitTestVisible = false,
        };
        label.SetResourceReference(TextBlock.FontFamilyProperty, "FK.Font.Family");
        label.SetResourceReference(TextBlock.FontSizeProperty, sizeKey);
        label.SetResourceReference(TextBlock.FontWeightProperty, "FK.Font.LabelWeight");
        label.SetResourceReference(TextBlock.ForegroundProperty, "FK.Brush.SlotText");
        return label;
    }

    // ------------------------------------------------------------------ taps

    /// <summary>
    /// The segment under a point (relative to the ring centre, DIP), or -1: anywhere within the ring's thickness
    /// (a little more for fingers), by angle. Gaps are transparent, so taps there never reach this window.
    /// </summary>
    public static int SegmentAt(Vector fromCenter, double radius, double a0, double dir, int n)
    {
        double r = fromCenter.Length;
        if (n <= 0 || r < radius - ThicknessDip / 2 - 4 || r > radius + ThicknessDip / 2 + 10) return -1;
        double t = (Math.Atan2(fromCenter.Y, fromCenter.X) - a0) * dir;
        t %= 2 * Math.PI;
        if (t < 0) t += 2 * Math.PI;
        int i = (int)Math.Floor(t / (Math.PI / n));
        return i >= 0 && i < n ? i : -1;
    }

    private int TargetAt(Point local) =>
        IsOpen ? SegmentAt(local - new Point(_half, _half), _radius, _a0, _dir, _segments.Count) : -1;

    private static bool IsTouchPromotedMouse(MouseEventArgs e) =>
        e.StylusDevice != null && e.StylusDevice.TabletDevice?.Type == TabletDeviceType.Touch;

    private void OnTouchDown(object? sender, TouchEventArgs e)
    {
        e.Handled = true;
        if (_pressed >= 0 || _mouseActive) return;
        int i = TargetAt(e.GetTouchPoint(this).Position);
        if (i < 0 || !CaptureTouch(e.TouchDevice)) return;
        _touchId = e.TouchDevice.Id;
        Press(i);
    }

    private void OnTouchMove(object? sender, TouchEventArgs e)
    {
        if (_touchId != e.TouchDevice.Id) return;
        e.Handled = true;
        PaintAt(_pressed, TargetAt(e.GetTouchPoint(this).Position) == _pressed);
    }

    private void OnTouchUp(object? sender, TouchEventArgs e)
    {
        if (_touchId != e.TouchDevice.Id) return;
        e.Handled = true;
        int over = TargetAt(e.GetTouchPoint(this).Position);
        _touchId = null; // before releasing, so OnLostTouchCapture ignores it
        ReleaseTouchCapture(e.TouchDevice);
        Release(over);
    }

    private void OnLostTouchCapture(object? sender, TouchEventArgs e)
    {
        if (_touchId != e.TouchDevice.Id) return;
        _touchId = null;
        EndPress();
    }

    private void OnMouseDown(object? sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        if (IsTouchPromotedMouse(e) || _pressed >= 0) return;
        int i = TargetAt(e.GetPosition(this));
        if (i < 0 || !CaptureMouse()) return;
        _mouseActive = true;
        Press(i);
    }

    private void OnMouseMove(object? sender, MouseEventArgs e)
    {
        if (!_mouseActive || IsTouchPromotedMouse(e)) return;
        PaintAt(_pressed, TargetAt(e.GetPosition(this)) == _pressed);
    }

    private void OnMouseUp(object? sender, MouseButtonEventArgs e)
    {
        if (!_mouseActive || IsTouchPromotedMouse(e)) return;
        e.Handled = true;
        int over = TargetAt(e.GetPosition(this));
        _mouseActive = false;
        ReleaseMouseCapture();
        Release(over);
    }

    private void OnLostMouseCapture(object? sender, MouseEventArgs e)
    {
        if (!_mouseActive) return;
        _mouseActive = false;
        EndPress();
    }

    private void Press(int index)
    {
        _pressed = index;
        PaintAt(index, true);
    }

    /// <summary>Fires the pressed segment if the pointer was released over it.</summary>
    private void Release(int over)
    {
        int pressed = _pressed;
        EndPress();
        if (pressed < 0 || over != pressed || pressed >= _segments.Count) return;
        var seg = _segments[pressed];
        // Raise after the input has been handled and capture released.
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, new Action(() =>
        {
            switch (seg.Kind)
            {
                case TargetKind.Arrows: ArrowsTapped?.Invoke(); break;
                case TargetKind.Numbers: NumbersTapped?.Invoke(); break;
                case TargetKind.Keyboard: KeyboardTapped?.Invoke(); break;
                case TargetKind.Settings: SettingsTapped?.Invoke(); break;
                default: SlotTapped?.Invoke(seg.SlotIndex); break;
            }
        }));
    }

    private void EndPress()
    {
        if (_pressed >= 0) PaintAt(_pressed, false);
        _pressed = -1;
        if (_touchId != null)
        {
            _touchId = null;
            ReleaseAllTouchCaptures();
        }
        if (_mouseActive)
        {
            _mouseActive = false;
            ReleaseMouseCapture();
        }
    }

    private void PaintAt(int index, bool on)
    {
        if (index >= 0 && index < _segments.Count) Paint(_segments[index], on);
    }

    /// <summary>Pressed: cta fill and edge, on-cta ink, and the segment slides a few DIP outward.</summary>
    private static void Paint(Segment seg, bool on)
    {
        string edge = on ? "FK.Brush.SlotHighlightBorder" : "FK.Brush.SlotBorder";
        string fill = on ? "FK.Brush.SlotHighlight" : "FK.Brush.SlotSurface";
        seg.Edge.SetResourceReference(Shape.FillProperty, edge);
        seg.Edge.SetResourceReference(Shape.StrokeProperty, edge);
        seg.Fill.SetResourceReference(Shape.FillProperty, fill);
        seg.Fill.SetResourceReference(Shape.StrokeProperty, fill);
        string text = on ? "FK.Brush.SlotHighlightText" : "FK.Brush.SlotText";
        seg.Label.SetResourceReference(TextBlock.ForegroundProperty, text);
        seg.Icon?.SetResourceReference(Shape.StrokeProperty, text);

        double d = on ? Theme.Get<double>("FK.Slot.PressedOffset") : 0;
        var duration = Theme.Motion("FK.Motion.Fast");
        seg.Offset.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(d * Math.Cos(seg.Mid), duration) { EasingFunction = Theme.Ease });
        seg.Offset.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(d * Math.Sin(seg.Mid), duration) { EasingFunction = Theme.Ease });
    }

    private void AnimateIn()
    {
        var duration = Theme.Motion("FK.Motion.Open");
        var ease = Theme.Ease;
        _canvas.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, duration) { EasingFunction = ease });
        foreach (var seg in _segments)
        {
            // Segments slide out from the button ("up and forward").
            double from = -_radius * 0.3;
            seg.Offset.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(from * Math.Cos(seg.Mid), 0, duration) { EasingFunction = ease });
            seg.Offset.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(from * Math.Sin(seg.Mid), 0, duration) { EasingFunction = ease });
        }
    }

    public void Dismiss()
    {
        EndPress();
        IsOpen = false;
        if (IsVisible) Hide();
        _canvas.Children.Clear();
        _segments.Clear();
    }
}
