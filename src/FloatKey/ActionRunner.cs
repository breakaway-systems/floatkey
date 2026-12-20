using System;
using System.Diagnostics;
using System.IO;

namespace FloatKey;

internal static class ActionRunner
{
    private const int MaxTextLength = 10_000;

    /// <summary>True for actions that repeat while a swipe is held: key combos only.</summary>
    public static bool Repeats(ActionConfig? action) =>
        action != null && string.Equals((action.Type ?? "").Trim(), "keys", StringComparison.OrdinalIgnoreCase);

    /// <summary>Executes an action. Returns an error message, or null on success.</summary>
    public static string? Run(ActionConfig? action)
    {
        if (action == null) return null;
        try
        {
            switch ((action.Type ?? "").Trim().ToLowerInvariant())
            {
                case "keys":
                    InputSender.SendCombo(action.Keys ?? "");
                    return null;
                case "text":
                    // A text action is a snippet, not a document. Refuse to flood the focused app with input.
                    if ((action.Text?.Length ?? 0) > MaxTextLength)
                        return $"Text action is longer than {MaxTextLength} characters.";
                    InputSender.SendText(action.Text ?? "");
                    return null;
                case "launch":
                    Launch(action.Path, action.Args);
                    return null;
                case "keyboard":
                    TouchKeyboard.Toggle();
                    return null;
                default:
                    return $"Unknown action type \"{action.Type}\" (use keys, text, launch or keyboard).";
            }
        }
        catch (Exception ex)
        {
            return ex.Message;
        }
    }

    private static void Launch(string? path, string? args)
    {
        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("Launch action has no path.");
        var psi = new ProcessStartInfo
        {
            FileName = Environment.ExpandEnvironmentVariables(path.Trim()),
            Arguments = string.IsNullOrWhiteSpace(args) ? "" : Environment.ExpandEnvironmentVariables(args),
            UseShellExecute = true,
        };
        string? dir = null;
        try { dir = Path.GetDirectoryName(psi.FileName); } catch (ArgumentException) { }
        if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir)) psi.WorkingDirectory = dir;
        using var _ = Process.Start(psi);
    }
}
