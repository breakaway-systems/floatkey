using System;
using System.Windows;
using System.Windows.Media.Animation;

namespace FloatKey;

/// <summary>CSS-style cubic-bezier easing, so motion tokens such as "ease" map exactly.</summary>
public sealed class CubicBezierEase : EasingFunctionBase
{
    public double X1 { get; set; } = 0.25;
    public double Y1 { get; set; } = 0.1;
    public double X2 { get; set; } = 0.25;
    public double Y2 { get; set; } = 1.0;

    public CubicBezierEase() => EasingMode = EasingMode.EaseIn; // EaseIn = apply the curve as written

    protected override double EaseInCore(double t)
    {
        if (t <= 0) return 0;
        if (t >= 1) return 1;
        // Solve x(s) = t for s with Newton-Raphson, falling back to bisection.
        double s = t;
        for (int i = 0; i < 8; i++)
        {
            double x = Bezier(s, X1, X2) - t;
            if (Math.Abs(x) < 1e-6) return Bezier(s, Y1, Y2);
            double dx = Derivative(s, X1, X2);
            if (Math.Abs(dx) < 1e-6) break;
            s -= x / dx;
        }
        double lo = 0, hi = 1;
        s = t;
        for (int i = 0; i < 30; i++)
        {
            double x = Bezier(s, X1, X2);
            if (Math.Abs(x - t) < 1e-6) break;
            if (x < t) lo = s; else hi = s;
            s = (lo + hi) / 2;
        }
        return Bezier(s, Y1, Y2);
    }

    private static double Bezier(double s, double p1, double p2) =>
        3 * p1 * s * (1 - s) * (1 - s) + 3 * p2 * s * s * (1 - s) + s * s * s;

    private static double Derivative(double s, double p1, double p2) =>
        3 * p1 * (1 - s) * (1 - s) + 6 * (p2 - p1) * s * (1 - s) + 3 * (1 - p2) * s * s;

    protected override Freezable CreateInstanceCore() => new CubicBezierEase();
}
