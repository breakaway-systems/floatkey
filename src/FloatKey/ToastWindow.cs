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
/// A short notice near the bottom of the screen the button is on. Confirmations ("Settings saved.") use the
/// Breakaway toast (inverted surface, success check); errors use the danger banner, with the part of the
/// message before the first ": " as its title. Never takes focus and is click-through, so it can't get in the
/// way of the app being used.
/// </summary>
internal sealed class ToastWindow : Window
{
    private const double PadDip = 48;        // room for shadow-3
    private const double BannerWidthDip = 400;

    private readonly Border _toast;
    private readonly ContentControl _toastIcon = new() { Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _toastText = new() { TextWrapping = TextWrapping.Wrap, MaxWidth = 360, VerticalAlignment = VerticalAlignment.Center };

    private readonly Border _banner;
    private readonly ContentControl _bannerIcon = new() { Margin = new Thickness(0, 1, 12, 0), VerticalAlignment = VerticalAlignment.Top };
    private readonly TextBlock _bannerTitle = new() { TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _bannerText = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) };

    private readonly Grid _host = new();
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

        // Toast: border-strong fill, surface text (14 / 500), radius-sm, shadow-3.
        StyleText(_toastText, "FK.Font.SmallSize", "FK.Brush.Surface", FontWeights.Medium);
        var toastRow = new StackPanel { Orientation = Orientation.Horizontal };
        toastRow.Children.Add(_toastIcon);
        toastRow.Children.Add(_toastText);
        _toast = new Border { Padding = new Thickness(16, 10, 16, 10), Child = toastRow };
        _toast.SetResourceReference(Border.CornerRadiusProperty, "FK.Radius.Sm");
        _toast.SetResourceReference(Border.BackgroundProperty, "FK.Brush.BorderStrong");
        _toast.SetResourceReference(EffectProperty, "FK.Effect.FloatShadow");

        // Banner (danger): danger-tint fill, radius-sm, danger icon and title, ink body.
        StyleText(_bannerTitle, "FK.Font.SmallSize", "FK.Brush.Danger", FontWeights.SemiBold);
        StyleText(_bannerText, "FK.Font.SmallSize", "FK.Brush.Ink", FontWeights.Normal);
        var bannerBody = new StackPanel();
        bannerBody.Children.Add(_bannerTitle);
        bannerBody.Children.Add(_bannerText);
        var bannerRow = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(_bannerIcon, Dock.Left);
        bannerRow.Children.Add(_bannerIcon);
        bannerRow.Children.Add(bannerBody);
        _banner = new Border { Padding = new Thickness(16, 14, 16, 14), Width = BannerWidthDip, Child = bannerRow };
        _banner.SetResourceReference(Border.CornerRadiusProperty, "FK.Radius.Sm");
        _banner.SetResourceReference(Border.BackgroundProperty, "FK.Brush.DangerTint");
        _banner.SetResourceReference(EffectProperty, "FK.Effect.FloatShadow");

        _host.Margin = new Thickness(PadDip);
        _host.Children.Add(_toast);
        _host.Children.Add(_banner);
        Content = _host;

        _timer.Tick += (_, _) => { _timer.Stop(); Hide(); };
        _hwnd = new WindowInteropHelper(this).EnsureHandle();
    }

    private static void StyleText(TextBlock t, string sizeKey, string brushKey, FontWeight weight)
    {
        t.FontWeight = weight;
        t.SetResourceReference(TextBlock.FontFamilyProperty, "FK.Font.Family");
        t.SetResourceReference(TextBlock.FontSizeProperty, sizeKey);
        t.SetResourceReference(TextBlock.ForegroundProperty, brushKey);
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        ApplyOverlayStyles(new WindowInteropHelper(this).Handle, clickThrough: true);
    }

    /// <summary>Splits "Could not open config: The file is in use." into a banner title and body.</summary>
    public static (string title, string? body) SplitError(string message)
    {
        int i = message.IndexOf(": ", StringComparison.Ordinal);
        if (i <= 0 || i > 80) return (message, null);
        string body = message[(i + 2)..].Trim();
        return body.Length == 0 ? (message[..i], null) : (message[..i], body);
    }

    /// <summary>Shows <paramref name="message"/> on the monitor that holds <paramref name="anchor"/>.</summary>
    public void ShowMessage(string message, bool isError, IntPtr anchor)
    {
        if (isError)
        {
            var (title, body) = SplitError(message);
            _bannerTitle.Text = title;
            _bannerText.Text = body ?? "";
            _bannerText.Visibility = body == null ? Visibility.Collapsed : Visibility.Visible;
            _bannerIcon.Content = Theme.Icon("FK.Icon.Alert", "FK.Brush.Danger", 20);
            _banner.Visibility = Visibility.Visible;
            _toast.Visibility = Visibility.Collapsed;
        }
        else
        {
            _toastText.Text = message;
            _toastIcon.Content = Theme.Icon("FK.Icon.Check", "FK.Brush.Success", 20);
            _toast.Visibility = Visibility.Visible;
            _banner.Visibility = Visibility.Collapsed;
        }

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

        _host.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, Theme.Motion("FK.Motion.Fast")) { EasingFunction = Theme.Ease });
        _timer.Stop();
        _timer.Interval = TimeSpan.FromSeconds(isError ? 5 : 2.5);
        _timer.Start();
    }
}
