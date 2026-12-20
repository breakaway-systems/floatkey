using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using static FloatKey.NativeMethods;

namespace FloatKey;

/// <summary>
/// A short confirmation ("Config reloaded") shown near the bottom of the screen the button is on.
/// Never takes focus and is click-through, so it can't get in the way of the app being used.
/// </summary>
internal sealed class ToastWindow : Window
{
    private const double PadDip = 48; // room for shadow-3
    private readonly TextBlock _text = new() { TextWrapping = TextWrapping.Wrap, MaxWidth = 360, VerticalAlignment = VerticalAlignment.Center };
    private readonly ContentControl _icon = new() { Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center };
    private readonly Border _card;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(2.5) };
    private readonly IntPtr _hwnd;

    public ToastWindow()
    {
        Title = "FloatKey notice";
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        Focusable = false;
        IsHitTestVisible = false;
        SizeToContent = SizeToContent.WidthAndHeight;

        _text.SetResourceReference(TextBlock.FontFamilyProperty, "FK.Font.Family");
        _text.SetResourceReference(TextBlock.FontSizeProperty, "FK.Font.BodySize");
        _text.SetResourceReference(TextBlock.ForegroundProperty, "FK.Brush.Ink");

        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(_icon);
        row.Children.Add(_text);

        _card = new Border
        {
            BorderThickness = new Thickness(1),
            Padding = new Thickness(20, 14, 24, 14),
            Margin = new Thickness(PadDip),
            Child = row,
        };
        _card.SetResourceReference(Border.CornerRadiusProperty, "FK.Radius.Md"); // radius-md
        _card.SetResourceReference(Border.BackgroundProperty, "FK.Brush.SurfaceRaised");
        _card.SetResourceReference(Border.BorderBrushProperty, "FK.Brush.Border");
        _card.SetResourceReference(EffectProperty, "FK.Effect.FloatShadow");
        Content = _card;

        _timer.Tick += (_, _) => { _timer.Stop(); Hide(); };
        _hwnd = new WindowInteropHelper(this).EnsureHandle();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        ApplyOverlayStyles(new WindowInteropHelper(this).Handle, clickThrough: true);
    }

    /// <summary>Shows <paramref name="message"/> on the monitor that holds <paramref name="anchor"/>.</summary>
    public void ShowMessage(string message, bool isError, IntPtr anchor)
    {
        _text.Text = message;
        _icon.Content = isError
            ? Theme.Icon("FK.Icon.Alert", "FK.Brush.Danger")
            : Theme.Icon("FK.Icon.Check", "FK.Brush.AccentText");

        if (!IsVisible) Show();
        UpdateLayout();

        IntPtr hmon = anchor != IntPtr.Zero
            ? MonitorFromWindow(anchor, MONITOR_DEFAULTTONEAREST)
            : MonitorFromPoint(new POINT(0, 0), MONITOR_DEFAULTTOPRIMARY);
        var work = GetWorkArea(hmon);
        double scale = GetWindowScale(_hwnd);
        int w = (int)Math.Ceiling(ActualWidth * scale), h = (int)Math.Ceiling(ActualHeight * scale);
        int x = work.Left + (work.Width - w) / 2;
        int y = work.Bottom - h - (int)Math.Round(24 * scale) + (int)Math.Round(PadDip * scale);
        // The transparent shadow padding may hang below the work area; the card itself sits 24 DIP above it.
        SetWindowPos(_hwnd, HWND_TOPMOST, x, y, 0, 0, SWP_NOSIZE | SWP_NOACTIVATE);

        _card.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, Theme.Motion("FK.Motion.Fast")) { EasingFunction = Theme.Ease });
        _timer.Stop();
        _timer.Interval = TimeSpan.FromSeconds(isError ? 5 : 2.5);
        _timer.Start();
    }
}
