using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using static FloatKey.NativeMethods;
using static FloatKey.OverlayLayout;

namespace FloatKey;

/// <summary>
/// The arrow pad: a donut of four separate segments (Up, Right, Down, Left) with gaps between them and a
/// round X in the middle. A segment sends its arrow key on press and repeats it while held, at the keyboard
/// repeat delay and rate. The pad stays open until its X is tapped (or FloatKey exits). The window never
/// activates, so the keys reach the foreground app, and everything outside the donut is fully transparent,
/// so taps there pass through to the app underneath.
/// </summary>
internal sealed class ArrowPadWindow : Window
{
    private sealed class Segment
    {
        public required string Key;
        public required Path Shape;
        public required Path Icon;
    }

    private readonly Func<ActionConfig?, bool> _fire;
    private readonly IntPtr _hwnd;
    private readonly Canvas _canvas = new();
    private readonly Segment[] _segments;
    private readonly Ellipse _centerFace;
    private readonly Path _centerIcon;
    private readonly DispatcherTimer _repeatTimer;

    // The press in progress: a segment (repeating) or the centre X.
    private Segment? _held;
    private bool _centerPressed;
    private UIElement? _captureOwner;
    private TouchDevice? _touch;
    private bool _mouse;
    private bool _repeated;

    /// <summary>The centre X was tapped.</summary>
    public event Action? CloseRequested;

    public bool IsOpen { get; private set; }

    public ArrowPadWindow(Func<ActionConfig?, bool> fire)
    {
        _fire = fire;
        Title = "FloatKey arrow pad";
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        Focusable = false;
        Width = Height = PadWindowDip;
        Stylus.SetIsPressAndHoldEnabled(this, false);
        Stylus.SetIsFlicksEnabled(this, false);
        Stylus.SetIsTapFeedbackEnabled(this, false);
        Stylus.SetIsTouchFeedbackEnabled(this, false);

        _canvas.Width = _canvas.Height = PadWindowDip;
        double c = PadWindowDip / 2;
        _segments = new[]
        {
            MakeSegment("Up", 0),
            MakeSegment("Right", 90),
            MakeSegment("Down", 180),
            MakeSegment("Left", 270),
        };

        // Centre X
        _centerFace = new Ellipse { Width = PadCenterDiameterDip, Height = PadCenterDiameterDip };
        _centerFace.SetResourceReference(Shape.FillProperty, "FK.Brush.SlotSurface");
        _centerFace.SetResourceReference(Shape.StrokeProperty, "FK.Brush.SlotBorder");
        _centerFace.SetResourceReference(Shape.StrokeThicknessProperty, "FK.Border.Thickness");
        _centerFace.SetResourceReference(EffectProperty, "FK.Effect.SlotShadow");
        Canvas.SetLeft(_centerFace, c - PadCenterDiameterDip / 2);
        Canvas.SetTop(_centerFace, c - PadCenterDiameterDip / 2);
        _canvas.Children.Add(_centerFace);
        _centerIcon = Theme.Icon("FK.Icon.Close", "FK.Brush.SlotText");
        Canvas.SetLeft(_centerIcon, c - 12);
        Canvas.SetTop(_centerIcon, c - 12);
        _canvas.Children.Add(_centerIcon);
        System.Windows.Automation.AutomationProperties.SetName(_centerFace, "Close arrow pad");

        Content = _canvas;

        _repeatTimer = new DispatcherTimer(DispatcherPriority.Input);
        _repeatTimer.Tick += OnRepeatTimer;

        TouchDown += OnTouchDown;
        TouchUp += OnTouchUp;
        LostTouchCapture += (_, e) => { if (e.TouchDevice == _touch) EndPress(fire: false); };
        MouseLeftButtonDown += OnMouseDown;
        MouseLeftButtonUp += OnMouseUp;
        LostMouseCapture += (_, _) => { if (_mouse) EndPress(fire: false); };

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

    /// <summary>
    /// One quarter of the donut, centred on <paramref name="angle"/> (0 = up, clockwise), minus straight gaps
    /// of <see cref="PadSegmentGapDip"/> along the diagonals so neighbouring segments stay visibly apart.
    /// </summary>
    public static Geometry SegmentGeometry(double angle)
    {
        double c = PadWindowDip / 2, R = PadOuterRadiusDip, r = PadInnerRadiusDip, big = 2 * R;
        Geometry ring = new CombinedGeometry(GeometryCombineMode.Exclude,
            new EllipseGeometry(new Point(c, c), R, R), new EllipseGeometry(new Point(c, c), r, r));
        // The upward quarter: a wedge between the two diagonals.
        var wedge = new PathGeometry(new[]
        {
            new PathFigure(new Point(c, c), new PathSegment[]
            {
                new LineSegment(new Point(c - big, c - big), true),
                new LineSegment(new Point(c + big, c - big), true),
            }, closed: true),
        });
        Geometry quarter = new CombinedGeometry(GeometryCombineMode.Intersect, ring, wedge);
        foreach (double diag in new[] { 45.0, -45.0 })
        {
            var gap = new RectangleGeometry(new Rect(c - PadSegmentGapDip / 2, c - big, PadSegmentGapDip, 2 * big),
                                            0, 0, new RotateTransform(diag, c, c));
            quarter = new CombinedGeometry(GeometryCombineMode.Exclude, quarter, gap);
        }
        var result = quarter.GetFlattenedPathGeometry();
        result.Transform = new RotateTransform(angle, c, c);
        var frozen = new PathGeometry();
        frozen.AddGeometry(result);
        frozen.Freeze();
        return frozen;
    }

    private Segment MakeSegment(string key, double angle)
    {
        double c = PadWindowDip / 2;
        var shape = new Path { Data = SegmentGeometry(angle) };
        shape.SetResourceReference(Shape.FillProperty, "FK.Brush.SlotSurface");
        shape.SetResourceReference(Shape.StrokeProperty, "FK.Brush.SlotBorder");
        shape.SetResourceReference(Shape.StrokeThicknessProperty, "FK.Border.Thickness");
        shape.SetResourceReference(EffectProperty, "FK.Effect.SlotShadow");
        System.Windows.Automation.AutomationProperties.SetName(shape, key);
        _canvas.Children.Add(shape);

        // Chevron at the middle of the segment, pointing outward.
        double mid = (PadOuterRadiusDip + PadInnerRadiusDip) / 2;
        double rad = angle * Math.PI / 180;
        var icon = Theme.Icon("FK.Icon.ChevronUp", "FK.Brush.SlotText");
        icon.RenderTransformOrigin = new Point(0.5, 0.5);
        icon.RenderTransform = new RotateTransform(angle);
        Canvas.SetLeft(icon, c + mid * Math.Sin(rad) - 12);
        Canvas.SetTop(icon, c - mid * Math.Cos(rad) - 12);
        _canvas.Children.Add(icon);

        return new Segment { Key = key, Shape = shape, Icon = icon };
    }

    /// <summary>Opens (or re-places) the pad at <paramref name="boundsPx"/> from <see cref="OverlayLayout.PlacePad"/>.</summary>
    public void Open(RECT boundsPx)
    {
        bool wasOpen = IsOpen;
        if (!IsVisible) Show();
        SetWindowPos(_hwnd, HWND_TOPMOST, boundsPx.Left, boundsPx.Top, boundsPx.Width, boundsPx.Height, SWP_NOACTIVATE);
        IsOpen = true;
        if (!wasOpen)
            _canvas.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, Theme.Motion("FK.Motion.Open")) { EasingFunction = Theme.Ease });
    }

    /// <summary>Closes the pad and stops any repeat.</summary>
    public void Dismiss()
    {
        EndPress(fire: false);
        IsOpen = false;
        if (IsVisible) Hide();
    }

    /// <summary>Stops a held arrow without closing the pad (config reload).</summary>
    public void StopRepeat() => EndPress(fire: false);

    protected override void OnClosed(EventArgs e)
    {
        _repeatTimer.Stop();
        base.OnClosed(e);
    }

    // ------------------------------------------------------------------ input

    private static bool IsTouchPromotedMouse(MouseEventArgs e) =>
        e.StylusDevice != null && e.StylusDevice.TabletDevice?.Type == TabletDeviceType.Touch;

    private Segment? SegmentFor(object source)
    {
        foreach (var s in _segments) if (ReferenceEquals(source, s.Shape)) return s;
        return null;
    }

    private bool IsCenter(object source) => ReferenceEquals(source, _centerFace);

    private void OnTouchDown(object? sender, TouchEventArgs e)
    {
        e.Handled = true;
        if (_touch != null || _mouse || !(e.OriginalSource is UIElement el)) return;
        var seg = SegmentFor(el);
        if (seg == null && !IsCenter(el)) return;
        if (!el.CaptureTouch(e.TouchDevice)) return;
        _touch = e.TouchDevice;
        _captureOwner = el;
        BeginPress(seg);
    }

    private void OnTouchUp(object? sender, TouchEventArgs e)
    {
        if (e.TouchDevice != _touch) return;
        e.Handled = true;
        bool over = IsOver(e.GetTouchPoint(this).Position);
        EndPress(fire: over);
    }

    private void OnMouseDown(object? sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        if (IsTouchPromotedMouse(e) || _touch != null || _mouse || !(e.OriginalSource is UIElement el)) return;
        var seg = SegmentFor(el);
        if (seg == null && !IsCenter(el)) return;
        if (!el.CaptureMouse()) return;
        _mouse = true;
        _captureOwner = el;
        BeginPress(seg);
    }

    private void OnMouseUp(object? sender, MouseButtonEventArgs e)
    {
        if (!_mouse || IsTouchPromotedMouse(e)) return;
        e.Handled = true;
        bool over = IsOver(e.GetPosition(this));
        EndPress(fire: over);
    }

    /// <summary>For the centre X: was the release still on it?</summary>
    private bool IsOver(Point local)
    {
        double c = PadWindowDip / 2;
        return (local - new Point(c, c)).Length <= PadCenterDiameterDip / 2 * 1.1;
    }

    private void BeginPress(Segment? seg)
    {
        if (seg == null)
        {
            _centerPressed = true;
            Highlight(_centerFace, _centerIcon, true);
            return;
        }
        _held = seg;
        _repeated = false;
        Highlight(seg.Shape, seg.Icon, true);
        // Arrow keys go on press, like a key going down, then repeat while held.
        if (!_fire(ActionConfig.KeyCombo(seg.Key))) { EndPress(fire: false); return; }
        _repeatTimer.Interval = TimeSpan.FromMilliseconds(KeyRepeat.SystemDelayMs);
        _repeatTimer.Start();
    }

    private void OnRepeatTimer(object? sender, EventArgs e)
    {
        // Re-check every tick: never keep sending an arrow once the press is gone.
        bool down = _held != null && IsOpen && _captureOwner != null &&
                    (_touch != null ? _touch.IsActive && _touch.Captured == _captureOwner : _mouse && _captureOwner.IsMouseCaptured);
        if (!down) { EndPress(fire: false); return; }
        if (!_repeated)
        {
            _repeated = true;
            _repeatTimer.Interval = TimeSpan.FromMilliseconds(KeyRepeat.SystemIntervalMs);
        }
        if (!_fire(ActionConfig.KeyCombo(_held!.Key))) EndPress(fire: false);
    }

    /// <summary>Ends the press on every path (release, capture loss, close, reload, exit) and stops the repeat.</summary>
    private void EndPress(bool fire)
    {
        _repeatTimer.Stop();
        bool closeTapped = _centerPressed && fire;
        if (_held != null) Highlight(_held.Shape, _held.Icon, false);
        if (_centerPressed) Highlight(_centerFace, _centerIcon, false);
        _held = null;
        _centerPressed = false;

        var owner = _captureOwner;
        var touch = _touch;
        bool mouse = _mouse;
        _captureOwner = null;
        _touch = null;
        _mouse = false;
        if (owner != null)
        {
            if (touch != null) owner.ReleaseTouchCapture(touch);
            if (mouse) owner.ReleaseMouseCapture();
        }

        if (closeTapped)
            Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => CloseRequested?.Invoke()));
    }

    private static void Highlight(Shape face, Path icon, bool on)
    {
        face.SetResourceReference(Shape.FillProperty, on ? "FK.Brush.SlotHighlight" : "FK.Brush.SlotSurface");
        face.SetResourceReference(Shape.StrokeProperty, on ? "FK.Brush.SlotHighlightBorder" : "FK.Brush.SlotBorder");
        icon.SetResourceReference(Shape.StrokeProperty, on ? "FK.Brush.SlotHighlightText" : "FK.Brush.SlotText");
    }
}
