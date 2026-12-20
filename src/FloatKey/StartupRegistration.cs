using System;
using System.IO;
using Microsoft.Win32;

namespace FloatKey;

/// <summary>
/// "Launch on startup" through the per-user Run key. The registry is the source of truth;
/// nothing about it is stored in config.json.
/// </summary>
internal static class StartupRegistration
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "FloatKey";

    public enum State { Off, OnThisExe, OnOtherExe }

    /// <summary>Full path of the exe that is running now.</summary>
    public static string CurrentExePath =>
        Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "FloatKey.exe");

    /// <summary>Reads the Run value. <paramref name="registeredPath"/> is the exe it points at, if any.</summary>
    public static State Read(out string? registeredPath)
    {
        registeredPath = null;
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: false);
            if (key?.GetValue(ValueName) is not string data || string.IsNullOrWhiteSpace(data)) return State.Off;
            registeredPath = ExtractExePath(data);
            return PathsEqual(registeredPath, CurrentExePath) ? State.OnThisExe : State.OnOtherExe;
        }
        catch (Exception)
        {
            return State.Off;
        }
    }

    /// <summary>Turns startup on (pointing at this exe) or off. Returns an error message or null.</summary>
    public static string? Apply(bool enabled)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKeyPath, writable: true);
            if (enabled) key.SetValue(ValueName, "\"" + CurrentExePath + "\"", RegistryValueKind.String);
            else if (key.GetValue(ValueName) != null) key.DeleteValue(ValueName, throwOnMissingValue: false);
            return null;
        }
        catch (Exception ex)
        {
            return "Could not change the startup setting: " + ex.Message;
        }
    }

    private static string ExtractExePath(string data)
    {
        data = data.Trim();
        if (data.StartsWith('"'))
        {
            int end = data.IndexOf('"', 1);
            return end > 1 ? data[1..end] : data.Trim('"');
        }
        int exe = data.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
        return exe > 0 ? data[..(exe + 4)] : data;
    }

    private static bool PathsEqual(string? a, string b)
    {
        if (string.IsNullOrEmpty(a)) return false;
        try
        {
            return string.Equals(Path.GetFullPath(Environment.ExpandEnvironmentVariables(a)),
                                 Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception)
        {
            return false;
        }
    }
}
