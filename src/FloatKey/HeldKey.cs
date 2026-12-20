using System;
using System.Collections.Generic;

namespace FloatKey;

/// <summary>One key on the number pad: what it shows and the key combo it sends.</summary>
internal sealed record NumPadKey(string Id, string Label, string Combo, string Name);

/// <summary>The number pad's keys, in reading order (three columns), then Enter.</summary>
internal static class NumPadKeys
{
    /// <summary>
    /// 7 8 9 / 4 5 6 / 1 2 3 / . 0 Backspace. Digits are the main-row digit keys and "." is the period key,
    /// so they type the same whether Num Lock is on or off.
    /// </summary>
    public static IReadOnlyList<NumPadKey> Grid { get; } = new[]
    {
        Digit('7'), Digit('8'), Digit('9'),
        Digit('4'), Digit('5'), Digit('6'),
        Digit('1'), Digit('2'), Digit('3'),
        new NumPadKey(".", ".", "Period", "Decimal point"),
        Digit('0'),
        new NumPadKey("back", "", "Backspace", "Backspace"),
    };

    public static NumPadKey Enter { get; } = new("enter", "Enter", "Enter", "Enter");

    private static NumPadKey Digit(char c) => new(c.ToString(), c.ToString(), c.ToString(), c.ToString());
}

/// <summary>
/// A key held down on a pad: sent once on press, then again at the keyboard repeat delay and rate while the
/// press lasts. Window-free so every way of stopping can be checked: the window calls <see cref="Tick"/> from
/// its timer with whether the press is still down, and <see cref="Stop"/> on release, capture loss, close,
/// reload and exit.
/// </summary>
internal sealed class HeldKey
{
    private readonly Func<ActionConfig?, bool> _fire;

    public HeldKey(Func<ActionConfig?, bool> fire) => _fire = fire;

    /// <summary>The combo being held, or null.</summary>
    public string? Held { get; private set; }

    /// <summary>The held key has repeated at least once.</summary>
    public bool Repeated { get; private set; }

    /// <summary>Sends <paramref name="combo"/> now. Returns the delay before the first repeat (ms), or -1 if sending failed.</summary>
    public int Press(string combo)
    {
        Held = combo;
        Repeated = false;
        if (!_fire(ActionConfig.KeyCombo(combo))) { Stop(); return -1; }
        return KeyRepeat.SystemDelayMs;
    }

    /// <summary>
    /// A repeat is due. Sends the held key again if the press is still down and returns the interval to the next
    /// repeat (ms); otherwise stops and returns -1 without sending anything.
    /// </summary>
    public int Tick(bool stillDown)
    {
        if (Held == null || !stillDown) { Stop(); return -1; }
        Repeated = true;
        if (!_fire(ActionConfig.KeyCombo(Held))) { Stop(); return -1; }
        return KeyRepeat.SystemIntervalMs;
    }

    public void Stop()
    {
        Held = null;
        Repeated = false;
    }
}
