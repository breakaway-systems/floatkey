using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace FloatKey;

/// <summary>An action FloatKey can fire. <see cref="Type"/> is "keys", "text", "launch" or "keyboard".</summary>
public sealed class ActionConfig
{
    public string Type { get; set; } = "keys";
    public string? Keys { get; set; }
    public string? Text { get; set; }
    public string? Path { get; set; }
    public string? Args { get; set; }

    /// <summary>Unknown properties from a hand-edited file, kept so a save doesn't drop them.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; set; }

    public static ActionConfig KeyCombo(string keys) => new() { Type = "keys", Keys = keys };

    public string Describe() => (Type ?? "").ToLowerInvariant() switch
    {
        "keys" => Keys ?? "",
        "text" => Text ?? "",
        "launch" => System.IO.Path.GetFileNameWithoutExtension(Path ?? ""),
        "keyboard" => "Show keyboard",
        _ => Type ?? "",
    };

    /// <summary>Longest swipe hint before it is cut with an ellipsis.</summary>
    public const int HintMaxLength = 24;

    /// <summary>
    /// <see cref="Describe"/> on one line, cut to <see cref="HintMaxLength"/> characters with an ellipsis:
    /// the swipe hint's text (key combo, program name, text snippet, "Show keyboard").
    /// </summary>
    public string HintText()
    {
        string s = string.Join(" ", Describe().Split(new[] { '\r', '\n', '\t' }, StringSplitOptions.RemoveEmptyEntries)).Trim();
        if (s.Length == 0) return Type ?? "";
        if (s.Length <= HintMaxLength) return s;
        int cut = HintMaxLength - 1;
        if (char.IsHighSurrogate(s[cut - 1])) cut--; // don't split an emoji
        return s[..cut].TrimEnd() + "\u2026";
    }
}

public sealed class SlotConfig
{
    public string? Label { get; set; }
    public ActionConfig? Action { get; set; }

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; set; }
}

public enum DockEdge { Right, Left, Top, Bottom }

public sealed class PositionConfig
{
    /// <summary>"right" (default), "left", "top" or "bottom".</summary>
    public string Edge { get; set; } = "right";

    /// <summary>
    /// Position of the button centre along its edge, 0-100 of the work area:
    /// top to bottom on the left/right edges, left to right on the top/bottom edges.
    /// </summary>
    public double Percent { get; set; } = 50;

    /// <summary>Older name for <see cref="Percent"/>; read for existing configs, never written.</summary>
    [JsonPropertyName("verticalPercent")]
    public double? LegacyVerticalPercent
    {
        get => null;
        set { if (value.HasValue) Percent = value.Value; }
    }

    [JsonIgnore]
    public DockEdge Dock => (Edge ?? "").Trim().ToLowerInvariant() switch
    {
        "left" => DockEdge.Left,
        "top" => DockEdge.Top,
        "bottom" => DockEdge.Bottom,
        _ => DockEdge.Right,
    };

    [JsonIgnore]
    public bool IsVerticalEdge => Dock is DockEdge.Left or DockEdge.Right;

    public static string EdgeName(DockEdge edge) => edge.ToString().ToLowerInvariant();
}

/// <summary>
/// The three swipes, relative to the button so they follow it to any edge: <see cref="UpOrLeft"/> runs along the
/// edge (up on the left and right edges, left on the top and bottom), <see cref="Inward"/> points into the screen,
/// and <see cref="DownOrRight"/> runs along the edge the other way. The swipe toward the edge is never used.
/// FloatKey 1.0 stored four absolute directions (up, down, left, right); those are still read and converted for
/// the edge the button was on (see <see cref="ResolveLegacy"/>).
/// </summary>
public sealed class SwipesConfig
{
    private ActionConfig? _upOrLeft, _inward, _downOrRight = ActionConfig.KeyCombo("Enter");
    private bool _hasRelative;
    private Dictionary<SwipeDir, ActionConfig?>? _legacy;

    // Nulls are written so a cleared swipe stays cleared (otherwise the default would come back on load).
    [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
    public ActionConfig? UpOrLeft { get => _upOrLeft; set { _upOrLeft = value; _hasRelative = true; } }

    [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
    public ActionConfig? Inward { get => _inward; set { _inward = value; _hasRelative = true; } }

    [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
    public ActionConfig? DownOrRight { get => _downOrRight; set { _downOrRight = value; _hasRelative = true; } }

    // FloatKey 1.0 names: read, never written (null is skipped on write).
    [JsonPropertyName("up")] public ActionConfig? LegacyUp { get => null; set => Legacy(SwipeDir.Up, value); }
    [JsonPropertyName("down")] public ActionConfig? LegacyDown { get => null; set => Legacy(SwipeDir.Down, value); }
    [JsonPropertyName("left")] public ActionConfig? LegacyLeft { get => null; set => Legacy(SwipeDir.Left, value); }
    [JsonPropertyName("right")] public ActionConfig? LegacyRight { get => null; set => Legacy(SwipeDir.Right, value); }

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; set; }

    /// <summary>Set by <see cref="ResolveLegacy"/> when 1.0 directions were converted, so the file can be updated.</summary>
    [JsonIgnore]
    public bool ConvertedFromLegacy { get; private set; }

    private void Legacy(SwipeDir dir, ActionConfig? action) => (_legacy ??= new())[dir] = action;

    /// <summary>
    /// Converts FloatKey 1.0 absolute directions to the three relative swipes for the edge the button is on,
    /// keeping exactly what each swipe did there. Ignored when the file already has the relative names.
    /// A 1.0 direction missing from the file takes its 1.0 default (down = Enter, the rest none).
    /// </summary>
    public void ResolveLegacy(DockEdge edge)
    {
        if (_legacy == null) return;
        var legacy = _legacy;
        _legacy = null;
        if (_hasRelative) return;
        ActionConfig? Old(SwipeDir d) => legacy.TryGetValue(d, out var a) ? a : d == SwipeDir.Down ? ActionConfig.KeyCombo("Enter") : null;
        foreach (var slot in new[] { SwipeSlot.UpOrLeft, SwipeSlot.Inward, SwipeSlot.DownOrRight })
            Set(slot, Old(DirectionFor(slot, edge)));
        ConvertedFromLegacy = true;
    }

    public ActionConfig? Get(SwipeSlot slot) => slot switch
    {
        SwipeSlot.UpOrLeft => UpOrLeft,
        SwipeSlot.Inward => Inward,
        _ => DownOrRight,
    };

    public void Set(SwipeSlot slot, ActionConfig? action)
    {
        switch (slot)
        {
            case SwipeSlot.UpOrLeft: UpOrLeft = action; break;
            case SwipeSlot.Inward: Inward = action; break;
            default: DownOrRight = action; break;
        }
    }

    /// <summary>The action for a swipe in screen direction <paramref name="dir"/> with the button on <paramref name="edge"/>.</summary>
    public ActionConfig? ForDirection(SwipeDir dir, DockEdge edge) => SlotFor(dir, edge) is { } slot ? Get(slot) : null;

    /// <summary>The direction that points into the screen, away from the docked edge.</summary>
    public static SwipeDir InwardFor(DockEdge edge) => edge switch
    {
        DockEdge.Left => SwipeDir.Right,
        DockEdge.Top => SwipeDir.Down,
        DockEdge.Bottom => SwipeDir.Up,
        _ => SwipeDir.Left,
    };

    /// <summary>The swipe direction that points off-screen (toward the edge) and so is never used.</summary>
    public static SwipeDir InactiveFor(DockEdge edge) => edge switch
    {
        DockEdge.Left => SwipeDir.Left,
        DockEdge.Top => SwipeDir.Up,
        DockEdge.Bottom => SwipeDir.Down,
        _ => SwipeDir.Right,
    };

    /// <summary>Which of the three swipes a screen direction is on <paramref name="edge"/>; null for none or off-screen.</summary>
    public static SwipeSlot? SlotFor(SwipeDir dir, DockEdge edge)
    {
        if (dir == SwipeDir.None || dir == InactiveFor(edge)) return null;
        if (dir == InwardFor(edge)) return SwipeSlot.Inward;
        return dir is SwipeDir.Up or SwipeDir.Left ? SwipeSlot.UpOrLeft : SwipeSlot.DownOrRight;
    }

    /// <summary>The screen direction of a swipe with the button on <paramref name="edge"/>.</summary>
    public static SwipeDir DirectionFor(SwipeSlot slot, DockEdge edge)
    {
        bool side = edge is DockEdge.Left or DockEdge.Right;
        return slot switch
        {
            SwipeSlot.Inward => InwardFor(edge),
            SwipeSlot.UpOrLeft => side ? SwipeDir.Up : SwipeDir.Left,
            _ => side ? SwipeDir.Down : SwipeDir.Right,
        };
    }
}

public enum SwipeDir { None, Up, Down, Left, Right }

/// <summary>The three swipes, relative to the docked edge.</summary>
public enum SwipeSlot { UpOrLeft, Inward, DownOrRight }

/// <summary>The "Show the touch keyboard" value FloatKey replaced. <see cref="Previous"/> null means the value was absent.</summary>
public sealed class TouchKeyboardRestore
{
    // Written even when null: null is meaningful (delete the value on restore).
    [JsonIgnore(Condition = JsonIgnoreCondition.Never)] public int? Previous { get; set; }

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; set; }
}

public sealed class AppConfig
{
    /// <summary>
    /// Most menu buttons the menu ring holds. With Arrows, Numbers and Keyboard at one end and Settings at
    /// the other (12 segments of 72 DIP along the ring), the ring radius is about 275 DIP and the menu about
    /// 615 DIP across, which still fits a landscape tablet's work area.
    /// </summary>
    public const int MaxSlots = 8;

    public ActionConfig? Tap { get; set; }
    public SwipesConfig? Swipes { get; set; } = new();
    public List<SlotConfig?>? Slots { get; set; }
    public PositionConfig? Position { get; set; }
    public double ButtonSize { get; set; } = 56;
    public int HoldDelayMs { get; set; } = 350;

    /// <summary>Show the settings gear at the lower end of the half circle.</summary>
    public bool ShowSettingsInMenu { get; set; } = true;

    /// <summary>Holding a swipe past the threshold repeats a keys action at the keyboard repeat rate. Missing means true.</summary>
    public bool SwipeRepeat { get; set; } = true;

    /// <summary>
    /// Present only while FloatKey has set "Show the touch keyboard" to Never: what was there before,
    /// so turning the setting off (or uninstalling) can put it back.
    /// </summary>
    public TouchKeyboardRestore? TouchKeyboardRestore { get; set; }

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; set; }

    public static AppConfig CreateDefault() => new()
    {
        Tap = ActionConfig.KeyCombo("Win+Tab"),
        Slots = new List<SlotConfig?>
        {
            new() { Label = "Copy", Action = ActionConfig.KeyCombo("Ctrl+C") },
            new() { Label = "Paste", Action = ActionConfig.KeyCombo("Ctrl+V") },
            new() { Label = "Undo", Action = ActionConfig.KeyCombo("Ctrl+Z") },
            new() { Label = "Esc", Action = ActionConfig.KeyCombo("Escape") },
            new() { Label = "Snip", Action = ActionConfig.KeyCombo("Win+Shift+S") },
        },
        Position = new PositionConfig(),
        ButtonSize = 56,
        HoldDelayMs = 350,
    };

    /// <summary>Repairs missing or out-of-range values in place so the rest of the app can trust them.</summary>
    public void Normalize()
    {
        var defaults = CreateDefault();
        Tap ??= defaults.Tap;
        var source = Slots ?? defaults.Slots ?? new List<SlotConfig?>();
        var cleaned = new List<SlotConfig?>();
        foreach (var s in source)
        {
            if (s?.Action == null) continue;
            if (string.IsNullOrWhiteSpace(s.Label)) s.Label = s.Action.Describe();
            cleaned.Add(s);
            if (cleaned.Count == MaxSlots) break;
        }
        Slots = cleaned;

        Position ??= new PositionConfig();
        Position.Edge = PositionConfig.EdgeName(Position.Dock);
        if (double.IsNaN(Position.Percent) || double.IsInfinity(Position.Percent))
            Position.Percent = 50;
        Position.Percent = Math.Clamp(Position.Percent, 0, 100);

        Swipes ??= new SwipesConfig();
        Swipes.ResolveLegacy(Position.Dock);

        if (double.IsNaN(ButtonSize) || double.IsInfinity(ButtonSize)) ButtonSize = 56;
        ButtonSize = Math.Clamp(ButtonSize, 56, 160);
        HoldDelayMs = Math.Clamp(HoldDelayMs, 150, 3000);
    }
}

internal static class ConfigStore
{
    /// <summary>Environment variable that points FloatKey at another config folder (for testing side by side).</summary>
    public const string DirectoryOverrideVariable = "FLOATKEY_CONFIG_DIR";

    public static string Directory { get; } = ResolveDirectory();

    /// <summary>Single-instance name. One instance per config folder; the default keeps the original name.</summary>
    public static string InstanceName { get; } = ResolveInstanceName();

    private static string ResolveDirectory()
    {
        string? overrideDir = Environment.GetEnvironmentVariable(DirectoryOverrideVariable);
        if (!string.IsNullOrWhiteSpace(overrideDir))
        {
            try { return System.IO.Path.GetFullPath(Environment.ExpandEnvironmentVariables(overrideDir.Trim())); }
            catch (Exception) { /* fall through to the default */ }
        }
        return System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "FloatKey");
    }

    private static string ResolveInstanceName()
    {
        const string baseName = @"Local\BreakawaySystems.FloatKey";
        string defaultDir = System.IO.Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "FloatKey");
        if (string.Equals(Directory.TrimEnd('\\'), defaultDir.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
            return baseName;
        byte[] hash = System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes(Directory.ToUpperInvariant()));
        return baseName + "." + Convert.ToHexString(hash, 0, 6);
    }

    public static string FilePath { get; } = System.IO.Path.Combine(Directory, "config.json");

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        NumberHandling = JsonNumberHandling.AllowReadingFromString,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = true,
        // Keep "+" in key combos readable instead of \u002B.
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>
    /// Loads the config. Never throws. When the file is missing it is created with defaults.
    /// When it is unreadable, defaults are returned with an error message and <c>writable</c> = false
    /// so the user's broken file is not overwritten.
    /// </summary>
    public static AppConfig Load(out string? error, out bool writable)
    {
        error = null;
        writable = true;
        try
        {
            if (!File.Exists(FilePath))
            {
                var fresh = AppConfig.CreateDefault();
                if (!Save(fresh)) error = "Could not write default config to " + FilePath;
                return fresh;
            }

            string json = ReadConfigText();
            var cfg = JsonSerializer.Deserialize<AppConfig>(json, Options) ?? throw new JsonException("Config is empty.");
            cfg.Normalize();
            // A FloatKey 1.0 file names swipes by screen direction. They were converted for the edge the button is on;
            // write the converted swipes back now, so moving the button later can't change what they do.
            if (cfg.Swipes is { ConvertedFromLegacy: true } swipes) PatchKey("swipes", JsonSerializer.SerializeToNode(swipes, Options));
            return cfg;
        }
        catch (Exception ex)
        {
            writable = false;
            error = "Config error, using defaults: " + ex.Message;
            var cfg = AppConfig.CreateDefault();
            cfg.Normalize();
            return cfg;
        }
    }

    /// <summary>
    /// Writes only <c>position</c> into the file on disk, leaving every other field (including edits
    /// made by hand since FloatKey last read it) untouched. Creates the file if it is missing.
    /// Returns false and writes nothing if the existing file can't be parsed.
    /// </summary>
    public static bool SavePosition(PositionConfig position)
    {
        if (!File.Exists(FilePath))
        {
            var fresh = AppConfig.CreateDefault();
            fresh.Position = new PositionConfig { Edge = position.Edge, Percent = position.Percent };
            return Save(fresh);
        }
        return PatchKey("position", JsonSerializer.SerializeToNode(position, Options));
    }

    /// <summary>
    /// Replaces one top-level key in the file on disk, leaving every other field untouched.
    /// Returns false and writes nothing if the file is missing or can't be parsed.
    /// </summary>
    private static bool PatchKey(string name, JsonNode? value)
    {
        try
        {
            if (!File.Exists(FilePath)) return false;
            var root = JsonNode.Parse(ReadConfigText(),
                new JsonNodeOptions { PropertyNameCaseInsensitive = true },
                new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true })
                as JsonObject;
            if (root == null) return false;

            // Replace an existing key whatever its casing, so we don't end up with two.
            foreach (var key in root.Select(p => p.Key).ToList())
                if (string.Equals(key, name, StringComparison.OrdinalIgnoreCase)) root.Remove(key);
            root[name] = value;

            return WriteAtomic(root.ToJsonString(Options));
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>A real config is a few kilobytes. Refuse anything huge instead of loading it into memory.</summary>
    private const long MaxConfigBytes = 1024 * 1024;

    private static string ReadConfigText()
    {
        if (new FileInfo(FilePath).Length > MaxConfigBytes)
            throw new InvalidDataException("config.json is larger than 1 MB.");
        return File.ReadAllText(FilePath);
    }

    private static bool WriteAtomic(string json)
    {
        try
        {
            System.IO.Directory.CreateDirectory(Directory);
            string tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, json);
            File.Move(tmp, FilePath, overwrite: true);
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>Deep copy through JSON, so an editor can change it freely.</summary>
    public static AppConfig Clone(AppConfig cfg)
    {
        var copy = JsonSerializer.Deserialize<AppConfig>(JsonSerializer.Serialize(cfg, Options), Options)
                   ?? AppConfig.CreateDefault();
        copy.Normalize();
        return copy;
    }

    /// <summary>Full write of the whole config (first run and the settings window's Save).</summary>
    public static bool Save(AppConfig cfg)
    {
        try { return WriteAtomic(JsonSerializer.Serialize(cfg, Options)); }
        catch (Exception) { return false; }
    }
}
