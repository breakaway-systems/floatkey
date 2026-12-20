using System;

namespace FloatKey;

/// <summary>
/// The user's keyboard repeat delay and rate (Control Panel > Keyboard), in milliseconds,
/// so holding a swipe repeats like holding a key on their hardware keyboard.
/// </summary>
internal static class KeyRepeat
{
    /// <summary>
    /// SystemParameters.KeyboardDelay is 0-3: 0 is about 250 ms and 3 about 1 second, in equal steps.
    /// </summary>
    public static int DelayMs(int keyboardDelay) => (Math.Clamp(keyboardDelay, 0, 3) + 1) * 250;

    /// <summary>
    /// SystemParameters.KeyboardSpeed is 0-31: 0 is about 2.5 repeats a second and 31 about 30, linear between.
    /// Returns the interval between repeats (about 400 ms down to 33 ms).
    /// </summary>
    public static int IntervalMs(int keyboardSpeed)
    {
        double perSecond = 2.5 + Math.Clamp(keyboardSpeed, 0, 31) * (30.0 - 2.5) / 31.0;
        return (int)Math.Round(1000.0 / perSecond);
    }

    /// <summary>The current system delay before the first repeat.</summary>
    public static int SystemDelayMs => DelayMs(System.Windows.SystemParameters.KeyboardDelay);

    /// <summary>The current system interval between repeats.</summary>
    public static int SystemIntervalMs => IntervalMs(System.Windows.SystemParameters.KeyboardSpeed);
}
