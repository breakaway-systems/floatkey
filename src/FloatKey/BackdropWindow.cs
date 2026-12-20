using System;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using static FloatKey.NativeMethods;

namespace FloatKey;

/// <summary>
/// Lies under the open half circle and covers the work area of the button's monitor, so a tap anywhere
/// else closes the menu without a global input hook. It is visually transparent but hit-testable: its
/// background has an alpha of 1/255, and a layered window only lets input through where alpha is 0.
/// It never activates, so the foreground app keeps focus. The tap that closes the menu is consumed: the
/// window captures that pointer and stays until it is released (or one second passes), so the app
/// underneath never sees half a tap.
/// </summary>
internal sealed class BackdropWindow : Window
{
    private static readonly TimeSpan ReleaseTimeout = TimeSpan.FromSeconds(1);

    private readonly IntPtr _hwnd;
    private readonly DispatcherTimer _releaseTimer;
    private bool _holding;

    /// <summary>A pointer went down on the backdrop: close the menu.</summary>
    public event Action? PointerDown;

    public BackdropWindow()
    {
        Title = "FloatKey menu backdrop";
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        // Alpha 1 of 255: invisible, but not click-through.
        var brush = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0));
        brush.Freeze();
        Background = brush;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        Focusable = false;
        Width = Height = 10;
        Stylus.SetIsPressAndHoldEnabled(this, false);
        Stylus.SetIsFlicksEnabled(this, false);
        Stylus.SetIsTapFeedbackEnabled(this, false);
        Stylus.SetIsTouchFeedbackEnabled(this, false);

        _releaseTimer = new DispatcherTimer(DispatcherPriority.Input) { Interval = ReleaseTimeout };
        _releaseTimer.Tick += (_, _) => HideNow();

        TouchDown += (_, e) =>
        {
            e.Handled = true;
            CaptureTouch(e.TouchDevice);
            Pressed();
        };
        TouchUp += (_, e) => { e.Handled = true; ReleaseTouchCapture(e.TouchDevice); Released(); };
        LostTouchCapture += (_, _) => Released();
        MouseDown += (_, e) =>
        {
            e.Handled = true;
            if (e.StylusDevice == null) CaptureMouse();
            Pressed();
        };
        MouseUp += (_, e) => { e.Handled = true; if (IsMouseCaptured) ReleaseMouseCapture(); Released(); };
        LostMouseCapture += (_, _) => Released();

        _hwnd = new WindowInteropHelper(this).EnsureHandle();
    }

    public bool IsShown => IsVisible;

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var hwnd = new WindowInteropHelper(this).Handle;
        ApplyOverlayStyles(hwnd, clickThrough: false);
        DisableTouchFeedback(hwnd);
        HwndSource.FromHwnd(hwnd)?.AddHook(NoActivateHook);
    }

    /// <summary>Covers <paramref name="work"/> (pixels): the work area of the button's monitor only.</summary>
    public void ShowOn(RECT work)
    {
        _releaseTimer.Stop();
        _holding = false;
        if (!IsVisible) Show();
        SetWindowPos(_hwnd, HWND_TOPMOST, work.Left, work.Top, work.Width, work.Height, SWP_NOACTIVATE);
    }

    /// <summary>
    /// Takes the backdrop away. While the closing tap is still down it stays (invisible) until that pointer
    /// is released, so the tap is consumed; <paramref name="now"/> skips that (reload, display change, exit).
    /// </summary>
    public void Dismiss(bool now = false)
    {
        if (_holding && !now)
        {
            _releaseTimer.Start(); // never left behind, even if the release is never seen
            return;
        }
        HideNow();
    }

    private void Pressed()
    {
        _holding = true;
        PointerDown?.Invoke();
    }

    private void Released()
    {
        if (!_holding) return;
        HideNow();
    }

    private void HideNow()
    {
        _releaseTimer.Stop();
        _holding = false;
        if (IsMouseCaptured) ReleaseMouseCapture();
        ReleaseAllTouchCaptures();
        if (IsVisible) Hide();
    }

    protected override void OnClosed(EventArgs e)
    {
        _releaseTimer.Stop();
        base.OnClosed(e);
    }
}
