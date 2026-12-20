using System;
using System.Windows;
using static FloatKey.NativeMethods;

namespace FloatKey;

/// <summary>
/// Where the arrow pad, the number pad and the swipe hint go, in screen pixels. Pure arithmetic so it can be checked for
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

    // ---- number pad (DIP)

    /// <summary>Width of the number pad card.</summary>
    public const double NumPadWidthDip = 220;
    /// <summary>
    /// Height of the number pad card: 1 border, 4 top padding, 44 header, 8, four rows of 52-DIP keys with 8
    /// between, 8, the 52-DIP Enter key, 12 bottom padding, 1 border.
    /// </summary>
    public const double NumPadHeightDip = 1 + 4 + 44 + 8 + 4 * 52 + 3 * 8 + 8 + 52 + 12 + 1;
    /// <summary>Transparent margin around the card for its shadow (shadow-3).</summary>
    public const double NumPadShadowDip = 48;
    /// <summary>
    /// Gap between the button's face (its configured size) and the card: the card sits 12 DIP outside the
    /// button window, which is 6 DIP larger than the face on every side.
    /// </summary>
    public const double NumPadButtonGapDip = 18;

    /// <summary>
    /// The number pad card's bounds in pixels: beside the button on the inward side, centred on the button along
    /// the edge, <see cref="NumPadButtonGapDip"/> from its face, then clamped inside the work area.
    /// </summary>
    public static RECT PlaceNumPad(Point buttonCenterPx, double buttonDip, DockEdge edge, RECT work, double scale)
    {
        double w = NumPadWidthDip * scale, h = NumPadHeightDip * scale;
        double near = (buttonDip / 2 + NumPadButtonGapDip) * scale; // button centre to the card's near side
        double cx = buttonCenterPx.X, cy = buttonCenterPx.Y;
        double left = edge switch
        {
            DockEdge.Left => cx + near,
            DockEdge.Right => cx - near - w,
            _ => cx - w / 2,
        };
        double top = edge switch
        {
            DockEdge.Top => cy + near,
            DockEdge.Bottom => cy - near - h,
            _ => cy - h / 2,
        };
        return ClampCard(left, top, w, h, work);
    }

    /// <summary>A card of <paramref name="w"/> x <paramref name="h"/> pixels at (left, top), moved inside the work area.</summary>
    public static RECT ClampCard(double left, double top, double w, double h, RECT work)
    {
        int iw = (int)Math.Ceiling(w), ih = (int)Math.Ceiling(h);
        int l = Clamp((int)Math.Round(left), work.Left, work.Right - iw);
        int t = Clamp((int)Math.Round(top), work.Top, work.Bottom - ih);
        return new RECT { Left = l, Top = t, Right = l + iw, Bottom = t + ih };
    }

    /// <summary>The number pad window around a card: the card plus the transparent shadow margin on every side.</summary>
    public static RECT NumPadWindowFor(RECT cardPx, double scale)
    {
        int m = (int)Math.Ceiling(NumPadShadowDip * scale);
        return new RECT { Left = cardPx.Left - m, Top = cardPx.Top - m, Right = cardPx.Right + m, Bottom = cardPx.Bottom + m };
    }

    /// <summary>True when two screen rectangles overlap.</summary>
    public static bool Overlaps(RECT a, RECT b) =>
        a.Left < b.Right && b.Left < a.Right && a.Top < b.Bottom && b.Top < a.Bottom;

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
    public static SwipeDir Inward(DockEdge edge) => SwipesConfig.InwardFor(edge);

    private static int Clamp(int v, int min, int max) => max < min ? min : Math.Clamp(v, min, max);
}
