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

/// <summary>Swipe actions by absolute direction. The direction that points off-screen for the docked edge is inactive.</summary>
public sealed class SwipesConfig
{
    // Nulls are written so a cleared swipe stays cleared (otherwise the default would come back on load).
    [JsonIgnore(Condition = JsonIgnoreCondition.Never)] public ActionConfig? Up { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.Never)] public ActionConfig? Down { get; set; } = ActionConfig.KeyCombo("Enter");
    [JsonIgnore(Condition = JsonIgnoreCondition.Never)] public ActionConfig? Left { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.Never)] public ActionConfig? Right { get; set; }

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; set; }

    /// <summary>The swipe direction that points off-screen (toward the edge) and so can't be used.</summary>
    public static SwipeDir InactiveFor(DockEdge edge) => edge switch
    {
        DockEdge.Left => SwipeDir.Left,
        DockEdge.Top => SwipeDir.Up,
        DockEdge.Bottom => SwipeDir.Down,
        _ => SwipeDir.Right,
    };

    public ActionConfig? Get(SwipeDir dir) => dir switch
    {
        SwipeDir.Up => Up,
        SwipeDir.Down => Down,
        SwipeDir.Left => Left,
        SwipeDir.Right => Right,
        _ => null,
    };

    public void Set(SwipeDir dir, ActionConfig? action)
    {
        switch (dir)
        {
            case SwipeDir.Up: Up = action; break;
            case SwipeDir.Down: Down = action; break;
            case SwipeDir.Left: Left = action; break;
            case SwipeDir.Right: Right = action; break;
        }
    }
}

public enum SwipeDir { None, Up, Down, Left, Right }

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
    /// Most menu buttons the half circle holds. With 64 px slots plus the arrow button and the settings
    /// gear at the two ends (10 positions), the arc radius is about 213 DIP and the menu about 530 DIP
    /// across, which still fits a landscape tablet's work area.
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

        Swipes ??= new SwipesConfig();

        Position ??= new PositionConfig();
        Position.Edge = PositionConfig.EdgeName(Position.Dock);
        if (double.IsNaN(Position.Percent) || double.IsInfinity(Position.Percent))
            Position.Percent = 50;
        Position.Percent = Math.Clamp(Position.Percent, 0, 100);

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
        try
        {
            if (!File.Exists(FilePath))
            {
                var fresh = AppConfig.CreateDefault();
                fresh.Position = new PositionConfig { Edge = position.Edge, Percent = position.Percent };
                return Save(fresh);
            }

            var root = JsonNode.Parse(ReadConfigText(),
                new JsonNodeOptions { PropertyNameCaseInsensitive = true },
                new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true })
                as JsonObject;
            if (root == null) return false;

            // Replace an existing "position" key whatever its casing, so we don't end up with two.
            foreach (var key in root.Select(p => p.Key).ToList())
                if (string.Equals(key, "position", StringComparison.OrdinalIgnoreCase)) root.Remove(key);
            root["position"] = JsonSerializer.SerializeToNode(position, Options);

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
