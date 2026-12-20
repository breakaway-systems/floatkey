using System;
using System.Collections.Generic;
using System.Linq;

namespace FloatKey.Settings;

/// <summary>One choice in the key picker. <see cref="Token"/> is the name written to the config ("" = none).</summary>
internal sealed record KeyChoice(string Token, string Display)
{
    public override string ToString() => Display;
}

/// <summary>The keys offered by the touch combo builder, and conversion to and from combo strings.</summary>
internal static class KeyCatalog
{
    public static KeyChoice None { get; } = new("", "None (modifiers only)");

    public static IReadOnlyList<KeyChoice> All { get; } = Build();

    private static IReadOnlyList<KeyChoice> Build()
    {
        var list = new List<KeyChoice> { None };
        void Add(string token, string? display = null) => list.Add(new KeyChoice(token, display ?? token));

        Add("Space"); Add("Enter"); Add("Escape", "Esc"); Add("Tab"); Add("Backspace");
        for (char c = 'A'; c <= 'Z'; c++) Add(c.ToString());
        for (char c = '0'; c <= '9'; c++) Add(c.ToString());
        for (int i = 1; i <= 24; i++) Add("F" + i);
        Add("Up", "Arrow up"); Add("Down", "Arrow down"); Add("Left", "Arrow left"); Add("Right", "Arrow right");
        Add("Home"); Add("End"); Add("PageUp", "Page up"); Add("PageDown", "Page down");
        Add("Insert"); Add("Delete");
        Add("PrintScreen", "Print screen"); Add("Pause"); Add("CapsLock", "Caps lock");
        Add("NumLock", "Num lock"); Add("ScrollLock", "Scroll lock"); Add("Apps", "Menu key");
        Add("VolumeUp", "Volume up"); Add("VolumeDown", "Volume down"); Add("VolumeMute", "Volume mute");
        Add("MediaPlayPause", "Media play/pause"); Add("MediaNext", "Media next"); Add("MediaPrev", "Media previous");
        Add("MediaStop", "Media stop");
        Add("BrowserBack", "Browser back"); Add("BrowserForward", "Browser forward");
        Add("BrowserRefresh", "Browser refresh"); Add("BrowserSearch", "Browser search"); Add("BrowserHome", "Browser home");
        Add("Semicolon", "; (semicolon)"); Add("Equals", "= (equals)"); Add("Comma", ", (comma)");
        Add("Minus", "- (minus)"); Add("Period", ". (period)"); Add("Slash", "/ (slash)");
        Add("Backtick", "` (backtick)"); Add("LBracket", "[ (left bracket)"); Add("Backslash", "\\ (backslash)");
        Add("RBracket", "] (right bracket)"); Add("Quote", "' (quote)");
        for (int i = 0; i <= 9; i++) Add("Numpad" + i, "Numpad " + i);
        Add("Multiply", "Numpad *"); Add("Add", "Numpad +"); Add("Subtract", "Numpad -");
        Add("Decimal", "Numpad ."); Add("Divide", "Numpad /");
        return list;
    }

    /// <summary>Builds "Ctrl+Shift+Alt+Win+Key"; the key may be empty for modifier-only combos.</summary>
    public static string Compose(bool ctrl, bool shift, bool alt, bool win, string? keyToken)
    {
        var parts = new List<string>();
        if (ctrl) parts.Add("Ctrl");
        if (shift) parts.Add("Shift");
        if (alt) parts.Add("Alt");
        if (win) parts.Add("Win");
        if (!string.IsNullOrEmpty(keyToken)) parts.Add(keyToken);
        return string.Join("+", parts);
    }

    /// <summary>
    /// Splits a combo into the builder's chips and one picker key. Returns false when the combo uses
    /// something the builder can't show (right-hand modifiers, two keys, a key not in the list).
    /// </summary>
    public static bool TryDecompose(string? combo, out bool ctrl, out bool shift, out bool alt, out bool win,
                                    out KeyChoice key)
    {
        ctrl = shift = alt = win = false;
        key = None;
        if (string.IsNullOrWhiteSpace(combo)) return true;

        List<ushort> mods, keys;
        try { (mods, keys) = InputSender.Parse(combo); }
        catch (FormatException) { return false; }

        foreach (var m in mods)
        {
            switch (m)
            {
                case InputSender.VkCtrl: ctrl = true; break;
                case InputSender.VkShift: shift = true; break;
                case InputSender.VkAlt: alt = true; break;
                case InputSender.VkWin: win = true; break;
                default: return false;
            }
        }

        if (keys.Count > 1) return false;
        if (keys.Count == 1)
        {
            ushort vk = keys[0];
            var match = All.FirstOrDefault(k => k.Token.Length > 0 &&
                                                InputSender.TryGetKeyVk(k.Token, out var kv) && kv == vk);
            if (match == null) return false;
            key = match;
        }
        return true;
    }
}
