using System;
using System.Windows;
using static FloatKey.NativeMethods;

namespace FloatKey;

/// <summary>
/// Where the arrow pad and the swipe hint go, in screen pixels. Pure arithmetic so it can be checked for
/// every docked edge without opening a window. The button sits at a screen edge, so neither can be
/// centred on it: both open on the inward side (or beside it) and are clamped inside the work area.
/// </summary>
internal static class OverlayLayout
{
    // ---- arrow pad (DIP)

    /// <summary>Outer radius of the donut.</summary>
    public const double PadOuterRadiusDip = 110;
    /// <summary>Inner radius of the donut. Segments are 72 DIP thick, each fits a 72 DIP circle.</summary>
    public const double PadInnerRadiusDip = 38;
    /// <summary>Width of the straight gaps between neighbouring segments.</summary>
    public const double PadSegmentGapDip = 8;
    /// <summary>The round close button in the middle (finger-sized, at least 56).</summary>
    public const double PadCenterDiameterDip = 60;
    /// <summary>Transparent margin around the donut for the shadow.</summary>
    public const double PadShadowDip = 20;
    /// <summary>Visible gap between the button face and the donut.</summary>
    public const double PadButtonGapDip = 12;

    /// <summary>Side of the pad window in DIP (donut plus shadow margin).</summary>
    public const double PadWindowDip = 2 * (PadOuterRadiusDip + PadShadowDip);

    /// <summary>
    /// The pad window's bounds in pixels: beside the button on the inward side, centred on the button along
    /// the edge, with <see cref="PadButtonGapDip"/> between face and donut, then clamped inside the work area.
    /// </summary>
    public static RECT PlacePad(Point buttonCenterPx, double buttonDip, DockEdge edge, RECT work, double scale)
    {
        double size = PadWindowDip * scale;
        double offset = (buttonDip / 2 + PadButtonGapDip + PadOuterRadiusDip) * scale; // button centre to donut centre
        Point c = edge switch
        {
            DockEdge.Left => new Point(buttonCenterPx.X + offset, buttonCenterPx.Y),
            DockEdge.Top => new Point(buttonCenterPx.X, buttonCenterPx.Y + offset),
            DockEdge.Bottom => new Point(buttonCenterPx.X, buttonCenterPx.Y - offset),
            _ => new Point(buttonCenterPx.X - offset, buttonCenterPx.Y),
        };
        int side = (int)Math.Ceiling(size);
        int left = Clamp((int)Math.Round(c.X - size / 2), work.Left, work.Right - side);
        int top = Clamp((int)Math.Round(c.Y - size / 2), work.Top, work.Bottom - side);
        return new RECT { Left = left, Top = top, Right = left + side, Bottom = top + side };
    }

    // ---- swipe hint

    /// <summary>Visible gap between the button face and the hint chip.</summary>
    public const double HintGapDip = 10;

    /// <summary>
    /// Top-left of the hint chip (the visible card, <paramref name="cardPx"/> in pixels).
    /// A swipe along the edge puts it on the inward side, centred on the button; the inward swipe puts it
    /// beside the button along the edge: above (left/right docks) or left (top/bottom docks) when it fits
    /// there, otherwise on the other side. Always clamped inside the work area.
    /// </summary>
    public static Point PlaceHint(Point buttonCenterPx, double buttonDip, DockEdge edge, SwipeDir dir, Size cardPx,
                                  RECT work, double scale)
    {
        double half = buttonDip / 2 * scale, gap = HintGapDip * scale;
        double w = cardPx.Width, h = cardPx.Height;
        double cx = buttonCenterPx.X, cy = buttonCenterPx.Y;
        bool sideDock = edge is DockEdge.Left or DockEdge.Right;
        bool inward = dir == Inward(edge);
        double x, y;

        if (sideDock && !inward)
        {
            // Up/down along a side: inward of the button, vertically centred.
            x = edge == DockEdge.Left ? cx + half + gap : cx - half - gap - w;
            y = cy - h / 2;
        }
        else if (!sideDock && !inward)
        {
            // Left/right along the top or bottom: inward of the button, horizontally centred.
            x = cx - w / 2;
            y = edge == DockEdge.Top ? cy + half + gap : cy - half - gap - h;
        }
        else if (sideDock)
        {
            // Inward swipe on a side: above the button, or below when it doesn't fit above.
            x = cx - w / 2;
            double above = cy - half - gap - h;
            y = above >= work.Top ? above : cy + half + gap;
        }
        else
        {
            // Inward swipe on the top or bottom: left of the button, or right when it doesn't fit left.
            y = cy - h / 2;
            double leftX = cx - half - gap - w;
            x = leftX >= work.Left ? leftX : cx + half + gap;
        }

        x = Math.Clamp(x, work.Left, Math.Max(work.Left, work.Right - w));
        y = Math.Clamp(y, work.Top, Math.Max(work.Top, work.Bottom - h));
        return new Point(Math.Round(x), Math.Round(y));
    }

    /// <summary>The swipe direction that points away from the docked edge, into the screen.</summary>
    public static SwipeDir Inward(DockEdge edge) => edge switch
    {
        DockEdge.Left => SwipeDir.Right,
        DockEdge.Top => SwipeDir.Down,
        DockEdge.Bottom => SwipeDir.Up,
        _ => SwipeDir.Left,
    };

    private static int Clamp(int v, int min, int max) => max < min ? min : Math.Clamp(v, min, max);
}
