using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using static FloatKey.NativeMethods;

namespace FloatKey;

/// <summary>Parses key combos such as "Ctrl+Shift+Esc" and injects them with SendInput.</summary>
internal static class InputSender
{
    private static readonly Dictionary<string, ushort> Modifiers = new(StringComparer.OrdinalIgnoreCase)
    {
        ["ctrl"] = 0xA2, ["control"] = 0xA2, ["lctrl"] = 0xA2, ["rctrl"] = 0xA3,
        ["shift"] = 0xA0, ["lshift"] = 0xA0, ["rshift"] = 0xA1,
        ["alt"] = 0xA4, ["lalt"] = 0xA4, ["ralt"] = 0xA5, ["altgr"] = 0xA5,
        ["win"] = 0x5B, ["windows"] = 0x5B, ["meta"] = 0x5B, ["super"] = 0x5B, ["lwin"] = 0x5B, ["rwin"] = 0x5C,
    };

    private static readonly Dictionary<string, ushort> Keys = BuildKeyMap();

    // Keys that need KEYEVENTF_EXTENDEDKEY so they are not interpreted as their numpad twins etc.
    private static readonly HashSet<ushort> Extended = new()
    {
        0xA3, 0xA5,             // RCtrl, RAlt
        0x5B, 0x5C, 0x5D,       // LWin, RWin, Apps
        0x21, 0x22, 0x23, 0x24, // PgUp, PgDn, End, Home
        0x25, 0x26, 0x27, 0x28, // arrows
        0x2D, 0x2E,             // Insert, Delete
        0x2C, 0x03,             // PrintScreen, Break
        0x6F, 0x90,             // Numpad divide, NumLock
        0xA6, 0xA7, 0xA8, 0xA9, 0xAA, 0xAB, 0xAC, // browser keys
        0xAD, 0xAE, 0xAF,       // volume
        0xB0, 0xB1, 0xB2, 0xB3, // media
        0xB4, 0xB5, 0xB6, 0xB7, // launch keys
    };

    private static Dictionary<string, ushort> BuildKeyMap()
    {
        var m = new Dictionary<string, ushort>(StringComparer.OrdinalIgnoreCase);
        for (char c = 'A'; c <= 'Z'; c++) m[c.ToString()] = c;
        for (char c = '0'; c <= '9'; c++) m[c.ToString()] = c;
        for (int i = 1; i <= 24; i++) m["F" + i] = (ushort)(0x70 + i - 1);
        for (int i = 0; i <= 9; i++) m["Num" + i] = m["Numpad" + i] = (ushort)(0x60 + i);

        void Add(ushort vk, params string[] names) { foreach (var n in names) m[n] = vk; }
        Add(0x1B, "Esc", "Escape");
        Add(0x0D, "Enter", "Return");
        Add(0x09, "Tab");
        Add(0x20, "Space", "Spacebar");
        Add(0x08, "Backspace", "Back", "Bksp");
        Add(0x2E, "Delete", "Del");
        Add(0x2D, "Insert", "Ins");
        Add(0x24, "Home");
        Add(0x23, "End");
        Add(0x21, "PageUp", "PgUp", "Prior");
        Add(0x22, "PageDown", "PgDn", "Next");
        Add(0x26, "Up", "ArrowUp");
        Add(0x28, "Down", "ArrowDown");
        Add(0x25, "Left", "ArrowLeft");
        Add(0x27, "Right", "ArrowRight");
        Add(0x2C, "PrintScreen", "PrtSc", "PrtScn", "Snapshot");
        Add(0x13, "Pause");
        Add(0x03, "Break", "Cancel");
        Add(0x14, "CapsLock", "Caps");
        Add(0x90, "NumLock");
        Add(0x91, "ScrollLock");
        Add(0x5D, "Apps", "Menu", "ContextMenu");
        Add(0x6A, "Multiply", "NumMultiply");
        Add(0x6B, "Add", "NumAdd");
        Add(0x6D, "Subtract", "NumSubtract");
        Add(0x6E, "Decimal", "NumDecimal");
        Add(0x6F, "Divide", "NumDivide");
        Add(0xBA, ";", "Semicolon");
        Add(0xBB, "=", "Equals", "Plus");
        Add(0xBC, ",", "Comma");
        Add(0xBD, "-", "Minus");
        Add(0xBE, ".", "Period");
        Add(0xBF, "/", "Slash");
        Add(0xC0, "`", "Backtick", "Grave");
        Add(0xDB, "[", "LBracket");
        Add(0xDC, "\\", "Backslash");
        Add(0xDD, "]", "RBracket");
        Add(0xDE, "'", "Quote", "Apostrophe");
        Add(0xA6, "BrowserBack");
        Add(0xA7, "BrowserForward");
        Add(0xA8, "BrowserRefresh");
        Add(0xAA, "BrowserSearch");
        Add(0xAC, "BrowserHome");
        Add(0xAD, "VolumeMute", "Mute");
        Add(0xAE, "VolumeDown");
        Add(0xAF, "VolumeUp");
        Add(0xB0, "MediaNext", "NextTrack");
        Add(0xB1, "MediaPrev", "MediaPrevious", "PrevTrack");
        Add(0xB2, "MediaStop");
        Add(0xB3, "MediaPlayPause", "PlayPause");
        return m;
    }

    // Virtual-key codes the combo builder maps to its Ctrl / Shift / Alt / Win chips.
    public const ushort VkCtrl = 0xA2, VkShift = 0xA0, VkAlt = 0xA4, VkWin = 0x5B;

    /// <summary>Looks up a non-modifier key name.</summary>
    public static bool TryGetKeyVk(string token, out ushort vk) => Keys.TryGetValue(token, out vk);

    /// <summary>
    /// Parses a combo into modifiers and keys. Throws <see cref="FormatException"/> on unknown names.
    /// Modifier-only combos such as "Ctrl+Win" are valid and return an empty key list.
    /// </summary>
    public static (List<ushort> mods, List<ushort> keys) Parse(string combo)
    {
        if (string.IsNullOrWhiteSpace(combo)) throw new FormatException("Empty key combo.");

        var tokens = new List<string>();
        string s = combo.Trim();
        // A trailing "+" after a separator means the plus key itself, e.g. "Ctrl++".
        if (s.EndsWith("++", StringComparison.Ordinal)) { s = s[..^2]; tokens.Add("Plus"); }
        else if (s == "+") { s = ""; tokens.Add("Plus"); }
        var parts = s.Length == 0 ? Array.Empty<string>() : s.Split('+');
        tokens.InsertRange(0, parts);

        var mods = new List<ushort>();
        var keys = new List<ushort>();
        foreach (var raw in tokens)
        {
            var t = raw.Trim();
            if (t.Length == 0) throw new FormatException($"Malformed key combo \"{combo}\".");
            if (Modifiers.TryGetValue(t, out var mvk)) { if (!mods.Contains(mvk)) mods.Add(mvk); }
            else if (Keys.TryGetValue(t, out var kvk)) keys.Add(kvk);
            else throw new FormatException($"Unknown key \"{t}\" in \"{combo}\".");
        }
        return (mods, keys);
    }

    public static void SendCombo(string combo)
    {
        var (mods, keys) = Parse(combo);
        var inputs = new List<INPUT>();
        foreach (var vk in mods) inputs.Add(Key(vk, up: false));
        foreach (var vk in keys) inputs.Add(Key(vk, up: false));
        for (int i = keys.Count - 1; i >= 0; i--) inputs.Add(Key(keys[i], up: true));
        for (int i = mods.Count - 1; i >= 0; i--) inputs.Add(Key(mods[i], up: true));
        Send(inputs);
    }

    public static void SendText(string text)
    {
        if (string.IsNullOrEmpty(text)) return;
        var inputs = new List<INPUT>();
        string normalized = text.Replace("\r\n", "\n");
        foreach (char c in normalized)
        {
            if (c == '\n')
            {
                inputs.Add(Key(0x0D, false));
                inputs.Add(Key(0x0D, true));
                continue;
            }
            // Surrogate pairs are sent as two consecutive UTF-16 units, which Windows recombines.
            inputs.Add(Unicode(c, false));
            inputs.Add(Unicode(c, true));
        }
        Send(inputs);
    }

    private static INPUT Key(ushort vk, bool up)
    {
        uint flags = up ? KEYEVENTF_KEYUP : 0;
        if (Extended.Contains(vk)) flags |= KEYEVENTF_EXTENDEDKEY;
        return new INPUT
        {
            type = INPUT_KEYBOARD,
            U = new InputUnion
            {
                ki = new KEYBDINPUT
                {
                    wVk = vk,
                    wScan = (ushort)MapVirtualKey(vk, MAPVK_VK_TO_VSC),
                    dwFlags = flags,
                }
            }
        };
    }

    private static INPUT Unicode(char c, bool up) => new()
    {
        type = INPUT_KEYBOARD,
        U = new InputUnion
        {
            ki = new KEYBDINPUT
            {
                wVk = 0,
                wScan = c,
                dwFlags = KEYEVENTF_UNICODE | (up ? KEYEVENTF_KEYUP : 0),
            }
        }
    };

    private static void Send(List<INPUT> inputs)
    {
        if (inputs.Count == 0) return;
        var arr = inputs.ToArray();
        uint sent = SendInput((uint)arr.Length, arr, Marshal.SizeOf<INPUT>());
        if (sent != arr.Length)
            throw new InvalidOperationException(
                $"SendInput injected {sent}/{arr.Length} events (error {Marshal.GetLastWin32Error()}). " +
                "The target window may be running elevated.");
    }
}
