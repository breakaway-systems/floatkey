using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;

namespace FloatKey;

internal static class Program
{
    [DllImport("user32.dll")]
    private static extern bool AllowSetForegroundWindow(int processId);
    private const int ASFW_ANY = -1;

    /// <summary>
    /// Command line: <c>--settings</c> opens the settings window. If FloatKey is already running
    /// (for the same config folder), the running instance opens it and this process exits.
    /// </summary>
    [STAThread]
    private static int Main(string[] args)
    {
        // Also set via runtimeconfig (csproj); repeated here so it holds even if that file is edited.
        AppContext.SetSwitch("Switch.System.Windows.Input.Stylus.EnablePointerSupport", true);

        // Launch actions with a bare file name ("notepad.exe") are resolved by the shell, which looks in the
        // current directory first. Pin that to System32 so whatever folder FloatKey was started from
        // (a downloads folder, a shared drive) can't supply a look-alike program.
        _ = ConfigStore.Directory; // resolve a relative FLOATKEY_CONFIG_DIR against the original directory first
        try { Environment.CurrentDirectory = Environment.SystemDirectory; }
        catch (Exception) { /* keep the inherited directory */ }

        bool openSettings = args.Any(a => string.Equals(a, "--settings", StringComparison.OrdinalIgnoreCase) ||
                                          string.Equals(a, "/settings", StringComparison.OrdinalIgnoreCase));

        using var mutex = new Mutex(initiallyOwned: true, ConfigStore.InstanceName, out bool isFirst);
        if (!isFirst)
        {
            if (openSettings) SignalRunningInstance();
            return 0;
        }

        var app = new App { OpenSettingsOnStart = openSettings };
        return app.Run();
    }

    private static void SignalRunningInstance()
    {
        try
        {
            // We were started by the user, so we may hand our right to take the foreground to the running instance.
            AllowSetForegroundWindow(ASFW_ANY);
            using var signal = EventWaitHandle.OpenExisting(App.SettingsSignalName);
            signal.Set();
        }
        catch (WaitHandleCannotBeOpenedException)
        {
            // The running copy is an older build without the settings window.
        }
    }
}
