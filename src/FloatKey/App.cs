using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using FloatKey.Settings;
using Microsoft.Win32;

namespace FloatKey;

internal sealed class App : Application
{
    /// <summary>Active Breakaway theme. Dark is the default; Theme.LightUri also works.</summary>
    private const string ThemeUri = Theme.DarkUri;

    private AppConfig _config = AppConfig.CreateDefault();
    private bool _configWritable = true;
    private ButtonWindow? _button;
    private TrayIcon? _tray;
    private ToastWindow? _toast;
    private SettingsWindow? _settings;
    private EventWaitHandle? _settingsSignal;
    private RegisteredWaitHandle? _settingsWait;

    /// <summary>Open the settings window once started (the --settings switch).</summary>
    public bool OpenSettingsOnStart { get; init; }

    /// <summary>Name of the event another instance sets to ask this one to open settings.</summary>
    public static string SettingsSignalName => ConfigStore.InstanceName + ".OpenSettings";

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        DispatcherUnhandledException += OnUnhandledException;

        Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri(ThemeUri, UriKind.Absolute) });

        _config = ConfigStore.Load(out string? error, out _configWritable);

        _tray = new TrayIcon(OpenSettings, OpenConfig, ReloadConfig, ExitApp);
        _toast = new ToastWindow();
        _button = new ButtonWindow(_config, RunAction, SavePosition, OpenSettings);
        _button.Show();

        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;

        // Let a second launch ("FloatKey.exe --settings") ask this instance to open settings.
        _settingsSignal = new EventWaitHandle(false, EventResetMode.AutoReset, SettingsSignalName);
        _settingsWait = ThreadPool.RegisterWaitForSingleObject(_settingsSignal,
            (_, _) => Dispatcher.BeginInvoke(new Action(OpenSettings)), null, Timeout.Infinite, executeOnlyOnce: false);

        if (error != null) Notify(error, isError: true);
        if (OpenSettingsOnStart) Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(OpenSettings));
    }

    protected override void OnExit(ExitEventArgs e)
    {
        SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
        _settingsWait?.Unregister(null);
        _settingsSignal?.Dispose();
        _tray?.Dispose();
        _tray = null;
        base.OnExit(e);
    }

    private void OnDisplaySettingsChanged(object? sender, EventArgs e) =>
        Dispatcher.BeginInvoke(new Action(() => _button?.RequestPlace()));

    /// <summary>Brief confirmation that never takes focus; errors also go to the tray balloon.</summary>
    private void Notify(string message, bool isError)
    {
        _toast?.ShowMessage(message, isError, _button?.Hwnd ?? IntPtr.Zero);
        if (isError) _tray?.ShowMessage(message, isError: true);
    }

    /// <summary>Runs an action and reports a failure. Returns true on success.</summary>
    private bool RunAction(ActionConfig? action)
    {
        string? error = ActionRunner.Run(action);
        if (error != null) Notify(error, isError: true);
        return error == null;
    }

    private void SavePosition(AppConfig config)
    {
        // Patch only "position" in the file, so edits made on disk since the last load survive.
        // If the file can't be parsed, SavePosition writes nothing (the user may be mid-edit).
        if (config.Position != null) ConfigStore.SavePosition(config.Position);
    }

    private void OpenSettings()
    {
        if (_settings != null)
        {
            if (_settings.WindowState == WindowState.Minimized) _settings.WindowState = WindowState.Normal;
            _settings.Activate();
            return;
        }

        // Load fresh from disk so the editor never brings back stale values.
        var fresh = ConfigStore.Load(out string? error, out _);
        var working = error == null ? fresh : ConfigStore.Clone(_config);
        if (working.Position == null || error == null) working.Position = _config.Position;

        _settings = new SettingsWindow(working, error, _button?.Hwnd ?? IntPtr.Zero, SaveFromSettings);
        _settings.Closed += (_, _) => _settings = null;
        _settings.Show();
        _settings.Activate();
    }

    /// <summary>Full write from the settings window, then live apply. Returns an error message or null.</summary>
    private string? SaveFromSettings(AppConfig edited)
    {
        // Same edge: keep wherever the button is right now (it may have moved while settings were open).
        // New edge chosen in settings: use the edge and percent from the editor.
        var live = _config.Position ?? new PositionConfig();
        if (edited.Position == null || edited.Position.Dock == live.Dock)
            edited.Position = new PositionConfig { Edge = live.Edge, Percent = live.Percent };
        edited.Normalize();
        if (!ConfigStore.Save(edited)) return "Could not write " + ConfigStore.FilePath + ". Check that the folder is writable.";
        _config = edited;
        _configWritable = true;
        _button?.ApplyConfig(_config);
        Notify("Settings saved.", isError: false);
        return null;
    }

    private void OpenConfig()
    {
        if (!File.Exists(ConfigStore.FilePath)) ConfigStore.Save(_config);
        try
        {
            using var _ = Process.Start(new ProcessStartInfo(ConfigStore.FilePath) { UseShellExecute = true });
        }
        catch (Win32Exception)
        {
            // No .json association: fall back to Notepad.
            // Full path, so a notepad.exe planted in the working directory or on PATH is never picked up.
            string notepad = Path.Combine(Environment.SystemDirectory, "notepad.exe");
            try { using var _ = Process.Start(notepad, "\"" + ConfigStore.FilePath + "\""); }
            catch (Exception ex) { Notify("Could not open config: " + ex.Message, true); }
        }
    }

    private void ReloadConfig()
    {
        _config = ConfigStore.Load(out string? error, out _configWritable);
        _button?.ApplyConfig(_config);
        Notify(error ?? "Config reloaded.", isError: error != null);
    }

    private void ExitApp()
    {
        _settings?.Close();
        _toast?.Close();
        _button?.Close();
        Shutdown();
    }

    private void OnUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(ConfigStore.Directory);
            string log = Path.Combine(ConfigStore.Directory, "error.log");
            // Keep the log from growing without bound if something fails repeatedly.
            if (File.Exists(log) && new FileInfo(log).Length > 1024 * 1024) File.Delete(log);
            File.AppendAllText(log,
                $"[{DateTime.Now:O}] {e.Exception}{Environment.NewLine}");
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        _tray?.ShowMessage("Unexpected error: " + e.Exception.Message, isError: true);
        e.Handled = true;
    }
}
