using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace FloatKey;

/// <summary>
/// The Windows touch keyboard: the per-user "Show the touch keyboard" setting (Settings > Time &amp; language >
/// Typing > Touch keyboard), and showing the keyboard on demand for the "keyboard" action.
/// The registry is the source of truth for the setting; config.json only remembers what FloatKey replaced.
/// </summary>
internal static class TouchKeyboard
{
    public const string KeyPath = @"Software\Microsoft\TabletTip\1.7";
    public const string ValueName = "TouchKeyboardTapInvoke";

    /// <summary>"Show the touch keyboard": 0 = Never, 1 = When no keyboard attached, 2 = Always. Absent = Windows default.</summary>
    public const int Never = 0;

    // ------------------------------------------------------------------ the "Show the touch keyboard" setting

    /// <summary>The current value, or null when it is absent (or not a DWORD).</summary>
    public static int? ReadTapInvoke(string keyPath = KeyPath)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(keyPath, writable: false);
            return key?.GetValue(ValueName) is int value ? value : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>True when Windows is set to never show the touch keyboard on its own.</summary>
    public static bool IsHidden(string keyPath = KeyPath) => ReadTapInvoke(keyPath) == Never;

    /// <summary>Sets the value to Never. Returns an error message or null.</summary>
    public static string? Hide(string keyPath = KeyPath) => Write(Never, keyPath);

    /// <summary>
    /// Puts back <paramref name="previous"/> (null = delete the value, which is Windows' default).
    /// Only acts while the value is still Never, so a choice made since in Windows Settings is left alone.
    /// Returns an error message or null.
    /// </summary>
    public static string? Restore(int? previous, string keyPath = KeyPath)
    {
        if (!IsHidden(keyPath)) return null;
        // The remembered value comes from config.json; only write one Windows defines, otherwise use the default.
        if (previous is < 0 or > 2) previous = null;
        return Write(previous, keyPath);
    }

    private static string? Write(int? value, string keyPath)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(keyPath, writable: true);
            if (value.HasValue) key.SetValue(ValueName, value.Value, RegistryValueKind.DWord);
            else key.DeleteValue(ValueName, throwOnMissingValue: false);
            return null;
        }
        catch (Exception ex)
        {
            return "Could not change the touch keyboard setting: " + ex.Message;
        }
    }

    // ------------------------------------------------------------------ showing the keyboard on demand

    [ComImport, Guid("37c994e7-432b-4834-a2f7-dce1f13b834b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ITipInvocation
    {
        void Toggle(IntPtr hwnd);
    }

    /// <summary>CLSID of the touch keyboard host's UIHostNoLaunch class, which implements ITipInvocation.</summary>
    private static readonly Guid UIHostNoLaunch = new("4ce576fa-83dc-4f88-951c-9d0782b4e376");

    [DllImport("user32.dll")]
    private static extern IntPtr GetDesktopWindow();

    /// <summary>
    /// Shows the touch keyboard, or hides it if it is showing. Works whatever "Show the touch keyboard" is set to.
    /// If the keyboard host isn't running (COM activation fails), starts TabTip.exe from its full path instead.
    /// </summary>
    public static void Toggle()
    {
        object? host = null;
        try
        {
            var type = Type.GetTypeFromCLSID(UIHostNoLaunch, throwOnError: true)!;
            host = Activator.CreateInstance(type);
            ((ITipInvocation)host!).Toggle(GetDesktopWindow());
            return;
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException or TypeLoadException)
        {
            // Not running: fall through to starting it.
        }
        finally
        {
            if (host != null && Marshal.IsComObject(host)) Marshal.ReleaseComObject(host);
        }
        StartTabTip();
    }

    private static void StartTabTip()
    {
        // Full path, never a bare name, so nothing on PATH or in the working directory can stand in for it.
        string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonProgramFiles),
                                   "microsoft shared", "ink", "TabTip.exe");
        if (!File.Exists(path)) throw new FileNotFoundException("The touch keyboard (TabTip.exe) was not found.", path);
        // TabTip.exe asks for uiAccess in its manifest, so it must go through the shell.
        using var _ = Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
    }
}
