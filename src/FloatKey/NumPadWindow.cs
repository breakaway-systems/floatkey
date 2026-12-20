using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using static FloatKey.NativeMethods;
using static FloatKey.OverlayLayout;

namespace FloatKey;

/// <summary>
/// The floating number pad: a card with a header (drag handle, "Numbers", close X), a 3 x 4 grid of keys
/// (7 8 9 / 4 5 6 / 1 2 3 / . 0 Backspace) and a wide Enter key. It opens beside the button on the inward side.
/// Drag it by the handle and it stays where you leave it until it is closed; otherwise it follows the button.
/// A key sends on press and repeats while held, at the keyboard repeat delay and rate. The pad stays open until
/// its X is tapped (or FloatKey exits). The window never activates, so keys reach the foreground app, and the
/// shadow margin around the card is transparent, so taps there pass through.
/// </summary>
internal sealed class NumPadWindow : Window
{
    private enum PartKind { Key, Close, Handle }

    private sealed class Part
    {
        public required PartKind Kind;
        public required Border Face;
        public NumPadKey? Key;
        public required FrameworkElement Ink;
    }

    private readonly IntPtr _hwnd;
    private readonly Grid _root = new();
    private readonly List<Part> _parts = new();
    private readonly HeldKey _held;
    private readonly DispatcherTimer _repeatTimer;

    // The press in progress: a key (repeating), the close X, or the drag handle.
    private Part? _pressed;
    private UIElement? _captureOwner;
    private TouchDevice? _touch;
    private bool _mouse;

    // Dragging by the handle (screen pixels).
    private Point _dragStart;
    private RECT _dragFrom;

    /// <summary>The X was tapped.</summary>
    public event Action? CloseRequested;

    public bool IsOpen { get; private set; }

    /// <summary>Dragged away by its handle since it opened: it stays put when the button moves.</summary>
    public bool UserMoved { get; private set; }

    public NumPadWindow(Func<ActionConfig?, bool> fire)
    {
        _held = new HeldKey(fire);
        Title = "FloatKey number pad";
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        Focusable = false;
        Width = NumPadWidthDip + 2 * NumPadShadowDip;
        Height = NumPadHeightDip + 2 * NumPadShadowDip;
        Stylus.SetIsPressAndHoldEnabled(this, false);
        Stylus.SetIsFlicksEnabled(this, false);
        Stylus.SetIsTapFeedbackEnabled(this, false);
        Stylus.SetIsTouchFeedbackEnabled(this, false);

        Content = BuildCard();

        _repeatTimer = new DispatcherTimer(DispatcherPriority.Input);
        _repeatTimer.Tick += OnRepeatTimer;

        TouchDown += OnTouchDown;
        TouchMove += OnTouchMove;
        TouchUp += OnTouchUp;
        LostTouchCapture += (_, e) => { if (e.TouchDevice == _touch) EndPress(fire: false); };
        MouseLeftButtonDown += OnMouseDown;
        MouseMove += OnMouseMove;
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

    // ------------------------------------------------------------------ visuals

    private UIElement BuildCard()
    {
        _root.Margin = new Thickness(NumPadShadowDip);
        _root.Width = NumPadWidthDip;
        _root.Height = NumPadHeightDip;

        // shadow-3 on a plain shape behind the card, so the key labels aren't rendered through the effect.
        var shadow = new Border();
        shadow.SetResourceReference(Border.CornerRadiusProperty, "FK.Radius.Md");
        shadow.SetResourceReference(Border.BackgroundProperty, "FK.Brush.SurfaceRaised");
        shadow.SetResourceReference(EffectProperty, "FK.Effect.FloatShadow");
        _root.Children.Add(shadow);

        var stack = new StackPanel { Margin = new Thickness(12, 4, 12, 12) };
        var card = new Border { BorderThickness = new Thickness(1), Child = stack };
        card.SetResourceReference(Border.CornerRadiusProperty, "FK.Radius.Md");
        card.SetResourceReference(Border.BackgroundProperty, "FK.Brush.SurfaceRaised");
        card.SetResourceReference(Border.BorderBrushProperty, "FK.Brush.Border");
        _root.Children.Add(card);

        // Header: drag handle, title, close.
        var header = new DockPanel { Margin = new Thickness(-8, 0, -8, 0), Height = 44, LastChildFill = true };
        var handle = HeaderButton(PartKind.Handle, "FK.Icon.Grip", "FK.Brush.Ink3", 2.5, "Move the number pad");
        var close = HeaderButton(PartKind.Close, "FK.Icon.Close", "FK.Brush.Ink2", 2, "Close the number pad");
        DockPanel.SetDock(handle, Dock.Left);
        DockPanel.SetDock(close, Dock.Right);
        header.Children.Add(handle);
        header.Children.Add(close);
        var title = new TextBlock { Text = "Numbers", VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
        title.SetResourceReference(TextBlock.FontFamilyProperty, "FK.Font.Family");
        title.SetResourceReference(TextBlock.FontSizeProperty, "FK.Font.LabelSize");
        title.SetResourceReference(TextBlock.FontWeightProperty, "FK.Font.LabelWeight");
        title.SetResourceReference(TextBlock.ForegroundProperty, "FK.Brush.Ink2");
        header.Children.Add(title);
        stack.Children.Add(header);

        // Keys: three columns, 52 DIP rows, 8 DIP gaps.
        var grid = new Grid { Margin = new Thickness(0, 8, 0, 0) };
        for (int c = 0; c < 5; c++)
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = c % 2 == 0 ? new GridLength(1, GridUnitType.Star) : new GridLength(8) });
        for (int r = 0; r < 7; r++)
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(r % 2 == 0 ? 52 : 8) });
        for (int i = 0; i < NumPadKeys.Grid.Count; i++)
        {
            var face = KeyFace(NumPadKeys.Grid[i]);
            Grid.SetColumn(face, (i % 3) * 2);
            Grid.SetRow(face, (i / 3) * 2);
            grid.Children.Add(face);
        }
        stack.Children.Add(grid);

        var enter = KeyFace(NumPadKeys.Enter);
        enter.Margin = new Thickness(0, 8, 0, 0);
        stack.Children.Add(enter);

        return _root;
    }

    private Border HeaderButton(PartKind kind, string iconKey, string inkKey, double stroke, string name)
    {
        var icon = Theme.Icon(iconKey, inkKey, 24, stroke);
        icon.HorizontalAlignment = HorizontalAlignment.Center;
        icon.VerticalAlignment = VerticalAlignment.Center;
        var face = new Border { Width = 44, Height = 44, Background = Brushes.Transparent, Child = icon };
        face.SetResourceReference(Border.CornerRadiusProperty, "FK.Radius.Pill");
        System.Windows.Automation.AutomationProperties.SetName(face, name);
        _parts.Add(new Part { Kind = kind, Face = face, Ink = icon });
        return face;
    }

    private Border KeyFace(NumPadKey key)
    {
        bool enter = key == NumPadKeys.Enter;
        FrameworkElement ink;
        if (key.Id == "back")
        {
            var icon = Theme.Icon("FK.Icon.Backspace", "FK.Brush.Ink");
            icon.HorizontalAlignment = HorizontalAlignment.Center;
            icon.VerticalAlignment = VerticalAlignment.Center;
            ink = icon;
        }
        else
        {
            var text = new TextBlock
            {
                Text = key.Label,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                FontWeight = FontWeights.SemiBold,
                IsHitTestVisible = false,
            };
            System.Windows.Documents.Typography.SetNumeralAlignment(text, FontNumeralAlignment.Tabular);
            text.SetResourceReference(TextBlock.FontFamilyProperty, "FK.Font.Family");
            text.SetResourceReference(TextBlock.FontSizeProperty, enter ? "FK.Font.ButtonSize" : "FK.Font.TitleSize");
            ink = text;
        }
        var face = new Border { Height = 52, Child = ink };
        face.SetResourceReference(Border.CornerRadiusProperty, "FK.Radius.Sm");
        if (enter) face.SetResourceReference(Border.BorderThicknessProperty, "FK.Border.Input");
        else face.BorderThickness = new Thickness(1);
        System.Windows.Automation.AutomationProperties.SetName(face, key.Name);
        var part = new Part { Kind = PartKind.Key, Face = face, Key = key, Ink = ink };
        _parts.Add(part);
        Paint(part, false);
        return face;
    }

    /// <summary>Rest and pressed looks: keys are surface-alt (Enter outlined in border-strong); pressed keys take the cta fill.</summary>
    private static void Paint(Part part, bool on)
    {
        string inkKey;
        if (part.Kind == PartKind.Key)
        {
            bool enter = part.Key == NumPadKeys.Enter;
            part.Face.SetResourceReference(Border.BackgroundProperty, on ? "FK.Brush.Cta" : enter ? "FK.Brush.SurfaceRaised" : "FK.Brush.SurfaceAlt");
            part.Face.SetResourceReference(Border.BorderBrushProperty, on ? "FK.Brush.Cta" : enter ? "FK.Brush.BorderStrong" : "FK.Brush.Border");
            inkKey = on ? "FK.Brush.OnCta" : "FK.Brush.Ink";
        }
        else if (part.Kind == PartKind.Close)
        {
            if (on) part.Face.SetResourceReference(Border.BackgroundProperty, "FK.Brush.HoverTint");
            else part.Face.Background = Brushes.Transparent;
            inkKey = on ? "FK.Brush.Ink" : "FK.Brush.Ink2";
        }
        else
        {
            inkKey = on ? "FK.Brush.Ink" : "FK.Brush.Ink3";
        }
        if (part.Ink is TextBlock t) t.SetResourceReference(TextBlock.ForegroundProperty, inkKey);
        else if (part.Ink is System.Windows.Shapes.Shape s) s.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, inkKey);
    }

    // ------------------------------------------------------------------ open, move, close

    private RECT WindowRect()
    {
        GetWindowRect(_hwnd, out var r);
        return r;
    }

    /// <summary>Opens the pad with its card at <paramref name="cardPx"/>, or moves it there if it is already open.</summary>
    public void Open(RECT cardPx, double scale)
    {
        bool wasOpen = IsOpen;
        var win = NumPadWindowFor(cardPx, scale);
        if (!IsVisible) Show();
        SetWindowPos(_hwnd, HWND_TOPMOST, win.Left, win.Top, win.Width, win.Height, SWP_NOACTIVATE);
        IsOpen = true;
        if (!wasOpen)
        {
            UserMoved = false;
            _root.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, Theme.Motion("FK.Motion.Open")) { EasingFunction = Theme.Ease });
        }
    }

    /// <summary>The card's bounds on screen, in pixels.</summary>
    public RECT CardRect(double scale)
    {
        var r = WindowRect();
        int m = (int)Math.Ceiling(NumPadShadowDip * scale);
        return new RECT { Left = r.Left + m, Top = r.Top + m, Right = r.Right - m, Bottom = r.Bottom - m };
    }

    /// <summary>Closes the pad and stops any repeat.</summary>
    public void Dismiss()
    {
        EndPress(fire: false);
        IsOpen = false;
        UserMoved = false;
        if (IsVisible) Hide();
    }

    /// <summary>Stops a held key without closing the pad (config reload).</summary>
    public void StopRepeat() => EndPress(fire: false);

    protected override void OnClosed(EventArgs e)
    {
        _repeatTimer.Stop();
        _held.Stop();
        base.OnClosed(e);
    }

    // ------------------------------------------------------------------ input

    private static bool IsTouchPromotedMouse(MouseEventArgs e) =>
        e.StylusDevice != null && e.StylusDevice.TabletDevice?.Type == TabletDeviceType.Touch;

    private Part? PartFor(object? source)
    {
        var d = source as DependencyObject;
        while (d != null)
        {
            foreach (var p in _parts) if (ReferenceEquals(p.Face, d)) return p;
            d = d is Visual ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
        }
        return null;
    }

    private void OnTouchDown(object? sender, TouchEventArgs e)
    {
        e.Handled = true;
        if (_touch != null || _mouse) return;
        var part = PartFor(e.OriginalSource);
        if (part == null || !part.Face.CaptureTouch(e.TouchDevice)) return;
        _touch = e.TouchDevice;
        _captureOwner = part.Face;
        BeginPress(part, PointToScreen(e.GetTouchPoint(this).Position));
    }

    private void OnTouchMove(object? sender, TouchEventArgs e)
    {
        if (e.TouchDevice != _touch) return;
        e.Handled = true;
        if (_pressed?.Kind == PartKind.Handle) DragTo(PointToScreen(e.GetTouchPoint(this).Position));
    }

    private void OnTouchUp(object? sender, TouchEventArgs e)
    {
        if (e.TouchDevice != _touch) return;
        e.Handled = true;
        EndPress(fire: IsOverPressed(e.GetTouchPoint(this).Position));
    }

    private void OnMouseDown(object? sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        if (IsTouchPromotedMouse(e) || _touch != null || _mouse) return;
        var part = PartFor(e.OriginalSource);
        if (part == null || !part.Face.CaptureMouse()) return;
        _mouse = true;
        _captureOwner = part.Face;
        BeginPress(part, PointToScreen(e.GetPosition(this)));
    }

    private void OnMouseMove(object? sender, MouseEventArgs e)
    {
        if (!_mouse || IsTouchPromotedMouse(e)) return;
        if (_pressed?.Kind == PartKind.Handle) DragTo(PointToScreen(e.GetPosition(this)));
    }

    private void OnMouseUp(object? sender, MouseButtonEventArgs e)
    {
        if (!_mouse || IsTouchPromotedMouse(e)) return;
        e.Handled = true;
        EndPress(fire: IsOverPressed(e.GetPosition(this)));
    }

    /// <summary>For the X: was the release still on it?</summary>
    private bool IsOverPressed(Point local)
    {
        if (_pressed == null) return false;
        var p = TranslatePoint(local, _pressed.Face);
        return p.X >= -4 && p.Y >= -4 && p.X <= _pressed.Face.ActualWidth + 4 && p.Y <= _pressed.Face.ActualHeight + 4;
    }

    private void BeginPress(Part part, Point screen)
    {
        _pressed = part;
        Paint(part, true);
        switch (part.Kind)
        {
            case PartKind.Key:
                // Keys go on press, like a key going down, then repeat while held.
                int delay = _held.Press(part.Key!.Combo);
                if (delay < 0) { EndPress(fire: false); return; }
                _repeatTimer.Interval = TimeSpan.FromMilliseconds(delay);
                _repeatTimer.Start();
                break;
            case PartKind.Handle:
                _dragStart = screen;
                _dragFrom = WindowRect();
                break;
        }
    }

    private void OnRepeatTimer(object? sender, EventArgs e)
    {
        // Re-check every tick: never keep sending a key once the press is gone.
        bool down = _pressed?.Kind == PartKind.Key && IsOpen && _captureOwner != null &&
                    (_touch != null ? _touch.IsActive && _touch.Captured == _captureOwner : _mouse && _captureOwner.IsMouseCaptured);
        int next = _held.Tick(down);
        if (next < 0) { EndPress(fire: false); return; }
        _repeatTimer.Interval = TimeSpan.FromMilliseconds(next);
    }

    /// <summary>Moves the pad with the finger on its handle, keeping the card inside the work area under it.</summary>
    private void DragTo(Point screen)
    {
        var v = screen - _dragStart;
        if (!UserMoved && v.Length < GestureMachine.TapSlopDip * GetWindowScale(_hwnd)) return;
        UserMoved = true;
        double scale = GetWindowScale(_hwnd);
        int m = (int)Math.Ceiling(NumPadShadowDip * scale);
        double left = _dragFrom.Left + m + v.X, top = _dragFrom.Top + m + v.Y;
        double w = _dragFrom.Width - 2 * m, h = _dragFrom.Height - 2 * m;
        var centre = new POINT((int)(left + w / 2), (int)(top + h / 2));
        var work = GetWorkArea(MonitorFromPoint(centre, MONITOR_DEFAULTTONEAREST));
        var card = ClampCard(left, top, w, h, work);
        SetWindowPos(_hwnd, IntPtr.Zero, card.Left - m, card.Top - m, 0, 0, SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE);
    }

    /// <summary>Ends the press on every path (release, capture loss, close, reload, exit) and stops the repeat.</summary>
    private void EndPress(bool fire)
    {
        _repeatTimer.Stop();
        _held.Stop();
        bool closeTapped = _pressed?.Kind == PartKind.Close && fire;
        if (_pressed != null) Paint(_pressed, false);
        _pressed = null;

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
}
