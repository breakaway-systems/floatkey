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
/// The half-circle menu. It stays open after the hold that revealed it, and each target is chosen with its
/// own tap. The window never activates. Only the targets are hit-testable: the rest of the window is fully
/// transparent, so a tap between them falls through to the backdrop underneath, which closes the menu.
/// Positions run along the arc: the arrow button first, then the slots, then the optional settings gear.
/// </summary>
internal sealed class RadialWindow : Window
{
    public const double SlotDiameterDip = 64;   // finger-sized; must stay >= 56
    private const double SlotGapDip = 10;
    private const double PadDip = 20;           // room for the slot shadow (shadow-2)

    private sealed class SlotVisual
    {
        public required Grid Root;
        public required Ellipse Face;
        public required TextBlock Label;
        public Path? Icon;
    }

    private readonly Canvas _canvas = new();
    private readonly List<SlotVisual> _slots = new();
    private readonly IntPtr _hwnd;

    private Vector[] _dirs = Array.Empty<Vector>();
    private Point _centerPx;
    private double _scale = 1, _radiusDip, _half;
    private int _slotCount;
    private int _gearIndex = -1;

    // The press in progress on a target: which one, and whether the pointer is still over it.
    private int _pressed = -1;
    private int? _touchId;
    private bool _mouseActive;

    /// <summary>A configured slot was tapped (its index in the config's slot list).</summary>
    public event Action<int>? SlotTapped;
    /// <summary>The settings gear was tapped.</summary>
    public event Action? GearTapped;
    /// <summary>The arrow button was tapped.</summary>
    public event Action? ArrowsTapped;

    public bool IsOpen { get; private set; }

    /// <summary>Position of the arrow button: always the first, at the upper (or left) end of the arc.</summary>
    private const int ArrowsIndex = 0;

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

    /// <summary>Radius (centre to slot centre) that fits <paramref name="n"/> positions on a half circle.</summary>
    private static double RadiusFor(int n, double buttonDip)
    {
        double clearButton = buttonDip / 2 + SlotDiameterDip / 2 + SlotGapDip;
        if (n < 2) return clearButton;
        double chord = SlotDiameterDip + SlotGapDip;
        double fit = chord / (2 * Math.Sin(Math.PI / (2 * (n - 1))));
        return Math.Max(clearButton, fit);
    }

    /// <summary>
    /// Opens the half circle away from <paramref name="edge"/>. Positions run from one end of the arc to
    /// the other: the arrow button first (top end for left/right docks, left end for top/bottom docks),
    /// then the slots in order, then the settings gear at the far end.
    /// </summary>
    public void Open(IReadOnlyList<SlotConfig?> slots, bool showGear, Point buttonCenterPx, DockEdge edge,
                     RECT work, double scale, double buttonDip)
    {
        EndPress();
        _slotCount = slots.Count;
        int n = 1 + slots.Count + (showGear ? 1 : 0);
        _gearIndex = showGear ? n - 1 : -1;

        _scale = scale;
        _radiusDip = RadiusFor(n, buttonDip);
        _half = _radiusDip + SlotDiameterDip / 2 + PadDip; // DIP from centre to window edge
        double halfPx = _half * scale;

        // "Out" points away from the docked edge; the arc starts at "start" and sweeps through "out".
        Vector outDir = edge switch
        {
            DockEdge.Left => new Vector(1, 0),
            DockEdge.Top => new Vector(0, 1),
            DockEdge.Bottom => new Vector(0, -1),
            _ => new Vector(-1, 0),
        };
        Vector start = edge is DockEdge.Left or DockEdge.Right ? new Vector(0, -1) : new Vector(-1, 0);
        _dirs = new Vector[n];
        for (int i = 0; i < n; i++)
        {
            double t = n > 1 ? (double)i / (n - 1) : 0.5;
            _dirs[i] = start * Math.Cos(Math.PI * t) + outDir * Math.Sin(Math.PI * t);
        }

        // Keep every slot inside the work area: slide the fan centre along each axis if needed
        // (near a corner the fan shifts away from the button rather than spilling off-screen).
        double slotR = (SlotDiameterDip / 2 + 4) * scale;
        double minX = double.MaxValue, maxX = double.MinValue, minY = double.MaxValue, maxY = double.MinValue;
        foreach (var d in _dirs)
        {
            minX = Math.Min(minX, d.X); maxX = Math.Max(maxX, d.X);
            minY = Math.Min(minY, d.Y); maxY = Math.Max(maxY, d.Y);
        }
        double r = _radiusDip * scale;
        double cx = ClampAxis(buttonCenterPx.X, minX * r - slotR, maxX * r + slotR, work.Left, work.Right);
        double cy = ClampAxis(buttonCenterPx.Y, minY * r - slotR, maxY * r + slotR, work.Top, work.Bottom);
        _centerPx = new Point(cx, cy);

        BuildSlots(slots, showGear);

        int sizePx = (int)Math.Ceiling(2 * halfPx);
        int left = (int)Math.Round(_centerPx.X - halfPx);
        int top = (int)Math.Round(_centerPx.Y - halfPx);
        SetWindowPos(_hwnd, HWND_TOPMOST, left, top, sizePx, sizePx, SWP_NOACTIVATE);
        Width = Height = 2 * _half;

        if (!IsVisible) Show();
        // WPF may have adjusted the window for its DPI on show; re-assert pixel bounds.
        SetWindowPos(_hwnd, HWND_TOPMOST, left, top, sizePx, sizePx, SWP_NOACTIVATE);
        IsOpen = true;
        AnimateIn();
    }

    /// <summary>Clamps a centre coordinate so [c + lo, c + hi] stays inside [min, max] when it can.</summary>
    private static double ClampAxis(double c, double lo, double hi, double min, double max)
    {
        if (hi - lo > max - min) return c; // can't fit; leave it centred on the button
        if (c + lo < min) c = min - lo;
        if (c + hi > max) c = max - hi;
        return c;
    }

    private void BuildSlots(IReadOnlyList<SlotConfig?> slots, bool showGear)
    {
        _canvas.Children.Clear();
        _slots.Clear();
        _canvas.Width = _canvas.Height = 2 * _half;

        for (int i = 0; i < _dirs.Length; i++)
        {
            SlotVisual visual;
            if (i == ArrowsIndex) visual = CreateTool(Theme.Get<Geometry>("FK.Icon.Move"), "Arrows");
            else if (i == _gearIndex) visual = CreateTool(Theme.GearGeometry, "Settings");
            else visual = CreateSlot(slots[i - 1]?.Label ?? "");
            Canvas.SetLeft(visual.Root, _half + _dirs[i].X * _radiusDip - SlotDiameterDip / 2);
            Canvas.SetTop(visual.Root, _half + _dirs[i].Y * _radiusDip - SlotDiameterDip / 2);
            _canvas.Children.Add(visual.Root);
            _slots.Add(visual);
        }
    }

    private static SlotVisual CreateSlot(string text)
    {
        var label = MakeLabel(text, "FK.Font.LabelSize");
        var root = MakeRoot(out var face);
        root.Children.Add(label);
        return new SlotVisual { Root = root, Face = face, Label = label };
    }

    /// <summary>A fixed tool target (arrow button, settings gear): icon plus a word, styled like a slot.</summary>
    private static SlotVisual CreateTool(Geometry iconGeometry, string text)
    {
        var icon = Theme.Icon(iconGeometry, "FK.Brush.SlotText", 20);
        icon.HorizontalAlignment = HorizontalAlignment.Center;
        var label = MakeLabel(text, "FK.Font.CaptionSize");
        label.Margin = new Thickness(0, 2, 0, 0);
        var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        stack.Children.Add(icon);
        stack.Children.Add(label);
        var root = MakeRoot(out var face);
        root.Children.Add(stack);
        return new SlotVisual { Root = root, Face = face, Label = label, Icon = icon };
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
            VerticalAlignment = VerticalAlignment.Center,
            MaxWidth = SlotDiameterDip - 10,
            IsHitTestVisible = false,
        };
        label.SetResourceReference(TextBlock.FontFamilyProperty, "FK.Font.Family");
        label.SetResourceReference(TextBlock.FontSizeProperty, sizeKey);
        label.SetResourceReference(TextBlock.FontWeightProperty, "FK.Font.LabelWeight");
        label.SetResourceReference(TextBlock.ForegroundProperty, "FK.Brush.SlotText");
        return label;
    }

    private static Grid MakeRoot(out Ellipse face)
    {
        face = new Ellipse();
        face.SetResourceReference(Shape.FillProperty, "FK.Brush.SlotSurface");
        face.SetResourceReference(Shape.StrokeProperty, "FK.Brush.SlotBorder");
        face.SetResourceReference(Shape.StrokeThicknessProperty, "FK.Border.Thickness");
        var root = new Grid
        {
            Width = SlotDiameterDip,
            Height = SlotDiameterDip,
            RenderTransformOrigin = new Point(0.5, 0.5),
            RenderTransform = new TransformGroup
            {
                Children = { new ScaleTransform(1, 1), new TranslateTransform() },
            },
        };
        root.SetResourceReference(EffectProperty, "FK.Effect.SlotShadow");
        root.Children.Add(face);
        return root;
    }

    // ------------------------------------------------------------------ taps

    /// <summary>The target under a point in window DIP, or -1. Circles are slightly enlarged for fingers.</summary>
    private int TargetAt(Point local)
    {
        if (!IsOpen) return -1;
        var c = new Point(_half, _half);
        for (int i = 0; i < _dirs.Length; i++)
        {
            var slotCenter = c + _dirs[i] * _radiusDip;
            if ((local - slotCenter).Length <= SlotDiameterDip / 2 * 1.1) return i;
        }
        return -1;
    }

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
        StyleSlot(_pressed, TargetAt(e.GetTouchPoint(this).Position) == _pressed);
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
        StyleSlot(_pressed, TargetAt(e.GetPosition(this)) == _pressed);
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
        StyleSlot(index, true);
    }

    /// <summary>Fires the pressed target if the pointer was released over it.</summary>
    private void Release(int over)
    {
        int pressed = _pressed;
        EndPress();
        if (pressed < 0 || over != pressed) return;
        // Raise after the input has been handled and capture released.
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, new Action(() =>
        {
            if (pressed == ArrowsIndex) ArrowsTapped?.Invoke();
            else if (pressed == _gearIndex) GearTapped?.Invoke();
            else
            {
                int slot = pressed - 1;
                if (slot >= 0 && slot < _slotCount) SlotTapped?.Invoke(slot);
            }
        }));
    }

    private void EndPress()
    {
        if (_pressed >= 0) StyleSlot(_pressed, false);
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

    private void StyleSlot(int index, bool on)
    {
        if (index < 0 || index >= _slots.Count) return;
        var slot = _slots[index];
        slot.Face.SetResourceReference(Shape.FillProperty, on ? "FK.Brush.SlotHighlight" : "FK.Brush.SlotSurface");
        slot.Face.SetResourceReference(Shape.StrokeProperty, on ? "FK.Brush.SlotHighlightBorder" : "FK.Brush.SlotBorder");
        string text = on ? "FK.Brush.SlotHighlightText" : "FK.Brush.SlotText";
        slot.Label.SetResourceReference(TextBlock.ForegroundProperty, text);
        slot.Icon?.SetResourceReference(Shape.StrokeProperty, text);

        double target = on ? Theme.Get<double>("FK.Slot.HighlightScale") : 1.0;
        var anim = new DoubleAnimation(target, Theme.Motion("FK.Motion.Fast")) { EasingFunction = Theme.Ease };
        var st = (ScaleTransform)((TransformGroup)slot.Root.RenderTransform).Children[0];
        st.BeginAnimation(ScaleTransform.ScaleXProperty, anim);
        st.BeginAnimation(ScaleTransform.ScaleYProperty, anim);
    }

    private void AnimateIn()
    {
        var duration = Theme.Motion("FK.Motion.Open");
        var ease = Theme.Ease;
        _canvas.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, duration) { EasingFunction = ease });
        for (int i = 0; i < _slots.Count; i++)
        {
            // Slots slide out from the button centre ("up and forward").
            var tt = (TranslateTransform)((TransformGroup)_slots[i].Root.RenderTransform).Children[1];
            var from = -_dirs[i] * _radiusDip * 0.5;
            tt.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(from.X, 0, duration) { EasingFunction = ease });
            tt.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(from.Y, 0, duration) { EasingFunction = ease });
        }
    }

    public void Dismiss()
    {
        EndPress();
        IsOpen = false;
        _gearIndex = -1;
        if (IsVisible) Hide();
        _canvas.Children.Clear();
        _slots.Clear();
        _dirs = Array.Empty<Vector>();
    }
}
