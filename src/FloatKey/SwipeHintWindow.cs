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
/// A small chip naming what an armed swipe will do ("Backspace", "Enter"). Display only, like the toast:
/// topmost, never activates and click-through (WS_EX_TRANSPARENT), so it can't take a touch or focus.
/// </summary>
internal sealed class SwipeHintWindow : Window
{
    private const double PadDip = 16;                                  // room for the slot shadow
    private static readonly TimeSpan LingerTime = TimeSpan.FromMilliseconds(600); // the beat after release

    private readonly TextBlock _text = new() { TextWrapping = TextWrapping.NoWrap, VerticalAlignment = VerticalAlignment.Center };
    private readonly Border _card;
    private readonly DispatcherTimer _lingerTimer = new(DispatcherPriority.Normal) { Interval = LingerTime };
    private readonly IntPtr _hwnd;
    private int _fadeGeneration;

    public SwipeHintWindow()
    {
        Title = "FloatKey swipe hint";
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
        _text.SetResourceReference(TextBlock.FontSizeProperty, "FK.Font.LabelSize");
        _text.SetResourceReference(TextBlock.FontWeightProperty, "FK.Font.LabelWeight");
        _text.SetResourceReference(TextBlock.ForegroundProperty, "FK.Brush.Ink");

        _card = new Border
        {
            BorderThickness = new Thickness(1),
            Padding = new Thickness(14, 8, 14, 8),
            Margin = new Thickness(PadDip),
            Child = _text,
        };
        _card.SetResourceReference(Border.CornerRadiusProperty, "FK.Radius.Sm"); // radius-sm: chips
        _card.SetResourceReference(Border.BackgroundProperty, "FK.Brush.SurfaceRaised");
        _card.SetResourceReference(Border.BorderBrushProperty, "FK.Brush.Border");
        _card.SetResourceReference(EffectProperty, "FK.Effect.SlotShadow");
        Content = _card;

        _lingerTimer.Tick += (_, _) => { _lingerTimer.Stop(); FadeOut(); };
        _hwnd = new WindowInteropHelper(this).EnsureHandle();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        ApplyOverlayStyles(new WindowInteropHelper(this).Handle, clickThrough: true);
    }

    public bool IsShown => IsVisible;

    /// <summary>Shows <paramref name="text"/> next to the button, placed for the swipe direction.</summary>
    public void ShowHint(string text, Point buttonCenterPx, double buttonDip, DockEdge edge, SwipeDir dir,
                         RECT work, double scale)
    {
        _lingerTimer.Stop();
        _fadeGeneration++;
        bool wasVisible = IsVisible && _card.Opacity > 0;
        _text.Text = text;
        if (!IsVisible) Show();
        UpdateLayout();

        double pad = PadDip * scale;
        var card = new Size(Math.Ceiling(_card.ActualWidth * scale), Math.Ceiling(_card.ActualHeight * scale));
        var at = OverlayLayout.PlaceHint(buttonCenterPx, buttonDip, edge, dir, card, work, scale);
        // The transparent shadow margin may hang outside the work area; the card itself stays inside.
        SetWindowPos(_hwnd, HWND_TOPMOST, (int)Math.Round(at.X - pad), (int)Math.Round(at.Y - pad), 0, 0,
                     SWP_NOSIZE | SWP_NOACTIVATE);

        // Cancel any fade-out in progress; fade in only when it wasn't already showing.
        _card.BeginAnimation(OpacityProperty, null);
        _card.Opacity = 1;
        if (!wasVisible)
            _card.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, Theme.Motion("FK.Motion.Fast")) { EasingFunction = Theme.Ease });
    }

    /// <summary>After a release: stay for a beat, then fade out.</summary>
    public void Linger()
    {
        if (!IsVisible) return;
        _lingerTimer.Stop();
        _lingerTimer.Start();
    }

    /// <summary>Gone now (cancel, slide back, drag start, reload, exit).</summary>
    public void HideNow()
    {
        _lingerTimer.Stop();
        _fadeGeneration++;
        _card.BeginAnimation(OpacityProperty, null);
        _card.Opacity = 0;
        if (IsVisible) Hide();
    }

    private void FadeOut()
    {
        int generation = ++_fadeGeneration;
        var duration = Theme.Motion("FK.Motion.Fast");
        if (duration.TimeSpan == TimeSpan.Zero) { HideNow(); return; }
        var anim = new DoubleAnimation(0, duration) { EasingFunction = Theme.Ease };
        anim.Completed += (_, _) => { if (generation == _fadeGeneration) HideNow(); };
        _card.BeginAnimation(OpacityProperty, anim);
    }

    protected override void OnClosed(EventArgs e)
    {
        _lingerTimer.Stop();
        base.OnClosed(e);
    }
}
