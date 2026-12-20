using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace FloatKey.Settings;

/// <summary>
/// Edits one action entirely by touch: a Keys / Text / Launch app / Show keyboard picker, and for keys a combo
/// builder made of Ctrl / Shift / Alt / Win chips plus a key picker (no "press the shortcut" recorder,
/// since the tablet has no keyboard attached).
/// </summary>
internal sealed class ActionEditor : StackPanel
{
    private static int _groupCounter;

    private readonly RadioButton _typeKeys, _typeText, _typeLaunch, _typeKeyboard;
    private readonly StackPanel _keysPanel, _textPanel, _launchPanel, _keyboardPanel;
    private readonly ToggleButton _ctrl, _shift, _alt, _win;
    private readonly ComboBox _key;
    private readonly TextBlock _preview, _customNote;
    private readonly TextBox _text, _path, _args;
    private readonly ErrorText _error = new();

    /// <summary>A hand-edited combo the builder can't show; kept as-is until the chips or key change.</summary>
    private string? _customCombo;
    private bool _loading;
    private ActionConfig? _original;

    public ActionEditor()
    {
        string group = "fk-action-type-" + (++_groupCounter);
        _typeKeys = Ui.Segment("Keys", group);
        _typeText = Ui.Segment("Text", group);
        _typeLaunch = Ui.Segment("Launch app", group);
        _typeKeyboard = Ui.Segment("Show keyboard", group);
        var types = new WrapPanel();
        types.Children.Add(_typeKeys);
        types.Children.Add(_typeText);
        types.Children.Add(_typeLaunch);
        types.Children.Add(_typeKeyboard);
        foreach (var r in new[] { _typeKeys, _typeText, _typeLaunch, _typeKeyboard }) r.Checked += (_, _) => UpdateVisibility();
        Children.Add(Ui.Label("Action"));
        Children.Add(types);

        // Keys: modifier chips + key picker
        _ctrl = Ui.Chip("Ctrl");
        _shift = Ui.Chip("Shift");
        _alt = Ui.Chip("Alt");
        _win = Ui.Chip("Win");
        var chips = new WrapPanel();
        foreach (var c in new[] { _ctrl, _shift, _alt, _win })
        {
            chips.Children.Add(c);
            c.Checked += (_, _) => OnComboEdited();
            c.Unchecked += (_, _) => OnComboEdited();
        }
        _key = new ComboBox { ItemsSource = KeyCatalog.All, SelectedItem = KeyCatalog.None };
        _key.SetResourceReference(StyleProperty, "FK.ComboBox");
        _key.SelectionChanged += (_, _) => OnComboEdited();
        _preview = Ui.Text("", "FK.Font.SmallSize", "FK.Brush.Ink2");
        _preview.Margin = new Thickness(0, 10, 0, 0);
        _customNote = Ui.Text("", "FK.Font.SmallSize", "FK.Brush.Ink2");
        _customNote.Margin = new Thickness(0, 6, 0, 0);
        _customNote.Visibility = Visibility.Collapsed;

        _keysPanel = new StackPanel();
        _keysPanel.Children.Add(Ui.Label("Modifiers"));
        _keysPanel.Children.Add(chips);
        _keysPanel.Children.Add(Ui.Label("Key"));
        _keysPanel.Children.Add(_key);
        _keysPanel.Children.Add(_preview);
        _keysPanel.Children.Add(_customNote);
        Children.Add(_keysPanel);

        // Text
        _text = Ui.TextBox();
        _text.AcceptsReturn = true;
        _text.TextWrapping = TextWrapping.Wrap;
        _text.MinHeight = 88;
        _text.VerticalContentAlignment = VerticalAlignment.Top;
        _textPanel = new StackPanel();
        _textPanel.Children.Add(Ui.Label("Text to type"));
        _textPanel.Children.Add(_text);
        Children.Add(_textPanel);

        // Launch
        _path = Ui.TextBox();
        var browse = Ui.Button("Browse", "FK.Button.Secondary", (_, _) => Browse());
        browse.Margin = new Thickness(8, 0, 0, 0);
        var pathRow = new DockPanel();
        DockPanel.SetDock(browse, Dock.Right);
        pathRow.Children.Add(browse);
        pathRow.Children.Add(_path);
        _args = Ui.TextBox();
        _launchPanel = new StackPanel();
        _launchPanel.Children.Add(Ui.Label("Program, file or web address"));
        _launchPanel.Children.Add(pathRow);
        _launchPanel.Children.Add(Ui.Label("Arguments (optional)"));
        _launchPanel.Children.Add(_args);
        Children.Add(_launchPanel);

        // Show keyboard: nothing to set
        var keyboardNote = Ui.Text("Shows the Windows touch keyboard, or hides it if it is showing. Works even when the touch keyboard is kept hidden.",
                                   "FK.Font.SmallSize", "FK.Brush.Ink2");
        keyboardNote.Margin = new Thickness(0, 10, 0, 0);
        _keyboardPanel = new StackPanel();
        _keyboardPanel.Children.Add(keyboardNote);
        Children.Add(_keyboardPanel);

        Children.Add(_error);
        Load(null);
    }

    public void Load(ActionConfig? action)
    {
        _loading = true;
        _original = action;
        string type = (action?.Type ?? "keys").Trim().ToLowerInvariant();
        (type switch { "text" => _typeText, "launch" => _typeLaunch, "keyboard" => _typeKeyboard, _ => _typeKeys }).IsChecked = true;

        _customCombo = null;
        string? combo = type == "keys" ? action?.Keys : null;
        if (KeyCatalog.TryDecompose(combo, out bool ctrl, out bool shift, out bool alt, out bool win, out var key))
        {
            _ctrl.IsChecked = ctrl; _shift.IsChecked = shift; _alt.IsChecked = alt; _win.IsChecked = win;
            _key.SelectedItem = key;
        }
        else
        {
            _ctrl.IsChecked = _shift.IsChecked = _alt.IsChecked = _win.IsChecked = false;
            _key.SelectedItem = KeyCatalog.None;
            _customCombo = combo;
        }
        _text.Text = type == "text" ? action?.Text ?? "" : "";
        _path.Text = type == "launch" ? action?.Path ?? "" : "";
        _args.Text = type == "launch" ? action?.Args ?? "" : "";
        _loading = false;
        UpdatePreview();
        UpdateVisibility();
        _error.Show(null);
    }

    private void OnComboEdited()
    {
        if (_loading) return;
        _customCombo = null; // any edit in the builder replaces a hand-edited combo
        UpdatePreview();
    }

    private string CurrentCombo() => _customCombo ?? KeyCatalog.Compose(
        _ctrl.IsChecked == true, _shift.IsChecked == true, _alt.IsChecked == true, _win.IsChecked == true,
        (_key.SelectedItem as KeyChoice)?.Token);

    private void UpdatePreview()
    {
        string combo = CurrentCombo();
        _preview.Text = combo.Length == 0 ? "Sends nothing yet. Pick a key, a modifier, or both." : "Sends " + combo;
        if (_customCombo != null)
        {
            _customNote.Text = "This combo was set in config.json and is kept as written. Changing the chips or key above replaces it.";
            _customNote.Visibility = Visibility.Visible;
        }
        else
        {
            _customNote.Visibility = Visibility.Collapsed;
        }
    }

    private void UpdateVisibility()
    {
        _keysPanel.Visibility = _typeKeys.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        _textPanel.Visibility = _typeText.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        _launchPanel.Visibility = _typeLaunch.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        _keyboardPanel.Visibility = _typeKeyboard.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Browse()
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Choose a program or file",
            Filter = "Programs and shortcuts|*.exe;*.lnk;*.bat;*.cmd|All files|*.*",
            CheckFileExists = true,
        };
        try
        {
            string current = Environment.ExpandEnvironmentVariables(_path.Text.Trim());
            string? dir = Path.GetDirectoryName(current);
            if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir)) dlg.InitialDirectory = dir;
        }
        catch (ArgumentException) { }
        if (dlg.ShowDialog(Window.GetWindow(this)) == true) _path.Text = dlg.FileName;
    }

    /// <summary>Checks the current values and shows an inline error naming the fix. Returns true when valid.</summary>
    public bool Validate()
    {
        string? error = null;
        _path.Tag = null;
        _text.Tag = null;
        if (_typeKeys.IsChecked == true)
        {
            string combo = CurrentCombo();
            if (combo.Length == 0) error = "Pick a key or turn on at least one modifier.";
            else
            {
                try { InputSender.Parse(combo); }
                catch (FormatException ex) { error = ex.Message + " Pick the keys again with the chips and key list."; }
            }
        }
        else if (_typeText.IsChecked == true)
        {
            if (_text.Text.Length == 0) { error = "Enter the text to type."; _text.Tag = "error"; }
        }
        else if (_typeLaunch.IsChecked == true)
        {
            string p = _path.Text.Trim();
            if (p.Length == 0) { error = "Enter a program, file or web address, or tap Browse."; _path.Tag = "error"; }
            else if (!p.Contains('%') && !p.Contains("://") && Path.IsPathRooted(p) && !File.Exists(p) && !Directory.Exists(p))
            {
                error = "Nothing exists at that path. Check it or tap Browse.";
                _path.Tag = "error";
            }
        }
        _error.Show(error);
        return error == null;
    }

    public ActionConfig Build()
    {
        // Keep unknown hand-edited properties when the type is unchanged.
        var extra = _original?.Extra;
        if (_typeText.IsChecked == true) return new ActionConfig { Type = "text", Text = _text.Text, Extra = extra };
        if (_typeKeyboard.IsChecked == true) return new ActionConfig { Type = "keyboard", Extra = extra };
        if (_typeLaunch.IsChecked == true)
            return new ActionConfig
            {
                Type = "launch",
                Path = _path.Text.Trim(),
                Args = string.IsNullOrWhiteSpace(_args.Text) ? null : _args.Text.Trim(),
                Extra = extra,
            };
        return new ActionConfig { Type = "keys", Keys = CurrentCombo(), Extra = extra };
    }

    /// <summary>A short default label for a new slot, from the action.</summary>
    public string Describe() => Build().Describe();
}
