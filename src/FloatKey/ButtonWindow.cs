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

namespace FloatKey;

/// <summary>
/// The floating, never-activating button. Feeds touch and mouse input to the <see cref="GestureMachine"/>
/// and carries out what it asks: firing actions, the swipe nudge, hint and hold-to-repeat, the menu ring
/// with its backdrop, and moving the button. Also owns the arrow pad and the number pad, which stay open on their own.
/// </summary>
internal sealed class ButtonWindow : Window, IGestureHost
{
    private const double EdgeMarginDip = 6;
    /// <summary>Transparent (click-through) margin around the face so the swipe nudge isn't clipped.</summary>
    private const double NudgePadDip = 6;
    private const double NudgeDip = 5;

    private readonly Func<ActionConfig?, bool> _fire;
    private readonly Action<AppConfig> _savePosition;
    private readonly Action _openSettings;
    private readonly GestureMachine _machine;
    private readonly RadialWindow _radial = new();
    private readonly BackdropWindow _backdrop = new();
    private readonly SwipeHintWindow _hint = new();
    private readonly ArrowPadWindow _pad;
    private readonly NumPadWindow _numPad;
    private readonly DispatcherTimer _holdTimer;
    /// <summary>Repeats a held keys swipe. It must never outlive the gesture; see StopRepeat's callers.</summary>
    private readonly DispatcherTimer _repeatTimer;
    private readonly Grid _root;
    private readonly Image _glyph;
    private readonly Viewbox _closeGlyph;
    private readonly ScaleTransform _pressScale = new(1, 1);
    private readonly TranslateTransform _nudge = new();

    /// <summary>The armed swipe as the window last showed it (nudge, hint, repeat).</summary>
    private SwipeDir _swipe = SwipeDir.None;
    /// <summary>The held swipe has fired at least once, so release doesn't fire it again.</summary>
    private bool _repeated;

    private AppConfig _config;
    private IntPtr _hwnd;
    private bool _placedOnce;
    private bool _placePending;
    private bool _placeAfterGesture;

    private int? _touchId;
    private TouchDevice? _touchDevice;
    private bool _mouseActive;

    public ButtonWindow(AppConfig config, Func<ActionConfig?, bool> fire, Action<AppConfig> savePosition, Action openSettings)
    {
        _config = config;
        _fire = fire;
        _savePosition = savePosition;
        _openSettings = openSettings;
        _machine = new GestureMachine(this);
        _pad = new ArrowPadWindow(fire);
        _numPad = new NumPadWindow(fire);

        Title = "FloatKey";
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        Focusable = false;
        Width = Height = config.ButtonSize + 2 * NudgePadDip;

        // Disable Windows' own touch gestures/feedback on this window.
        Stylus.SetIsPressAndHoldEnabled(this, false);
        Stylus.SetIsFlicksEnabled(this, false);
        Stylus.SetIsTapFeedbackEnabled(this, false);
        Stylus.SetIsTouchFeedbackEnabled(this, false);

        _glyph = new Image
        {
            Source = new DrawingImage(Theme.GlyphDrawing("FK.Brush.Glyph", "FK.Brush.GlyphAccent")),
            Stretch = Stretch.Uniform,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false,
        };
        _closeGlyph = new Viewbox
        {
            Child = Theme.Icon("FK.Icon.Close", "FK.Brush.Glyph"),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false,
            Visibility = Visibility.Collapsed,
        };
        _root = BuildVisual();
        Content = _root;

        _holdTimer = new DispatcherTimer(DispatcherPriority.Input);
        _holdTimer.Tick += (_, _) => _machine.HoldElapsed();
        _repeatTimer = new DispatcherTimer(DispatcherPriority.Input);
        _repeatTimer.Tick += OnRepeatTimer;

        _radial.SlotTapped += OnSlotTapped;
        _radial.SettingsTapped += OnGearTapped;
        _radial.ArrowsTapped += OnArrowsTapped;
        _radial.NumbersTapped += OnNumbersTapped;
        _radial.KeyboardTapped += OnKeyboardTapped;
        _backdrop.PointerDown += () => _machine.CloseMenu();
        _pad.CloseRequested += () => _pad.Dismiss();
        _numPad.CloseRequested += () => _numPad.Dismiss();

        TouchDown += OnTouchDown;
        TouchMove += OnTouchMove;
        TouchUp += OnTouchUp;
        LostTouchCapture += OnLostTouchCapture;
        MouseLeftButtonDown += OnMouseDown;
        MouseMove += OnMouseMove;
        MouseLeftButtonUp += OnMouseUp;
        LostMouseCapture += OnLostMouseCapture;
    }

    private Grid BuildVisual()
    {
        var face = new Ellipse { Margin = new Thickness(3) };
        face.SetResourceReference(Shape.FillProperty, "FK.Brush.ButtonSurface");
        face.SetResourceReference(Shape.StrokeProperty, "FK.Brush.ButtonBorder");
        face.SetResourceReference(Shape.StrokeThicknessProperty, "FK.Border.Thickness");
        face.SetResourceReference(EffectProperty, "FK.Effect.ButtonShadow");
        face.Tag = "face";

        double glyphFraction = Theme.Get<double>("FK.Button.GlyphFraction");

        var grid = new Grid
        {
            Margin = new Thickness(NudgePadDip),
            RenderTransform = new TransformGroup { Children = { _pressScale, _nudge } },
            RenderTransformOrigin = new Point(0.5, 0.5),
        };
        grid.SetResourceReference(OpacityProperty, "FK.Opacity.Idle");
        grid.Children.Add(face);
        grid.Children.Add(_glyph);
        grid.Children.Add(_closeGlyph);
        grid.SizeChanged += (_, e) =>
        {
            // The keyboard glyph (or the X while the menu is open) sits in the centre of the face.
            _glyph.Width = _glyph.Height = Math.Max(8, e.NewSize.Width * glyphFraction);
            _closeGlyph.Width = _closeGlyph.Height = Math.Max(8, e.NewSize.Width * glyphFraction);
        };
        return grid;
    }

    public IntPtr Hwnd => _hwnd;

    public void ApplyConfig(AppConfig config)
    {
        // Reload: stop any repeat, drop the hint and close the menu. The arrow pad stays, but stops a held arrow.
        StopRepeat();
        _hint.HideNow();
        _machine.CloseMenu();
        _backdrop.Dismiss(now: true);
        _pad.StopRepeat();
        _numPad.StopRepeat();
        _config = config;
        if (_machine.Current == GestureMachine.State.Idle) Place();
        else _placeAfterGesture = true;
    }

    // ------------------------------------------------------------------ window plumbing

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        _hwnd = new WindowInteropHelper(this).Handle;
        ApplyOverlayStyles(_hwnd, clickThrough: false);
        DisableTouchFeedback(_hwnd);
        HwndSource.FromHwnd(_hwnd)?.AddHook(WndProc);
        Place();
    }

    protected override void OnClosed(EventArgs e)
    {
        // Exit: nothing may be left behind or left repeating.
        _holdTimer.Stop();
        StopRepeat();
        _hint.Close();
        _radial.Close();
        _backdrop.Close();
        _pad.Dismiss();
        _pad.Close();
        _numPad.Dismiss();
        _numPad.Close();
        base.OnClosed(e);
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        switch (msg)
        {
            case WM_DISPLAYCHANGE:
            case WM_DPICHANGED:
                RequestPlace();
                break;
            case WM_SETTINGCHANGE:
                if (wParam.ToInt64() == SPI_SETWORKAREA) RequestPlace();
                break;
            default:
                return NoActivateHook(hwnd, msg, wParam, lParam, ref handled);
        }
        return IntPtr.Zero;
    }

    /// <summary>
    /// The display or work area changed: close the menu and its backdrop now (they were sized for the old
    /// layout), then re-place the button (and the arrow pad) soon, coalesced and deferred during a gesture.
    /// </summary>
    public void RequestPlace()
    {
        _machine.CloseMenu();
        _backdrop.Dismiss(now: true);
        if (_placePending) return;
        _placePending = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
        {
            _placePending = false;
            if (_machine.Current == GestureMachine.State.Idle) Place();
            else _placeAfterGesture = true;
        }));
    }

    /// <summary>
    /// Positions the button from the config's edge + percent, against the monitor's work area (so a
    /// bottom-docked button sits above the taskbar). The visible face keeps EdgeMarginDip from the edge;
    /// the window is NudgePadDip larger on every side, and that padding is transparent and click-through.
    /// An open arrow pad follows the button.
    /// </summary>
    private void Place(IntPtr monitor = default)
    {
        if (_hwnd == IntPtr.Zero) return;

        IntPtr hmon = monitor != IntPtr.Zero ? monitor
            : _placedOnce ? MonitorFromWindow(_hwnd, MONITOR_DEFAULTTONEAREST)
            : MonitorFromPoint(new POINT(0, 0), MONITOR_DEFAULTTOPRIMARY);

        var work = GetWorkArea(hmon);
        double scale = GetMonitorScale(hmon);
        var pos = _config.Position!;

        double face = _config.ButtonSize * scale;
        double pad = NudgePadDip * scale;
        double margin = EdgeMarginDip * scale;
        int size = (int)Math.Round(face + 2 * pad);
        double half = face / 2;

        // Centre of the face: fixed distance from the docked edge, percent along it (clamped on-screen).
        double along(double start, double length) =>
            Math.Clamp(start + length * pos.Percent / 100.0, start + half + margin, Math.Max(start + half + margin, start + length - half - margin));
        double cx, cy;
        switch (pos.Dock)
        {
            case DockEdge.Left: cx = work.Left + margin + half; cy = along(work.Top, work.Height); break;
            case DockEdge.Top: cy = work.Top + margin + half; cx = along(work.Left, work.Width); break;
            case DockEdge.Bottom: cy = work.Bottom - margin - half; cx = along(work.Left, work.Width); break;
            default: cx = work.Right - margin - half; cy = along(work.Top, work.Height); break;
        }

        Width = Height = _config.ButtonSize + 2 * NudgePadDip;
        SetWindowPos(_hwnd, HWND_TOPMOST, (int)Math.Round(cx - size / 2.0), (int)Math.Round(cy - size / 2.0),
                     size, size, SWP_NOACTIVATE);
        _placedOnce = true;

        if (_pad.IsOpen) OpenPad();
        // The number pad follows the button unless it was dragged somewhere else.
        if (_numPad.IsOpen && !_numPad.UserMoved) OpenNumPad();
    }

    /// <summary>Centre of the button window in screen pixels, its monitor's work area and scale.</summary>
    private (Point center, RECT work, double scale) Geometry()
    {
        GetWindowRect(_hwnd, out var r);
        var center = new Point(r.Left + r.Width / 2.0, r.Top + r.Height / 2.0);
        IntPtr hmon = MonitorFromWindow(_hwnd, MONITOR_DEFAULTTONEAREST);
        return (center, GetWorkArea(hmon), GetMonitorScale(hmon));
    }

    /// <summary>Opens the arrow pad beside the button, or moves it there if it is already open.</summary>
    private void OpenPad()
    {
        var (center, work, scale) = Geometry();
        _pad.Open(OverlayLayout.PlacePad(center, _config.ButtonSize, _config.Position!.Dock, work, scale));
    }

    /// <summary>Opens the number pad beside the button, or moves it there if it is already open.</summary>
    private void OpenNumPad()
    {
        var (center, work, scale) = Geometry();
        _numPad.Open(OverlayLayout.PlaceNumPad(center, _config.ButtonSize, _config.Position!.Dock, work, scale), scale);
    }

    // ------------------------------------------------------------------ input adapters

    private static bool IsTouchPromotedMouse(MouseEventArgs e) =>
        e.StylusDevice != null && e.StylusDevice.TabletDevice?.Type == TabletDeviceType.Touch;

    private Point ToScreen(Point local) => PointToScreen(local);

    private void OnTouchDown(object? sender, TouchEventArgs e)
    {
        e.Handled = true;
        if (_machine.Current != GestureMachine.State.Idle) return;
        if (!CaptureTouch(e.TouchDevice)) return;
        _touchId = e.TouchDevice.Id;
        _touchDevice = e.TouchDevice;
        _machine.Down(ToScreen(e.GetTouchPoint(this).Position));
    }

    private void OnTouchMove(object? sender, TouchEventArgs e)
    {
        if (_touchId != e.TouchDevice.Id) return;
        e.Handled = true;
        _machine.Move(ToScreen(e.GetTouchPoint(this).Position));
    }

    private void OnTouchUp(object? sender, TouchEventArgs e)
    {
        if (_touchId != e.TouchDevice.Id) return;
        e.Handled = true;
        var p = ToScreen(e.GetTouchPoint(this).Position);
        _touchId = null; // before releasing, so OnLostTouchCapture ignores it
        _touchDevice = null;
        ReleaseTouchCapture(e.TouchDevice);
        _machine.Up(p);
        AfterGesture();
    }

    private void OnLostTouchCapture(object? sender, TouchEventArgs e)
    {
        if (_touchId != e.TouchDevice.Id) return;
        _touchId = null;
        _touchDevice = null;
        _machine.Cancel();
        AfterGesture();
    }

    private void OnMouseDown(object? sender, MouseButtonEventArgs e)
    {
        if (IsTouchPromotedMouse(e)) { e.Handled = true; return; }
        e.Handled = true;
        if (_machine.Current != GestureMachine.State.Idle) return;
        if (!CaptureMouse()) return;
        _mouseActive = true;
        _machine.Down(ToScreen(e.GetPosition(this)));
    }

    private void OnMouseMove(object? sender, MouseEventArgs e)
    {
        if (!_mouseActive || IsTouchPromotedMouse(e)) return;
        _machine.Move(ToScreen(e.GetPosition(this)));
    }

    private void OnMouseUp(object? sender, MouseButtonEventArgs e)
    {
        if (!_mouseActive || IsTouchPromotedMouse(e)) return;
        e.Handled = true;
        var p = ToScreen(e.GetPosition(this));
        _mouseActive = false;
        ReleaseMouseCapture();
        _machine.Up(p);
        AfterGesture();
    }

    private void OnLostMouseCapture(object? sender, MouseEventArgs e)
    {
        if (!_mouseActive) return;
        _mouseActive = false;
        _machine.Cancel();
        AfterGesture();
    }

    /// <summary>Belt and braces after every gesture end: no repeat survives it, and a deferred placement runs.</summary>
    private void AfterGesture()
    {
        StopRepeat();
        if (_placeAfterGesture)
        {
            _placeAfterGesture = false;
            Place();
        }
    }

    // ------------------------------------------------------------------ IGestureHost

    double IGestureHost.Scale => GetWindowScale(_hwnd);

    void IGestureHost.StartHoldTimer()
    {
        _holdTimer.Interval = TimeSpan.FromMilliseconds(_config.HoldDelayMs);
        _holdTimer.Start();
    }

    void IGestureHost.StopHoldTimer() => _holdTimer.Stop();

    void IGestureHost.SetPressed(bool pressed) => SetPressed(pressed);

    void IGestureHost.FireTap() => FireLater(_config.Tap);

    void IGestureHost.DragTo(Point screen) => MoveCenterTo(screen);

    void IGestureHost.EndDrag() => SnapAndSave();

    /// <summary>
    /// The armed direction changed. Nudges the face toward an assigned direction, names the action in the
    /// hint, and (re)starts the hold-to-repeat delay for a keys action; None undoes all of that.
    /// </summary>
    void IGestureHost.SetSwipe(SwipeDir dir)
    {
        if (dir == _swipe) return;
        _swipe = dir;
        StopRepeat();
        _repeated = false;
        var action = SwipeAction(dir);
        if (action != null && _config.SwipeRepeat && ActionRunner.Repeats(action))
        {
            _repeatTimer.Interval = TimeSpan.FromMilliseconds(KeyRepeat.SystemDelayMs);
            _repeatTimer.Start();
        }
        Nudge(action != null ? dir : SwipeDir.None);
        if (action != null)
        {
            var (center, work, scale) = Geometry();
            _hint.ShowHint(action.HintText(), center, _config.ButtonSize, _config.Position!.Dock, dir, work, scale);
        }
        else
        {
            _hint.HideNow();
        }
    }

    void IGestureHost.EndSwipe(SwipeDir dir, bool released)
    {
        StopRepeat();
        bool repeated = _repeated;
        _repeated = false;
        _swipe = SwipeDir.None;
        Nudge(SwipeDir.None);
        var action = SwipeAction(dir);
        if (released && action != null)
        {
            // A swipe that already repeated while held is done; release doesn't add one more.
            if (!repeated) FireLater(action);
            _hint.Linger();
        }
        else
        {
            _hint.HideNow();
        }
    }

    void IGestureHost.SetMenuOpen(bool open)
    {
        if (open)
        {
            var (center, work, scale) = Geometry();
            // Backdrop first, the menu over it, the button over both (its X closes the menu).
            _backdrop.ShowOn(work);
            var slots = _config.Slots ?? new System.Collections.Generic.List<SlotConfig?>();
            _radial.Open(slots, _config.ShowSettingsInMenu, center, _config.Position!.Dock, work, scale, _config.ButtonSize);
            SetWindowPos(_hwnd, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
        }
        else
        {
            _radial.Dismiss();
            _backdrop.Dismiss();
        }
        _glyph.Visibility = open ? Visibility.Collapsed : Visibility.Visible;
        _closeGlyph.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
    }

    // ------------------------------------------------------------------ menu targets

    private void OnSlotTapped(int slot)
    {
        _machine.CloseMenu();
        if (_config.Slots != null && slot >= 0 && slot < _config.Slots.Count)
            FireLater(_config.Slots[slot]?.Action);
    }

    private void OnGearTapped()
    {
        _machine.CloseMenu();
        Dispatcher.BeginInvoke(DispatcherPriority.Background, _openSettings);
    }

    private void OnArrowsTapped()
    {
        // Already open: the ring closes and the pad stays where it is.
        _machine.CloseMenu();
        if (_pad.IsOpen) return;
        OpenPad();
        // Both pads open beside the button; one that would sit under the other closes.
        if (_numPad.IsOpen && OverlayLayout.Overlaps(_numPad.CardRect(Geometry().scale), PadRect())) _numPad.Dismiss();
    }

    private void OnNumbersTapped()
    {
        // Already open: the ring closes and the number pad stays where it is (even if it was dragged away).
        _machine.CloseMenu();
        if (_numPad.IsOpen) return;
        OpenNumPad();
        if (_pad.IsOpen && OverlayLayout.Overlaps(_numPad.CardRect(Geometry().scale), PadRect())) _pad.Dismiss();
    }

    private RECT PadRect()
    {
        GetWindowRect(new System.Windows.Interop.WindowInteropHelper(_pad).Handle, out var r);
        return r;
    }

    /// <summary>The ring's Keyboard target: shows the Windows touch keyboard, or hides it if it is showing.</summary>
    private void OnKeyboardTapped()
    {
        _machine.CloseMenu();
        FireLater(new ActionConfig { Type = "keyboard" });
    }

    // ------------------------------------------------------------------ swipes

    /// <summary>The action for a swipe, or null when unassigned or when it points off-screen for the docked edge.</summary>
    private ActionConfig? SwipeAction(SwipeDir dir)
    {
        return _config.Swipes?.ForDirection(dir, _config.Position!.Dock);
    }

    /// <summary>Nudges the face a few pixels toward <paramref name="dir"/>; None returns it to centre. It stays for the whole hold.</summary>
    private void Nudge(SwipeDir dir)
    {
        var target = dir switch
        {
            SwipeDir.Up => new Vector(0, -NudgeDip),
            SwipeDir.Down => new Vector(0, NudgeDip),
            SwipeDir.Left => new Vector(-NudgeDip, 0),
            SwipeDir.Right => new Vector(NudgeDip, 0),
            _ => new Vector(),
        };
        var duration = Theme.Motion("FK.Motion.Fast");
        _nudge.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(target.X, duration) { EasingFunction = Theme.Ease });
        _nudge.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(target.Y, duration) { EasingFunction = Theme.Ease });
    }

    /// <summary>First tick after the keyboard delay, then every repeat interval while the swipe is held.</summary>
    private void OnRepeatTimer(object? sender, EventArgs e)
    {
        // Re-check everything on every tick: a stuck repeat (Backspace, say) would be destructive.
        bool held = _machine.Current == GestureMachine.State.Swiping && _machine.Swipe == _swipe &&
                    _config.SwipeRepeat && PointerStillDown();
        var action = held ? SwipeAction(_swipe) : null;
        if (!ActionRunner.Repeats(action))
        {
            StopRepeat();
            return;
        }
        if (!_repeated)
        {
            _repeated = true;
            _repeatTimer.Interval = TimeSpan.FromMilliseconds(KeyRepeat.SystemIntervalMs);
        }
        // Fires now, with the finger still down. Stops at the first failure instead of repeating the error.
        if (!_fire(action)) StopRepeat();
    }

    private void StopRepeat() => _repeatTimer.Stop();

    /// <summary>The finger or mouse button that started the gesture is still down and captured by this window.</summary>
    private bool PointerStillDown()
    {
        if (_touchDevice != null)
            return _touchId == _touchDevice.Id && _touchDevice.IsActive && _touchDevice.Captured == this;
        return _mouseActive && IsMouseCaptured;
    }

    /// <summary>Fires after the current input has been fully processed and capture released.</summary>
    private void FireLater(ActionConfig? action)
    {
        if (action == null) return;
        Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => _fire(action)));
    }

    // ------------------------------------------------------------------ moving

    /// <summary>Moves the widget so its centre sits under the finger.</summary>
    private void MoveCenterTo(Point screen)
    {
        GetWindowRect(_hwnd, out var r);
        SetWindowPos(_hwnd, IntPtr.Zero, (int)Math.Round(screen.X - r.Width / 2.0), (int)Math.Round(screen.Y - r.Height / 2.0),
                     0, 0, SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE);
    }

    private void SnapAndSave()
    {
        GetWindowRect(_hwnd, out var r);
        var center = new POINT(r.Left + r.Width / 2, r.Top + r.Height / 2);
        IntPtr hmon = MonitorFromPoint(center, MONITOR_DEFAULTTONEAREST);
        var work = GetWorkArea(hmon);

        // Snap to the nearest of left, top and right. Bottom can only be chosen in settings.
        int toLeft = center.X - work.Left, toRight = work.Right - center.X, toTop = center.Y - work.Top;
        var edge = toTop < toLeft && toTop < toRight ? DockEdge.Top
                 : toLeft <= toRight ? DockEdge.Left : DockEdge.Right;

        var pos = _config.Position!;
        pos.Edge = PositionConfig.EdgeName(edge);
        double percent = edge == DockEdge.Top
            ? (work.Width > 0 ? (center.X - work.Left) * 100.0 / work.Width : 50)
            : (work.Height > 0 ? (center.Y - work.Top) * 100.0 / work.Height : 50);
        pos.Percent = Math.Round(Math.Clamp(percent, 0, 100), 2);

        Place(hmon); // also re-places an open arrow pad
        _savePosition(_config);
    }

    // ------------------------------------------------------------------ visuals

    private void SetPressed(bool pressed)
    {
        var duration = Theme.Motion("FK.Motion.Fast");
        var ease = Theme.Ease;
        double target = pressed ? Theme.Get<double>("FK.Button.PressedScale") : 1.0;
        foreach (var prop in new[] { ScaleTransform.ScaleXProperty, ScaleTransform.ScaleYProperty })
            _pressScale.BeginAnimation(prop, new DoubleAnimation(target, duration) { EasingFunction = ease });

        if (pressed)
        {
            _root.SetResourceReference(OpacityProperty, "FK.Opacity.Pressed");
            SetFace("FK.Brush.ButtonSurfacePressed");
        }
        else
        {
            _root.SetResourceReference(OpacityProperty, "FK.Opacity.Idle");
            SetFace("FK.Brush.ButtonSurface");
        }
    }

    private void SetFace(string key)
    {
        foreach (var child in _root.Children)
            if (child is Ellipse { Tag: "face" } face)
                face.SetResourceReference(Shape.FillProperty, key);
    }
}
